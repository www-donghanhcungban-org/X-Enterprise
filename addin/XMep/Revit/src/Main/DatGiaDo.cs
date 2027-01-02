using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using XMEP.Core.HinhHoc;
using XMEP.Core.KetQua;
using XMEP.Core.Luat;
using XMEP.Revit.Khung;

namespace XMEP.Revit.Lenh
{
    /// <summary>
    /// ĐẶT GIÁ ĐỠ — MỘT nút, hộp thoại 3 vùng ở đỉnh (anh 21–22/11): Ống gió | Ống nước | Máng cáp; Chạy = đặt giá của vùng đang chọn.
    /// Vùng ỐNG GIÓ NGANG (đợt 1 HVAC): chữ nhật → giá V (trapeze), tròn → đai treo.
    /// Rải theo luật Core <see cref="RaiGiaDo"/> (cách phụ kiện 500, khoảng ≤ 1700, né mối bích 150 + thân tap, ống ngắn 1 giá / không giá);
    /// ty đo THẬT tới mặt dưới sàn / dầm / mái phía trên (cả file link, <see cref="KhoKetCau"/>). Giá là Duct Accessories theo LEVEL của ống, ghi hệ
    /// (XMEP_He) + ống (XMEP_Ong) → tắt hệ (category / lọc XMEP_He) là giá tắt theo. Chạy lại không đặt trùng (đã có giá trong hành lang ống, cách vị trí
    /// &lt; nửa khoảng). Ống đứng (khung V + eke), ống dốc &gt; 2 %, ống oval, ống xoay tiết diện lệch: báo "bước sau", không im lặng.
    /// Vùng ỐNG NƯỚC / MÁNG CÁP: xem DatGiaDo.CacHe.cs. Dùng chung: nạp family (thiếu / bản cũ), kết cấu, chỉ mục mọi ống / máng (ty né ống cắt
    /// ngang, dò ty xuyên ống), giá đã có, đo ty, đặt (theo level + workset của ống, xoay theo lô).
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public sealed partial class DatGiaDo : LenhHT
    {
        public override string Ten => "Đặt giá đỡ ống gió";

        /// <summary>Tên lệnh khi chạy vùng ống nước / máng cáp (bước Undo, bảng kết quả, nhật ký — NguCanh.DoiTenLenh).</summary>
        internal const string TenOngNuoc = "Đặt giá đỡ ống nước", TenMangCap = "Đặt giá đỡ máng cáp";

        /// <summary>
        /// Phiên bản bộ family X-MEP cài kèm (tham số type XMEP_Phien_ban của mọi XMEP_GD_*, số nguyên yyyyMMddHH). Family X-MEP trong dự án cũ hơn → nạp đè
        /// từ &lt;dll&gt;\Families (giữ số đã ghi trên giá cũ + ghi lại XMEP_He / XMEP_Ong) + 1 dòng báo. Tăng khi sửa hình family.
        /// 22/11 20h: ty THAM SỐ M6–M16 (trước: 20261122 — ty theo khối M10 / M12 / M16). 22/11 22h: ê ke ống đứng V2 (chống xiên, 2 tay đối xứng) +
        /// khung / ê ke chỉ giữ thép V40x4 / V50x5 / V63x6. 23/11 13h: ê ke xiên thoải — cột thòng R/2 thay R (anh: "V xiên đặt giữa, ê ke tính ngắn lại").
        /// </summary>
        public const int PhienBanFamily = 2026123108;

        /// <summary>
        /// Shared parameter của bộ giá X-MEP (F1, GUID CỐ ĐỊNH — View Filter / Schedule / Tag theo GUID): XMEP_He = tên hệ được đỡ, XMEP_Ong = UniqueId ống
        /// được đỡ (nhiều ống nối ";"). Bộ dựng family (ThuFamilyGiaDo) dùng đúng các GUID này.
        /// </summary>
        internal static readonly Guid GuidXmepHe = new Guid("16338f11-83dc-4aed-924b-e2b97cb77967"), GuidXmepOng = new Guid("62a796da-2181-4b7d-a89c-40a05b13b766");
        internal const string TenXmepHe = "XMEP_He", TenXmepOng = "XMEP_Ong";

        // Revit có thể giữ tên định nghĩa cũ trong dự án dù family mới dùng cùng GUID.
        static Parameter LienKet(Element e, bool he)
            => e.get_Parameter(he ? GuidXmepHe : GuidXmepOng)
                ?? e.LookupParameter(he ? TenXmepHe : TenXmepOng)
                ?? e.LookupParameter(he ? "HT_He" : "HT_Ong");

        const double MM = 1 / 304.8;

        /// <summary>Bộ thử: true = cả view, false = tự chọn / đang chọn (không hiện hộp thoại).</summary>
        internal static bool? CaViewThu { get; set; }

        /// <summary>Bộ thử: view dùng cho "cả view" thay view đang mở (Revit chặn đổi view đang mở giữa lượt thử).</summary>
        internal static ElementId ViewThu { get; set; }

        /// <summary>Bộ thử: bỏ bước đọc kết cấu (đo xem đọc hình học link có làm lần lưu sau chậm không).</summary>
        internal static bool KhongDoTyThu { get; set; }

        /// <summary>Bộ thử (so A/B): true = tạo "có hướng" (level làm host, không thuộc level, khỏi xoay) thay cho tạo theo level + xoay.</summary>
        internal static bool TaoCoHuongThu { get; set; }

        /// <summary>Bộ thử: bước làm tròn ty (mm) thay mặc định của bảng (0 = theo bảng).</summary>
        internal static double BuocTyThu { get; set; }

        /// <summary>Bộ thử: bảng giá dùng khi không hiện hộp thoại (null = bảng mặc định X-MEP của VÙNG thử — bộ thử không đọc bảng anh đã lưu).</summary>
        internal static BangGiaDo BangThu { get; set; }

        /// <summary>Bộ thử: vùng chạy khi không hiện hộp thoại (null = ống gió).</summary>
        internal static VungGiaDo? VungThu { get; set; }

        /// <summary>Bộ thử: chip nhóm hệ vùng ống nước (null / rỗng = mọi nhóm).</summary>
        internal static List<LoaiGiaDo> NhomOngThu { get; set; }

        /// <summary>Bộ thử: phần giá (Ngang / Đứng) — null = cả hai (hành vi trước 23/11).</summary>
        internal static PhanGiaDo? PhanThu { get; set; }
        internal static bool XemTruocThu { get; set; }
        internal static Action<BuocTiep> BuocApDungThu { get; set; }

        Action<NguCanh, IList<ElementId>> _moApDung;
        IList<ElementId> _ongDaXem;

        public static bool SupportsDuct(Element support, Duct duct) =>
            support is FamilyInstance fi &&
            fi.get_Parameter(GuidXmepHe)?.Definition.Name == TenXmepHe &&
            fi.get_Parameter(GuidXmepOng)?.Definition.Name == TenXmepOng &&
            fi.get_Parameter(GuidXmepOng)?.AsString() == duct.UniqueId &&
            fi.Symbol.LookupParameter(ThamSoPhienBan)?.AsInteger() == PhienBanFamily;

        public static double RodFeet(double gapFeet)
        {
            var rules = BangGiaDo.MacDinh();
            var mm = gapFeet * 304.8;
            if (!(mm >= rules.TyLamTronMm && mm <= rules.TyMaxMm))
                throw new InvalidOperationException("Khoảng neo ngoài giới hạn.");
            return rules.LamTronTy(mm) / 304.8;
        }

        public static void TryHorizontal(UIApplication app, Duct duct)
        {
            var command = new DatGiaDo { _ongDaXem = new[] { duct.Id } };
            var report = Runner.ChayNgam(app, "X-MEP · Thử đai treo", nc =>
                command.ChayOngGio(nc, nc.UiDoc.ActiveView, false, MacDinhCua(VungGiaDo.OngGio),
                    PhanGiaDo.Ngang), out var reason);
            if (report == null) throw new InvalidOperationException(reason);
            if (report.DaHuy || report.LoiTool.Count > 0)
                throw new InvalidOperationException("Đặt giá bị hủy hoặc thiếu kết quả.");
        }

        /// <summary>Bộ thử (chẩn đoán khoảng giá): ghi kế hoạch rải từng tuyến + vị trí bị bỏ và vì sao. null = tắt.</summary>
        internal static Action<string> NhatKyRaiThu { get; set; }

        /// <summary>Khoá cài đặt: bảng giá đỡ lưu THEO DỰ ÁN (%LOCALAPPDATA%\X-Enterprise\MEP\Professional\cai_dat\BangGiaDo@&lt;dự án&gt;.xml), như bảng kiểu nối.</summary>
        public const string KhoaBang = "BangGiaDo";

        /// <summary>Bảng của vùng ống nước / máng cáp — KHOÁ RIÊNG (22/11 "các hệ"): bảng ống gió anh đã lưu không bị dòng hệ khác làm hỏng.</summary>
        public const string KhoaBangOngNuoc = "BangGiaDoOngNuoc", KhoaBangMangCap = "BangGiaDoMangCap";

        internal static string KhoaCua(VungGiaDo v) => v == VungGiaDo.OngNuoc ? KhoaBangOngNuoc : v == VungGiaDo.MangCap ? KhoaBangMangCap : KhoaBang;

        internal static BangGiaDo MacDinhCua(VungGiaDo v)
            => v == VungGiaDo.OngNuoc ? BangGiaDoHe.MacDinhOngNuoc() : v == VungGiaDo.MangCap ? BangGiaDoHe.MacDinhMangCap() : BangGiaDo.MacDinh();

        /// <summary>Các vùng theo thứ tự thẻ ở đỉnh hộp thoại.</summary>
        static readonly VungGiaDo[] CacVung = { VungGiaDo.OngGio, VungGiaDo.OngNuoc, VungGiaDo.MangCap };

        /// <summary>Family X-MEP của vùng (chỉ nạp family mà bảng vùng có dùng) — giá ngang + khung V ống đứng (<see cref="HoKhung"/>) + ê ke tường (<see cref="HoEke"/>).</summary>
        internal static string[] HoCua(VungGiaDo v) => HoNgang(v).Concat(new[] { HoKhung(v), HoEke(v) }).ToArray();

        /// <summary>Ê ke tường ống đứng của vùng (nhóm phụ kiện của hệ).</summary>
        internal static string HoEke(VungGiaDo v)
            => v == VungGiaDo.OngNuoc ? BangGiaDo.HoEkeTuongOngNuoc : v == VungGiaDo.MangCap ? BangGiaDo.HoEkeTuongMangCap : BangGiaDo.HoEkeTuongOngGio;

        /// <summary>Family giá NGANG của vùng (luồng ngang chỉ nạp các family này; khung ống đứng chỉ nạp khi có ống đứng cần khung).</summary>
        static string[] HoNgang(VungGiaDo v)
            => v == VungGiaDo.OngNuoc ? new[] { BangGiaDo.HoTreoOngNuoc, BangGiaDo.HoTrapezeOngNuoc }
             : v == VungGiaDo.MangCap ? new[] { BangGiaDo.HoTrapezeMangCap }
             : new[] { BangGiaDo.HoTrapeze, BangGiaDo.HoDaiTron };

        /// <summary>Khung V ống đứng của vùng (nhóm phụ kiện của hệ).</summary>
        internal static string HoKhung(VungGiaDo v)
            => v == VungGiaDo.OngNuoc ? BangGiaDo.HoKhungDungOngNuoc : v == VungGiaDo.MangCap ? BangGiaDo.HoKhungDungMangCap : BangGiaDo.HoKhungDungOngGio;

        /// <summary>
        /// Ty ngoài bộ M6–M16 (Core <see cref="TyGiaDo"/>, luật anh 22/11 19:30 — bảng lưu trước đó, vd M20): giá vẫn đặt theo bảng, MỘT dòng Cần kiểm
        /// để anh sửa bảng (không tự đổi cỡ anh đã chọn).
        /// </summary>
        static void BaoTyLa(BaoCao bc, IEnumerable<GiaDat> gia)
        {
            var la = gia.Where(g => !TyGiaDo.LaCoChuan(g.DkTyMm)).ToList();
            if (la.Count == 0) return;
            bc.CanKiem(la.Count + " giá ty " + string.Join(" / ", la.Select(g => TyGiaDo.Ten(g.DkTyMm)).Distinct()), "Ty ngoài M6–M16 — anh sửa bảng giá",
                la.SelectMany(g => g.Chung && g.OngChung != null ? g.OngChung : new List<long> { g.OngId }).Distinct());
        }

        /// <summary>Nhóm Revit của giá vùng (anh 22/11: giá là phụ kiện của hệ — tắt hệ là giá tắt theo; máng không có nhóm phụ kiện → Cable Tray Fittings).</summary>
        static BuiltInCategory NhomGia(VungGiaDo v)
            => v == VungGiaDo.OngNuoc ? BuiltInCategory.OST_PipeAccessory : v == VungGiaDo.MangCap ? BuiltInCategory.OST_CableTrayFitting : BuiltInCategory.OST_DuctAccessory;

        static bool BangDung(BangGiaDo bang, string ho) => bang.Dong.Any(d => d?.Gia != null && d.Gia.StartsWith(ho + " : ", StringComparison.Ordinal));

        /// <summary>Gợi ý kèm câu "ty có thể xuyên ống / máng khác" (DoTy) theo vùng.</summary>
        const string GoiYXuyenOngGio = " — chọn cả 2 ống để làm giá 2 lớp, hoặc dời giá", GoiYXuyenHe = " — dời giá";

        sealed class GiaDat
        {
            public XYZ Goc;
            public double GocQuay;
            public FamilySymbol Sym;
            public Level Lv;
            public double ThanhMm, TyMm, DkTyMm, DuongKinhMm;
            /// <summary>Ty cách đầu thanh (mm) theo BẢNG — family đặt ty đúng chỗ lệnh đã đo (trước 22/11 ghi cứng 40: anh sửa bảng thì ty lệch chỗ đo).</summary>
            public double TyCachDauMm = 40;
            /// <summary>Gốc tại TÂM ống, ghi Duong_kinh (đai ống gió tròn, quang treo ống nước); false = giá V (gốc mặt trên thanh = đáy ống / máng).</summary>
            public bool Tron;
            /// <summary>Giá của cặp ống chồng (2 lớp, chung ty).</summary>
            public bool HaiLop;
            /// <summary>false = tắt tắc kê (giá DƯỚI của cặp 2 lớp: ty bắt vào thanh trên, không khoan bê tông); null = theo family.</summary>
            public bool? CoTacKe;
            public string He, Ong, CanKiem;
            public long OngId;
            /// <summary>Workset của ống được đỡ (dự án chia workset theo hệ: tắt workset hệ là giá tắt theo).</summary>
            public WorksetId Ws;
            /// <summary>Các hệ: nhãn dòng báo cáo ("quang treo PCCC : Chuan", "giá V chung Chiller : V40x4"…).</summary>
            public string Nhan;
            /// <summary>Giá CHUNG nhiều ống / máng: ống tại trạm (Id, theo thứ tự ngang); mọi ống trong phạm vi của các tuyến cùng giá (dòng báo cáo).</summary>
            public bool Chung;
            public List<long> OngChung, OngNhom;
            /// <summary>Giá chung: ống cao hơn mặt thanh (đáy thấp nhất) nhiều nhất bao nhiêu mm — cần đệm.</summary>
            public double ChenhDemMm;
            /// <summary>Khung V ống đứng trên sàn: ghi ô khung Rong × Sau (+ Le, bu lông, thép lật) thay cho ty / thanh / đường kính.</summary>
            public bool Khung;
            public double KhungRongMm, KhungSauMm;
            /// <summary>
            /// Khung: phần thò mỗi đầu thanh (mm; 0 = mặc định 150) — anh 23/11 "L ngắn nhất giữa 2 kết cấu": thanh theo phương ngắn nhất, thò vừa tới
            /// kết cấu. <see cref="KhungXoay"/> = thanh theo cạnh ngắn; <see cref="KhungBotMm"/> = mỗi thanh ngắn hơn bản cũ (báo cáo tiết kiệm);
            /// <see cref="KhungVuonLo"/> = thanh vươn qua lỗ / hộp kỹ thuật rộng.
            /// </summary>
            public double KhungLeMm, KhungBotMm;
            public bool KhungXoay, KhungVuonLo;
            /// <summary>Ê ke tường đặt THAY khung sàn (ống đứng sát tường, ít thép hơn — anh 23/11); thép bớt ghi ở <see cref="KhungBotMm"/>.</summary>
            public bool EkeThayKhung;
            /// <summary>Ê ke tường ống đứng: ghi Rong (dọc tường) × Sau (vuông góc tường) + Cach_tuong (tâm → mặt tường); family −Y về tường.</summary>
            public bool Eke;
            public double EkeCachTuongMm;
            /// <summary>Ê ke V2: bộ xiên tối đa (mm) theo chỗ tường / sàn lệnh dò — null = không giới hạn (chỉ theo tay).</summary>
            public double? EkeXienToiDaMm;
            /// <summary>Giá KHÔNG đối xứng qua tâm (ê ke): góc 180° vẫn phải xoay (giá đối xứng bỏ qua 180° — đỡ một lần xoay).</summary>
            public bool KhongDoiXung;
            /// <summary>Giá đã tạo (sau <see cref="Dat"/>; lô hỏng làm lại thì ghi lại).</summary>
            public ElementId Moi;
        }

        /// <summary>Khung chuẩn của MỘT tuyến (chiều cố định, toạ độ dọc tuyến mm tính từ Dau) — dùng chung cho giá đơn + dò cặp 2 lớp.</summary>
        sealed class KhungTuyen
        {
            public TuyenOng T;
            public Duct D;
            public bool Tron;
            public List<ElementId> Ids;
            public readonly List<long> OngTuyen = new List<long>(), Ong = new List<long>();
            /// <summary>UniqueId mọi đoạn của tuyến: khớp giá đã có theo XMEP_Ong.</summary>
            public HashSet<string> UidTuyen;
            public XYZ Dau, Truc, NgangH, N;
            public double Dai, W, H, Ins, GocQuay;
            public List<VungCam> Cam;
            public string Co;
            /// <summary>Đoạn từng ống trên trục (mm) → giá ghi đúng ống nó đỡ (XMEP_Ong, XMEP_He, level).</summary>
            public readonly List<Tuple<double, double, Duct>> Doan = new List<Tuple<double, double, Duct>>();
            /// <summary>Cặp 2 lớp: tuyến phía trên / phía dưới đi chung giá; đoạn chung tính trong khung CỦA tuyến này.</summary>
            public KhungTuyen Tren, Duoi;
            public double ChungTu, ChungDen;
            public bool CoHaiLop => Tren != null || Duoi != null;
            public Duct OngTai(double s) => Doan.FirstOrDefault(x => s >= x.Item1 - 1 && s <= x.Item2 + 1)?.Item3 ?? D;
        }

        sealed class ViecTuyen
        {
            /// <summary>Ống của tuyến TRONG phạm vi (đã đăng ký đầu vào) — dòng kết quả chỉ nêu các ống này.</summary>
            public readonly List<long> Ong = new List<long>();
            /// <summary>Mọi ống của tuyến (kể cả ống anh không chọn / ngoài view): tính vị trí, né, bỏ qua khi dò ty xuyên ống.</summary>
            public readonly List<long> OngTuyen = new List<long>();
            public readonly List<GiaDat> Gia = new List<GiaDat>();
            public ElementId DaiDien;
            public string Co, NhanGia, NhanGia2Lop, KhongLam, KhongCan, CanKiemKhongGia;
            /// <summary>Câu "Ống dốc …" — chỉ báo khi tuyến CÓ giá mới (chạy lại không giá mới thì không nhắc lại, không chặn "Đã có giá").</summary>
            public string GhiDoc;
            /// <summary>DaCo2Lop: trạm 2 lớp bỏ vì CẢ 2 ống đã có giá (chạy lại) — chỉ khi đó ống dưới mới là "Đã có giá" (soát 23/11 #2).</summary>
            public int DaCo, NgoaiPhamVi, SoGia2Lop, DaCo2Lop;
            public readonly List<string> CanKiemTuyen = new List<string>();
            public readonly List<ElementId> GiaMoi = new List<ElementId>();
            public readonly List<ElementId> GiaMoi2Lop = new List<ElementId>();
            public readonly List<Tuple<long, long, string>> CanKiemGia = new List<Tuple<long, long, string>>();   // (ống, giá, câu)
            /// <summary>Tuyến DƯỚI của cặp 2 lớp: tuyến trên mang giá chung (kết cục theo tuyến đó). Tuyến TRÊN: tuyến dưới của cặp.</summary>
            public ViecTuyen HaiLopVoi, CapDuoi;
        }

        protected override void Chay(NguCanh nc)
        {
            var doc = nc.Doc;
            var bc = nc.BaoCao;
            var view = (ViewThu != null ? doc.GetElement(ViewThu) as View : null) ?? nc.UiDoc.ActiveView;

            // 0) hộp thoại 3 vùng: phạm vi + bảng chọn giá + thông số CỦA MỖI VÙNG (khoá riêng); nói rõ family nào sẽ được nạp
            // (QUY_UOC: không nạp im lặng). Hộp thoại tự nhớ vùng lần trước.
            VungGiaDo vung;
            bool caView;
            BangGiaDo bang;
            var nhomOng = new List<LoaiGiaDo>();
            var phan = PhanGiaDo.CaHai;
            bool xemTruoc = false;
            if (CaViewThu.HasValue)
            {
                vung = VungThu ?? VungGiaDo.OngGio;
                caView = CaViewThu.Value;
                bang = BangThu != null ? CuaSoGiaDo.Sao(BangThu) : MacDinhCua(vung);
                if (NhomOngThu != null) nhomOng.AddRange(NhomOngThu);
                phan = PhanThu ?? PhanGiaDo.CaHai;
                xemTruoc = XemTruocThu && phan == PhanGiaDo.Dung;
            }
            else
            {
                var bangVung = new Dictionary<VungGiaDo, BangGiaDo>();
                var loiVung = new Dictionary<VungGiaDo, string>();
                foreach (var v in CacVung)
                {
                    bangVung[v] = DocBang(doc, v, out var l);
                    if (l != null) loiVung[v] = l;
                }
                vung = VungGiaDo.OngGio;
                bang = bangVung[vung];
                caView = false;
                if (Runner.HienKetQua)
                {
                    var thieuVung = new Dictionary<VungGiaDo, IList<string>>();
                    var dsVung = new Dictionary<VungGiaDo, IList<string>>();
                    foreach (var v in CacVung)
                    {
                        var th = HoCua(v).Where(h => TimHo(doc, h) == null).ToList();
                        thieuVung[v] = th;
                        dsVung[v] = DanhSachGia(doc, v, th);
                    }
                    var tc = nc.ChoAnh(() => CuaSoGiaDo.Hoi(nc.UiApp, bangVung, VungGiaDo.OngGio, dsVung, thieuVung, view?.Name));
                    if (tc == null) throw new HuyLenhException("Anh bấm Huỷ ở hộp thoại.", lucChon: true);
                    vung = tc.Vung;
                    caView = tc.CaView;
                    phan = tc.Phan;
                    xemTruoc = tc.XemTruoc;
                    bang = tc.Bang ?? bangVung[vung];
                    if (tc.NhomOng != null) nhomOng.AddRange(tc.NhomOng);
                    // lưu theo dự án, khoá CỦA VÙNG, NGAY khi bấm Chạy (lệnh lỗi giữa chừng thì bảng anh vừa sửa vẫn còn cho lần sau)
                    try { CaiDat.Luu(KhoaCua(vung), bang, doc, true); }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException)
                    {
                        NhatKy.Loi("Lưu bảng giá đỡ", ex);
                        bc.CanKiem("Bảng giá chưa lưu được", ex.Message + " — lần chạy này vẫn dùng bảng anh vừa sửa");
                    }
                }
                if (loiVung.TryGetValue(vung, out var loiBang))
                    bc.CanKiem("Bảng giá đã lưu", loiBang.StartsWith("Bảng cũ có dòng theo vật liệu", StringComparison.Ordinal) ? loiBang : loiBang + " — dùng bảng mặc định X-MEP");
            }
            // một nút nhiều vùng: bước Undo / bảng kết quả / nhật ký mang tên vùng đã chạy (gọi trước khi sửa)
            if (vung == VungGiaDo.OngNuoc) nc.DoiTenLenh(TenOngNuoc);
            else if (vung == VungGiaDo.MangCap) nc.DoiTenLenh(TenMangCap);
            if (BuocTyThu > 0) bang.TyLamTronMm = BuocTyThu;
            bc.PhamVi = (caView ? "Cả view \"" + view?.Name + "\"" : "Tự chọn") + (phan == PhanGiaDo.Ngang ? " · giá ngang" : phan == PhanGiaDo.Dung ? " · giá đứng" : "");
            if (xemTruoc)
            {
                bc.LaXemTruoc = true;
                nc.DoiTenLenh("Xem trước giá đứng · " + (vung == VungGiaDo.OngNuoc ? "Ống nước" : vung == VungGiaDo.MangCap ? "Máng cáp" : "Ống gió"));
                _moApDung = (ctx, ids) =>
                {
                    var ten = vung == VungGiaDo.OngNuoc ? TenOngNuoc : vung == VungGiaDo.MangCap ? TenMangCap : Ten;
                    ctx.TiepTheo = new BuocTiep
                    {
                        Ten = ten,
                        NhanNut = "Áp dụng",
                        GoiY = "Tính lại trên các ống đã xem và đặt giá đủ điều kiện (Esc: chỉ đóng)",
                        Chay = app =>
                        {
                            if (!doc.IsValidObject || view == null || !view.IsValidObject || !Compat.CungTaiLieu(app.ActiveUIDocument?.Document, doc) || app.ActiveUIDocument.ActiveView.Id != view.Id)
                            {
                                TaskDialog.Show("X-MEP", "Hãy mở lại đúng mô hình và view rồi xem trước giá đứng lần nữa.");
                                return;
                            }
                            var lenh = new DatGiaDo { _ongDaXem = ids };
                            Runner.Chay(app, ten, ncMoi =>
                            {
                                ncMoi.BaoCao.PhamVi = "Ống đã xem trước · " + view.Name;
                                lenh.ChayVung(ncMoi, view, false, bang, vung, nhomOng, PhanGiaDo.Dung);
                            });
                        },
                    };
                    BuocApDungThu?.Invoke(ctx.TiepTheo);
                };
            }
            ChayVung(nc, view, caView, bang, vung, nhomOng, phan);
        }

        void ChayVung(NguCanh nc, View view, bool caView, BangGiaDo bang, VungGiaDo vung, List<LoaiGiaDo> nhomOng, PhanGiaDo phan)
        {
            if (vung == VungGiaDo.OngGio) ChayOngGio(nc, view, caView, bang, phan);
            else ChayCacHe(nc, view, caView, bang, vung, nhomOng, phan);
        }

        /// <summary>
        /// Vùng ỐNG GIÓ — luồng đợt 1, giữ hành vi. Sửa chung 22/11 ("các hệ"): ty cách đầu thanh theo bảng (trước ghi cứng 40), giá vào workset
        /// của ống, ty né / dò cả ống nước + máng cắt ngang (chỉ mục mọi ống), nạp đè family X-MEP bản cũ.
        /// </summary>
        void ChayOngGio(NguCanh nc, View view, bool caView, BangGiaDo bang, PhanGiaDo phan = PhanGiaDo.CaHai)
        {
            var doc = nc.Doc;
            var bc = nc.BaoCao;
            // chỉ nạp family X-MEP mà bảng có dùng (anh chọn family giá riêng thì không nạp thêm family X-MEP vào dự án)
            var hoCan = HoNgang(VungGiaDo.OngGio).Where(h => BangDung(bang, h)).ToList();

            // 1) gom ống
            nc.DoGio.Buoc("chọn");
            List<Element> ongs;
            var ngoai = new List<Element>();
            if (_ongDaXem != null) ongs = _ongDaXem.Select(doc.GetElement).Where(e => e is Duct).ToList();
            else if (caView)
            {
                if (view == null || view.IsTemplate || view is ViewSheet || view is ViewSchedule)
                {
                    bc.KhongCoGiDeLam("View này không phải mặt bằng / mặt cắt / 3D");
                    return;
                }
                ongs = new FilteredElementCollector(doc, view.Id).OfClass(typeof(Duct)).ToList();
            }
            else ongs = nc.DangChonHoacQuet(e => e is Duct, "Chọn ống gió cần đặt giá", out ngoai);
            // ống gió nhận vào sau khi phân loại — chỉ PHẦN đang chạy (Ngang / Đứng); xem dưới
            bc.DauVao(ngoai.Select(e => Compat.Id(e.Id)));
            if (ngoai.Count > 0)
                bc.KhongLam(ngoai.Count + " phần tử không phải ống gió", "Lệnh chỉ đặt giá cho ống gió — giữ nguyên", ngoai.Select(e => Compat.Id(e.Id)));
            if (ongs.Count == 0)
            {
                if (ngoai.Count == 0) bc.KhongCoGiDeLam(caView ? "View không có ống gió nào đang hiện." : "Không chọn được ống gió nào.");
                return;
            }

            // 2) phân loại: ngang làm; đứng → khung V trên sàn (DatGiaDo.OngDung.cs); dốc / oval / xoay lệch báo bước sau
            var dung = new List<MEPCurve>();
            var doc_ = new List<long>();
            var oval = new List<long>();
            var cong = new List<long>();
            var lech = new List<long>();
            var ngang = new List<Duct>();
            foreach (var e in ongs)
            {
                var d = (Duct)e;
                long id = Compat.Id(d.Id);
                if (!(d.Location is LocationCurve lc) || !(lc.Curve is Line ln)) { cong.Add(id); continue; }
                double z = Math.Abs(ln.Direction.Z);
                if (z > 0.98) { dung.Add(d); continue; }
                if (z > 0.02) { doc_.Add(id); continue; }
                var hinh = Hinh(d);
                if (hinh == ConnectorProfileType.Oval) { oval.Add(id); continue; }
                if (hinh == ConnectorProfileType.Rectangular && TietDien(d, ln) == 2) { lech.Add(id); continue; }
                ngang.Add(d);
            }
            // ĐẦU VÀO THEO PHẦN (anh chạy thật 23/11 00:48: phần Đứng nhận cả 4 ống ngang vào → "Lỗi tool: phần tử đã nhận vào nhưng lệnh không ghi
            // kết quả"): chỉ phần đang chạy là đầu vào; phần kia — Cả view: bỏ qua, 1 dòng thông tin; Tự chọn: 1 dòng Không làm (có Id) "thuộc phần …"
            KetPhan(bc, phan, caView, "ống gió", dung.Select(e => Compat.Id(e.Id)).ToList(), ongs.Select(e => Compat.Id(e.Id)).ToList(), out var conPhan);
            if (phan == PhanGiaDo.Dung)
            {
                if (dung.Count == 0)
                {
                    if (caView) bc.KhongCoGiDeLam("View không có ống gió đứng nào đang hiện — phần Đứng chỉ đặt khung / ê ke ống đứng.");
                    return;
                }
                DatOngDung(nc, bang, VungGiaDo.OngGio, dung, e => He((Duct)e));
                return;
            }
            if (doc_.Count > 0) bc.KhongLam(doc_.Count + " ống dốc", "Dốc > 2 % — chưa đặt giá cho ống dốc", doc_);
            if (oval.Count > 0) bc.KhongLam(oval.Count + " ống oval", "Chưa có giá cho ống oval", oval);
            if (cong.Count > 0) bc.KhongLam(cong.Count + " ống không thẳng", "Không đọc được trục ống", cong);
            if (lech.Count > 0) bc.KhongLam(lech.Count + " ống xoay tiết diện", "Cạnh ống không nằm ngang / đứng — chưa đặt giá cho ống xoay lệch", lech);
            if (dung.Count > 0 && phan != PhanGiaDo.Ngang) DatOngDung(nc, bang, VungGiaDo.OngGio, dung, e => He((Duct)e));
            if (!conPhan)
            {
                if (caView) bc.KhongCoGiDeLam("View chỉ có ống gió đứng — chọn phần Đứng để đặt khung / ê ke.");
                return;
            }
            nc.DoGio.Ghi("ống ngang", ngang.Count);
            if (ngang.Count == 0) return;
            var trongPhamVi = new HashSet<long>(ngang.Select(d => Compat.Id(d.Id)));

            // 3) tuyến: ống chữ nhật dùng bộ dò tuyến của Chia đốt (mối bích có sẵn + vùng tap) — giá né mối, cách phụ kiện tính theo cả tuyến
            nc.DoGio.Buoc("dò tuyến");
            var tuyen = new List<Tuple<TuyenOng, Duct, bool>>();
            var daXet = new HashSet<long>();
            var loiTuyen = new List<long>();
            foreach (var d in ngang)
            {
                long id = Compat.Id(d.Id);
                if (daXet.Contains(id)) continue;
                var hinh = Hinh(d);
                if (hinh == ConnectorProfileType.Rectangular)
                {
                    TuyenOng t = null;
                    var truoc = new HashSet<long>(daXet);
                    try { t = DoiKieuOng.TuyenCua(d, daXet); }
                    catch (Exception ex) when (!(ex is HuyLenhException) && !(ex is OutOfMemoryException))
                    {
                        // dò tuyến hỏng giữa chừng: trả các ống bộ dò đã đánh dấu (chúng được xét lại) + báo, ống này đặt theo từng ống (soát 22/11)
                        daXet.Clear();
                        daXet.UnionWith(truoc);
                        t = null;
                        loiTuyen.Add(id);
                        NhatKy.Loi("Đặt giá: dò tuyến ống " + id + " (đặt theo từng ống)", ex);
                    }
                    if (t != null && t.Ong.Count > 0 && !t.Dung)
                    {
                        foreach (var o in t.Ong) daXet.Add(Compat.Id(o));
                        daXet.Add(id);
                        tuyen.Add(Tuple.Create(t, d, false));
                        continue;
                    }
                }
                daXet.Add(id);
                tuyen.Add(Tuple.Create((TuyenOng)null, d, hinh == ConnectorProfileType.Round));
            }
            nc.DoGio.Ghi("tuyến", tuyen.Count);
            if (loiTuyen.Count > 0)
                bc.CanKiem(loiTuyen.Count + " ống", "Dò tuyến lỗi — giá đặt theo từng ống (chưa né mối bích / tap của tuyến)", loiTuyen);

            // 4) family (nạp nếu thiếu — đã báo ở hộp thoại; bản cũ hơn bản cài → nạp đè + 1 dòng báo)
            nc.DoGio.Buoc("nạp family");
            NapFamily(nc, hoCan);
            var Sym = TimType(doc);

            // 5) kho kết cấu + chỉ mục ống / máng (dò ty xuyên ống phía trên, cả file link) trong hộp vùng làm việc (+ chiều ty tối đa phía trên) + tường
            nc.DoGio.Buoc("đọc kết cấu");
            DocKetCau(nc, tuyen.SelectMany(x => x.Item1 != null ? (IEnumerable<ElementId>)x.Item1.Ong : new[] { x.Item2.Id }), bang, out var kho, out var ongKhac, out var tuong);

            // 6) giá đã có (XMEP_GD_* + HT_GD_* của v1 + family giá riêng của bảng, mọi nhóm giá các hệ) → chạy lại không đặt trùng
            nc.DoGio.Buoc("giá đã có");
            var daCo = GiaDaCoOng(doc, bang);
            nc.DoGio.Ghi("giá đã có", daCo.Count);

            // 7) khung từng tuyến → cặp ỐNG CHỒNG (2 lớp) → giá đơn trên các đoạn ngoài vùng chồng → giá 2 lớp chung ty trên đoạn chung
            nc.DoGio.Buoc("tính vị trí");
            var khung = tuyen.Select(x => DungKhung(doc, x.Item1, x.Item2, x.Item3, bang, trongPhamVi)).ToList();
            bool CoGia2Lop(double rong) { var d2 = bang.DongCho(LoaiGiaDo.OngGio2Lop, rong); return d2 != null && Sym(d2.Gia) != null; }
            int soCap = TimHaiLop(khung, bang, kho, CoGia2Lop);
            nc.DoGio.Ghi("cặp 2 lớp", soCap);
            var viec = new List<ViecTuyen>();
            var theoKhung = new Dictionary<KhungTuyen, ViecTuyen>();
            var moi = new List<XYZ>();   // giá mới của lần chạy này (theo thứ tự tuyến) — tách khỏi giá đã có (daCo)
            foreach (var k in khung)
            {
                var v = KeHoach(doc, k, bang, Sym, kho, ongKhac, tuong, daCo, moi, trongPhamVi);
                viec.Add(v);
                theoKhung[k] = v;
            }
            foreach (var k in khung.Where(k => k.Duoi != null))
                KeHoachHaiLop(k, k.Duoi, theoKhung[k], theoKhung[k.Duoi], bang, Sym, kho, ongKhac, tuong, daCo, moi, trongPhamVi);
            int ngoaiPv = viec.Sum(v => v.NgoaiPhamVi);
            if (ngoaiPv > 0) nc.DoGio.Ghi("vị trí trên ống ngoài phạm vi (bỏ)", ngoaiPv);
            // ty ngoài M6–M16 (bảng lưu trước luật 22/11 19:30) → 1 dòng Cần kiểm
            BaoTyLa(bc, viec.SelectMany(v => v.Gia));
            // số BỘ SỐ ĐO khác nhau (type × thanh × ty × …): Revit dựng hình riêng cho mỗi bộ — chỉ số chính của thời gian đặt
            nc.DoGio.Ghi("bộ số đo", viec.SelectMany(v => v.Gia).Select(g => Compat.Id(g.Sym.Id) + "|" + g.ThanhMm + "|" + g.TyMm + "|" + g.DkTyMm + "|" + (g.Tron ? g.DuongKinhMm : 0)).Distinct().Count());
            nc.DoGio.Ghi("bước ty", bang.TyLamTronMm);

            // 8) đặt: mỗi tuyến một SubTransaction (tuyến hỏng chỉ hoàn tác phần của nó)
            nc.DoGio.Buoc("đặt");
            var coGia = viec.Where(v => v.Gia.Count > 0).ToList();
            var theoId = coGia.ToDictionary(v => Compat.Id(v.DaiDien));
            var boi = new BoiDat(nc.DoGio);
            var xong = coGia.Count == 0 ? new List<ElementId>()
                : GiaoDich.TungPhanTuRieng(nc, "Đặt giá đỡ", coGia.Select(v => v.DaiDien).ToList(),
                    id => DatTuyen(doc, theoId[Compat.Id(id)], boi),
                    id => "Tuyến " + (theoId.TryGetValue(Compat.Id(id), out var vt) ? vt.Co : "ống"), loToiDa: 40);
            nc.DoGio.Buoc("báo cáo");

            // 9) báo cáo gọn: cùng loại / cùng lý do một dòng, chỉ nêu ống trong phạm vi
            var daXong = new HashSet<long>(xong.Select(Compat.Id));
            bool Ok(ViecTuyen v) => daXong.Contains(Compat.Id(v.DaiDien));
            foreach (var g in coGia.Where(v => Ok(v) && v.GiaMoi.Count > v.GiaMoi2Lop.Count).GroupBy(v => v.NhanGia))
            {
                var gia = g.SelectMany(v => v.GiaMoi.Except(v.GiaMoi2Lop)).Select(Compat.Id).ToList();
                bc.Xong("Đặt " + gia.Count + " giá " + Gon(g.Key), g.SelectMany(v => v.Ong), gia);
            }
            // giá 2 lớp (ống chồng, chung ty): dòng riêng, nêu ống trên + ống dưới của cặp
            foreach (var g in coGia.Where(v => Ok(v) && v.GiaMoi2Lop.Count > 0).GroupBy(v => v.NhanGia2Lop))
            {
                var gia = g.SelectMany(v => v.GiaMoi2Lop).Select(Compat.Id).ToList();
                bc.Xong("Đặt " + gia.Count / 2 + " giá 2 lớp chung ty " + Gon(g.Key) + " (ống chồng)",
                    g.SelectMany(v => v.Ong.Concat(v.CapDuoi?.Ong ?? new List<long>())).Distinct(), gia);
            }
            // tuyến hỏng: các ống còn lại trong phạm vi nhận ĐÚNG lý do khung ghi cho ống đại diện (soát 22/11: trước ghi "(dòng trên)")
            foreach (var g in coGia.Where(v => !Ok(v)).GroupBy(v => LyDoHong(bc, v)))
            {
                var ds = g.SelectMany(v => v.Ong.Where(i => i != Compat.Id(v.DaiDien))).ToList();
                if (ds.Count > 0) bc.KhongLam(ds.Count + " ống cùng tuyến", g.Key, ds);
            }
            foreach (var g in coGia.Where(Ok).SelectMany(v => v.CanKiemGia).GroupBy(c => c.Item3))
                bc.CanKiem(g.Count() + " giá", g.Key, g.Select(c => c.Item1).Distinct(), g.Select(c => c.Item2));
            // Cần kiểm CỦA TUYẾN — cả tuyến KHÔNG có giá mới (soát 23/11 #3: chạy lại, mọi vị trí trùng giá đã có lệch chỗ → câu "Khoảng giá vượt …"
            // bị nuốt, tuyến báo "Đã có giá"; như CacHe). Tuyến Không làm chỉ giữ câu "2 lớp: …" (đoạn chung của cặp). Câu "2 lớp: …" nêu cả ống dưới.
            // "Ống dốc" chỉ khi tuyến có giá mới.
            foreach (var g in viec.Where(v => v.Gia.Count == 0 || Ok(v))
                         .SelectMany(v => v.CanKiemTuyen.Where(c => v.Gia.Count > 0 || v.KhongLam == null || LaCau2Lop(c))
                             .Concat(v.Gia.Count > 0 && v.GhiDoc != null ? new[] { v.GhiDoc } : new string[0]).Select(c => Tuple.Create(v, c)))
                         .GroupBy(x => x.Item2))
            {
                var tg = g.Select(x => x.Item1).Distinct().ToList();
                bc.CanKiem(tg.Count + " tuyến", g.Key, tg.SelectMany(v => LaCau2Lop(g.Key) && v.CapDuoi != null ? v.Ong.Concat(v.CapDuoi.Ong) : v.Ong).Distinct(),
                    tg.SelectMany(v => v.GiaMoi).Select(Compat.Id));
            }
            var khongGia = viec.Where(v => v.Gia.Count == 0).ToList();
            // ống DƯỚI của cặp 2 lớp không có giá đơn: kết cục theo tuyến TRÊN mang giá chung
            var hongDuoi = new HashSet<ViecTuyen>();
            var daBao2Lop = new HashSet<ViecTuyen>();
            foreach (var v in khongGia.Where(v => v.HaiLopVoi != null && v.KhongLam == null).ToList())
            {
                var t = v.HaiLopVoi;
                bool cau2Lop = t.CanKiemTuyen.Any(LaCau2Lop);
                if (t.Gia.Count > 0 && !Ok(t) && (t.SoGia2Lop > 0 || cau2Lop))
                {
                    bc.KhongLam(v.Ong.Count + " ống dưới (2 lớp)", LyDoHong(bc, t), v.Ong);
                    hongDuoi.Add(v);
                    continue;
                }
                if (t.SoGia2Lop == 0)
                {
                    // không có giá 2 lớp mới: bỏ câu "Đỡ bằng giá 2 lớp" (giữ Cần kiểm đoạn ngoài của chính ống dưới — soát 23/11 #5). "Đã có giá" chỉ khi
                    // đoạn chung không có câu "2 lớp: …" (giá cũ chỉ đỡ một ống, không có chỗ, rơi vào ống chưa chọn — dòng đó đã nêu ống dưới; #2)
                    v.KhongCan = null;
                    if (cau2Lop) daBao2Lop.Add(v);
                }
            }
            khongGia.RemoveAll(hongDuoi.Contains);
            // Không làm / Cần kiểm "không có giá" — MỌI tuyến (soát 23/11 #5: tuyến có giá 2 lớp mà phần ngoài đoạn chung thiếu giá đơn — bảng thiếu dòng /
            // không có chỗ — trước bị nuốt; như CacHe), trừ tuyến hỏng (đã báo Không làm theo lý do hỏng)
            var baoTuyen = viec.Where(v => (v.Gia.Count == 0 || Ok(v)) && !hongDuoi.Contains(v)).ToList();
            foreach (var g in baoTuyen.Where(v => v.KhongLam != null).GroupBy(v => v.KhongLam))
                bc.KhongLam(g.Sum(v => v.Ong.Count) + " ống", g.Key, g.SelectMany(v => v.Ong));
            foreach (var g in baoTuyen.Where(v => v.KhongLam == null && v.CanKiemKhongGia != null).GroupBy(v => v.CanKiemKhongGia))
                bc.CanKiem(g.Sum(v => v.Ong.Count) + (g.Key.StartsWith(DoanNgoai2Lop, StringComparison.Ordinal) ? " ống thiếu giá đơn ngoài đoạn 2 lớp" : " ống không có giá"),
                    g.Key, g.SelectMany(v => v.Ong));
            foreach (var g in khongGia.Where(v => v.KhongLam == null && v.CanKiemKhongGia == null && v.KhongCan != null).GroupBy(v => v.KhongCan))
                bc.Xong(g.Key, g.SelectMany(v => v.Ong));
            // "Đã có giá" chỉ khi tuyến không có Cần kiểm nào (ống không vừa "Đã có giá" vừa "Khoảng giá vượt" — soát 23/11 #3)
            var chiDaCo = khongGia.Where(v => v.KhongLam == null && v.CanKiemKhongGia == null && v.KhongCan == null && v.CanKiemTuyen.Count == 0 && !daBao2Lop.Contains(v)).ToList();
            if (chiDaCo.Count > 0) bc.Xong("Đã có giá — giữ nguyên", chiDaCo.SelectMany(v => v.Ong));
            BaoBoiDat(doc, bc, boi);
        }

        /// <summary>Câu Cần kiểm về đoạn chung của cặp 2 lớp (tuyến trên mang) — báo kèm ống dưới của cặp.</summary>
        // Keep both end supports and all exclusion zones. Repair only feasible gaps.
        internal static (List<double> ViTriMm, string CanKiem, string KhongDat) RaiTheoBuoc(
            double length, LuatRaiGiaDo rule, IReadOnlyList<VungCam> blocked)
        {
            var basePlan=RaiGiaDo.Rai(length,rule,blocked);
            var x=basePlan.ViTriMm;
            var max=rule.KhoangMaxMm;
            var min=rule.CachGiaToiThieuMm;
            // If the first layout fails, propagate reachable closed intervals along the route.
            if(x.Count>0 && max>=min && min>0){
                var gaps=new[]{0d}.Concat(x).Concat(new[]{length}).ToArray();
                int worst=Enumerable.Range(1,gaps.Length-1).OrderByDescending(i=>gaps[i]-gaps[i-1]).First();
                if(gaps[worst]-gaps[worst-1]>max+1e-6){
                    double edge=rule.SatDauToiThieuMm, cursor=edge;
                    var free=new List<(double a,double b)>();
                    if(blocked!=null)foreach(var z in blocked.OrderBy(t=>t.TuMm)){
                        if(z.DenMm<cursor)continue;
                        double end=Math.Min(z.TuMm-0.5,length-edge);
                        if(cursor<=end)free.Add((cursor,end));
                        cursor=Math.Max(cursor,z.DenMm+0.5);
                        if(cursor>length-edge)break;
                    }
                    if(cursor<=length-edge)free.Add((cursor,length-edge));
                    var layers=new List<List<(double a,double b)>>();
                    var prev=new List<(double a,double b)>{(0,0)};
                    while(prev.Count>0){
                        var next=new List<(double a,double b)>();
                        foreach(var f in free)foreach(var s in prev){
                            double l=Math.Max(f.a,s.a+(layers.Count==0?edge:min)),h=Math.Min(f.b,s.b+max);
                            if(h<l)continue;
                            if(next.Count>0 && next.Last().b>=l)next[next.Count-1]=(next.Last().a,Math.Max(next.Last().b,h));
                            else next.Add((l,h));
                        }
                        if(next.Count==0)break;
                        layers.Add(next);
                        if(next.Last().b>=length-max && (layers.Count>=2 || length<=rule.MotGiaToiDaMm)){
                            var plan=new List<double>();
                            double to=length;
                            for(int i=layers.Count-1;i>=0;i--){
                                double hi=to-(i==layers.Count-1?edge:min),lo=to-max;
                                var feasible=layers[i].Where(t=>t.b>=lo-1e-7 && t.a<=hi+1e-7).ToList();
                                if(feasible.Count==0)break;
                                double target=i==layers.Count-1?length-rule.CachPhuKienMm:lo;
                                to=feasible.Select(t=>Math.Max(t.a,Math.Min(t.b,Math.Min(hi,Math.Max(lo,target))))).OrderBy(v=>Math.Abs(v-target)).First();
                                plan.Add(to);
                            }
                            plan.Reverse();
                            if(plan.Count==layers.Count && plan[0]<=max+1e-6 && length-plan.Last()<=max+1e-6 &&
                               plan.Skip(1).Select((t,i)=>t-plan[i]).All(t=>t>=min-1e-6 && t<=max+1e-6)){
                                NhatKyRaiThu?.Invoke("REPLAN "+length+" "+string.Join(" ",plan));
                                return (plan,null,null);
                            }
                        }
                        prev=next;
                    }
                    var reason=$"Chưa đặt đoạn này. Khoảng {gaps[worst-1]:0}–{gaps[worst]:0} mm vượt bước {max:0} mm, cần kiểm tra vật cản.";
                    NhatKyRaiThu?.Invoke("BLOCK "+length+" "+reason);
                    return (new List<double>(),null,reason);
                }
            }
            if(x.Count<2 || max<min) return (x,basePlan.CanKiem,basePlan.KhongDat);
            bool Clear(double p)=>p>=rule.SatDauToiThieuMm && p<=length-rule.SatDauToiThieuMm &&
                 (blocked==null || !blocked.Any(v=>p>v.TuMm+1e-6 && p<v.DenMm-1e-6));
            int added=0;
            for(int j=x.Count-1;j>0;j--){
                double a=x[j-1], b=x[j];
                if(b-a<=max+1e-6)continue;
                double lo=Math.Max(a+min,b-max),hi=Math.Min(a+max,b-min);
                if(lo>hi)continue;
                var options=new List<double>{hi,lo,(lo+hi)/2};
                if(blocked!=null)foreach(var z in blocked){options.Add(z.TuMm-1);options.Add(z.DenMm+1);}
                foreach(double p in options.Where(p=>p>=lo && p<=hi).OrderByDescending(p=>p)){
                    if(!Clear(p))continue;
                    x.Insert(j,p);added++;break;
                }
            }
            // A reverse full pitch may fit where the forward pitch hits a flange.
            for(int j=x.Count-2;j>0;j--){
                double pos=x[j+1]-max;
                if(x[j]-x[j-1]>=max-1e-6 || x[j+1]-x[j]>=max-1e-6 ||
                   pos-x[j-1]<min || !Clear(pos))continue;
                x[j]=pos;
            }
            string warning=basePlan.CanKiem;
            if(added>0 && warning!=null && warning.StartsWith("Khoảng giá vượt",StringComparison.Ordinal) &&
               x[0]<=max && length-x.Last()<=max && x.Skip(1).Select((v,i)=>v-x[i]).All(t=>t<=max+1e-6))warning=null;
            return (x,warning,basePlan.KhongDat);
        }

        static bool LaCau2Lop(string c) => c != null && c.StartsWith("2 lớp:", StringComparison.Ordinal);

        /// <summary>Tiền tố câu Cần kiểm khi phần NGOÀI đoạn chung 2 lớp (giá đơn) không có chỗ đặt.</summary>
        const string DoanNgoai2Lop = "Đoạn ngoài giá 2 lớp: ";

        static string DoHaiLop(KhungTuyen k) => "Đỡ bằng giá 2 lớp chung ty với ống " + (k.Tren != null ? "phía trên" : "phía dưới");

        /// <summary>Lý do khung GiaoDich ghi cho ống đại diện của tuyến hỏng.</summary>
        static string LyDoHong(BaoCao bc, ViecTuyen v) => LyDoHong(bc, v.DaiDien);

        static string LyDoHong(BaoCao bc, ElementId daiDien)
        {
            long dd = Compat.Id(daiDien);
            return bc.Dongs.LastOrDefault(x => x.Muc == Muc.KhongLam && x.Ids.Contains(dd))?.LyDo ?? "Revit không đặt được giá cho tuyến này";
        }

        /// <summary>Dòng chung sau khi đặt: family thiếu tham số, giá không vào được workset của ống.</summary>
        static void BaoBoiDat(Document doc, BaoCao bc, BoiDat boi)
        {
            if (boi.ThieuTs.Count > 0) bc.CanKiem("Family giá thiếu tham số", string.Join(", ", boi.ThieuTs) + " — giá đặt đúng chỗ nhưng chưa ghi số này");
            // chỉ giá còn trong mô hình (lô hỏng đã hoàn tác thì giá của lần thử đó không còn)
            var ngoaiWs = boi.NgoaiWorkset.Where(id => doc.GetElement(Compat.Id(id)) != null).Distinct().ToList();
            if (ngoaiWs.Count > 0) bc.CanKiem(ngoaiWs.Count + " giá", "Không vào được workset của ống — giá ở workset đang mở", null, ngoaiWs);
        }

        /// <summary>Khung chuẩn của một tuyến: trục, chiều CỐ ĐỊNH, cỡ thật (xoay 90° đổi rộng / cao), bảo ôn, vùng cấm, đoạn từng ống.</summary>
        static KhungTuyen DungKhung(Document doc, TuyenOng t, Duct d, bool tron, BangGiaDo bang, HashSet<long> trongPhamVi)
        {
            var k = new KhungTuyen { T = t, D = d, Tron = tron };
            k.Ids = t != null ? t.Ong.ToList() : new List<ElementId> { d.Id };
            k.OngTuyen.AddRange(k.Ids.Select(Compat.Id));
            k.UidTuyen = new HashSet<string>(k.Ids.Select(i => doc.GetElement(i)?.UniqueId).Where(u => u != null), StringComparer.Ordinal);
            k.Ong.AddRange(k.OngTuyen.Where(trongPhamVi.Contains));
            XYZ dau, truc;
            double dai, w, h;
            var cam = new List<VungCam>();
            var lnD = (Line)((LocationCurve)d.Location).Curve;
            if (t != null)
            {
                dau = t.Dau; truc = t.Huong.Normalize(); dai = t.DaiMm; w = t.RongMm; h = t.CaoMm;
                cam.AddRange(RaiGiaDo.VungMoi(t.MoiCoSanMm, bang.NeMoiMm));
                cam.AddRange(t.Cam);
            }
            else
            {
                dau = lnD.GetEndPoint(0); truc = lnD.Direction; dai = lnD.Length / MM;
                if (tron) w = h = (d.get_Parameter(BuiltInParameter.RBS_CURVE_DIAMETER_PARAM)?.AsDouble() ?? 0) / MM;
                else
                {
                    w = (d.get_Parameter(BuiltInParameter.RBS_CURVE_WIDTH_PARAM)?.AsDouble() ?? 0) / MM;
                    h = (d.get_Parameter(BuiltInParameter.RBS_CURVE_HEIGHT_PARAM)?.AsDouble() ?? 0) / MM;
                }
                // thân tap trên ống (soát 22/11: đai tròn có thể ôm đúng cổ lấy gió)
                cam.AddRange(VungTap(d, dau, truc, bang.NeMoiMm));
            }
            // tiết diện xoay 90° (cạnh rộng đứng): rộng / cao theo phương thật (soát 22/11)
            if (!tron && TietDien(d, lnD) == 1) { var tg = w; w = h; h = tg; }
            k.Co = tron ? "Ø" + Math.Round(w) : Math.Round(w) + "x" + Math.Round(h);
            // chiều tuyến CỐ ĐỊNH (X tăng, rồi Y tăng): vị trí giá không đổi theo ống được dò trước → chạy lại không lệch, không trùng (soát 22/11)
            if (truc.X < -1e-9 || (Math.Abs(truc.X) <= 1e-9 && truc.Y < 0))
            {
                dau = dau + truc * (dai * MM);
                truc = truc.Negate();
                cam = cam.Select(c => new VungCam(dai - c.DenMm, dai - c.TuMm)).ToList();
            }
            k.Dau = dau; k.Truc = truc; k.Dai = dai; k.W = w; k.H = h; k.Cam = cam;
            // vị trí giá theo TRỤC 3D (ống hơi dốc ≤ 2 %: giá đi theo dốc ống); hướng ngang chỉ để xoay thanh + đặt ty 2 bên (soát 22/11)
            k.NgangH = new XYZ(truc.X, truc.Y, 0).Normalize();
            k.N = new XYZ(-k.NgangH.Y, k.NgangH.X, 0);
            k.GocQuay = Math.Atan2(k.NgangH.Y, k.NgangH.X) + Math.PI / 2;
            k.Ins = BaoOnMm(doc, k.Ids);
            foreach (var oid in k.Ids)
            {
                if (!(doc.GetElement(oid) is Duct o) || !(o.Location is LocationCurve olc)) continue;
                double a = (olc.Curve.GetEndPoint(0) - dau).DotProduct(truc) / MM, b = (olc.Curve.GetEndPoint(1) - dau).DotProduct(truc) / MM;
                k.Doan.Add(Tuple.Create(Math.Min(a, b), Math.Max(a, b), o));
            }
            return k;
        }

        /// <summary>
        /// Tìm cặp ỐNG CHỒNG (anh 22/11: 2 ống trên dưới dùng CHUNG 2 cây ty + kéo dài thanh V, không để ty ống dưới đâm ống trên, không thừa giá):
        /// 2 tuyến chữ nhật song song, đoạn chung dọc tuyến ≥ max(HaiLopChongMinMm, 400), nhìn mặt bằng phủ nhau / mép cách &lt; HaiLopSatMm,
        /// khe đứng 0…HaiLopCachMaxMm, giữa 2 ống KHÔNG có sàn / dầm, bảng có giá 2 lớp cho cỡ. Mỗi tuyến vào tối đa 1 cặp (khe nhỏ trước);
        /// ống 3 lớp: chỉ ghép 1 cặp, lớp còn lại vẫn dò "ty xuyên ống" như cũ. Chỉ ghép tuyến TRONG phạm vi (tự chọn: chọn cả 2 ống).
        /// </summary>
        static int TimHaiLop(List<KhungTuyen> ks, BangGiaDo bang, KhoKetCau kho, Func<double, bool> coGia2Lop)
        {
            var cn = ks.Where(k => !k.Tron && k.Ong.Count > 0 && k.Dai > 0).ToList();
            var ung = new List<Tuple<double, KhungTuyen, KhungTuyen>>();
            double chongMin = Math.Max(bang.HaiLopChongMinMm, 400), cosMin = Math.Cos(Math.PI / 180);
            for (int i = 0; i < cn.Count; i++)
                for (int j = i + 1; j < cn.Count; j++)
                {
                    KhungTuyen a = cn[i], b = cn[j];
                    if (a.Truc.DotProduct(b.Truc) < cosMin) continue;   // chiều đã cố định: song song = cùng chiều
                    double b0 = (b.Dau - a.Dau).DotProduct(a.Truc) / MM;
                    var chung = HaiLop.DoanChung(0, a.Dai, b0, b0 + b.Dai, chongMin);
                    if (chung == null) continue;
                    double sm = (chung.TuMm + chung.DenMm) / 2;
                    XYZ pa = a.Dau + a.Truc * (sm * MM);
                    XYZ pb = b.Dau + b.Truc * ((pa - b.Dau).DotProduct(b.Truc));
                    double u = (pb - pa).DotProduct(a.N) / MM;
                    if (!HaiLop.ChongNgang(0, a.W / 2 + a.Ins, u, b.W / 2 + b.Ins, bang.HaiLopSatMm)) continue;
                    bool aTren = pa.Z >= pb.Z;
                    KhungTuyen tren = aTren ? a : b, duoi = aTren ? b : a;
                    XYZ pt = aTren ? pa : pb, pd = aTren ? pb : pa;
                    double dinhDuoi = pd.Z / MM + duoi.H / 2 + duoi.Ins;
                    double khe = (pt.Z / MM - tren.H / 2 - tren.Ins) - dinhDuoi;
                    if (khe < -5 || khe > bang.HaiLopCachMaxMm) continue;   // chạm / chồng lấn nhau, hoặc quá xa
                    if (!coGia2Lop(Math.Max(tren.W + 2 * tren.Ins, duoi.W + 2 * duoi.Ins))) continue;
                    // giữa 2 ống có sàn / dầm → ống dưới treo vào kết cấu đó, giá riêng
                    if (kho != null && khe > 20 && kho.MatTren(new XYZ(pd.X, pd.Y, dinhDuoi * MM), (khe - 10) * MM, out _) != null) continue;
                    ung.Add(Tuple.Create(khe, tren, duoi));
                }
            int so = 0;
            foreach (var c in ung.OrderBy(c => c.Item1))
            {
                KhungTuyen tren = c.Item2, duoi = c.Item3;
                if (tren.CoHaiLop || duoi.CoHaiLop) continue;
                double d0 = (duoi.Dau - tren.Dau).DotProduct(tren.Truc) / MM;   // đầu tuyến dưới, trong khung tuyến trên
                var chung = HaiLop.DoanChung(0, tren.Dai, d0, d0 + duoi.Dai, 0);
                if (chung == null) continue;
                tren.Duoi = duoi;
                duoi.Tren = tren;
                tren.ChungTu = chung.TuMm; tren.ChungDen = chung.DenMm;
                duoi.ChungTu = chung.TuMm - d0; duoi.ChungDen = chung.DenMm - d0;
                so++;
            }
            return so;
        }

        /// <summary>
        /// Giá ĐƠN của một tuyến. Tuyến thuộc cặp 2 lớp: chỉ rải trên các đoạn NGOÀI đoạn chung (± khoảng tối thiểu 2 giá), mỗi đoạn như một
        /// tuyến riêng (giá cách đầu đoạn = cách phụ kiện) → không trùng / không sát giá 2 lớp, khoảng không vượt.
        /// </summary>
        static ViecTuyen KeHoach(Document doc, KhungTuyen k, BangGiaDo bang, Func<string, FamilySymbol> sym, KhoKetCau kho, ChiMucOng ongKhac,
            LuoiDoan<DoanTuong> tuong, List<GiaCo> daCo, List<XYZ> moi, HashSet<long> trongPhamVi)
        {
            var v = new ViecTuyen { DaiDien = k.Ids[0], Co = k.Co };
            v.OngTuyen.AddRange(k.OngTuyen);
            v.Ong.AddRange(k.Ong);
            double doDoc = Math.Abs(k.Truc.Z);
            if (doDoc > 0.002) v.GhiDoc = "Ống dốc " + (doDoc * 100).ToString("0.#") + " % — giá đặt theo dốc ống, anh xem lại";

            // đoạn rải — dựng TRƯỚC khi tra bảng (soát 23/11 #5): tuyến thuộc cặp 2 lớp chỉ rải NGOÀI đoạn chung (± khoảng tối thiểu 2 giá); nằm trọn
            // trong đoạn chung thì không cần dòng giá đơn (trước: tra bảng trước → "Bảng giá chưa có dòng" gán cho cả ống dưới nằm trọn đoạn chung,
            // còn ống trên có giá 2 lớp thì câu đó bị nuốt). Cách tối thiểu / ống ngắn: mặc định của luật rải (bảng không đè 2 số này)
            var l0 = new LuatRaiGiaDo();
            var doanRai = new List<Tuple<double, double>>();
            if (k.CoHaiLop)
            {
                double m = l0.CachGiaToiThieuMm;
                if (k.ChungTu - m > 1) doanRai.Add(Tuple.Create(0.0, k.ChungTu - m));
                if (k.ChungDen + m < k.Dai - 1) doanRai.Add(Tuple.Create(k.ChungDen + m, k.Dai));
                if (!doanRai.Any(d => d.Item2 - d.Item1 >= l0.OngNganMinMm)) { v.KhongCan = DoHaiLop(k); return v; }
            }
            else doanRai.Add(Tuple.Create(0.0, k.Dai));

            var loai = k.Tron ? LoaiGiaDo.OngGioTron : LoaiGiaDo.OngGioChuNhat;
            var dong = bang.DongCho(loai, k.W);
            if (dong == null) { v.KhongLam = "Bảng giá chưa có dòng cho " + (k.Tron ? "ống tròn Ø" : "ống rộng ") + Math.Round(k.W); return v; }
            var s = sym(dong.Gia);
            if (s == null) { v.KhongLam = "Dự án không có family / type " + dong.Gia; return v; }
            v.NhanGia = dong.Gia;
            var luat = bang.LuatRai(dong);

            // ống khác CẮT NGANG mà ty sẽ chạm (phía trên, hoặc gần cùng cao độ: ống nhánh / ống giao sát bên) → vùng cấm, giá tự né
            // (anh 22/11: "lỗi đâm ống"; thử dự án thử 13:02 còn 10 ty chạm ống vuông góc có đáy thấp hơn đỉnh ống này — tính từ gốc giá, không từ đỉnh ống);
            // chỉ ống nằm DƯỚI mặt kết cấu ty bắt vào tại chỗ giao (soát 23/11 #7: ống tầng trên không chắn)
            double nuaTy = k.Tron ? 0 : (k.W / 2 + k.Ins + bang.TimTyCachMepMm) * MM;
            double zGoc = k.Dau.Z - (k.Tron ? 0 : (k.H / 2 + k.Ins) * MM);
            var camDu = k.Cam.ToList();
            if (ongKhac != null) camDu.AddRange(ongKhac.VungCat(k, nuaTy, zGoc, zGoc + bang.TyMaxMm * MM, new HashSet<long>(k.OngTuyen), kho));
            // chỗ ống XUYÊN TƯỜNG: thanh V / đai (và ty) không nằm trong tường (soát 23/11 #6)
            camDu.AddRange(VungCatTuong(tuong, k.Dau, k.NgangH, k.Dai, k.Dau.Z - (k.H / 2 + k.Ins) * MM, k.Dau.Z + (k.H / 2 + k.Ins) * MM,
                k.Tron ? k.W / 2 + k.Ins : bang.DaiThanhMm(k.W + 2 * k.Ins) / 2, BeThepMm(s)));

            var viTri = new List<double>();
            string khongDat = null;
            foreach (var dr in doanRai)
            {
                double a = dr.Item1, b = dr.Item2;
                var camDoan = camDu.Where(c => c.DenMm > a && c.TuMm < b).Select(c => new VungCam(c.TuMm - a, c.DenMm - a)).ToArray();
                var kq = RaiTheoBuoc(b - a, luat, camDoan);
                if (kq.CanKiem != null) v.CanKiemTuyen.Add(kq.CanKiem);
                if (kq.ViTriMm.Count == 0 && khongDat == null && b - a >= luat.OngNganMinMm) khongDat = kq.KhongDat;
                viTri.AddRange(kq.ViTriMm.Select(x => a + x));
            }
            NhatKyRaiThu?.Invoke("tuyến " + string.Join(",", k.OngTuyen) + " · dài " + Math.Round(k.Dai) + " · cấm [" + string.Join(" ", camDu.Select(c => Math.Round(c.TuMm) + "–" + Math.Round(c.DenMm)))
                + "] · đoạn rải [" + string.Join(" ", doanRai.Select(d => Math.Round(d.Item1) + "–" + Math.Round(d.Item2))) + "] · vị trí [" + string.Join(" ", viTri.Select(x => Math.Round(x))) + "]"
                + (k.CoHaiLop ? " · 2 lớp " + Math.Round(k.ChungTu) + "–" + Math.Round(k.ChungDen) : ""));
            if (viTri.Count == 0)
            {
                // gộp một dòng (anh 21/11: cùng lý do một dòng); không có chỗ đặt (vướng mối / tap / tường) là Cần kiểm, không phải Xong (soát 22/11) —
                // xét TRƯỚC giá 2 lớp: đoạn ngoài đoạn chung ≥ 400 không có chỗ thì không được báo "Đỡ bằng giá 2 lớp" (soát 23/11 #5, như CacHe)
                if (khongDat != null) v.CanKiemKhongGia = (k.CoHaiLop ? DoanNgoai2Lop : "") + khongDat;
                else if (k.CoHaiLop) v.KhongCan = DoHaiLop(k);
                else if (k.Dai < luat.OngNganMinMm) v.KhongCan = "Ống ngắn < " + luat.OngNganMinMm + " mm — ống bên đỡ, không đặt giá";
                else v.CanKiemKhongGia = "Không có chỗ đặt giá";
                return v;
            }
            // một đoạn ngoài đặt được, đoạn kia vướng hết → Cần kiểm (trước: bỏ im lặng)
            if (k.CoHaiLop && khongDat != null) v.CanKiemTuyen.Add(DoanNgoai2Lop + khongDat);

            double tyMax = bang.TyMaxMm * MM, nuaKhoang = luat.KhoangMaxMm / 2 * MM;
            var boQua = new HashSet<long>(k.OngTuyen);
            // giá MỚI của lần chạy này từ vị trí batDau trở đi là của CHÍNH tuyến này — không bao giờ coi là "đã có" (soát thật 23/11: 2 vị trí
            // rải cách nhau 300–790 vì né mối / cút → vị trí sau bị bỏ "đã có giá gần" → khoảng 2490 không báo)
            int batDau = moi.Count;
            var mocThat = new List<double>();   // vị trí THẬT có giá dọc tuyến (mm): giá đặt + giá đã có làm mốc + vị trí trên ống ngoài phạm vi
            bool coBoVi = false, coLechCao = false;
            foreach (var s0 in viTri)
            {
                var o = k.OngTai(s0);
                if (!trongPhamVi.Contains(Compat.Id(o.Id)))   // anh không chọn / ngoài view (soát 22/11)
                {
                    v.NgoaiPhamVi++;
                    mocThat.Add(s0);
                    NhatKyRaiThu?.Invoke("   bỏ " + Math.Round(s0) + ": ống " + Compat.Id(o.Id) + " ngoài phạm vi");
                    continue;
                }
                var c = k.Dau + k.Truc * (s0 * MM);
                double zo = k.Tron ? c.Z : c.Z - (k.H / 2 + k.Ins) * MM;
                var goc = new XYZ(c.X, c.Y, zo);
                // giá ĐÃ CÓ trước lần chạy (chạy lại / anh tự đặt): trong nửa khoảng → không đặt trùng, vị trí giá đó làm mốc
                // giá của chính tuyến mà lệch cao độ (ống đổi cỡ / dời cao độ) cũng không đặt chồng, báo Cần kiểm
                var gan = DaCoGanTuyen(daCo, k.UidTuyen, goc, k.Dau, k.NgangH, k.N, k.Dai, nuaKhoang, HanhLangGiaDo.RongMm, out bool lechCao);
                coLechCao |= lechCao;
                // giá MỚI của tuyến khác ngay sát (< 150 mm — 2 khung tuyến cho cùng một ống): trùng vật lý → bỏ
                if (gan == null) gan = TrungSat(moi, batDau, goc, k.NgangH, k.N);
                if (gan != null)
                {
                    v.DaCo++;
                    coBoVi = true;
                    mocThat.Add((gan - k.Dau).DotProduct(k.NgangH) / MM);
                    NhatKyRaiThu?.Invoke("   bỏ " + Math.Round(s0) + ": đã có giá gần (" + Math.Round(gan.X / MM) + ", " + Math.Round(gan.Y / MM) + ", " + Math.Round(gan.Z / MM) + ")");
                    continue;
                }
                mocThat.Add(s0);
                double nua = k.Tron ? 0 : (k.W / 2 + k.Ins + bang.TimTyCachMepMm) * MM;
                var ck = DoTy(kho, ongKhac, goc, k.N, nua, tyMax, bang, boQua, out var tyMm, GoiYXuyenOngGio);
                v.Gia.Add(new GiaDat
                {
                    Goc = goc, GocQuay = k.GocQuay, Sym = s, Lv = o.ReferenceLevel ?? k.D.ReferenceLevel,
                    ThanhMm = bang.DaiThanhMm(k.W + 2 * k.Ins), TyMm = bang.LamTronTy(tyMm), DkTyMm = dong.DkTyMm, DuongKinhMm = k.W + 2 * k.Ins, Tron = k.Tron,
                    TyCachDauMm = bang.TyCachDauThanhMm, Ws = o.WorksetId,
                    He = He(o), Ong = o.UniqueId, OngId = Compat.Id(o.Id), CanKiem = ck,
                });
                moi.Add(goc);
            }
            if (coLechCao) v.CanKiemTuyen.Add(CauLechCao);
            // bỏ vị trí vì giá đã có lệch chỗ → khoảng THẬT có thể vượt khoảng tối đa: soát lại, vượt thì Cần kiểm (không im lặng). Tuyến 2 lớp: đoạn
            // chung do giá 2 lớp đỡ (rải sau) — không soát ở đây
            if (coBoVi && !k.CoHaiLop && !v.CanKiemTuyen.Any(x => x.StartsWith("Khoảng giá vượt", StringComparison.Ordinal)))
            {
                var ds = mocThat.OrderBy(x => x).ToList();
                double S = luat.KhoangMaxMm;
                bool vuot = ds[0] > S + 5 || k.Dai - ds[ds.Count - 1] > S + 5;
                for (int i = 1; i < ds.Count && !vuot; i++) vuot = ds[i] - ds[i - 1] > S + 5;
                if (vuot) v.CanKiemTuyen.Add("Khoảng giá vượt " + Math.Round(S) + " mm (giá đã có lệch chỗ so với vị trí tính) — anh xem / thêm giá");
            }
            if (v.Gia.Count == 0 && v.DaCo == 0 && v.NgoaiPhamVi > 0)
                v.KhongCan = "Giá của tuyến rơi vào ống bên cạnh (ống anh chọn nằm giữa 2 giá) — không cần thêm";
            return v;
        }

        /// <summary>
        /// Giá MỚI (cùng lần chạy) của tuyến KHÁC trùng sát vị trí — cùng hành lang như "giá đã có" (lệch ngang theo <paramref name="n"/> ≤
        /// <paramref name="ngangMaxMm"/> — ống gió 100; ống nước / máng nhỏ: hẹp theo cỡ, <see cref="HanhLangGiaDo.HepMm"/> — cao độ ±60 mm) nhưng dọc
        /// tuyến chỉ &lt; 150 mm (trùng vật lý). Chỉ xét <paramref name="ds"/>[0 … <paramref name="den"/>) — phần sau là giá của chính tuyến đang rải
        /// (không bao giờ tự chặn). Cùng hành lang với lần chạy lại → chạy lại không thêm (soát thật 23/11). Trả giá trùng, null = không.
        /// </summary>
        static XYZ TrungSat(List<XYZ> ds, int den, XYZ goc, XYZ doc, XYZ n, double ngangMaxMm = HanhLangGiaDo.RongMm)
        {
            for (int i = 0; i < den && i < ds.Count; i++)
            {
                var q = ds[i];
                if (Math.Abs(q.Z - goc.Z) >= 60 * MM) continue;
                var d = q - goc;
                if (!HanhLangGiaDo.Trong(d.DotProduct(n) / MM, ngangMaxMm)) continue;
                if (Math.Abs(d.DotProduct(doc)) < 150 * MM) return q;
            }
            return null;
        }

        /// <summary>
        /// Giá 2 LỚP trên đoạn chung của cặp (ghép vào việc của tuyến TRÊN → cùng một giao dịch, cùng góc xoay): mỗi vị trí 2 giá cùng tâm, cùng
        /// thanh (phủ mép ngoài cả 2 ống, lệch nhau vẫn đủ → ty nằm NGOÀI cả 2 ống); giá trên ty lên sàn / dầm (đo thật); giá dưới ty lên tới
        /// thanh trên (chung 2 cây ty, không tắc kê). Vùng cấm của CẢ 2 ống (mối bích, tap); khoảng theo dòng bảng "2 lớp" (cỡ = ống rộng hơn).
        /// </summary>
        static void KeHoachHaiLop(KhungTuyen tren, KhungTuyen duoi, ViecTuyen vTren, ViecTuyen vDuoi, BangGiaDo bang, Func<string, FamilySymbol> sym,
            KhoKetCau kho, ChiMucOng ongKhac, LuoiDoan<DoanTuong> tuong, List<GiaCo> daCo, List<XYZ> moi, HashSet<long> trongPhamVi)
        {
            int batDau = moi.Count;   // giá 2 lớp của chính cặp này (thêm sau) không tự chặn nhau
            vDuoi.HaiLopVoi = vTren;
            vTren.CapDuoi = vDuoi;
            double rongMax = Math.Max(tren.W + 2 * tren.Ins, duoi.W + 2 * duoi.Ins);
            var dong = bang.DongCho(LoaiGiaDo.OngGio2Lop, rongMax);
            var s = dong == null ? null : sym(dong.Gia);
            if (s == null)
            {
                vTren.CanKiemTuyen.Add("2 lớp: bảng giá chưa có giá 2 lớp cho ống rộng " + Math.Round(rongMax));
                if (vTren.Gia.Count == 0) vTren.KhongCan = null;   // không còn "Đỡ bằng giá 2 lớp" khi không có giá 2 lớp
                return;
            }
            vTren.NhanGia2Lop = dong.Gia;
            var luat = bang.LuatRai(dong);
            double L2 = tren.ChungDen - tren.ChungTu;
            // thanh chung đo tại giữa đoạn chung (ty ở ± nửa thanh − ty cách đầu); vùng cắt tính theo tâm thanh (lệch theo ống dưới) — khung tạm ở tâm thanh
            double sm = (tren.ChungTu + tren.ChungDen) / 2;
            XYZ pm = tren.Dau + tren.Truc * (sm * MM), pdm = duoi.Dau + duoi.Truc * ((duoi.ChungTu + sm - tren.ChungTu) * MM);
            var thMid = HaiLop.ThanhChung(0, tren.W / 2 + tren.Ins, (pdm - pm).DotProduct(tren.N) / MM, duoi.W / 2 + duoi.Ins, bang.TimTyCachMepMm, bang.TyCachDauThanhMm);
            var kTam = new KhungTuyen { Dau = tren.Dau + tren.N * (thMid.TamMm * MM), Truc = tren.Truc, NgangH = tren.NgangH, N = tren.N, Dai = tren.Dai };
            double zGocD = duoi.Dau.Z - (duoi.H / 2 + duoi.Ins) * MM, zGocT = tren.Dau.Z - (tren.H / 2 + tren.Ins) * MM;
            var camTren = tren.Cam.ToList();
            // ống khác cắt ngang phía trên ống TRÊN mà ty chung sẽ chạm — ty chung đi từ thanh DƯỚI lên sàn: ống giao nằm giữa 2 lớp cũng chắn; mặt kết
            // cấu dò từ đáy ống TRÊN (giữa 2 lớp không có sàn / dầm — TimHaiLop) — ống trên mặt đó không chắn (soát 23/11 #7)
            if (ongKhac != null)
                camTren.AddRange(ongKhac.VungCat(kTam, (thMid.DaiMm / 2 - bang.TyCachDauThanhMm) * MM, zGocD,
                    zGocT + bang.TyMaxMm * MM, new HashSet<long>(tren.OngTuyen.Concat(duoi.OngTuyen)), kho, zGocT));
            // chỗ cặp ống XUYÊN TƯỜNG: thanh chung (và ty) không nằm trong tường (soát 23/11 #6)
            camTren.AddRange(VungCatTuong(tuong, kTam.Dau, tren.NgangH, tren.Dai, zGocD, tren.Dau.Z + (tren.H / 2 + tren.Ins) * MM, thMid.DaiMm / 2, BeThepMm(s)));
            var cam = camTren.Where(c => c.DenMm > tren.ChungTu && c.TuMm < tren.ChungDen).Select(c => new VungCam(c.TuMm - tren.ChungTu, c.DenMm - tren.ChungTu))
                .Concat(duoi.Cam.Where(c => c.DenMm > duoi.ChungTu && c.TuMm < duoi.ChungDen).Select(c => new VungCam(c.TuMm - duoi.ChungTu, c.DenMm - duoi.ChungTu)))
                .ToArray();
            var kq = RaiTheoBuoc(L2, luat, cam);
            if (kq.CanKiem != null) vTren.CanKiemTuyen.Add("2 lớp: " + kq.CanKiem);
            if (kq.ViTriMm.Count == 0) vTren.CanKiemTuyen.Add("2 lớp: " + (kq.KhongDat ?? "không có chỗ đặt giá"));
            double tyMax = bang.TyMaxMm * MM, nuaKhoang = luat.KhoangMaxMm / 2 * MM;
            var boQua = new HashSet<long>(tren.OngTuyen.Concat(duoi.OngTuyen));
            int chiTren = 0, chiDuoi = 0, ngoaiPv = 0;
            bool coLechCao = false;
            foreach (var x in kq.ViTriMm)
            {
                double st = tren.ChungTu + x, sd = duoi.ChungTu + x;
                Duct oT = tren.OngTai(st), oD = duoi.OngTai(sd);
                if (!trongPhamVi.Contains(Compat.Id(oT.Id)) || !trongPhamVi.Contains(Compat.Id(oD.Id))) { vTren.NgoaiPhamVi++; ngoaiPv++; continue; }
                XYZ pt = tren.Dau + tren.Truc * (st * MM), pd = duoi.Dau + duoi.Truc * (sd * MM);
                double u = (pd - pt).DotProduct(tren.N) / MM;
                var thanh = HaiLop.ThanhChung(0, tren.W / 2 + tren.Ins, u, duoi.W / 2 + duoi.Ins, bang.TimTyCachMepMm, bang.TyCachDauThanhMm);
                XYZ c = pt + tren.N * (thanh.TamMm * MM);
                double zoT = pt.Z - (tren.H / 2 + tren.Ins) * MM, zoD = pd.Z - (duoi.H / 2 + duoi.Ins) * MM;
                XYZ gocT = new XYZ(c.X, c.Y, zoT), gocD = new XYZ(c.X, c.Y, zoD);
                // giá đã có XÉT RIÊNG từng ống (soát 23/11 #2): gocT / gocD lệch cao độ ≥ cao ống dưới + khe (> hành lang ±60) → giá đơn cũ của MỘT ống
                // không bị coi là giá 2 lớp của cả cặp. Cả 2 có → bỏ trạm (chạy lại); chỉ 1 ống có → KHÔNG đặt giá 2 lớp chồng lên giá cũ, KHÔNG tự đặt giá
                // đơn cho ống kia (ty ống dưới đâm ống trên — luật 2 lớp anh 22/11) → Cần kiểm "2 lớp: giá cũ chỉ đỡ …" (nêu cả 2 ống)
                bool coT = DaCoGanTuyen(daCo, tren.UidTuyen, gocT, tren.Dau, tren.NgangH, tren.N, tren.Dai, nuaKhoang, HanhLangGiaDo.RongMm, out bool lechT) != null
                    || TrungSat(moi, batDau, gocT, tren.NgangH, tren.N) != null;
                bool coD = DaCoGanTuyen(daCo, duoi.UidTuyen, gocD, duoi.Dau, duoi.NgangH, duoi.N, duoi.Dai, nuaKhoang, HanhLangGiaDo.RongMm, out bool lechD) != null
                    || TrungSat(moi, batDau, gocD, duoi.NgangH, duoi.N) != null;
                coLechCao |= lechT || lechD;
                if (coT || coD)
                {
                    vTren.DaCo++;
                    if (coT && coD) vTren.DaCo2Lop++;
                    else if (coT) chiTren++;
                    else chiDuoi++;
                    continue;
                }
                double nua = (thanh.DaiMm / 2 - bang.TyCachDauThanhMm) * MM;
                var ck = DoTy(kho, ongKhac, gocT, tren.N, nua, tyMax, bang, boQua, out var tyT, GoiYXuyenOngGio);
                double thanhMm = Math.Round(thanh.DaiMm);
                vTren.Gia.Add(new GiaDat
                {
                    Goc = gocT, GocQuay = tren.GocQuay, Sym = s, Lv = oT.ReferenceLevel ?? tren.D.ReferenceLevel, ThanhMm = thanhMm,
                    TyMm = bang.LamTronTy(tyT), DkTyMm = dong.DkTyMm, HaiLop = true, He = He(oT), Ong = oT.UniqueId, OngId = Compat.Id(oT.Id), CanKiem = ck,
                    TyCachDauMm = bang.TyCachDauThanhMm, Ws = oT.WorksetId,
                });
                // giá dưới: ty từ thanh dưới lên tới mặt trên thanh trên (chung ty) — tròn mm, không làm tròn xuống bước (ty phải chạm thanh trên)
                vTren.Gia.Add(new GiaDat
                {
                    Goc = gocD, GocQuay = tren.GocQuay, Sym = s, Lv = oD.ReferenceLevel ?? duoi.D.ReferenceLevel, ThanhMm = thanhMm,
                    TyMm = Math.Round((zoT - zoD) / MM), DkTyMm = dong.DkTyMm, HaiLop = true, CoTacKe = false,
                    He = He(oD), Ong = oD.UniqueId, OngId = Compat.Id(oD.Id), TyCachDauMm = bang.TyCachDauThanhMm, Ws = oD.WorksetId,
                });
                vTren.SoGia2Lop += 2;
                moi.Add(gocT);
                moi.Add(gocD);
            }
            if (coLechCao) vTren.CanKiemTuyen.Add("2 lớp: " + CauLechCao);
            // giá cũ chỉ đỡ MỘT ống của cặp (lần trước chọn một ống / ống mới vẽ thêm / giá v1): ống kia chưa có giá ở đoạn chung — báo, không im lặng
            if (chiTren > 0) vTren.CanKiemTuyen.Add("2 lớp: giá cũ chỉ đỡ ống trên — ống dưới chưa có giá ở đoạn chung (xoá giá cũ đoạn chung rồi chạy lại để đặt giá 2 lớp)");
            if (chiDuoi > 0) vTren.CanKiemTuyen.Add("2 lớp: giá cũ chỉ đỡ ống dưới — ống trên chưa có giá ở đoạn chung, ty cũ có thể xuyên ống trên (xoá giá cũ đoạn chung rồi chạy lại)");
            // mọi trạm rơi vào ống chưa chọn (không giá 2 lớp mới, không trạm nào đã có giá): đoạn chung trống — nói rõ (giá đơn tương ứng: "rơi vào ống bên cạnh")
            if (ngoaiPv > 0 && vTren.SoGia2Lop == 0 && vTren.DaCo2Lop == 0 && chiTren + chiDuoi == 0)
                vTren.CanKiemTuyen.Add("2 lớp: giá rơi vào ống chưa chọn — chọn cả 2 ống / cả tuyến rồi chạy lại");
            // không đặt được giá 2 lớp nào: bỏ câu "đỡ bằng giá 2 lớp" — "Đã có giá" chỉ khi đoạn chung không có câu "2 lớp: …" (báo cáo xét, soát 23/11 #2)
            if (vTren.SoGia2Lop == 0 && vTren.Gia.Count == 0) vTren.KhongCan = null;
        }

        /// <summary>
        /// Đo ty 2 bên (±<paramref name="nua"/> theo <paramref name="n"/>; 0 = một ty tại gốc — đai / quang treo) tới mặt dưới kết cấu; trả câu Cần kiểm
        /// (null = ổn). <paramref name="goiYXuyen"/>: gợi ý kèm câu "ty có thể xuyên ống / máng khác" theo vùng.
        /// </summary>
        static string DoTy(KhoKetCau kho, ChiMucOng ongKhac, XYZ goc, XYZ n, double nua, double tyMax, BangGiaDo bang, HashSet<long> boQua, out double tyMm,
            string goiYXuyen)
        {
            XYZ pa = goc + n * nua, pb = goc - n * nua;
            double? za = null, zb = null;
            bool ta = false, tb = false;
            if (kho != null)
            {
                za = kho.MatTren(pa, tyMax, out ta);
                if (nua > 0) zb = kho.MatTren(pb, tyMax, out tb);
                else { zb = za; tb = ta; }
            }
            string ck = null;
            if (za == null && zb == null) { tyMm = bang.TyMacDinhMm; ck = "Không thấy sàn / dầm phía trên — ty mặc định " + bang.TyMacDinhMm; }
            else
            {
                double z = Math.Min(za ?? double.MaxValue, zb ?? double.MaxValue);
                tyMm = (z - goc.Z) / MM;
                if (za != null && zb != null && Math.Abs(za.Value - zb.Value) / MM > 50) ck = "2 ty lệch > 50 mm (sàn / dầm khác cao độ) — ty lấy theo mặt thấp";
                else if (za == null || zb == null) ck = "Một ty không thấy sàn / dầm phía trên";
            }
            // ty SÁT MÉP dầm (≤ 30 mm có mặt dưới thấp hơn chỗ ty đo): ty cọ cạnh dầm — không bắt sàn, không bắt dầm được (soát thật 23/11)
            bool satMep = kho != null && (SatMep(kho, pa, za, tyMax) || (nua > 0 && SatMep(kho, pb, zb, tyMax)));
            if (ta || tb) ck = "Ống / ty chạm dầm hoặc sàn (điểm treo nằm trong kết cấu)";
            else if (satMep) ck = "Ty sát mép dầm (≤ 30 mm) — dời giá hoặc bắt ty vào dầm, anh xem";
            // Keep structural warnings and check both rods independently, including rounded length.
            if (ongKhac != null)
            {
                double zTy = goc.Z + Math.Max(tyMm, bang.LamTronTy(tyMm)) * MM;
                bool linkA, linkB=false;
                bool ca = ongKhac.CatTy(pa, zTy, boQua, out linkA);
                bool cb = nua > 0 && ongKhac.CatTy(pb, zTy, boQua, out linkB);
                if (ca || cb)
                {
                    string reason = (linkA || linkB)
                        ? "Ty có thể xuyên ống / máng trong file link" + GoiYXuyenHe
                        : "Ty có thể xuyên ống / máng khác (ống chồng / ống giao)" + goiYXuyen;
                    ck = string.IsNullOrEmpty(ck) ? reason : ck + " • " + reason;
                }
            }
            return ck;
        }

        /// <summary>Có mặt dưới kết cấu THẤP hơn mặt ty đo (hơn 10 mm) trong bán kính 30 mm quanh ty → ty sát mép dầm.</summary>
        static bool SatMep(KhoKetCau kho, XYZ p, double? z, double tyMax)
        {
            var zGan = kho.MatTrenGan(p, 30 * MM, tyMax);
            return zGan != null && (z == null || zGan.Value < z.Value - 10 * MM);
        }

        /// <summary>
        /// Đã có giá KHÔNG rõ ống trên tim tuyến (trong chiều dài tuyến — giá của tuyến thẳng hàng sau côn / cút không tính), cách vị trí
        /// &lt; nửa khoảng → không đặt trùng. Hành lang HẸP ±100 mm quanh tâm giá (rộng theo cỡ ống thì ống sát cạnh bị coi là đã có giá — thử
        /// 22/11 11:54); cao độ ±60 mm (ống chồng sát nhau vẫn có giá riêng — thử 22/11 12:25).
        /// Khung trục bất kỳ: đầu <paramref name="dau"/>, hướng mặt bằng <paramref name="ngangH"/>, pháp tuyến <paramref name="n"/>, dài (mm).</summary>
        static bool DaCoGia(List<XYZ> daCo, XYZ goc, XYZ dau, XYZ ngangH, XYZ n, double daiMm, double nuaKhoang)
            => daCo.Any(q => GanCho(q, goc, dau, ngangH, n, daiMm, nuaKhoang, false, HanhLangGiaDo.RongMm) == KetQuaKhopGia.DaCo);

        /// <summary>
        /// Giá <paramref name="q"/> với vị trí <paramref name="goc"/> của tuyến: trong chiều dài tuyến (±50), cách vị trí &lt; nửa khoảng dọc tuyến, rồi
        /// xét cao độ và lệch ngang theo <see cref="KhopGiaCu.Ngang"/>.
        /// </summary>
        static KetQuaKhopGia GanCho(XYZ q, XYZ goc, XYZ dau, XYZ ngangH, XYZ n, double daiMm, double nuaKhoang, bool cuaTuyen, double hepMm)
        {
            double dq = (q - dau).DotProduct(ngangH) / MM;
            if (dq <= -50 || dq >= daiMm + 50 || Math.Abs((q - goc).DotProduct(ngangH)) >= nuaKhoang) return KetQuaKhopGia.Khong;
            return KhopGiaCu.Ngang((q.Z - goc.Z) / MM, (q - goc).DotProduct(n) / MM, cuaTuyen, HanhLangGiaDo.RongMm, hepMm);
        }

        const string CauLechCao = "Giá cũ của tuyến lệch cao độ so với ống (ống đã đổi cỡ hoặc dời) — không đặt thêm, dời hoặc xoá giá cũ rồi chạy lại";

        /// <summary>
        /// Giá đã có của TUYẾN (soát 23/11 #1): giá ghi XMEP_Ong trỏ một đoạn của tuyến → hành lang ±100; giá không rõ ống (v1, XMEP_Ong trống / trỏ ống đã
        /// xoá) hoặc của ống khác → hành lang <paramref name="hepMm"/> (các hệ: hẹp, giá của ống / máng nằm cạnh không lọt; ống gió: ±100 như cũ).
        /// Giá của chính tuyến lệch cao độ từ 60 đến <see cref="KhopGiaCu.TranLechCaoMm"/> mm vẫn trả vị trí với <paramref name="lechCao"/> = true để
        /// không đặt chồng; lệch hơn là giá chép sang tầng khác, không tính. Null = không có.
        /// </summary>
        static XYZ DaCoGanTuyen(List<GiaCo> daCo, HashSet<string> uidTuyen, XYZ goc, XYZ dau, XYZ ngangH, XYZ n, double daiMm, double nuaKhoang, double hepMm,
            out bool lechCao)
        {
            lechCao = false;
            XYZ lech = null;
            foreach (var g in daCo)
            {
                var kq = GanCho(g.P, goc, dau, ngangH, n, daiMm, nuaKhoang, g.Ong.Overlaps(uidTuyen), hepMm);
                if (kq == KetQuaKhopGia.DaCo) return g.P;
                if (kq == KetQuaKhopGia.LechCao && lech == null) lech = g.P;
            }
            lechCao = lech != null;
            return lech;
        }

        static string He(Duct o) => o.get_Parameter(BuiltInParameter.RBS_DUCT_SYSTEM_TYPE_PARAM)?.AsValueString() ?? "";

        /// <summary>
        /// Tiết diện ống chữ nhật: 0 = bình thường (cạnh rộng nằm ngang), 1 = xoay 90° (cạnh rộng đứng), 2 = xoay lệch.
        /// Đo bề cao THẬT của tiết diện từ hộp bao (trừ phần dâng do dốc) — không dựa vào trục đầu nối.
        /// </summary>
        static int TietDien(Duct d, Line ln)
        {
            double w = d.get_Parameter(BuiltInParameter.RBS_CURVE_WIDTH_PARAM)?.AsDouble() ?? 0, h = d.get_Parameter(BuiltInParameter.RBS_CURVE_HEIGHT_PARAM)?.AsDouble() ?? 0;
            if (Math.Abs(w - h) < 1e-6) return 0;
            var bb = d.get_BoundingBox(null);
            if (bb == null) return 0;
            double caoThat = (bb.Max.Z - bb.Min.Z) - Math.Abs(ln.Direction.Z) * ln.Length;
            double lechH = Math.Abs(caoThat - h), lechW = Math.Abs(caoThat - w);
            if (lechH <= lechW && lechH < 20 * MM) return 0;
            if (lechW < 20 * MM) return 1;
            return 2;
        }

        /// <summary>Vùng cấm quanh thân tap gắn trên MỘT ống (tâm đầu nối tap ± nửa cỡ nhánh ± <paramref name="neMm"/>), đo từ <paramref name="dau"/>.</summary>
        static IEnumerable<VungCam> VungTap(Duct d, XYZ dau, XYZ truc, double neMm)
        {
            foreach (Connector k in d.ConnectorManager.Connectors)
            {
                if (k.ConnectorType != ConnectorType.Curve || !k.IsConnected) continue;
                double s = (k.Origin - dau).DotProduct(truc) / MM;
                double co = 0;
                foreach (Connector r in k.AllRefs)
                {
                    if (r.Owner == null || r.Owner.Id.Equals(d.Id) || r.ConnectorType == ConnectorType.Logical || r.Owner is InsulationLiningBase) continue;
                    co = Math.Max(co, TuyenThang.CoDau(r));
                }
                double nua = (co > 0 ? co / MM : 300) / 2 + neMm;
                yield return new VungCam(s - nua, s + nua);
            }
        }

        /// <summary>
        /// Chỉ mục MỌI ống / máng trong vùng (ống gió, ống nước, máng cáp, ống luồn, ống mềm — lưới 1 m): hộp bao (dò ty treo thẳng đứng xuyên ống
        /// khác) + trục / bề rộng NGOÀI / đáy của ống NGANG (tính đoạn trên tuyến mà ty sẽ chạm ống CẮT NGANG phía trên → vùng cấm, giá tự né — anh
        /// 22/11: "lỗi đâm ống"; ống nước chắn thanh giá chung). Bề rộng ngoài theo lớp: ống gió rộng / Ø (như đợt 1); ống nước OD (0 → DN) + 2 bảo
        /// ôn; máng rộng; ống luồn Ø ngoài. 22/11 "các hệ": giá ống gió nay cũng né ống nước / máng cắt ngang (THIET_KE 3: chấp nhận).
        /// </summary>
        sealed class ChiMucOng
        {
            const double O = 1.0 / 0.3048;
            readonly Dictionary<long, List<Tuple<long, XYZ, XYZ>>> _o = new Dictionary<long, List<Tuple<long, XYZ, XYZ>>>();

            sealed class OngNgang
            { public double EndPad;
                public long Id;
                public XYZ C0, U;                 // đầu + hướng trục trên mặt bằng (Z = 0)
                public double L, R, ZMin, ZMax;   // dài mặt bằng, nửa bề rộng ngoài, đáy, đỉnh (feet)
            }
            readonly List<Tuple<long,XYZ,XYZ>> bounds=new List<Tuple<long,XYZ,XYZ>>();readonly List<OngNgang> _ngang = new List<OngNgang>();

            static readonly List<BuiltInCategory> NhomMep = new List<BuiltInCategory>
            {
                BuiltInCategory.OST_DuctCurves, BuiltInCategory.OST_PipeCurves, BuiltInCategory.OST_CableTray, BuiltInCategory.OST_Conduit,
                BuiltInCategory.OST_FlexDuctCurves, BuiltInCategory.OST_FlexPipeCurves,
            };

            static long Khoa(int ix, int iy) => ((long)ix << 32) ^ (uint)iy;

            static double Cheo(XYZ a, XYZ b) => a.X * b.Y - a.Y * b.X;

            /// <summary>Đoạn ty cắt ống ngang khác — khung chuẩn của tuyến ống gió <paramref name="k"/> (xem overload khung bất kỳ).</summary>
            public IEnumerable<VungCam> VungCat(KhungTuyen k, double nuaFt, double zGocFt, double zTyMaxFt, HashSet<long> boQua, KhoKetCau kho = null, double? zDoFt = null)
                => VungCat(k.Dau, k.NgangH, k.N, k.Dai, nuaFt, zGocFt, zTyMaxFt, boQua, kho, zDoFt);

            /// <summary>
            /// Đoạn (mm từ <paramref name="dau"/> theo <paramref name="ngangH"/>) mà ty ở ±<paramref name="nuaFt"/> (theo <paramref name="n"/>) quanh trục sẽ
            /// chạm ống NGANG khác cắt ngang: thân ống đó nằm trong đoạn ty (đỉnh cao hơn gốc giá <paramref name="zGocFt"/>, đáy thấp hơn đầu ty) —
            /// cả ống phía trên lẫn ống gần cùng cao độ (ống nhánh / ống giao sát bên, đáy thấp hơn đỉnh ống này — thử dự án thử 22/11 13:02). Ống gần song
            /// song (lệch &lt; 10°) không tính — đó là ống chồng (giá 2 lớp) hoặc ống cạnh nhau; còn sót thì <see cref="CatTy"/> vẫn báo.
            /// Đầu ty = mặt dưới sàn / dầm ty bắt vào TẠI CHỖ GIAO (<paramref name="kho"/>, dò từ cao độ <paramref name="zDoFt"/> — mặc định gốc giá):
            /// ống nằm trên mặt đó (ống tầng trên, ống trên mái) không chắn (soát 23/11 #7 — trước lấy cả ty dài nhất 6 m). Chỗ không thấy kết cấu (lỗ
            /// sàn, link chưa nạp) hoặc không có kho → giữ giới hạn <paramref name="zTyMaxFt"/>.
            /// </summary>
            public IEnumerable<VungCam> VungCat(XYZ dau, XYZ ngangH, XYZ n, double daiMm, double nuaFt, double zGocFt, double zTyMaxFt, HashSet<long> boQua,
                KhoKetCau kho = null, double? zDoFt = null)
            {
                var a0 = new XYZ(dau.X, dau.Y, 0);
                double zDo=zDoFt??zGocFt, length=daiMm*MM;
                bool Clip(double a,double u,double min,double max,ref double lo,ref double hi)
                {
                    if(Math.Abs(u)<1e-9)return a>=min && a<=max;
                    double p=(min-a)/u,q=(max-a)/u;
                    lo=Math.Max(lo,Math.Min(p,q));hi=Math.Min(hi,Math.Max(p,q));
                    return lo<hi;
                }
                var starts=nuaFt>0 ? new[]{a0-n*nuaFt,a0+n*nuaFt}:new[]{a0};
                // Bound each rod independently. Keep the original clearance at crossings.
                foreach(var o in _ngang)
                {
                    if(boQua.Contains(o.Id)||o.ZMax<=zGocFt+10*MM||o.ZMin>=zTyMaxFt-10*MM)continue;
                    double b=Cheo(ngangH,o.U);
                    if(Math.Abs(b)<Math.Sin(Math.PI/18))continue;
                    double rc=o.R+60*MM;double cap=60*MM+o.EndPad;
                    foreach(var a in starts)
                    {
                        double lo=-1,hi=length+1;
                        if(!Clip(Cheo(a-o.C0,o.U),b,-rc,rc,ref lo,ref hi) ||
                           !Clip((a-o.C0).DotProduct(o.U),ngangH.DotProduct(o.U),-cap,o.L+cap,ref lo,ref hi) ||
                           hi<=0 || lo>=length)continue;
                        if(kho!=null){
                            var z=MatTrenTaiCho(kho,new XYZ(a.X,a.Y,zDo),ngangH,n,0,lo,hi,length,zTyMaxFt-zDo);
                            if(z.HasValue && o.ZMin>=z.Value-10*MM)continue;
                        }
                        yield return new VungCam(lo/MM,hi/MM);
                    }
                }
                // Same conservative envelopes as CatTy, including vertical and parallel runs.
                double pad=15*MM;
                foreach(var m in bounds)
                {
                    if(boQua.Contains(m.Item1)||m.Item3.Z<=zGocFt+10*MM||m.Item2.Z>=zTyMaxFt-10*MM)continue;
                    foreach(var a in starts)
                    {
                        double lo=-1,hi=length+1;
                        if(!Clip(a.X,ngangH.X,m.Item2.X-pad,m.Item3.X+pad,ref lo,ref hi) ||
                           !Clip(a.Y,ngangH.Y,m.Item2.Y-pad,m.Item3.Y+pad,ref lo,ref hi) ||
                           hi<=0 || lo>=length)continue;
                        if(kho!=null && m.Item2.Z>zDo){
                            var z=MatTrenTaiCho(kho,new XYZ(a.X,a.Y,zDo),ngangH,n,0,lo,hi,length,zTyMaxFt-zDo);
                            if(z.HasValue && m.Item2.Z>=z.Value-10*MM)continue;
                        }
                        yield return new VungCam(lo/MM,hi/MM);
                    }
                }
            }
            static double? MatTrenTaiCho(KhoKetCau kho, XYZ goc, XYZ ngangH, XYZ n, double nuaFt, double lo, double hi, double daiFt, double toiDaFt)
            {
                double zt = double.MinValue;
                foreach (var phia in nuaFt > 0 ? new[] { -1.0, 1.0 } : new[] { 0.0 })
                    foreach (var s in new[] { Math.Max(lo, 0), (lo + hi) / 2, Math.Min(hi, daiFt) })
                    {
                        var z = kho.MatTren(goc + ngangH * s + n * (phia * nuaFt), toiDaFt, out _);
                        if (z == null) return null;
                        zt = Math.Max(zt, z.Value);
                    }
                return zt;
            }

            /// <summary>
            /// Ống / máng NGANG song song trục (lệch ≤ 1°) có mặt cắt chạm khoảng ngang (<paramref name="uMinMm"/>, <paramref name="uMaxMm"/>) (khung
            /// trục: gốc <paramref name="dau"/>, hướng <paramref name="ngangH"/>, ngang <paramref name="n"/>), đoạn dọc chạm [<paramref name="sMinMm"/>,
            /// <paramref name="sMaxMm"/>], cao độ chạm dải [<paramref name="zMinFt"/>, <paramref name="zMaxFt"/>] — thanh giá chung đi qua là vướng
            /// (THIET_KE 6: ống khác hệ chen giữa cặp → không gom). Trả thành viên khoá riêng ("KHAC|id": không nối chuỗi với ai), mã từ <paramref name="maDau"/>.
            /// </summary>
            public List<ThanhVienNhom> ChanGiua(XYZ dau, XYZ ngangH, XYZ n, double uMinMm, double uMaxMm, double sMinMm, double sMaxMm,
                double zMinFt, double zMaxFt, HashSet<long> boQua, int maDau)
            {
                var kq = new List<ThanhVienNhom>();
                double sin1 = Math.Sin(Math.PI / 180);
                var a0 = new XYZ(dau.X, dau.Y, 0);
                foreach (var o in _ngang)
                {
                    if (boQua.Contains(o.Id) || o.ZMax < zMinFt || o.ZMin > zMaxFt) continue;
                    if (Math.Abs(Cheo(ngangH, o.U)) > sin1) continue;
                    XYZ c0 = o.C0 - a0, c1 = c0 + o.U * o.L;
                    double s0 = c0.DotProduct(ngangH) / MM, s1 = c1.DotProduct(ngangH) / MM;
                    if (Math.Max(s0, s1) <= sMinMm || Math.Min(s0, s1) >= sMaxMm) continue;
                    double u = (c0 + c1).DotProduct(n) / 2 / MM, r = o.R / MM;
                    if (u + r <= uMinMm || u - r >= uMaxMm) continue;
                    kq.Add(new ThanhVienNhom { Ma = maDau + kq.Count, Khoa = "KHAC|" + o.Id, U = u, R = r, Day = o.ZMin / MM, Tu = Math.Min(s0, s1), Den = Math.Max(s0, s1) });
                }
                return kq;
            }

            /// <summary>Nửa bề rộng NGOÀI (feet) theo lớp; <paramref name="baoOn"/> = bề dày bảo ôn ống nước (tham số của ống — nhanh, đủ cho chỉ mục).</summary>
            static double NuaRong(Element e, out double baoOn)
            {
                baoOn = 0;
                switch (e)
                {
                    case Duct _:
                        return (e.get_Parameter(BuiltInParameter.RBS_CURVE_WIDTH_PARAM)?.AsDouble() ?? e.get_Parameter(BuiltInParameter.RBS_CURVE_DIAMETER_PARAM)?.AsDouble() ?? 0) / 2;
                    case Pipe _:
                        double od = e.get_Parameter(BuiltInParameter.RBS_PIPE_OUTER_DIAMETER)?.AsDouble() ?? 0;
                        if (!(od > 0)) od = e.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM)?.AsDouble() ?? 0;
                        baoOn = Math.Max(0, e.get_Parameter(BuiltInParameter.RBS_REFERENCE_INSULATION_THICKNESS)?.AsDouble() ?? 0);
                        return od / 2 + baoOn;
                    case CableTray _:
                        return (e.get_Parameter(BuiltInParameter.RBS_CABLETRAY_WIDTH_PARAM)?.AsDouble() ?? 0) / 2;
                    case Conduit _:
                        double dk = e.get_Parameter(BuiltInParameter.RBS_CONDUIT_OUTER_DIAM_PARAM)?.AsDouble() ?? 0;
                        if (!(dk > 0)) dk = e.get_Parameter(BuiltInParameter.RBS_CONDUIT_DIAMETER_PARAM)?.AsDouble() ?? 0;
                        return dk / 2;
                    default:
                        return 0;   // ống mềm: chỉ hộp bao (dò ty xuyên)
                }
            }

            /// <summary>Số ống / máng đọc từ FILE LINK đã nạp (đo giờ) và số link chưa nạp (không soát ống theo link đó).</summary>
            public int SoOngLink { get; private set; }
            public int SoLinkChuaNap { get; private set; }
            int _demLink;

            public static ChiMucOng Dung(Document doc, XYZ mn, XYZ mx)
            {
                var cm = new ChiMucOng();
                foreach (var e in Loc(doc, new Outline(mn, mx))) cm.Them(e, Transform.Identity, Compat.Id(e.Id));
                // ống / máng trong FILE LINK (dự án tách bộ môn: HVAC link CTN / Điện / PCCC — soát 23/11 #10: trước chỉ đọc tệp chủ → ty không né, không
                // báo xuyên). Khoá ÂM riêng: Id trong link có thể trùng số Id dự án → bỏ qua oan (boQua) / trùng khoá "KHAC|" (ChanGiua)
                cm.DocLink(doc, Transform.Identity, mn, mx, 0);
                return cm;
            }

            static IEnumerable<Element> Loc(Document d, Outline vung)
                => new FilteredElementCollector(d).WherePasses(new ElementMulticategoryFilter(NhomMep)).WhereElementIsNotElementType()
                       .WherePasses(new BoundingBoxIntersectsFilter(vung));

            /// <summary>Link (cả link lồng, như KhoKetCau.DocLink): hộp vùng đổi về trục của tài liệu link (8 góc qua phép đổi ngược — link xoay vẫn đúng).</summary>
            void DocLink(Document d, Transform T, XYZ mn, XYZ mx, int cap)
            {
                foreach (var li in new FilteredElementCollector(d).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>().ToList())
                {
                    if (cap == 0 && (d.GetElement(li.GetTypeId()) as RevitLinkType)?.IsNestedLink == true) continue;
                    var ld = li.GetLinkDocument();
                    if (ld == null) { if (cap == 0) SoLinkChuaNap++; continue; }
                    var T2 = T.Multiply(li.GetTotalTransform());
                    var hop = HopQua(T2.Inverse, mn, mx);
                    foreach (var e in Loc(ld, new Outline(hop.Item1, hop.Item2))) Them(e, T2, -(++_demLink));
                    if (cap < 2) DocLink(ld, T2, mn, mx, cap + 1);
                }
            }

            /// <summary>Một ống / máng (tài liệu chủ: <paramref name="T"/> = Identity, khoá = Id; link: phép đổi của link, khoá âm) → hộp bao + trục ngang.</summary>
            void Them(Element e, Transform T, long khoa)
            {
                if (!(e is MEPCurve)) return;
                var bb = e.get_BoundingBox(null);
                if (bb == null) return;
                double r = NuaRong(e, out var baoOn);
                bool goc = T.IsIdentity;
                XYZ bMin = bb.Min, bMax = bb.Max;
                if (!goc)
                {
                    var hop = HopQua(T, bb.Min, bb.Max);
                    bMin = hop.Item1;
                    bMax = hop.Item2;
                }
                if (baoOn > 0)
                {
                    var d = new XYZ(baoOn, baoOn, baoOn);
                    bMin -= d;
                    bMax += d;
                }
                if (e.Location is LocationCurve lc && lc.Curve is Line ln)
                {
                    XYZ p0 = goc ? ln.GetEndPoint(0) : T.OfPoint(ln.GetEndPoint(0)), dir = goc ? ln.Direction : T.OfVector(ln.Direction);
                    if (Math.Abs(dir.Z) < 0.1)
                    {
                        var u = new XYZ(dir.X, dir.Y, 0);
                        if (u.GetLength() > 1e-9 && r > 0)
                            _ngang.Add(new OngNgang
                            {
                                EndPad = Math.Abs(dir.Z)<1e-8?baoOn:r, Id = khoa, C0 = new XYZ(p0.X, p0.Y, 0), U = u.Normalize(), L = u.GetLength() * ln.Length, R = r, ZMin = bMin.Z, ZMax = bMax.Z,
                            });
                    }
                }
                if (khoa < 0) SoOngLink++;
                var muc = Tuple.Create(khoa, bMin, bMax);bounds.Add(muc);
                for (int ix = (int)Math.Floor(bMin.X / O); ix <= (int)Math.Floor(bMax.X / O); ix++)
                    for (int iy = (int)Math.Floor(bMin.Y / O); iy <= (int)Math.Floor(bMax.Y / O); iy++)
                    {
                        var k = Khoa(ix, iy);
                        if (!_o.TryGetValue(k, out var ds)) _o[k] = ds = new List<Tuple<long, XYZ, XYZ>>();
                        ds.Add(muc);
                    }
            }

            /// <summary>Ống khác (ngoài <paramref name="boQua"/>) chắn đoạn ty thẳng đứng tại <paramref name="p"/> từ p.Z lên <paramref name="zTren"/>.</summary>
            public bool CatTy(XYZ p, double zTren, HashSet<long> boQua) => CatTy(p, zTren, boQua, out _);

            /// <summary>Như trên; <paramref name="laLink"/> = phần tử chắn nằm trong file link (khoá âm).</summary>
            public bool CatTy(XYZ p, double zTren, HashSet<long> boQua, out bool laLink)
            {
                laLink = false;
                if (!_o.TryGetValue(Khoa((int)Math.Floor(p.X / O), (int)Math.Floor(p.Y / O)), out var ds)) return false;
                foreach (var m in ds)
                {
                    if (boQua.Contains(m.Item1)) continue;
                    if (p.X < m.Item2.X || p.X > m.Item3.X || p.Y < m.Item2.Y || p.Y > m.Item3.Y) continue;
                    if (m.Item3.Z > p.Z + 10 * MM && m.Item2.Z < zTren - 10 * MM) { laLink = m.Item1 < 0; return true; }
                }
                return false;
            }
        }

        /// <summary>
        /// Đặt các giá của MỘT tuyến (trong SubTransaction của khung), THEO LEVEL của ống (giá có Level + Elevation from Level đúng nghĩa, bảng KL
        /// theo tầng gom được). Chỉ xoay khi cần (ống dọc trục X): ống dọc trục Y thì thanh (trục X family) đã ngang ống — góc 0 / 180° khỏi xoay
        /// (thanh V, đai tròn đối xứng); cả tuyến xoay MỘT lần quanh trục chung.
        /// Đo thật 22/11: thời gian đặt ≈ số BỘ SỐ ĐO khác nhau × số khối của family (Revit dựng mọi khối, kể cả khối ẩn theo tham số hiển thị) —
        /// family v1 97 khối ~114 ms / bộ; xoay / lưu chỉ là lúc việc dựng đó xảy ra. Vì vậy: family gọn (ThuFamilyGiaDo.LamGon) + làm tròn ty.
        /// Đã thử và BỎ: tạo "có hướng" (level làm host) → giá không thuộc level (LevelId −1, Schedule Level không ghi được); family Work Plane-Based
        /// cũng không thuộc level. Cao độ kiểm 1 lần / (type, level) bằng dựng lại + đo.
        /// </summary>
        /// <summary>Bối cảnh đặt giá của cả lệnh: bù cao độ theo (type, level), tham số family thiếu, giá không vào được workset của ống.</summary>
        sealed class BoiDat
        {
            public BoiDat(DoGio dg) { Dg = dg; }
            public readonly DoGio Dg;
            public readonly Dictionary<string, double> HieuChinh = new Dictionary<string, double>();
            public readonly HashSet<string> ThieuTs = new HashSet<string>();
            public readonly List<long> NgoaiWorkset = new List<long>();
        }

        /// <summary>Đặt giá của MỘT tuyến ống gió (trong SubTransaction của khung) → giá mới / giá 2 lớp / Cần kiểm của tuyến.</summary>
        static void DatTuyen(Document doc, ViecTuyen v, BoiDat boi)
        {
            v.GiaMoi.Clear();
            v.GiaMoi2Lop.Clear();
            v.CanKiemGia.Clear();
            Dat(doc, v.Gia, boi);
            foreach (var g in v.Gia)
            {
                if (g.Moi == null) continue;
                v.GiaMoi.Add(g.Moi);
                if (g.HaiLop) v.GiaMoi2Lop.Add(g.Moi);
                if (g.CanKiem != null) v.CanKiemGia.Add(Tuple.Create(g.OngId, Compat.Id(g.Moi), g.CanKiem));
            }
        }

        static void Dat(Document doc, IList<GiaDat> gia, BoiDat boi)
        {
            var dg = boi.Dg;
            var hieuChinh = boi.HieuChinh;
            // XOAY THEO LÔ theo TỪNG GÓC (cùng tuyến = cùng góc → một lô như trước; ống đứng: khung sàn một góc, ê ke mỗi mặt tường một góc): giá
            // cần xoay đặt sẵn ở vị trí "trước khi xoay" quanh trục chung của lô (giá đầu tiên có góc đó), cuối lượt xoay mỗi lô MỘT lần
            var lo = new Dictionary<long, Tuple<XYZ, double, List<ElementId>>>();
            foreach (var g in gia)
            {
                g.Moi = null;
                if (!g.Sym.IsActive) { g.Sym.Activate(); doc.Regenerate(); }
                if (g.Lv == null) throw new InvalidOperationException("Ống không có level tham chiếu");
                var dh = Stopwatch.StartNew();
                var khoa = Compat.Id(g.Sym.Id) + "|" + Compat.Id(g.Lv.Id);
                bool daDo = hieuChinh.TryGetValue(khoa, out var dz);
                // giá đối xứng qua tâm (giá V, đai, khung sàn): góc 180° = không xoay (tuyến theo Y không tốn lần xoay); ê ke KHÔNG đối xứng → xoay cả 180°
                bool xoay = Math.Abs(Math.Sin(g.GocQuay)) > 1e-6 || (g.KhongDoiXung && Math.Cos(g.GocQuay) < 0);
                var p = g.Goc;
                Tuple<XYZ, double, List<ElementId>> loXoay = null;
                if (TaoCoHuongThu)
                {
                    // so A/B: tạo có hướng thẳng ở cao độ thật (không thuộc level)
                    var fh = doc.Create.NewFamilyInstance(g.Goc, g.Sym, new XYZ(Math.Cos(g.GocQuay), Math.Sin(g.GocQuay), 0), g.Lv, StructuralType.NonStructural);
                    dg.Cong("tạo giá", dh.Elapsed);
                    GhiThamSo(fh, g, boi);
                    g.Moi = fh.Id;
                    continue;
                }
                if (xoay)
                {
                    // lô theo góc (chuẩn về [0, 2π), làm tròn 1e-6 rad)
                    double gc = g.GocQuay % (2 * Math.PI);
                    if (gc < 0) gc += 2 * Math.PI;
                    long khoaGoc = (long)Math.Round(gc * 1e6);
                    if (!lo.TryGetValue(khoaGoc, out loXoay)) lo[khoaGoc] = loXoay = Tuple.Create(g.Goc, g.GocQuay, new List<ElementId>());
                    var truc = loXoay.Item1;
                    double goc = loXoay.Item2;
                    // điểm đặt = điểm thật xoay NGƯỢC góc quanh trục chung → sau lần xoay chung về đúng chỗ
                    double cs = Math.Cos(goc), sn = Math.Sin(goc), dx = g.Goc.X - truc.X, dy = g.Goc.Y - truc.Y;
                    p = new XYZ(truc.X + dx * cs + dy * sn, truc.Y - dx * sn + dy * cs, g.Goc.Z);
                }
                // Z truyền vào tính TỪ LEVEL (đo 22/11: đường này cộng cao độ level vào Z)
                var fi = doc.Create.NewFamilyInstance(new XYZ(p.X, p.Y, p.Z - g.Lv.ProjectElevation - dz), g.Sym, g.Lv, StructuralType.NonStructural);
                if (xoay) loXoay.Item3.Add(fi.Id);
                dg.Cong("tạo giá", dh.Elapsed);
                dh.Restart();
                if (!daDo)
                {
                    // kiểm cao độ MỘT lần mỗi (type, level): dựng lại → đo → lệch thì dời giá này + bù cho các giá sau
                    doc.Regenerate();
                    var thuc = (fi.Location as LocationPoint)?.Point;
                    double lech = thuc == null ? 0 : thuc.Z - g.Goc.Z;
                    if (Math.Abs(lech) > 0.1 * MM) ElementTransformUtils.MoveElement(doc, fi.Id, new XYZ(0, 0, -lech));
                    hieuChinh[khoa] = dz + lech;
                    dg.Cong("kiểm cao độ", dh.Elapsed);
                    dh.Restart();
                }
                GhiThamSo(fi, g, boi);
                dg.Cong("tham số", dh.Elapsed);
                g.Moi = fi.Id;
            }
            foreach (var l in lo.Values)
            {
                if (l.Item3.Count == 0) continue;
                var dh = Stopwatch.StartNew();
                ElementTransformUtils.RotateElements(doc, l.Item3, Line.CreateBound(l.Item1, l.Item1 + XYZ.BasisZ), l.Item2);
                dg.Cong("xoay", dh.Elapsed);
            }
        }

        /// <summary>
        /// Tham số giá: ty, cỡ ty; đai / quang treo → đường kính (gồm bảo ôn); giá V → thanh + ty cách đầu THEO BẢNG; hệ + ống; tắc kê (giá dưới 2 lớp
        /// tắt; các hệ ghi 1); workset của ống được đỡ.
        /// </summary>
        /// <summary>
        /// Đầu vào theo PHẦN (Ngang / Đứng — anh 23/11): đăng ký đầu vào của phần đang chạy; phần kia — Cả view: không nhận vào, 1 dòng thông tin;
        /// Tự chọn (anh chọn trúng): nhận vào + 1 dòng Không làm có Id "thuộc phần …" (mọi phần tử nhận vào đều có kết quả — không "Lỗi tool").
        /// <paramref name="conPhan"/> = phần đang chạy còn phần tử. CaHai (bộ thử): nhận tất cả.
        /// </summary>
        static void KetPhan(BaoCao bc, PhanGiaDo phan, bool caView, string ten, List<long> idDung, List<long> idTatCa, out bool conPhan)
        {
            var dungSet = new HashSet<long>(idDung);
            var idNgang = idTatCa.Where(i => !dungSet.Contains(i)).ToList();
            var idPhan = phan == PhanGiaDo.Dung ? idDung : phan == PhanGiaDo.Ngang ? idNgang : idTatCa;
            var idKhac = phan == PhanGiaDo.Dung ? idNgang : phan == PhanGiaDo.Ngang ? idDung : new List<long>();
            bc.DauVao(idPhan);
            conPhan = idPhan.Count > 0;
            if (idKhac.Count == 0) return;
            string tenKhac = phan == PhanGiaDo.Dung ? ten + " ngang / dốc" : ten + " đứng", phanKhac = phan == PhanGiaDo.Dung ? "Ngang" : "Đứng";
            if (caView) bc.GhiThongTin(idKhac.Count + " " + tenKhac + " — thuộc phần " + phanKhac + ", lần này không đặt");
            else
            {
                bc.DauVao(idKhac);
                bc.KhongLam(idKhac.Count + " " + tenKhac, "Thuộc phần " + phanKhac + " — bấm " + phanKhac + " rồi Chạy", idKhac);
            }
        }

        /// <summary>Ê ke V2: bật đúng một cờ Xien_R (bộ cột + thanh xiên) — <paramref name="r"/> thuộc <see cref="LuatEkeTuong.CacTamXien"/>.</summary>
        static void GhiXien(FamilyInstance fi, double r, HashSet<string> thieu)
        {
            foreach (var bo in LuatEkeTuong.CacTamXien) GhiSo(fi, "Xien_" + bo, Math.Abs(bo - r) < 0.5 ? 1 : 0, thieu);
        }

        static void GhiThamSo(FamilyInstance fi, GiaDat g, BoiDat boi)
        {
            var thieu = boi.ThieuTs;
            if (g.Eke)
            {
                // ê ke tường (family Eke_Tuong: X_tay, Y_truoc, Dai_tay, Dai_truoc là công thức): ô dọc tường × vuông góc tường + khoảng tâm → mặt tường
                GhiSo(fi, "Rong", g.KhungRongMm, thieu);
                GhiSo(fi, "Sau", g.KhungSauMm, thieu);
                GhiSo(fi, "Cach_tuong", g.EkeCachTuongMm, thieu);
                // ê ke V2 (mẫu anh): bộ cột + thanh xiên theo chiều dài tay = mặt tường → mép ngoài thanh trước (Cach_tuong + Sau / 2 + bề thép)
                if (fi.LookupParameter("Xien_0") != null)
                {
                    double rongThanh = (fi.Symbol.LookupParameter("Rong_thanh")?.AsDouble() ?? 40 * MM) / MM;
                    double tay = g.EkeCachTuongMm + g.KhungSauMm / 2 + rongThanh;
                    double r = g.EkeXienToiDaMm.HasValue ? LuatEkeTuong.TamXien(tay, g.EkeXienToiDaMm.Value) : LuatEkeTuong.TamXien(tay);
                    GhiXien(fi, r, thieu);
                }
                GhiChu(fi, "XMEP_He", g.He, thieu);
                GhiChu(fi, "XMEP_Ong", g.Ong, thieu);
                VaoWorkset(fi, g, boi);
                return;
            }
            if (g.Khung)
            {
                // khung V ống đứng (family Khung_Dung: Chieu_dai_thanh = Rong + 2·Le, X_ty, Y_thanh là công thức): ô khung, phần thò, bu lông nở ở giữa
                // phần thò (đúng chỗ lệnh đã dò mặt sàn), thép V lật (cánh áp sàn)
                GhiSo(fi, "Rong", g.KhungRongMm, thieu);
                GhiSo(fi, "Sau", g.KhungSauMm, thieu);
                GhiSo(fi, "Le", g.KhungLeMm > 0 ? g.KhungLeMm : LeKhungMm, thieu);
                GhiSo(fi, "Ty_cach_dau", BuLongCachDauMm, thieu);
                GhiSo(fi, "Lat_thanh", 1, thieu);
                GhiChu(fi, "XMEP_He", g.He, thieu);
                GhiChu(fi, "XMEP_Ong", g.Ong, thieu);
                VaoWorkset(fi, g, boi);
                return;
            }
            GhiSo(fi, "Chieu_dai_ty", g.TyMm, thieu);
            GhiSo(fi, "DK_ty", g.DkTyMm, thieu);
            if (g.Tron) GhiSo(fi, "Duong_kinh", g.DuongKinhMm, thieu);
            else
            {
                GhiSo(fi, "Chieu_dai_thanh", g.ThanhMm, thieu);
                GhiSo(fi, "Ty_cach_dau", g.TyCachDauMm, thieu);
            }
            GhiChu(fi, "XMEP_He", g.He, thieu);
            GhiChu(fi, "XMEP_Ong", g.Ong, thieu);
            // giá dưới của cặp 2 lớp: ty bắt vào thanh trên, không khoan bê tông → tắt tắc kê
            if (g.CoTacKe.HasValue) GhiSo(fi, "Co_tac_ke", g.CoTacKe.Value ? 1 : 0, thieu);
            VaoWorkset(fi, g, boi);
        }

        /// <summary>
        /// Dự án chia workset: giá vào WORKSET của ống được đỡ (mô hình chia workset theo hệ — tắt workset hệ là giá tắt theo). Tham số chỉ đọc
        /// (phần tử trong nhóm…) → giữ workset đang mở; Revit từ chối → đếm, báo Cần kiểm chung (giá vẫn đặt).
        /// </summary>
        static void VaoWorkset(FamilyInstance fi, GiaDat g, BoiDat boi)
        {
            if (g.Ws == null || g.Ws == WorksetId.InvalidWorksetId || !fi.Document.IsWorkshared) return;
            var p = fi.get_Parameter(BuiltInParameter.ELEM_PARTITION_PARAM);
            if (p == null || p.IsReadOnly || p.StorageType != StorageType.Integer || p.AsInteger() == g.Ws.IntegerValue) return;
            bool duoc;
            try { duoc = p.Set(g.Ws.IntegerValue); }
            catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.InvalidOperationException || ex is Autodesk.Revit.Exceptions.ArgumentException)
            {
                // workset của ống không mở được để ghi (người khác giữ / workset chỉ đọc): giá vẫn đặt, ở workset đang mở — báo dòng chung
                NhatKy.Loi("Đặt giá: đưa giá vào workset " + g.Ws.IntegerValue, ex);
                duoc = false;
            }
            if (!duoc) boi.NgoaiWorkset.Add(Compat.Id(fi.Id));
        }

        static void GhiSo(FamilyInstance fi, string ten, double mm, HashSet<string> thieu)
        {
            var p = fi.LookupParameter(ten);
            if (p == null || p.IsReadOnly) { thieu.Add(ten); return; }
            switch (p.StorageType)
            {
                case StorageType.Double: p.Set(mm * MM); break;
                case StorageType.Integer: p.Set((int)Math.Round(mm)); break;
                case StorageType.String: p.Set("M" + Math.Round(mm)); break;
                default: thieu.Add(ten); break;
            }
        }

        static void GhiChu(FamilyInstance fi, string ten, string giaTri, HashSet<string> thieu)
        {
            var p = LienKet(fi, ten == TenXmepHe);
            if (p == null || p.IsReadOnly || p.StorageType != StorageType.String) { thieu.Add(ten); return; }
            p.Set(giaTri ?? "");
        }

        static double BaoOnMm(Document doc, IEnumerable<ElementId> ids)
        {
            double m = 0;
            foreach (var id in ids)
                foreach (var iid in InsulationLiningBase.GetInsulationIds(doc, id))
                    if (doc.GetElement(iid) is DuctInsulation di) m = Math.Max(m, di.Thickness / MM);
            return m;
        }

        static ConnectorProfileType Hinh(Duct d)
        {
            foreach (Connector k in d.ConnectorManager.Connectors) return k.Shape;
            return ConnectorProfileType.Invalid;
        }

        static Family TimHo(Document doc, string ten)
            => new FilteredElementCollector(doc).OfClass(typeof(Family)).Cast<Family>().FirstOrDefault(f => f.Name == ten);

        static string Gon(string gia) => gia == null ? "" : gia.Replace("XMEP_GD_", "").Replace("_", " ");

        /// <summary>
        /// Bảng giá của dự án: cấp dự án → cấp người dùng → mặc định XMEP. KHÔNG dùng CaiDat.Doc (không có tệp thì nó trả bảng RỖNG, không phải mặc định).
        /// Tệp hỏng: <paramref name="loi"/> = lý do, dùng cấp kế tiếp. Bảng đọc được mà không còn dòng nào (tệp sửa tay) → mặc định.
        /// </summary>
        internal static BangGiaDo DocBang(Document doc, out string loi) => DocBang(doc, VungGiaDo.OngGio, out loi);

        /// <summary>Bảng của <paramref name="vung"/>: cấp dự án → người dùng → mặc định của vùng (khoá riêng mỗi vùng — <see cref="KhoaCua"/>).</summary>
        internal static BangGiaDo DocBang(Document doc, VungGiaDo vung, out string loi)
        {
            loi = null;
            foreach (var duAn in new[] { true, false })
            {
                var b = CaiDat.DocCap<BangGiaDo>(KhoaCua(vung), doc, duAn, out _, out var l);
                if (l != null) loi = loi == null ? l : loi + "; " + l;
                if (b == null) continue;
                b.Dong = (b.Dong ?? new List<DongGiaDo>()).Where(d => d != null).ToList();
                if (b.Dong.Count == 0) continue;
                // anh 23/11 "vật liệu bỏ": loại còn dòng theo vật liệu (bảng lưu bản 22/11) → thay cả loại bằng mặc định mới (cấp nước = bộ PP-R…), báo
                var daThay = b.BoDongVatLieu(MacDinhCua(vung));
                if (daThay.Count > 0)
                {
                    var bao = "Bảng cũ có dòng theo vật liệu — đã thay " + string.Join(", ", daThay.Select(NhomHe.Ten)) + " bằng bảng mặc định mới, anh xem lại cột Khoảng";
                    loi = loi == null ? bao : loi + "; " + bao;
                }
                // bảng lưu trước khi có dòng "Ống đứng" (đời 0): thêm dòng khung V mặc định của vùng MỘT lần, không đụng dòng anh đã sửa
                b.BoSungLoai(MacDinhCua(vung));
                return b;
            }
            return MacDinhCua(vung);
        }

        /// <summary>"Family : Type" cho ô chọn giá vùng ống gió (bộ thử gọi thẳng) — xem overload theo vùng.</summary>
        internal static List<string> DanhSachGia(Document doc, IList<string> thieuXMEP) => DanhSachGia(doc, VungGiaDo.OngGio, thieuXMEP);

        /// <summary>
        /// "Family : Type" cho ô chọn giá của <paramref name="vung"/>: mọi type phụ kiện của hệ (ống gió: Duct Accessories; ống nước: Pipe Accessories —
        /// anh 22/11: giá là phụ kiện của hệ; máng: không liệt kê phụ kiện máng — cút / tê máng không phải giá) + family giá X-MEP CỦA NHÓM vùng + family
        /// giá HT_GD_* của v1 (Generic Models, mọi vùng) — trừ ty ren lồng trong family giá + type mặc định của family X-MEP vùng sẽ nạp khi chạy.
        /// </summary>
        internal static List<string> DanhSachGia(Document doc, VungGiaDo vung, IList<string> thieuXMEP)
        {
            var ds = new List<string>();
            long nhom = (long)NhomGia(vung);
            foreach (var s in new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>())
            {
                var ho = s.FamilyName ?? "";
                bool v1 = ho.StartsWith("HT_GD_", StringComparison.Ordinal), xmep = ho.StartsWith("XMEP_GD_", StringComparison.Ordinal);
                if ((v1 || xmep) && ho.IndexOf("Ty_Ren", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                bool cungNhom = s.Category != null && Compat.Id(s.Category.Id) == nhom;
                if (v1 || (cungNhom && (xmep || vung != VungGiaDo.MangCap))) ds.Add(ho + " : " + s.Name);
            }
            foreach (var d in MacDinhCua(vung).Dong)
                if ((thieuXMEP ?? new string[0]).Any(h => d.Gia.StartsWith(h + " : ", StringComparison.Ordinal)) && !ds.Contains(d.Gia)) ds.Add(d.Gia);
            return ds;
        }

        /// <summary>"Family : Type" → FamilySymbol (nhớ trong một lần chạy). Type ghi trong bảng phải KHỚP TÊN — lệch thì null (không chọn ngầm type đầu).</summary>
        static Func<string, FamilySymbol> TimType(Document doc)
        {
            var symTheoTen = new Dictionary<string, FamilySymbol>();
            return gia =>
            {
                if (symTheoTen.TryGetValue(gia, out var s)) return s;
                var p = gia.Split(new[] { " : " }, StringSplitOptions.None);
                s = new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>()
                    .Where(x => x.FamilyName == p[0].Trim()).OrderBy(x => p.Length > 1 && x.Name == p[1].Trim() ? 0 : 1).FirstOrDefault();
                if (s != null && p.Length > 1 && s.Name != p[1].Trim()) s = null;
                symTheoTen[gia] = s;
                return s;
            };
        }

        /// <summary>
        /// Vùng cấm (mm dọc trục từ <paramref name="dau"/> theo <paramref name="ngangH"/>) chỗ trục tuyến XUYÊN TƯỜNG (soát 23/11 #6: giá rơi đúng tim
        /// tường — thanh / đai và ty nằm trong tường, không né, không báo). Tường dự án + link (<see cref="TuongTrongHop"/>, đã bỏ tường phá dỡ /
        /// phương án phụ) có cao độ chạm dải giá (đáy tường ≤ đỉnh ống <paramref name="zDinhFt"/>, đỉnh tường ≥ gốc giá <paramref name="zGocFt"/> − 60
        /// — tường thấp dưới đáy ống / tường tầng trên bỏ), tim tường cắt trục (đầu đoạn tường kéo thêm dày / 2 + nửa thanh + bề thép: thanh chạm đầu
        /// tường ngay cạnh ống cũng tính) → Core <see cref="RaiGiaDo.VungTuong"/> (nửa thanh / đai <paramref name="nuaThanhMm"/>, bề thép
        /// <paramref name="beThanhMm"/>, lề 30). Ống chạy dọc tường (lệch &lt; 10°): chưa xét — dễ báo thừa với ống đi sát tường hành lang.
        /// </summary>
        static List<VungCam> VungCatTuong(LuoiDoan<DoanTuong> tuong, XYZ dau, XYZ ngangH, double daiMm, double zGocFt, double zDinhFt, double nuaThanhMm, double beThanhMm)
        {
            var kq = new List<VungCam>();
            if (tuong == null || tuong.SoDoan == 0 || !(daiMm > 0)) return kq;
            double zGoc = zGocFt / MM, zDinh = zDinhFt / MM;
            var a0 = new Diem2(dau.X / MM, dau.Y / MM);
            var u = new Diem2(ngangH.X, ngangH.Y).DonVi();
            var daXet = new HashSet<string>(StringComparer.Ordinal);
            int n = Math.Max(1, (int)Math.Ceiling(daiMm / 1000));
            for (int i = 0; i <= n; i++)
                foreach (var kv in tuong.UngVien(a0 + u * (daiMm * i / n), 1000 + nuaThanhMm))
                {
                    var t = kv.Value;
                    var w = kv.Key;
                    if (!daXet.Add(t.LinkId + "|" + t.Id + "|" + w.A.X + "|" + w.A.Y + "|" + w.B.X + "|" + w.B.Y)) continue;
                    if (t.ZDuoiMm > zDinh || t.ZTrenMm < zGoc - 60) continue;
                    double dai = w.DoDai;
                    if (dai < 1e-6) continue;
                    var wu = (w.B - w.A) * (1 / dai);
                    double sin = u.Cross(wu), cos = u.Dot(wu);
                    if (Math.Abs(sin) < RaiGiaDo.SinXuyenTuongMin) continue;
                    // giao trục (a0 + s·u) với tim tường (A + t·wu)
                    var d0 = w.A - a0;
                    double s = d0.Cross(wu) / sin, tw = d0.Cross(u) / sin, keo = t.DayMm / 2 + nuaThanhMm + beThanhMm;
                    if (tw < -keo || tw > dai + keo) continue;
                    var vc = RaiGiaDo.VungTuong(s, t.DayMm, sin, cos, nuaThanhMm, beThanhMm, 30);
                    if (vc != null && vc.DenMm > 0 && vc.TuMm < daiMm) kq.Add(vc);
                }
            return kq;
        }

        /// <summary>Bề cánh thép thanh / đai giá (mm, dọc trục ống): tham số type Rong_thanh → số sau "V" trong tên type (V40x4 → 40) → 50.</summary>
        static double BeThepMm(FamilySymbol s)
        {
            var p = s?.LookupParameter("Rong_thanh");
            if (p != null && p.StorageType == StorageType.Double && p.AsDouble() > 0) return p.AsDouble() / MM;
            var m = System.Text.RegularExpressions.Regex.Match(s?.Name ?? "", @"[Vv]\s*(\d+)");
            return m.Success && double.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var v) && v > 0 ? v : 50;
        }

        /// <summary>
        /// Chỉ mục TƯỜNG có hộp bao chạm hộp vùng làm việc (dự án + link đã nạp, cả link lồng) — vùng cấm chỗ ống xuyên tường (soát 23/11 #6). Như
        /// <see cref="HinhHocMoHinh.Tuong"/> (đường định vị ± dày / 2, cao theo hộp bao; bỏ tường phá dỡ / phương án phụ) nhưng CHỈ đọc tường trong hộp
        /// (lọc hộp bao của Revit — toà nhiều nghìn tường không quét hết mỗi lần chạy, không phụ thuộc chỉ mục cũ). mm, toạ độ dự án.
        /// </summary>
        static LuoiDoan<DoanTuong> TuongTrongHop(Document doc, XYZ mn, XYZ mx, out int soTuong)
        {
            var luoi = new LuoiDoan<DoanTuong>(2000);
            soTuong = ThemTuongHop(doc, Transform.Identity, 0, mn, mx, luoi, 0);
            return luoi;
        }

        static int ThemTuongHop(Document d, Transform T, long linkId, XYZ mn, XYZ mx, LuoiDoan<DoanTuong> luoi, int cap)
        {
            int n = 0;
            var hop = HopQua(T.Inverse, mn, mx);
            foreach (var w in new FilteredElementCollector(d).OfClass(typeof(Wall)).WherePasses(new BoundingBoxIntersectsFilter(new Outline(hop.Item1, hop.Item2))).Cast<Wall>())
            {
                if (w.DemolishedPhaseId != ElementId.InvalidElementId) continue;
                var phuongAn = w.DesignOption;
                if (phuongAn != null && !phuongAn.IsPrimary) continue;
                if (!(w.Location is LocationCurve lc) || lc.Curve == null) continue;
                var bb = w.get_BoundingBox(null);
                if (bb == null) continue;
                double day;
                try { day = w.Width; }
                catch (Autodesk.Revit.Exceptions.InvalidOperationException) { day = 0; }   // một số tường kính
                double z0 = T.OfPoint(bb.Min).Z / MM, z1 = T.OfPoint(bb.Max).Z / MM;
                var tt = new DoanTuong { Id = Compat.Id(w.Id), LinkId = linkId, DayMm = day / MM, ZDuoiMm = Math.Min(z0, z1), ZTrenMm = Math.Max(z0, z1) };
                var diem = lc.Curve is Line ? new List<XYZ> { lc.Curve.GetEndPoint(0), lc.Curve.GetEndPoint(1) } : lc.Curve.Tessellate().ToList();
                for (int i = 1; i < diem.Count; i++)
                {
                    XYZ a = T.OfPoint(diem[i - 1]), b = T.OfPoint(diem[i]);
                    luoi.Them(new Doan2(new Diem2(a.X / MM, a.Y / MM), new Diem2(b.X / MM, b.Y / MM)), tt, tt.DayMm / 2);
                }
                n++;
            }
            if (cap < 2)
                foreach (var li in new FilteredElementCollector(d).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>().ToList())
                {
                    if (cap == 0 && (d.GetElement(li.GetTypeId()) as RevitLinkType)?.IsNestedLink == true) continue;
                    var ld = li.GetLinkDocument();
                    if (ld == null) continue;   // link chưa nạp: kho kết cấu đã báo
                    n += ThemTuongHop(ld, T.Multiply(li.GetTotalTransform()), cap == 0 ? Compat.Id(li.Id) : linkId, mn, mx, luoi, cap + 1);
                }
            return n;
        }

        /// <summary>Hộp bao (min, max) của hộp <paramref name="mn"/>–<paramref name="mx"/> sau phép đổi <paramref name="T"/> (8 góc — link xoay vẫn đúng).</summary>
        static Tuple<XYZ, XYZ> HopQua(Transform T, XYZ mn, XYZ mx)
        {
            double x0 = double.MaxValue, y0 = double.MaxValue, z0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue, z1 = double.MinValue;
            foreach (var x in new[] { mn.X, mx.X })
                foreach (var y in new[] { mn.Y, mx.Y })
                    foreach (var z in new[] { mn.Z, mx.Z })
                    {
                        var q = T.OfPoint(new XYZ(x, y, z));
                        x0 = Math.Min(x0, q.X); y0 = Math.Min(y0, q.Y); z0 = Math.Min(z0, q.Z);
                        x1 = Math.Max(x1, q.X); y1 = Math.Max(y1, q.Y); z1 = Math.Max(z1, q.Z);
                    }
            return Tuple.Create(new XYZ(x0, y0, z0), new XYZ(x1, y1, z1));
        }

        /// <summary>
        /// Kho kết cấu (mặt dưới sàn / dầm / mái, cả link) + chỉ mục MỌI ống / máng (cả file link) trong hộp bao các đoạn <paramref name="ids"/> (±0,3 m,
        /// nới lên ty dài nhất) + chỉ mục tường trong cùng hộp (<see cref="TuongTrongHop"/>) — chung cho mọi vùng.
        /// </summary>
        static void DocKetCau(NguCanh nc, IEnumerable<ElementId> ids, BangGiaDo bang, out KhoKetCau kho, out ChiMucOng ongKhac, out LuoiDoan<DoanTuong> tuong)
            => DocKetCau(nc, ids, bang, out kho, out ongKhac, out tuong, true);

        static void DocKetCau(NguCanh nc, IEnumerable<ElementId> ids, BangGiaDo bang, out KhoKetCau kho, out ChiMucOng ongKhac)
            => DocKetCau(nc, ids, bang, out kho, out ongKhac, out _, false);

        static void DocKetCau(NguCanh nc, IEnumerable<ElementId> ids, BangGiaDo bang, out KhoKetCau kho, out ChiMucOng ongKhac, out LuoiDoan<DoanTuong> tuong, bool docTuong)
        {
            tuong = null;
            var doc = nc.Doc;
            XYZ mn = null, mx = null;
            foreach (var oid in ids)
            {
                var bb = doc.GetElement(oid)?.get_BoundingBox(null);
                if (bb == null) continue;
                mn = mn == null ? bb.Min : new XYZ(Math.Min(mn.X, bb.Min.X), Math.Min(mn.Y, bb.Min.Y), Math.Min(mn.Z, bb.Min.Z));
                mx = mx == null ? bb.Max : new XYZ(Math.Max(mx.X, bb.Max.X), Math.Max(mx.Y, bb.Max.Y), Math.Max(mx.Z, bb.Max.Z));
            }
            kho = null;
            ongKhac = null;
            if (mn != null)
            {
                var vMin = mn - new XYZ(1, 1, 1);
                var vMax = mx + new XYZ(1, 1, bang.TyMaxMm * MM);
                if (!KhongDoTyThu) kho = KhoKetCau.Dung(doc, vMin, vMax);
                ongKhac = ChiMucOng.Dung(doc, vMin, vMax);
                if (ongKhac.SoOngLink > 0) nc.DoGio.Ghi("ống / máng link", ongKhac.SoOngLink);
                if (docTuong && !KhongDoTyThu)
                {
                    var dh = Stopwatch.StartNew();
                    tuong = TuongTrongHop(doc, vMin, vMax, out var soTuong);
                    nc.DoGio.Ghi("tường (giá né)", soTuong + " / " + dh.ElapsedMilliseconds + " ms");
                }
            }
            if (kho != null)
            {
                nc.DoGio.Ghi("kết cấu", kho.SoPhanTu);
                nc.DoGio.Ghi("link", kho.SoLink);
                nc.DoGio.Ghi("tam giác", kho.SoTamGiac);
                if (kho.SoMesh > 0) nc.DoGio.Ghi("mesh", kho.SoMesh);
                nc.DoGio.Ghi("dọn ms", kho.MsDon);
                if (kho.CanhBao.Count > 0) nc.BaoCao.CanKiem("Đo ty", string.Join("; ", kho.CanhBao.Take(5)) + (kho.CanhBao.Count > 5 ? "; …" : ""));
            }
        }

        /// <summary>Giá đã có: vị trí + ống được đỡ (XMEP_Ong, chỉ UniqueId còn trong dự án; rỗng = không rõ — giá v1 / family riêng không ghi / ống đã xoá).</summary>
        sealed class GiaCo
        {
            public XYZ P;
            public HashSet<string> Ong;
        }

        /// <summary>
        /// Giá đã có: XMEP_GD_* + HT_GD_* (v1) mọi nhóm giá các hệ + mọi instance có tham số shared XMEP_Ong (family X-MEP bị đổi tên) + mọi instance của
        /// FAMILY GIÁ RIÊNG trong bảng (bảng đang chạy + 3 bảng đã lưu của dự án; ô giá cho gõ cả family nhóm khác — không lọc nhóm). Soát 23/11 #4:
        /// trước chỉ nhận tiền tố X-MEP / v1 → bảng dùng family công ty thì chạy lại đặt chồng toàn bộ. Không bỏ hẳn lọc tên (van gió / VCD cũng là
        /// phụ kiện ống — sẽ bị coi là giá). Kèm XMEP_Ong để khớp giá theo ống.
        /// </summary>
        static List<GiaCo> GiaDaCoOng(Document doc, BangGiaDo bang)
        {
            var kq = new List<GiaCo>();
            var daLay = new HashSet<long>();
            var rong = new HashSet<string>(StringComparer.Ordinal);
            void Them(FamilyInstance fi)
            {
                if (!(fi.Location is LocationPoint lp) || !daLay.Add(Compat.Id(fi.Id))) return;
                var ong = rong;
                var chu = LienKet(fi, false)?.AsString();
                if (!string.IsNullOrEmpty(chu))
                {
                    ong = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var u in chu.Split(';'))
                    {
                        var t = u.Trim();
                        if (t.Length > 0 && doc.GetElement(t) != null) ong.Add(t);
                    }
                }
                kq.Add(new GiaCo { P = lp.Point, Ong = ong });
            }
            var nhomGia = new ElementMulticategoryFilter(new List<BuiltInCategory>
            {
                BuiltInCategory.OST_DuctAccessory, BuiltInCategory.OST_PipeAccessory, BuiltInCategory.OST_CableTrayFitting, BuiltInCategory.OST_GenericModel,
            });
            foreach (var fi in new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)).WherePasses(nhomGia).Cast<FamilyInstance>())
            {
                var fn = fi.Symbol?.FamilyName ?? "";
                if (fn.StartsWith("XMEP_GD_", StringComparison.Ordinal) || fn.StartsWith("HT_GD_", StringComparison.Ordinal)
                    || !string.IsNullOrEmpty(fi.get_Parameter(GuidXmepOng)?.AsString()))
                    Them(fi);
            }
            // family giá RIÊNG trong bảng (vd "MEP_Hanger : V40") — lọc theo type (nhanh trên dự án lớn), mọi nhóm
            var hoBang = HoGiaRieng(doc, bang);
            if (hoBang.Count > 0)
                foreach (var f in new FilteredElementCollector(doc).OfClass(typeof(Family)).Cast<Family>().Where(f => hoBang.Contains(f.Name)).ToList())
                    foreach (var sid in f.GetFamilySymbolIds())
                        foreach (var fi in new FilteredElementCollector(doc).WherePasses(new FamilyInstanceFilter(doc, sid)).Cast<FamilyInstance>())
                            Them(fi);
            return kq;
        }

        /// <summary>Tên family (trước " : ") của mọi dòng giá trong bảng đang chạy + 3 bảng đã lưu của dự án — trừ family XMEP_GD_ / HT_GD_ (đã nhận theo tiền tố).</summary>
        static HashSet<string> HoGiaRieng(Document doc, BangGiaDo bang)
        {
            var ho = new HashSet<string>(StringComparer.Ordinal);
            var cacBang = CacVung.Select(v => DocBang(doc, v, out _)).ToList();
            if (bang != null) cacBang.Add(bang);
            foreach (var b in cacBang)
                foreach (var d in b?.Dong ?? new List<DongGiaDo>())
                {
                    var ten = (d?.Gia ?? "").Split(new[] { " : " }, StringSplitOptions.None)[0].Trim();
                    if (ten.Length == 0 || ten.StartsWith("XMEP_GD_", StringComparison.Ordinal) || ten.StartsWith("HT_GD_", StringComparison.Ordinal)) continue;
                    ho.Add(ten);
                }
            return ho;
        }

        /// <summary>
        /// Ê ke X-MEP đã đặt trong dự án: (gốc = tâm ống ở mặt tay, chân cột dưới mặt tay — ft) theo bộ xiên đang bật (Xien_R; bản chưa có bộ xiên →
        /// cột ngắn 150) + thép dày 6 (lớn nhất). Chỉ duyệt instance của các family XMEP_GD_Eke_Tuong_* (lọc theo type — nhanh trên dự án lớn).
        /// </summary>
        static List<Tuple<XYZ, double>> EkeDaCo(Document doc)
        {
            var kq = new List<Tuple<XYZ, double>>();
            foreach (var f in new FilteredElementCollector(doc).OfClass(typeof(Family)).Cast<Family>().Where(f => f.Name.StartsWith("XMEP_GD_Eke_Tuong_", StringComparison.Ordinal)))
                foreach (var sid in f.GetFamilySymbolIds())
                    foreach (var fi in new FilteredElementCollector(doc).WherePasses(new FamilyInstanceFilter(doc, sid)).Cast<FamilyInstance>())
                    {
                        if (!(fi.Location is LocationPoint lp)) continue;
                        double r = LuatEkeTuong.CacTamXien.Where(x => fi.LookupParameter("Xien_" + x)?.AsInteger() == 1).DefaultIfEmpty(0).Max();
                        kq.Add(Tuple.Create(lp.Point, LuatEkeTuong.ChanCotMm(r, 6) * MM));
                    }
            return kq;
        }

        const string ThamSoPhienBan = "XMEP_Phien_ban";

        /// <summary>
        /// Family đã thử nạp lại trong phiên Revit này mà bản cài kèm VẪN cũ (chưa cài lại X-MEP): không nạp lại mỗi lần chạy (mỗi lần nạp lại = Revit
        /// dựng lại mọi giá đã đặt), chỉ báo. Khoá = tệp dự án | family.
        /// </summary>
        static readonly HashSet<string> _banCaiCu = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>Phiên bản (XMEP_Phien_ban, tham số type) của family trong dự án; 0 = family cũ chưa có tham số.</summary>
        internal static long PhienBan(Document doc, Family f)
        {
            foreach (var id in f.GetFamilySymbolIds())
            {
                var symbol = doc.GetElement(id) as FamilySymbol;
                var p = symbol?.LookupParameter(ThamSoPhienBan) ?? symbol?.LookupParameter("HT_Phien_ban");
                if (p == null || !p.HasValue) continue;
                switch (p.StorageType)
                {
                    case StorageType.Integer: return p.AsInteger();
                    case StorageType.Double: return (long)Math.Round(p.AsDouble());
                    case StorageType.String: return long.TryParse(p.AsString(), out var v) ? v : 0;
                }
            }
            return 0;
        }

        /// <summary>
        /// Nạp family X-MEP vùng cần (<paramref name="hoCan"/> — family bảng vùng có dùng): CHƯA có → nạp (đã báo "Sẽ nạp" ở hộp thoại); có mà CŨ
        /// (XMEP_Phien_ban &lt; <see cref="PhienBanFamily"/>) → nạp đè từ &lt;dll&gt;\Families với overwriteParameterValues = TRUE (XMEP_Phien_ban của TYPE mới
        /// lên — để false thì lần nào cũng nạp lại; tham số INSTANCE ty / thanh / đường kính Revit vẫn giữ — đo 22/11 15:33). Riêng XMEP_He / XMEP_Ong:
        /// bản cũ là tham số THƯỜNG, bản mới là SHARED cùng tên → Revit coi là tham số khác, giá cũ MẤT giá trị → đọc của mọi giá TRƯỚC khi nạp (theo
        /// Id), ghi lại vào tham số shared SAU khi nạp (ô trống bỏ qua) + 1 dòng "Cập nhật family … (N giá giữ hệ / ống)".
        /// Nạp lại mà family vẫn cũ (bản cài kèm cũ) → Cần kiểm "cài lại X-MEP", không thử lại trong phiên.
        /// </summary>
        static void NapFamily(NguCanh nc, IEnumerable<string> hoCan)
        {
            var doc = nc.Doc;
            var bc = nc.BaoCao;
            string khoaTep = (doc.PathName ?? "") + "|" + doc.Title + "|";
            var nap = new List<string>();
            var napLai = new List<string>();
            var cu = new List<string>();
            foreach (var h in hoCan.Distinct())
            {
                var f = TimHo(doc, h);
                if (f == null) nap.Add(h);
                else if (PhienBan(doc, f) < PhienBanFamily)
                {
                    if (_banCaiCu.Contains(khoaTep + h)) cu.Add(h);
                    else napLai.Add(h);
                }
            }
            var giu = new Dictionary<string, Tuple<int, List<long>>>();   // family nạp lại → (số giá giữ hệ / ống, giá chưa ghi lại được)
            if (nap.Count + napLai.Count > 0)
            {
                if (!nc.DangSua) nc.BatDauSua();
                var thuMuc = Path.Combine(Path.GetDirectoryName(typeof(DatGiaDo).Assembly.Location) ?? "", "Families");
                using (var t = new Transaction(doc, "Nạp family giá đỡ X-MEP"))
                {
                    t.Start();
                    foreach (var h in nap.Concat(napLai))
                    {
                        var duong = Path.Combine(thuMuc, h + ".rfa");
                        if (!File.Exists(duong)) { bc.CanKiem("Thiếu family " + h, "Không thấy " + duong + " — cài lại X-MEP"); continue; }
                        // nạp lại: đọc XMEP_He / XMEP_Ong mọi giá của family TRƯỚC khi nạp đè
                        var cuFam = napLai.Contains(h) ? TimHo(doc, h) : null;
                        var heOng = cuFam == null ? null : DocHeOng(doc, cuFam);
                        // ê ke đặt bằng bản chưa có bộ xiên (Xien_R): nạp đè xong family gán mặc định → chọn lại theo tay như lệnh (soát 22/11 23:30)
                        var chuaXien = cuFam != null && h.StartsWith("XMEP_GD_Eke_Tuong_", StringComparison.Ordinal)
                            ? cuFam.GetFamilySymbolIds().SelectMany(sid => new FilteredElementCollector(doc).WherePasses(new FamilyInstanceFilter(doc, sid)).ToElementIds())
                                .Where(id => (doc.GetElement(id) as FamilyInstance)?.LookupParameter("Xien_0") == null).ToList()
                            : new List<ElementId>();
                        // nạp lại mà Revit thấy family giống hệt thì trả false — kết quả nạp lại kiểm bằng phiên bản sau khi lưu
                        if (!doc.LoadFamily(duong, new NapDeFamily(), out Family _) && nap.Contains(h))
                            bc.CanKiem("Không nạp được " + h, "Revit từ chối nạp " + duong);
                        if (heOng != null && heOng.Count > 0)
                        {
                            var restored = GhiLaiHeOng(doc, heOng);
                            if (restored.Item1 != heOng.Count)
                                throw new InvalidOperationException("Không khôi phục đủ liên kết giá của " + h);
                            giu[h] = restored;
                        }
                        // chọn theo tay như lệnh nhưng CHƯA dò tường / sàn (cột mới dài hơn bản mã cũ) → Cần kiểm kèm Id để anh xem từng cái (soát 23:55)
                        var doiXien = new List<long>();
                        var thieuXien = new HashSet<string>();
                        foreach (var id in chuaXien)
                        {
                            if (!(doc.GetElement(id) is FamilyInstance fi) || fi.LookupParameter("Xien_0") == null) continue;
                            double ct = fi.LookupParameter("Cach_tuong")?.AsDouble() ?? 0, sau = fi.LookupParameter("Sau")?.AsDouble() ?? 0;
                            double rt = fi.Symbol.LookupParameter("Rong_thanh")?.AsDouble() ?? 40 * MM;
                            var th = new HashSet<string>();
                            GhiXien(fi, LuatEkeTuong.TamXien((ct + sau / 2 + rt) / MM), th);
                            if (th.Count == 0) doiXien.Add(Compat.Id(fi.Id));
                            else thieuXien.UnionWith(th);
                        }
                        if (doiXien.Count > 0)
                            bc.CanKiem(doiXien.Count + " ê ke cũ " + Gon(h), "Nạp lại family: đổi sang cột + thanh xiên theo tay, chưa dò tường / sàn — anh xem", null, doiXien);
                        if (thieuXien.Count > 0) bc.CanKiem("Ê ke cũ " + Gon(h), "Family thiếu tham số " + string.Join(", ", thieuXien) + " — chưa chọn bộ xiên");
                    }
                    t.Commit();
                }
            }
            var daNapLai = new List<string>();
            foreach (var h in napLai)
            {
                var f = TimHo(doc, h);
                if (f != null && PhienBan(doc, f) >= PhienBanFamily) daNapLai.Add(h);
                else
                {
                    _banCaiCu.Add(khoaTep + h);
                    cu.Add(h);
                }
            }
            foreach (var h in daNapLai)
            {
                giu.TryGetValue(h, out var g);
                bc.GhiThongTin("Cập nhật family " + h + " bản mới (" + (g?.Item1 ?? 0) + " giá giữ hệ / ống)");
                if (g != null && g.Item2.Count > 0) bc.CanKiem(g.Item2.Count + " giá " + Gon(h), "Nạp lại family: chưa ghi lại hệ / ống", null, g.Item2);
            }
            foreach (var h in cu) bc.CanKiem("Family " + h + " bản cũ", "Bản cài kèm X-MEP cũ hơn " + PhienBanFamily + " — cài lại X-MEP");
        }

        /// <summary>XMEP_He / XMEP_Ong (đọc theo TÊN — bản cũ là tham số thường) của mọi giá thuộc family <paramref name="f"/>, theo Id; giá không có cả hai thì bỏ.</summary>
        internal static Dictionary<ElementId, string[]> DocHeOng(Document doc, Family f)
        {
            var kq = new Dictionary<ElementId, string[]>();
            foreach (var sid in f.GetFamilySymbolIds())
                foreach (var fi in new FilteredElementCollector(doc).WherePasses(new FamilyInstanceFilter(doc, sid)).Cast<FamilyInstance>())
                {
                    string he = LienKet(fi, true)?.AsString(), ong = LienKet(fi, false)?.AsString();
                    if (!string.IsNullOrEmpty(he) || !string.IsNullOrEmpty(ong)) kq[fi.Id] = new[] { he, ong };
                }
            return kq;
        }

        /// <summary>
        /// Ghi lại XMEP_He / XMEP_Ong đã đọc vào tham số SHARED cùng tên (GUID <see cref="GuidXmepHe"/> / <see cref="GuidXmepOng"/>; family không shared thì theo tên)
        /// sau khi nạp đè; ô trống bỏ qua, đã đúng thì không ghi. Trả (số giá giữ đủ, Id giá chưa ghi lại được — tham số chỉ đọc / không có).
        /// </summary>
        static Tuple<int, List<long>> GhiLaiHeOng(Document doc, Dictionary<ElementId, string[]> heOng)
        {
            int du = 0;
            var hong = new List<long>();
            foreach (var kv in heOng)
            {
                if (!(doc.GetElement(kv.Key) is FamilyInstance fi)) continue;
                bool ok = true;
                for (int i = 0; i < 2; i++)
                {
                    var giaTri = kv.Value[i];
                    if (string.IsNullOrEmpty(giaTri)) continue;
                    var p = LienKet(fi, i == 0);
                    if (p == null || p.StorageType != StorageType.String) { ok = false; continue; }
                    if (p.AsString() == giaTri) continue;
                    if (p.IsReadOnly || !p.Set(giaTri)) ok = false;
                }
                if (ok) du++;
                else hong.Add(Compat.Id(fi.Id));
            }
            return Tuple.Create(du, hong);
        }

        /// <summary>
        /// Nạp đè family X-MEP: ghi đè hình family + giá trị tham số TYPE (XMEP_Phien_ban, thép hình… lấy theo bản cài — để false thì type trong dự án
        /// giữ số cũ, XMEP_Phien_ban không bao giờ lên bản mới, lần nào cũng nạp lại). Giá trị tham số INSTANCE (ty, thanh, đường kính, XMEP_He, XMEP_Ong
        /// đã ghi trên giá đã đặt) Revit luôn giữ khi nạp lại. Family lồng (ty ren): lấy bản trong family chủ.
        /// </summary>
        sealed class NapDeFamily : IFamilyLoadOptions
        {
            public bool OnFamilyFound(bool familyInUse, out bool overwriteParameterValues)
            {
                overwriteParameterValues = true;
                return true;
            }

            public bool OnSharedFamilyFound(Family sharedFamily, bool familyInUse, out FamilySource source, out bool overwriteParameterValues)
            {
                source = FamilySource.Family;
                overwriteParameterValues = true;
                return true;
            }
        }
    }
}
