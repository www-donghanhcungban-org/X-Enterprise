using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.UI;
using XMEP.Core.KetQua;
using XMEP.Core.Luat;
using XMEP.Revit.Khung;

namespace XMEP.Revit.Lenh
{
    /// <summary>Số dự kiến cho vùng Chia đốt của hộp thoại (chỉ đọc mô hình, chưa sửa gì) — chỉ số tuyến / mối, không chi tiết từng đốt.</summary>
    internal sealed class XemTruocChia
    {
        public int SoTuyen, SoMoi, SoGiu, SoBoQua;
        /// <summary>Không có gì để chia (vd chưa chọn ống) — câu ngắn.</summary>
        public string KhongCo;
    }

    /// <summary>Một tuyến ống thẳng: ống chữ nhật thẳng hàng, cùng cỡ, nối nhau qua mặt bích (union); thứ tự từ ĐẦU CHIA.</summary>
    internal sealed class TuyenOng
    {
        public readonly List<ElementId> Ong = new List<ElementId>();
        public readonly List<ElementId> Moi = new List<ElementId>();
        public XYZ Dau, Huong;
        public double DaiMm, RongMm, CaoMm;
        public double CanhLonMm => Math.Max(RongMm, CaoMm);
        /// <summary>Tên Duct Type chung của các ống trong tuyến (null nếu tuyến lẫn nhiều type) — chọn dòng bảng theo type anh đã đặt.</summary>
        public string TenType;
        public bool Dung, NoiDau0, NoiDau1;
        /// <summary>Phần tử đang cắm ở đầu 0 / đầu 1 lúc đọc tuyến (null = hở) — Chia đốt: đầu hở vì chính lệnh xoá tap ở đó thì không coi là rời đầu.</summary>
        public ElementId BenDau0, BenDau1;
        /// <summary>null = rõ đầu chia; có = câu Cần kiểm (không rõ phía máy dù 2 đầu đều nối mạng).</summary>
        public string CanKiemHuong;
        public readonly List<VungCam> Cam = new List<VungCam>();
        public readonly List<double> TapMm = new List<double>();
        public readonly List<ElementId> Tap = new List<ElementId>();
        public readonly List<int> NoiTap = new List<int>();
        /// <summary>Theo từng tap: family, nhánh thò ra ngoài mép mặt ống bao nhiêu mm (≤ 0 = gọn), nhánh tròn?</summary>
        public readonly List<string> HoTap = new List<string>();
        public readonly List<double> TapTranMm = new List<double>();
        public readonly List<bool> TapNhanhTron = new List<bool>();
        /// <summary>Nhánh là ống thẳng (nắn được đầu ống vào gọn mặt ống chủ).</summary>
        public readonly List<bool> TapNhanhThang = new List<bool>();
        public readonly List<double> MoiCoSanMm = new List<double>();
        public readonly List<double> DotCoSanMm = new List<double>();
        public readonly List<string> HoMoiCoSan = new List<string>();
        public ElementId DaiDien => Ong[0];
        public IEnumerable<ElementId> TatCa => Ong.Concat(Moi);
        /// <summary>Phần tử phải sửa được (central): ống + mặt bích + tap (tap có thể phải gắn lại khi cắt).</summary>
        public IEnumerable<ElementId> KhoaHet => TatCa.Concat(Tap);
    }

    /// <summary>
    /// Tap phải gắn lại khi cắt ống: MechanicalUtils.BreakCurve chỉ giữ tap trên phần ống GỐC (phía đầu 1 của ống); tap ở phần thành ống MỚI
    /// (phía đầu 0) thì Revit ném lỗi / báo "tap rời ống" (thử trên bản chép dự án thử 21/11 — đảo chiều ống trước khi cắt cũng không được).
    /// Cách làm: ghi lại tap (type, đầu nối nhánh, tham số, bảo ôn / lót, tag) → gỡ → cắt → dựng lại đúng type trên đốt chứa nó.
    /// </summary>
    internal sealed class TapGanLai
    {
        public ElementId Cu, Type, Nhanh, Pha;
        /// <summary>Tap hở nhánh: ống tạm nối vào miệng tap (để có đầu nhánh dựng lại) — xoá sau khi gắn lại.</summary>
        public ElementId Tam;
        public WorksetId Workset;
        public XYZ Diem, GocNhanh, ViTri;
        public bool Ghim;
        public string Ho;
        public readonly List<Tuple<BuiltInParameter, Guid?, string, StorageType, object>> ThamSo = new List<Tuple<BuiltInParameter, Guid?, string, StorageType, object>>();
        /// <summary>type, dày, true = lớp lót.</summary>
        public readonly List<Tuple<ElementId, double, bool>> BaoOn = new List<Tuple<ElementId, double, bool>>();
        public readonly List<Tuple<ElementId, ElementId, bool, TagOrientation, XYZ>> Tag = new List<Tuple<ElementId, ElementId, bool, TagOrientation, XYZ>>();
        /// <summary>Bộ thử: mọi tham số tap cũ (tên → chuỗi) để so với tap dựng lại.</summary>
        public Dictionary<string, string> ChuoiThamSo;
        /// <summary>Nhánh tap cũ tràn ra ngoài mép mặt ống chủ bao nhiêu mm (≤ 0 = nằm gọn) — đo lúc gỡ.</summary>
        public double TranMm;
        /// <summary>Dựng lại bằng family KHÁC (Revit không dựng được family cũ ở chỗ này): tên family mới + đầu nhánh dời bao nhiêu mm.</summary>
        public string HoThay;
        public double DichNhanhMm;
        /// <summary>Đã NẮN đầu ống nhánh vào gọn mặt ống chủ bao nhiêu mm (0 = không nắn).</summary>
        public double NanMm;
        /// <summary>
        /// Đã gọi NewTakeoffFitting cho CHÍNH tap này (lần làm này, hoặc lần làm trước trong cùng lượt, cùng nhánh + đốt chủ, đã thử mọi cách
        /// A/B/D dùng được mà hỏng — CachLyDo). Chưa thử mà hỏng thì KHÔNG được để tap đã xoá: cả tuyến hoàn tác (tap cũ còn nguyên).
        /// </summary>
        public bool DaThuDung;
    }

    /// <summary>Tap lệnh Chia đốt đã XOÁ vì Revit không cho giữ (anh 21/11 23:45: "cái nào lỗi thì xoá luôn… tôi thấy thiếu là biết kết nối lại").</summary>
    internal sealed class TapDaXoa
    {
        /// <summary>Id tap cũ (đã xoá).</summary>
        public long Cu;
        public string Ho;
        /// <summary>Nhóm lý do ngắn (vd "nhánh thò ngoài mặt ống") — gộp dòng trên bảng kết quả.</summary>
        public string LyDo;
        /// <summary>Phần tử nhánh còn lại (đang hở) — anh chọn để nối lại; null nếu tap hở nhánh sẵn.</summary>
        public ElementId Nhanh;
        /// <summary>Chỗ đầu nhánh hở (miệng tap cũ): tuyến nhánh bị chia sau đó thì đầu hở sang ống khác — báo cáo tìm lại theo điểm này.</summary>
        public XYZ Mieng;
    }

    /// <summary>
    /// CHIA ĐỐT ỐNG GIÓ (vùng 2 của hộp thoại — anh 21/11: một nút, trên đỉnh 2 vùng Đổi kiểu | Chia đốt).
    /// Chia theo TUYẾN (gom ống thẳng hàng nối qua mặt bích), không chia từng ống như v1. Dài đốt + mặt bích lấy từ bảng kiểu nối của dự án;
    /// "L nhỏ nhất" (mặc định 300) là ngưỡng dư: nhỏ hơn thì cộng đốt bên rồi chia đều. Luật chia ở XMEP.Core.Luat.ChiaDot (có test số).
    /// Đầu chia: ống đứng từ dưới lên; ống ngang từ PHÍA MÁY (đi từng lớp ra 2 phía — phía gặp ống to hơn trước là phía máy; hoà thì phía
    /// mạng lớn hơn; vẫn hoà thì máy của hệ). Mối có sẵn: đúng family + đúng luật → giữ; đúng chỗ, đúng kiểu nhưng khác family → chỉ đổi
    /// family; còn lại → dời / chèn thêm theo kế hoạch. Lưu theo lô nhỏ: một tuyến lỗi chỉ làm lại lô đó, tuyến lỗi hoàn tác riêng + báo.
    /// </summary>
    public sealed partial class DoiKieuOng
    {
        public const string TenChia = "Chia đốt ống gió";
        /// <summary>Đệm quanh miệng tap (mm) — mối nối không đặt trong vùng này (mặc định, chờ anh chốt).</summary>
        const double DemTapMm = 40;
        const double KheNgoaiThanTapMm = 2;
        /// <summary>Số tuyến mỗi lần lưu: tuyến lỗi chỉ làm lại lô của nó (21/11 cả view 413 tuyến một lô: 32 lần lưu hỏng, 175 s).</summary>
        const int TuyenMoiLo = 10;
        /// <summary>Tuyến không tap: Revit hầu như không từ chối lưu → lô lớn, ít lần lưu (mỗi lần lưu ~0,3 s).</summary>
        const int LoKhongTap = 25;
        /// <summary>
        /// Tuyến có tap: Revit có thể từ chối (tap rời) → lô vừa, hỏng thì chỉ làm lại vài tuyến. 21/11 23:05: tap tràn mép đã gỡ / báo trước,
        /// cả view dự án thử chỉ còn 1 lần bị từ chối → lô 4 → 8 (bớt ~7 lần lưu, mỗi lần ~0,25 s).
        /// </summary>
        const int LoCoTap = 8;
        /// <summary>Một tuyến chia ≈ 7 lần một lần đổi type (đo TẦNG 6 thử 21/11: 160 ms / tuyến, 23 ms / phần tử đổi kiểu) — trọng số vòng tiến trình.</summary>
        const int HeSoChia = 7;

        sealed class KeHoachTuyen
        {
            public TuyenOng T;
            public DongKieuOng Dong;
            public FamilySymbol Bich;
            public KetQuaChia Kq;
            public string BoQua;
            public Muc MucBoQua;
            /// <summary>Mối có sẵn đúng family + đúng luật → giữ nguyên.</summary>
            public bool Giu;
            /// <summary>Mối có sẵn đúng chỗ, đúng kiểu nhưng khác family bích → chỉ đổi family, không dời.</summary>
            public bool ChiDoiHo;
            public double LechMm;
            /// <summary>Ống + mặt bích + tap gắn lại mới tạo (lần làm cuối cùng — GiaoDich có thể làm lại lô).</summary>
            public readonly List<ElementId> Moi = new List<ElementId>();
            /// <summary>Tap đã gắn lại: id cũ → id mới.</summary>
            public readonly Dictionary<ElementId, ElementId> TapMoi = new Dictionary<ElementId, ElementId>();
            /// <summary>Mối cũ phải BỎ (chỉ số theo thứ tự mối của tuyến) — tuyến nhiều mối hơn kế hoạch: gộp 2 ống hai bên thành một.</summary>
            public readonly List<int> BoMoi = new List<int>();
            /// <summary>Số mối cũ đã gộp ở lần làm cuối (báo cáo).</summary>
            public int DaGop;
            /// <summary>Lần làm cuối có dùng cách cắt giữ đầu 0 (chép ống, co ống gốc).</summary>
            public bool DaCatGiuDau0;
            /// <summary>Lượt 2: chỉ cắt thường (BreakCurve) + gắn lại tap — tuyến mà cắt giữ đầu 0 làm Revit từ chối lưu (tap rời).</summary>
            public bool ChiCatThuong;
            /// <summary>Tap đã ĐỔI family ở lần làm cuối: family cũ, family mới, đầu nhánh dời (mm), id tap mới — báo trên bảng kết quả.</summary>
            public readonly List<Tuple<string, string, double, ElementId>> TapThay = new List<Tuple<string, string, double, ElementId>>();
            /// <summary>Nhánh đã NẮN vào gọn mặt ống ở lần làm cuối: family tap, mm, id ống nhánh, id tap mới — báo Cần kiểm.</summary>
            public readonly List<Tuple<string, double, ElementId, ElementId>> TapNan = new List<Tuple<string, double, ElementId, ElementId>>();
            /// <summary>
            /// Tap phải XOÁ ngay từ đầu (id tap cũ → nhóm lý do) — anh 21/11 23:45: "cái nào lỗi thì xoá luôn đi để tôi thấy thiếu là biết kết nối
            /// lại": tuyến 1 ống có tap nhánh thò quá mức nắn được (Revit không cho cắt dù đổi tap).
            /// </summary>
            public readonly Dictionary<long, string> TapXoa = new Dictionary<long, string>();
            /// <summary>Tap ĐÃ XOÁ ở lần làm cuối (nhánh đang hở) — báo Cần kiểm "anh nối lại".</summary>
            public readonly List<TapDaXoa> DaXoa = new List<TapDaXoa>();
            /// <summary>Ống nhánh của tap đã gắn lại ở lần làm cuối → id tap cũ: Revit từ chối lưu nêu ống nhánh (tap rời) vẫn biết đúng tap nào.</summary>
            public readonly Dictionary<long, long> NhanhTap = new Dictionary<long, long>();
            /// <summary>
            /// Lần làm cuối đã qua KiemSau, đang chờ lưu: chỉ tuyến này mới được dùng TapMoi / NhanhTap / DaXoa để quy câu Revit từ chối về tap.
            /// Lần làm bị hoàn tác (lỗi riêng / kiểm sau hỏng / lô bị từ chối rồi bỏ tuyến) giữ id cũ — Revit có thể dùng lại id đó cho phần tử khác.
            /// </summary>
            public bool DangCho;
            public bool CanLam => BoQua == null && !Giu && Kq != null && (ChiDoiHo || Kq.SoMoi > 0 || T.Moi.Count > 0);
            public int SoMoiDich => ChiDoiHo ? T.Moi.Count : Kq.SoMoi;
        }

        // ================= lệnh =================

        static void ChiaDotChinh(NguCanh nc, TuyChonDoiKieu tc)
        {
            var doc = nc.Doc;
            var bc = nc.BaoCao;
            // chỉ ỐNG THẲNG (anh 21/11: "chia ống thôi … tính ống thẳng mà chia") — cút / côn / tap không đụng, không báo; phụ kiện lẫn trong vùng chọn bỏ qua.
            // KHÔNG đổi type ống, KHÔNG xét type (anh 21/11: "lệnh chia không cần quan tâm type"; 21:45 "chia theo kích thước tôi đặt trên,
            // bỏ qua tất cả"): dòng bảng (mặt bích + dài đốt) chọn theo cạnh lớn, xem LapKeHoach
            var pv = GomPhamVi(nc, tc, false, (tc.DuODau ? " · dư ở đầu" : " · dư ở cuối") + " · L nhỏ nhất " + Math.Round(LNhoNhat(tc)), boQuaPhuKienIm: true);
            if (pv == null) return;
            var bd = DocBangLenh(nc, pv);
            if (bd == null) return;

            nc.DoGio.Buoc("gom tuyến");
            var tuyen = GomTuyen(pv.Ong.OfType<Duct>(), out var khongThang);
            if (khongThang.Count > 0) bc.KhongLam(khongThang.Count + " ống", "Ống cong / lỗi đầu nối — không chia", khongThang.Select(Compat.Id));
            // ống cùng tuyến nằm ngoài vùng chọn (nối qua mặt bích) cũng được chia → có kết cục riêng
            bc.DauVao(tuyen.SelectMany(t => t.Ong).Select(Compat.Id));
            nc.DoGio.Ghi("tuyến", tuyen.Count);
            var daChon = new HashSet<ElementId>(pv.Ong.Select(e => e.Id));
            int ngoaiVung = tuyen.SelectMany(t => t.Ong).Distinct().Count(i => !daChon.Contains(i));
            if (ngoaiVung > 0)
            {
                bc.PhamVi += " · gồm " + ngoaiVung + " ống ngoài vùng chọn";
                if (TuyChonThu == null && Runner.HienKetQua && !nc.ChoAnh(() => DongYNgoaiVung(pv.Ong.Count, ngoaiVung)))
                    throw new HuyLenhException("Anh bấm Huỷ khi tuyến gồm ống ngoài vùng chọn.", lucChon: true);
            }
            // central: mượn ống + mặt bích + tap của mọi tuyến MỘT lần trước khi sửa (mượn không làm được giữa giao dịch)
            var khoa = tuyen.SelectMany(t => t.KhoaHet).Distinct().ToList();
            var duoc = new HashSet<ElementId>(KhoaChung.LocSuaDuoc(nc, khoa, i => MoTaMot(doc.GetElement(i))));
            ChiaCacTuyen(nc, tc, bd, tuyen, duoc);
            nc.DoGio.Buoc("báo cáo");
        }

        static bool DongYNgoaiVung(int chon, int ngoai) => new TaskDialog(TenChia)
        {
            TitleAutoPrefix = false,
            MainInstruction = "Chia cả " + ngoai + " ống ngoài vùng chọn?",
            MainContent = "Anh chọn " + chon + " ống. Các ống này nối thẳng qua mặt bích với " + ngoai +
                " ống khác, nên cả tuyến được chia lại. Bấm Cancel để giữ nguyên mô hình.",
            CommonButtons = TaskDialogCommonButtons.Ok | TaskDialogCommonButtons.Cancel,
            DefaultButton = TaskDialogResult.Ok
        }.Show() == TaskDialogResult.Ok;

        static double LNhoNhat(TuyChonDoiKieu tc) => tc.LNhoNhat > 0 ? tc.LNhoNhat : 300;

        static void ChiaCacTuyen(NguCanh nc, TuyChonDoiKieu tc, BangLenh bd, List<TuyenOng> tuyenTruoc, HashSet<ElementId> duoc)
        {
            var doc = nc.Doc;
            var bc = nc.BaoCao;
            CachDung.Clear();
            CachLyDo.Clear();
            HoTapHong.Clear();
            HoTapTot.Clear();
            SoLanHong.Clear();
            HoTapDuoc.Clear();
            TapPhaiThay.Clear();
            TuyenTuChoi.Clear();
            TapMoiCuaHo.Clear();
            TapLoiCuaTuyen.Clear();
            TapMoiCuaCu.Clear();
            TapXoaHan.Clear();
            TapNeuLuot.Clear();
            TuyenTapKhongRo.Clear();
            TapLenhDaXoa.Clear();
            SoTapDaXoaThu = 0;
            // đọc lại hình học (giữa lúc gom tuyến và lúc chia có thể đã khác), giữ đầu chia đã chọn
            var tuyen = new List<TuyenOng>();
            foreach (var t0 in tuyenTruoc)
            {
                if (t0.KhoaHet.Any(i => !duoc.Contains(i)))
                {
                    var con = t0.Ong.Where(duoc.Contains).Select(Compat.Id).ToList();   // phần bị giữ: KhoaChung đã ghi
                    if (con.Count > 0) bc.KhongLam("Tuyến", "Tuyến có phần tử người khác giữ — chưa chia", con);
                    continue;
                }
                var t = doc.GetElement(t0.DaiDien) is Duct o ? DungTuyen(o, null, t0.Dau) : null;
                if (t == null) { bc.KhongLam("Tuyến", MAT_KHOI_MO_HINH, t0.Ong.Select(Compat.Id)); continue; }
                var ngoaiKhoa = t.KhoaHet.Where(i => !duoc.Contains(i)).ToList();
                if (ngoaiKhoa.Count > 0 && doc.IsWorkshared)
                {
                    bc.KhongLam("Tuyến", "Tuyến đổi sau khi đổi kiểu — chạy lại", t0.Ong.Select(Compat.Id));
                    continue;
                }
                // ống mới vào tuyến (đổi kiểu làm liền tuyến) cũng phải có kết cục
                bc.DauVao(t.Ong.Select(Compat.Id));
                t.CanKiemHuong = t0.CanKiemHuong;
                tuyen.Add(t);
            }

            var bichTheoTen = PhuKienTheoKieu.TheoTen(doc);
            var typeTheoTen = DuctTypeTheoTen(doc);
            var beDay = BeDayCoSan(doc);
            double lMin = LNhoNhat(tc);
            List<KeHoachTuyen> LapHet() => tuyen.Select(t => LapKeHoach(t, bd.Bang, bichTheoTen, typeTheoTen, beDay, tc.DuODau, lMin)).ToList();
            var keHoach = LapHet();
            var lam = keHoach.Where(k => k.CanLam).ToList();

            // bề dày mặt bích thật: family chưa có cái nào trong mô hình → chèn thử 1 cái rồi hoàn tác, chia lại theo bề dày đo được
            if (lam.Count > 0)
            {
                nc.BatDauSua();
                if (DoBeDayThu(doc, lam, beDay))
                {
                    keHoach = LapHet();
                    lam = keHoach.Where(k => k.CanLam).ToList();
                }
            }

            foreach (var g in keHoach.Where(k => k.BoQua != null).GroupBy(k => k.MucBoQua + "|" + k.BoQua))
            {
                var ids = g.SelectMany(k => k.T.Ong).Select(Compat.Id);
                if (g.First().MucBoQua == Muc.CanKiem) bc.CanKiem("Tuyến", g.First().BoQua, ids);
                else bc.KhongLam("Tuyến", g.First().BoQua, ids);
            }
            var giu = keHoach.Where(k => k.BoQua == null && k.Giu).ToList();
            if (giu.Count > 0) bc.Xong("Đã chia đúng — giữ nguyên (" + giu.Count + " tuyến)", giu.SelectMany(k => k.T.Ong).Select(Compat.Id));
            var ngan = keHoach.Where(k => k.BoQua == null && !k.Giu && !k.CanLam).ToList();
            if (ngan.Count > 0) bc.Xong("Ngắn hơn dài đốt — không chia (" + ngan.Count + " ống)", ngan.SelectMany(k => k.T.Ong).Select(Compat.Id));
            if (lam.Count == 0) return;

            nc.BatDauSua();
            // vòng đi tiếp từ chỗ chặng đổi kiểu dừng (không về 0, không kẹt 95 %): mỗi tuyến = HeSoChia đơn vị
            nc.KeHoachChangSau(lam.Count, HeSoChia);
            var theoId = lam.ToDictionary(k => k.T.DaiDien);
            // phần tử nào thuộc tuyến nào (ống, bích, tap; ống / bích / tap mới và nhánh tap ghi thêm lúc làm) — Revit từ chối lưu nêu tap / ống
            // mới thì tách ĐÚNG tuyến đó, khỏi chia đôi lô làm lại (dự án thử 21/11: 32 lần lưu, 29 lần hỏng → 54 s)
            ThuocTuyen.Clear();
            foreach (var k in lam)
                foreach (var i in k.T.Ong.Concat(k.T.Moi).Concat(k.T.Tap)) ThuocTuyen[Compat.Id(i)] = k.T.DaiDien;
            nc.DoGio.Buoc("chia");
            // MỖI tuyến một SubTransaction: tuyến lỗi chỉ hoàn tác phần của nó, cả lô không phải làm lại
            List<ElementId> ChiaLuot(IList<KeHoachTuyen> ds, int lo, bool lamLai = false) => GiaoDich.TungPhanTuRieng(nc, "Chia đốt", ds.Select(k => k.T.DaiDien).ToList(),
                lamMot: id => ThucHien(doc, theoId[id]),
                moTa: id => MoTaMot(doc.GetElement(id)),
                sauDungLai: id => KiemSau(doc, theoId[id]),
                canhBaoLaLoi: CanhBaoLaLoi,
                loToiDa: lo,
                veLo: i => ThuocTuyen.TryGetValue(i, out var d) ? d : null,
                khiTuChoi: bat => HocTapHong(doc, bat, theoId),
                lamLai: lamLai);
            // Revit chỉ từ chối lưu ở tuyến CÓ TAP (tap rời…); mỗi lần từ chối là cả lô phải làm lại → tuyến không tap: lô lớn (ít lần lưu),
            // tuyến có tap: lô nhỏ (hỏng một tuyến chỉ làm lại vài tuyến) — dự án thử 21/11: ~10 s / 29 s là làm lại lô sau khi Revit từ chối
            var xong = new List<ElementId>();
            var khongTap = lam.Where(k => k.T.Tap.Count == 0).ToList();
            var coTap = lam.Where(k => k.T.Tap.Count > 0).ToList();
            if (khongTap.Count > 0) xong.AddRange(ChiaLuot(khongTap, LoKhongTap));
            if (coTap.Count > 0) xong.AddRange(ChiaLuot(coTap, LoCoTap));
            var daXong = new HashSet<ElementId>(xong);
            // lượt 2–3: tuyến Revit từ chối LƯU. Lượt 2: tap cũ Revit nêu (tap rời khi ống chủ có mối mới) → gỡ trước, dựng lại / nắn / đổi
            // (TapPhaiThay); tap DỰNG LẠI bị từ chối → xoá tap cũ (TapXoaHan); đã cắt giữ đầu 0 mà không nêu tap nào → cắt thường.
            // Lượt 3: chỉ XOÁ đúng tap Revit nêu khi từ chối ở lượt 2 (TapNeuLuot — nêu thẳng, qua tap dựng lại, qua ống nhánh của nó), nhánh hở
            // (anh 21/11 23:45 "cái nào lỗi thì xoá luôn"); tap khác của tuyến vẫn gỡ rồi dựng lại. Câu "Tap must be attached" không quy được về
            // tap nào → xoá mọi tap TapPhaiThay của tuyến (như cũ). Lượt 2 bị từ chối không vì tap (phần tử tuyến khác cùng lô…) → làm lại, không xoá tap
            bool CoTapLoi(KeHoachTuyen k) => k.T.Tap.Any(i => TapPhaiThay.Contains(Compat.Id(i)) || TapXoaHan.Contains(Compat.Id(i)));
            for (int luot = 2; luot <= 3; luot++)
            {
                var tuChoi = new HashSet<long>(TuyenTuChoi);
                TuyenTuChoi.Clear();
                // tap Revit nêu ở lượt VỪA XONG: lấy ra rồi xoá, lượt này ghi lại của riêng nó
                var tapNeu = TapNeuLuot.ToDictionary(kv => kv.Key, kv => kv.Value);
                var tapKhongRo = new HashSet<long>(TuyenTapKhongRo);
                TapNeuLuot.Clear();
                TuyenTapKhongRo.Clear();
                // lượt sau cắt khác (ChiCatThuong / TapPhaiThay / TapXoaHan) → hình học khác: tap lượt trước không dựng được phải được thử lại thật
                CachLyDo.Clear();
                var lai = lam.Where(k => !daXong.Contains(k.T.DaiDien) && tuChoi.Contains(Compat.Id(k.T.DaiDien)) && (CoTapLoi(k) || k.DaCatGiuDau0)).ToList();
                if (lai.Count == 0) break;
                foreach (var k in lai)
                {
                    k.ChiCatThuong = k.DaCatGiuDau0 && !CoTapLoi(k);
                    if (luot != 3) continue;
                    long dd = Compat.Id(k.T.DaiDien);
                    if (tapNeu.TryGetValue(dd, out var neu) && neu.Count > 0) TapXoaHan.UnionWith(neu);
                    else if (tapKhongRo.Contains(dd))
                        foreach (var i in k.T.Tap) if (TapPhaiThay.Contains(Compat.Id(i))) TapXoaHan.Add(Compat.Id(i));
                }
                bc.BoKetCuc(lai.Select(k => Compat.Id(k.T.DaiDien)));   // dòng lỗi lượt trước của các tuyến này bỏ đi, lượt này ghi lại kết cục
                nc.DoGio.Ghi("chia lượt " + luot, lai.Count);
                foreach (var id in ChiaLuot(lai, LoCoTap, lamLai: true)) if (daXong.Add(id)) xong.Add(id);
            }
            var lamXong = lam.Where(k => daXong.Contains(k.T.DaiDien)).ToList();
            // family tap gắn lại ĐƯỢC thật = có trong tuyến đã lưu (tuyến hoàn tác không tính — dự án thử 21/11: tuyến 2 tap ROD2, cái đầu dựng được,
            // cái sau hỏng → hoàn tác; tính cái đầu là "được" thì không nhận ra ROD2 hỏng)
            foreach (var k in lamXong)
                foreach (var idMoi in k.TapMoi.Values)
                    if (doc.GetElement(idMoi) is FamilyInstance tm) HoTapTot.Add(tm.Symbol.FamilyName);
            foreach (var g in lamXong.Where(k => !k.ChiDoiHo).GroupBy(k => k.Dong.Kieu + " " + Math.Round(k.Dong.DaiDot)))
                bc.Xong("Chia " + g.Count() + " tuyến " + g.Key + " · " + g.Sum(k => k.Kq.SoMoi) + " mối",
                    g.SelectMany(k => k.T.Ong).Select(Compat.Id), g.SelectMany(k => k.Moi).Select(Compat.Id));
            var doiHo = lamXong.Where(k => k.ChiDoiHo).ToList();
            if (doiHo.Count > 0)
                bc.Xong("Đổi mặt bích đúng kiểu — giữ chỗ chia (" + doiHo.Count + " tuyến)", doiHo.SelectMany(k => k.T.Ong).Select(Compat.Id), doiHo.SelectMany(k => k.T.Moi).Select(Compat.Id));
            var gop = lamXong.Where(k => k.DaGop > 0).ToList();
            if (gop.Count > 0)
                bc.Xong("Gộp bớt mối cũ — " + gop.Count + " tuyến, bỏ " + gop.Sum(k => k.DaGop) + " mối", gop.SelectMany(k => k.T.Ong).Select(Compat.Id));
            // tap ĐỔI family (Revit không dựng lại được family cũ — tap tràn mép mặt ống…): một dòng mỗi cặp family, nhánh dời > 1 mm thì Cần kiểm
            var thay = lamXong.SelectMany(k => k.TapThay.Select(x => new { k, x })).ToList();
            foreach (var g in thay.GroupBy(z => z.x.Item1 + "\u0001" + z.x.Item2))
                bc.Xong("Đổi " + g.Count() + " tap \"" + g.First().x.Item1 + "\" → \"" + g.First().x.Item2 + "\" (Revit không dựng lại được tap cũ khi cắt ống)",
                    g.SelectMany(z => z.k.T.Ong).Distinct().Select(Compat.Id), g.Select(z => Compat.Id(z.x.Item4)));
            // nhánh đã NẮN vào gọn mặt ống (anh xem lại: ống nhánh lệch / dốc vài mm). Các dòng nắn / xoá / đổi tap chỉ đúng khi thay đổi được
            // GIỮ → chiKhiGiuThayDoi: cả lệnh hoàn tác thì bỏ (không báo "nhánh đang hở" khi mô hình vẫn đủ tap)
            var nan = lamXong.SelectMany(k => k.TapNan.Select(x => new { k, x })).ToList();
            if (nan.Count > 0)
                bc.CanKiem(nan.Count + " nhánh tap đã nắn", "Nhánh tap " + string.Join(", ", nan.Select(z => "\"" + z.x.Item1 + "\"").Distinct())
                           + " thò ngoài mặt ống — đã dời đầu ống nhánh " + Math.Round(nan.Min(z => z.x.Item2))
                           + (nan.Count > 1 ? "–" + Math.Round(nan.Max(z => z.x.Item2)) : "") + " mm vào gọn mặt ống để cắt được",
                           nan.SelectMany(z => z.k.T.Ong).Distinct().Select(Compat.Id), nan.SelectMany(z => new[] { Compat.Id(z.x.Item3), Compat.Id(z.x.Item4) }),
                           chiKhiGiuThayDoi: true);
            // tap ĐÃ XOÁ (Revit không cho giữ dù nắn / đổi): một dòng mỗi family + lý do; Chọn dòng này = chọn nhánh đang hở để anh nối lại
            var xoa = lamXong.SelectMany(k => k.DaXoa.Select(x => new { k, x })).ToList();
            SoTapDaXoaThu = xoa.Count;
            // tuyến nhánh chia SAU khi xoá: đầu hở có thể đã sang ống mới (BreakCurve / chép ống) → tìm lại theo chỗ miệng tap cũ
            var ongMoiXong = xoa.Count > 0 ? lamXong.SelectMany(k => k.Moi).ToList() : new List<ElementId>();
            foreach (var g in xoa.GroupBy(z => z.x.Ho + "\u0001" + z.x.LyDo))
                bc.CanKiem("Xoá " + g.Count() + " tap", "Đã xoá tap \"" + g.First().x.Ho + "\" (" + g.First().x.LyDo + ") — nhánh đang hở, anh nối lại",
                    g.SelectMany(z => z.k.T.Ong).Distinct().Select(Compat.Id), g.Where(z => z.x.Nhanh != null).Select(z => Compat.Id(NhanhDangHo(doc, z.x, ongMoiXong))),
                    chiKhiGiuThayDoi: true);
            var dich = thay.Where(z => z.x.Item3 > 1).ToList();
            if (dich.Count > 0)
                bc.CanKiem(dich.Count + " tap đã đổi", "Nhánh dời " + Math.Round(dich.Min(z => z.x.Item3)) + (dich.Count > 1 ? "–" + Math.Round(dich.Max(z => z.x.Item3)) : "")
                           + " mm cho tap vừa mặt ống", dich.SelectMany(z => z.k.T.Ong).Distinct().Select(Compat.Id), dich.Select(z => Compat.Id(z.x.Item4)), chiKhiGiuThayDoi: true);
            foreach (var k in lamXong)
            {
                var ids = k.T.Ong.Select(Compat.Id).ToList();
                if (!k.ChiDoiHo && k.Kq.CanKiem != null) bc.CanKiem("Tuyến", k.Kq.CanKiem, ids);
                // (bỏ dòng "Không rõ phía máy — dư nằm cuối chiều vẽ" 21/11 23:25 — anh: "quy định chia điểm đầu đến điểm cuối không cần,
                //  ống 2 đầu là phụ kiện thì chia được rồi"; vẫn chia theo chiều vẽ, không báo)
                if (k.LechMm > 5) bc.CanKiem("Tuyến", "Mối không về đúng chỗ, đốt lệch " + Math.Round(k.LechMm) + " mm", ids);
            }
            // tuyến không làm được: GiaoDich ghi dòng cho ống đại diện → các ống còn lại của tuyến cùng lý do (GopGon gộp một dòng).
            // Lượt 2 vẫn bị Revit từ chối vì tap: MỘT câu nêu family tap thay câu chung ("tap rời ống", "mất kết nối mạng ống"…)
            foreach (var k in lam.Where(k => !daXong.Contains(k.T.DaiDien)))
            {
                TapLoiCuaTuyen.TryGetValue(Compat.Id(k.T.DaiDien), out var tapLoi);
                var dongCu = bc.Dongs.LastOrDefault(d => d.Muc != Muc.Xong && d.Ids.Contains(Compat.Id(k.T.DaiDien)));
                if (tapLoi != null && (dongCu?.LyDo ?? "").StartsWith(CauRevit.Dau))
                {
                    bc.GhiLaiKetCuc(k.T.Ong.Select(Compat.Id), Muc.KhongLam, "Tuyến", LyDoTapHong(tapLoi));
                    continue;
                }
                long dd = Compat.Id(k.T.DaiDien);
                var lyDo = bc.Dongs.LastOrDefault(d => d.Muc != Muc.Xong && d.Ids.Contains(dd))?.LyDo ?? "Revit không cho chia";
                var con = k.T.Ong.Skip(1).Select(Compat.Id).ToList();
                if (con.Count > 0) bc.KhongLam("Tuyến", lyDo, con);
            }
        }

        static Dictionary<string, DuctType> DuctTypeTheoTen(Document doc)
        {
            var kq = new Dictionary<string, DuctType>(StringComparer.Ordinal);
            foreach (var t in new FilteredElementCollector(doc).OfClass(typeof(DuctType)).Cast<DuctType>().Where(t => t.Shape == ConnectorProfileType.Rectangular))
                if (!kq.ContainsKey(t.Name)) kq[t.Name] = t;
            return kq;
        }

        // ================= gom tuyến =================

        static List<TuyenOng> GomTuyen(IEnumerable<Duct> ongs, out List<ElementId> khongThang)
        {
            var daXet = new HashSet<long>();
            var kq = new List<TuyenOng>();
            khongThang = new List<ElementId>();
            foreach (var o in ongs)
            {
                if (daXet.Contains(Compat.Id(o.Id))) continue;
                var t = DungTuyen(o, daXet);
                if (t == null) { daXet.Add(Compat.Id(o.Id)); khongThang.Add(o.Id); continue; }
                kq.Add(t);
            }
            return kq;
        }

        static IEnumerable<Connector> DauNoi(Element e)
        {
            var cm = (e as MEPCurve)?.ConnectorManager ?? (e as FamilyInstance)?.MEPModel?.ConnectorManager;
            if (cm == null) yield break;
            foreach (Connector k in cm.Connectors) if (k.ConnectorType == ConnectorType.End) yield return k;
        }

        /// <summary>
        /// Đầu nối vật lý của phần tử KHÁC đang nối với <paramref name="c"/>. Bỏ lớp lót / bảo ôn (DuctLining, DuctInsulation): chúng cũng nằm trong
        /// AllRefs của đầu nối — dự án thử 21/11 ống có lót, đi tuyến gặp lót trước nên tưởng tuyến đứt ("chèn được 0/10 mặt bích" dù bích đã nối đúng).
        /// </summary>
        static Connector Doi(Connector c)
        {
            if (c == null || !PhuKienTheoKieu.LaVatLy(c) || !c.IsConnected) return null;
            foreach (Connector r in c.AllRefs)
                if (r.Owner != null && !r.Owner.Id.Equals(c.Owner.Id) && r.ConnectorType != ConnectorType.Logical && !(r.Owner is InsulationLiningBase)) return r;
            return null;
        }

        static bool LaUnion(FamilyInstance fi) => PhuKienTheoKieu.Loai(fi) == PartType.Union;

        static Connector XaNhat(List<Connector> ds, XYZ tu) => ds[0].Origin.DistanceTo(tu) >= ds[1].Origin.DistanceTo(tu) ? ds[0] : ds[1];

        static double CachDuong(Line l, XYZ p)
        {
            var v = p - l.GetEndPoint(0);
            return (v - l.Direction.Multiply(v.DotProduct(l.Direction))).GetLength();
        }

        /// <summary>2 ống cùng tuyến qua mặt bích tại <paramref name="diem"/>: song song (≤ 0,5°), CẢ HAI trục qua điểm nối (≤ 2 mm — đối xứng, đi từ đầu nào cũng ra một tuyến), cùng cỡ ±1 mm.</summary>
        static bool CungTuyen(Duct a, Duct b, XYZ diem)
        {
            if (!(a.Location is LocationCurve la) || !(la.Curve is Line l1) || !(b.Location is LocationCurve lb) || !(lb.Curve is Line l2)) return false;
            if (Math.Abs(l1.Direction.DotProduct(l2.Direction)) < Math.Cos(0.5 * Math.PI / 180)) return false;
            if (CachDuong(l1, diem) > 2 * MmFt || CachDuong(l2, diem) > 2 * MmFt) return false;
            return Math.Abs(CoOng(a, BuiltInParameter.RBS_CURVE_WIDTH_PARAM) - CoOng(b, BuiltInParameter.RBS_CURVE_WIDTH_PARAM)) <= 1 * MmFt
                   && Math.Abs(CoOng(a, BuiltInParameter.RBS_CURVE_HEIGHT_PARAM) - CoOng(b, BuiltInParameter.RBS_CURVE_HEIGHT_PARAM)) <= 1 * MmFt;
        }

        /// <summary>
        /// Dựng tuyến chứa ống <paramref name="o"/>: đi 2 phía qua mặt bích tới ống thẳng hàng cùng cỡ. <paramref name="dauCoDinh"/> = giữ đầu chia đã chọn
        /// (đọc lại sau khi sửa); null = tự chọn (ống đứng: dưới lên; ống ngang: phía máy). null nếu ống cong / lỗi đầu nối.
        /// </summary>
        static TuyenOng DungTuyen(Duct o, HashSet<long> daXet, XYZ dauCoDinh = null)
        {
            if (!(o.Location is LocationCurve lc) || !(lc.Curve is Line)) return null;
            var dau = DauNoi(o).ToList();
            if (dau.Count != 2) return null;
            var ong = new List<Duct> { o };
            var moi = new List<FamilyInstance>();
            daXet?.Add(Compat.Id(o.Id));
            var ngoai = new Connector[2];
            for (int phia = 0; phia < 2; phia++)
            {
                var cur = o;
                var k = dau[phia];
                while (true)
                {
                    var r = Doi(k);
                    if (!(r?.Owner is FamilyInstance u) || !LaUnion(u)) break;
                    var du = DauNoi(u).ToList();
                    if (du.Count != 2) break;
                    var kia = XaNhat(du, r.Origin);
                    var r2 = Doi(kia);
                    if (!(r2?.Owner is Duct d2) || ong.Any(x => x.Id.Equals(d2.Id)) || !CungTuyen(cur, d2, (r.Origin + kia.Origin) / 2)) break;
                    var dau2 = DauNoi(d2).ToList();
                    if (dau2.Count != 2) break;
                    if (phia == 0) { ong.Insert(0, d2); moi.Insert(0, u); } else { ong.Add(d2); moi.Add(u); }
                    daXet?.Add(Compat.Id(d2.Id));
                    k = XaNhat(dau2, r2.Origin);
                    cur = d2;
                }
                ngoai[phia] = k;
            }

            XYZ p0 = ngoai[0].Origin, p1 = ngoai[1].Origin;
            double dai = p0.DistanceTo(p1);
            if (dai < 1 * MmFt) return null;
            var huong0 = (p1 - p0) / dai;
            bool dung = Math.Abs(huong0.Z) > 0.95;
            string canKiem = null;
            bool dao;
            if (dauCoDinh != null) dao = dauCoDinh.DistanceTo(p1) < dauCoDinh.DistanceTo(p0);
            else if (dung) dao = p1.Z < p0.Z;   // ống đứng: chia từ dưới lên, dư sát cút trên (L16)
            else
            {
                var boQua = new HashSet<long>(ong.Select(x => Compat.Id(x.Id)).Concat(moi.Select(x => Compat.Id(x.Id))));
                int phia = PhiaMay(ngoai[0], ngoai[1], boQua);
                if (phia == 0)
                {
                    var may = ViTriMay(o);
                    if (may != null) phia = may.DistanceTo(p1) < may.DistanceTo(p0) ? 1 : -1;
                }
                dao = phia == 1;
                // chỉ báo khi 2 đầu đều nối mạng mà vẫn không rõ (ống lẻ / đầu hở: chiều nào cũng như nhau)
                if (phia == 0 && ngoai[0].IsConnected && ngoai[1].IsConnected) canKiem = "Không rõ phía máy — dư nằm cuối chiều vẽ";
            }
            if (dao) { ong.Reverse(); moi.Reverse(); var tam = ngoai[0]; ngoai[0] = ngoai[1]; ngoai[1] = tam; }

            var S = ngoai[0].Origin;
            var huong = (ngoai[1].Origin - S).Normalize();
            var t = new TuyenOng
            {
                Dau = S, Huong = huong, DaiMm = dai / MmFt, Dung = dung, CanKiemHuong = canKiem,
                RongMm = CoOng(o, BuiltInParameter.RBS_CURVE_WIDTH_PARAM) / MmFt, CaoMm = CoOng(o, BuiltInParameter.RBS_CURVE_HEIGHT_PARAM) / MmFt,
                NoiDau0 = ngoai[0].IsConnected, NoiDau1 = ngoai[1].IsConnected,
                BenDau0 = Doi(ngoai[0])?.Owner?.Id, BenDau1 = Doi(ngoai[1])?.Owner?.Id,
            };
            t.Ong.AddRange(ong.Select(x => x.Id));
            t.Moi.AddRange(moi.Select(x => x.Id));
            var cacType = ong.Select(x => x.GetTypeId()).Distinct().ToList();
            t.TenType = cacType.Count == 1 ? o.Document.GetElement(cacType[0])?.Name : null;
            foreach (var m in moi)
            {
                var dm = DauNoi(m).ToList();
                var tamM = dm.Count == 2 ? (dm[0].Origin + dm[1].Origin) / 2 : (m.Location as LocationPoint)?.Point ?? S;
                t.MoiCoSanMm.Add((tamM - S).DotProduct(huong) / MmFt);
                t.HoMoiCoSan.Add(m.Symbol.FamilyName);
            }
            foreach (var d in ong)
            {
                var dd = DauNoi(d).ToList();
                t.DotCoSanMm.Add(dd.Count == 2 ? dd[0].Origin.DistanceTo(dd[1].Origin) / MmFt : 0);
                // cổ lấy gió (tap) gắn mặt ống = đầu nối kiểu Curve → vùng cấm đặt mối nối
                foreach (Connector k in d.ConnectorManager.Connectors)
                {
                    if (k.ConnectorType != ConnectorType.Curve || !k.IsConnected) continue;
                    if (!(Doi(k)?.Owner is FamilyInstance tap)) continue;
                    double vt = (k.Origin - S).DotProduct(huong) / MmFt;
                    var than = KhoangThanTap(tap, S, huong);
                    if (than != null)
                    {
                        t.Cam.Add(new VungCam(Math.Min(vt, than.Item1) - KheNgoaiThanTapMm,
                            Math.Max(vt, than.Item2) + KheNgoaiThanTapMm));
                    }
                    else
                    {
                        double nua = NuaRongTapDoc(tap, huong) / MmFt;
                        var bao = KhoangDoc(tap, S, huong);
                        double tu = Math.Min(vt - nua, bao?.Item1 ?? double.MaxValue);
                        double den = Math.Max(vt + nua, bao?.Item2 ?? double.MinValue);
                        t.Cam.Add(new VungCam(tu - DemTapMm, den + DemTapMm));
                    }
                    t.TapMm.Add(vt);
                    t.Tap.Add(tap.Id);
                    t.NoiTap.Add(PhuKienTheoKieu.SoNoiTatCa(tap));
                    t.HoTap.Add(tap.Symbol.FamilyName);
                    t.TapTranMm.Add(TranMepMm(tap, d, out var hinhNhanh, out var phanNhanh));
                    t.TapNhanhTron.Add(hinhNhanh == ConnectorProfileType.Round);
                    t.TapNhanhThang.Add(phanNhanh is Duct dn && dn.Location is LocationCurve lcn && lcn.Curve is Line lnn && lnn.Length >= 300 * MmFt);
                }
            }
            return t;
        }

        /// <summary>
        /// Phía máy của tuyến ngang: đi TỪNG LỚP phần tử ra 2 phía (bỏ chính tuyến). Lớp đầu tiên mà một phía gặp tiết diện lớn hơn hẳn phía kia
        /// → phía đó là phía máy (ống to dần về máy — cả gió cấp lẫn gió hồi). Hoà → phía có mạng lớn hơn hẳn (nhánh cuối chỉ là cây con).
        /// -1 = đầu 0, 1 = đầu 1, 0 = không rõ.
        /// </summary>
        static int PhiaMay(Connector dau0, Connector dau1, HashSet<long> boQua)
        {
            var a = new LoangLop(dau0, boQua);
            var b = new LoangLop(dau1, boQua);
            for (int lop = 0; lop < 40 && (a.Con || b.Con); lop++)
            {
                a.Lop();
                b.Lop();
                if (a.Max > b.Max * 1.02) return -1;
                if (b.Max > a.Max * 1.02) return 1;
            }
            if (a.Dem > b.Dem * 1.5 + 10) return -1;
            if (b.Dem > a.Dem * 1.5 + 10) return 1;
            return 0;
        }

        /// <summary>Đi loang từng lớp từ một đầu tuyến: tiết diện lớn nhất đã gặp + số phần tử đã đi (tối đa 300).</summary>
        sealed class LoangLop
        {
            const int ToiDa = 300;
            readonly HashSet<long> _da;
            List<Element> _bien = new List<Element>();
            public double Max;
            public int Dem;
            public bool Con => _bien.Count > 0 && Dem < ToiDa;

            public LoangLop(Connector dau, HashSet<long> boQua)
            {
                _da = new HashSet<long>(boQua);
                var r = Doi(dau);
                if (r != null && _da.Add(Compat.Id(r.Owner.Id))) _bien.Add(r.Owner);
            }

            public void Lop()
            {
                var ke = new List<Element>();
                foreach (var e in _bien)
                {
                    if (Dem >= ToiDa) break;
                    Dem++;
                    var cm = (e as MEPCurve)?.ConnectorManager ?? (e as FamilyInstance)?.MEPModel?.ConnectorManager;
                    if (cm == null) continue;
                    foreach (Connector k in cm.Connectors)
                    {
                        if (k.ConnectorType == ConnectorType.End) Max = Math.Max(Max, DienTichDau(k));
                        if (!PhuKienTheoKieu.LaVatLy(k) || !k.IsConnected) continue;   // đầu nối logic (thiết bị): hỏi IsConnected là Revit ném lỗi
                        foreach (Connector r in k.AllRefs)
                            if (r.Owner != null && r.ConnectorType != ConnectorType.Logical && !(r.Owner is InsulationLiningBase) && _da.Add(Compat.Id(r.Owner.Id))) ke.Add(r.Owner);
                    }
                }
                _bien = ke;
            }
        }

        // Đo trực tiếp thân chân rẽ có cạnh thẳng. Hộp bao Revit có thể gồm nét
        // điều khiển và cổ nhánh không đối xứng quanh đầu nối của ống chính.
        static Tuple<double, double> KhoangThanTap(FamilyInstance tap, XYZ dau, XYZ huong)
        {
            double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
            bool doDuoc = true;
            void Doc(GeometryElement hinh)
            {
                if (hinh == null) return;
                foreach (GeometryObject obj in hinh)
                {
                    if (obj is GeometryInstance inst)
                        Doc(inst.GetInstanceGeometry());
                    else if (obj is Solid khoi && khoi.Faces.Size > 0 && khoi.Volume > 1e-9)
                    {
                        foreach (Edge canh in khoi.Edges)
                        {
                            if (!(canh.AsCurve() is Line line)) { doDuoc = false; return; }
                            for (int i = 0; i < 2; i++)
                            {
                                double s = (line.GetEndPoint(i) - dau).DotProduct(huong) / MmFt;
                                lo = Math.Min(lo, s);
                                hi = Math.Max(hi, s);
                            }
                        }
                    }
                    else if (obj is Mesh) { doDuoc = false; return; }
                    if (!doDuoc) return;
                }
            }

            try
            {
                using (var opt = new Options { DetailLevel = ViewDetailLevel.Fine })
                    Doc(tap.get_Geometry(opt));
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException) { return null; }
            return doDuoc && hi > lo + 1 ? Tuple.Create(lo, hi) : null;
        }

        /// <summary>Khoảng (mm, tính từ đầu chia) mà thân phần tử chiếm dọc trục tuyến — theo hộp bao; null nếu không có hình.</summary>
        static Tuple<double, double> KhoangDoc(Element e, XYZ dau, XYZ huong)
        {
            var bb = e.get_BoundingBox(null);
            if (bb == null) return null;
            double lo = double.MaxValue, hi = double.MinValue;
            foreach (var x in new[] { bb.Min.X, bb.Max.X })
                foreach (var y in new[] { bb.Min.Y, bb.Max.Y })
                    foreach (var z in new[] { bb.Min.Z, bb.Max.Z })
                    {
                        double s = (new XYZ(x, y, z) - dau).DotProduct(huong) / MmFt;
                        lo = Math.Min(lo, s);
                        hi = Math.Max(hi, s);
                    }
            return Tuple.Create(lo, hi);
        }

        static double DienTichDau(Connector k)
        {
            try { return k.Shape == ConnectorProfileType.Round ? Math.PI * k.Radius * k.Radius : k.Width * k.Height; }
            catch (Autodesk.Revit.Exceptions.InvalidOperationException) { return 0; }
        }

        static XYZ ViTriMay(Duct o)
        {
            try { return ((o.MEPSystem as MechanicalSystem)?.BaseEquipment?.Location as LocationPoint)?.Point; }
            catch (Autodesk.Revit.Exceptions.ApplicationException) { return null; }
        }

        // ================= kế hoạch =================

        static KeHoachTuyen BoQua(KeHoachTuyen kh, string lyDo, Muc muc)
        {
            kh.BoQua = lyDo;
            kh.MucBoQua = muc;
            return kh;
        }

        static KeHoachTuyen LapKeHoach(TuyenOng t, BangKieuOng bang, Dictionary<string, FamilySymbol> bichTheoTen, Dictionary<string, DuctType> typeTheoTen,
                                       Dictionary<long, double> beDay, bool duODau, double lNhoNhat)
        {
            var kh = new KeHoachTuyen { T = t };
            // THEO CỠ trong bảng anh đặt (cạnh lớn → dài đốt + mặt bích), BỎ QUA type ống — anh 21/11 21:45: "chia theo kích thước tôi đặt
            // trên, bỏ qua tất cả" (trước đó em hiểu nhầm "type C / TDC quyết định bích")
            var dong = bang.DongCho(t.CanhLonMm);
            if (dong == null) return BoQua(kh, "Cạnh lớn " + Math.Round(t.CanhLonMm) + " mm ngoài bảng kiểu nối", Muc.KhongLam);
            kh.Dong = dong;
            if (!(dong.DaiDot > 0)) return BoQua(kh, "Kiểu " + dong.Kieu + " chưa có dài đốt", Muc.KhongLam);
            kh.Bich = BichCho(dong, bichTheoTen, typeTheoTen, out var lyDo);
            if (kh.Bich == null) return BoQua(kh, lyDo, Muc.KhongLam);
            bool phuBi = ChiaTheoPhuBi(dong.Kieu);
            bool daDo = beDay.TryGetValue(Compat.Id(kh.Bich.Id), out var x);
            if (phuBi && daDo && double.IsNaN(x))
                return BoQua(kh, "Chưa đo được bề dày mặt bích để tính phủ bì", Muc.CanKiem);
            double tMm = daDo && !double.IsNaN(x) ? x : 0;
            double thanMm = phuBi ? dong.DaiDot - tMm : dong.DaiDot;
            if (!(thanMm > 0))
                return BoQua(kh, "Phủ bì phải lớn hơn bề dày mặt bích " + Math.Round(tMm, 2) + " mm", Muc.CanKiem);
            var luat = new LuatChia { LMaxMm = thanMm, BeDayMoiNoiMm = tMm, DuToiThieuMm = lNhoNhat };
            kh.Kq = phuBi ? ChiaDot.ChiaTheoPhuBi(t.DaiMm, luat, t.Cam, duODau) : ChiaDot.Chia(t.DaiMm, luat, t.Cam, duODau);
            // không có cách đặt mối nào khỏi trúng tap → không chia, báo chia tay (chia trúng tap thì Revit bỏ cả tuyến). Tuyến có mối cũ cũng
            // để NGUYÊN — không gộp mất mối cũ của anh khi chính tool cũng không chia được (thử TẦNG 6 21/11: gộp hết rồi báo chia tay)
            if (kh.Kq.SoMoi == 0 && kh.Kq.CanKiem != null) return BoQua(kh, kh.Kq.CanKiem, Muc.CanKiem);
            // tuyến MỘT ống (chắc chắn bị cắt) có tap mà nhánh thò ra ngoài mặt ống: cắt là Revit báo tap rời, đổi tap cũng vậy (nhánh vẫn thò) —
            // báo ngay, khỏi cắt thử rồi hoàn tác (dự án thử 21/11 23:04: 8 tuyến như vậy, mỗi tuyến ~0,6 s làm rồi bỏ). Nhánh tròn thò ít (≤ 30) còn
            // đổi tap được → để lệnh thử. Tuyến nhiều ống: tap có thể nằm ở ống không bị cắt → để lệnh làm (gỡ tap tràn khi cắt đúng ống đó)
            // (nhánh là ống thẳng thò ≤ NanToiDaMm: lệnh tự nắn đầu ống nhánh vào gọn mặt ống → vẫn chia)
            // Thò quá mức nắn được: XOÁ tap rồi chia (anh 21/11 23:45 "cái nào lỗi thì xoá luôn đi để tôi thấy thiếu là biết kết nối lại")
            if (t.Ong.Count == 1 && kh.Kq.SoMoi > 0)
                for (int i = 0; i < t.Tap.Count; i++)
                {
                    double tr = t.TapTranMm[i];
                    if (tr <= TranChoPhepMm || (t.TapNhanhThang[i] && tr <= NanToiDaMm) || (t.TapNhanhTron[i] && tr <= TranTronToiDaMm)) continue;
                    kh.TapXoa[Compat.Id(t.Tap[i])] = LY_DO_XOA_THO;
                }
            if (t.Moi.Count == 0) return kh;

            // Giữ mối cũ khi các đốt đã khớp phương án chia, kể cả cặp đốt chia đôi và phương án né tap.
            bool hopLe = t.DotCoSanMm.Count == kh.Kq.DotMm.Count
                && t.DotCoSanMm.Zip(kh.Kq.DotMm, (a, b) => Math.Abs(a - b))
                    .All(delta => delta <= DungSaiChiaDotMm)
                && t.Moi.All(id => kh.Bich.Document.GetElement(id) is FamilyInstance fi
                    && Math.Abs(BeDayMoi(fi) - tMm) <= DungSaiChiaDotMm);
            bool dungHo = phuBi
                ? t.Moi.All(id => kh.Bich.Document.GetElement(id) is FamilyInstance fi && fi.Symbol.Id.Equals(kh.Bich.Id))
                : t.HoMoiCoSan.All(h => h == kh.Bich.FamilyName);
            bool khacKieu = t.HoMoiCoSan.Any(h => { var k = DoiKieuOngLuat.GoiYKieuTheoTen(h); return k != null && k != dong.Kieu; });
            if (hopLe && dungHo) { kh.Giu = true; return kh; }
            if (hopLe && !khacKieu && !phuBi) { kh.ChiDoiHo = true; return kh; }
            // nhiều mối cũ hơn kế hoạch (anh 21/11 "làm tiếp"): giữ các mối gần chỗ kế hoạch nhất, BỎ phần thừa — gộp 2 ống hai bên (ThucHien)
            if (kh.Kq.SoMoi < t.Moi.Count) kh.BoMoi.AddRange(ChiaDot.ChonMoiBo(t.MoiCoSanMm, kh.Kq.MoiNoiMm));
            // mối cũ dời qua tap: tap được gỡ rồi gắn lại vào ống chứa nó (ThucHien) — không chặn
            return kh;
        }

        /// <summary>Mặt bích của dòng bảng: cột Mặt bích; trống thì luật Unions trong Routing Preferences của Duct Type dòng đó.</summary>
        static FamilySymbol BichCho(DongKieuOng dong, Dictionary<string, FamilySymbol> bichTheoTen, Dictionary<string, DuctType> typeTheoTen, out string lyDo)
        {
            lyDo = null;
            if (!string.IsNullOrWhiteSpace(dong.MoiNoi))
            {
                if (bichTheoTen.TryGetValue(dong.MoiNoi.Trim(), out var s) && PhuKienTheoKieu.LoaiCuaType(s) == PartType.Union) return s;
                lyDo = "Dự án không có mặt bích \"" + dong.MoiNoi + "\"";
                return null;
            }
            if (!string.IsNullOrWhiteSpace(dong.DuctType) && typeTheoTen.TryGetValue(dong.DuctType, out var dt))
            {
                var rpm = dt.RoutingPreferenceManager;
                for (int i = 0; i < rpm.GetNumberOfRules(RoutingPreferenceRuleGroupType.Unions); i++)
                    if (dt.Document.GetElement(rpm.GetRule(RoutingPreferenceRuleGroupType.Unions, i).MEPPartId) is FamilySymbol s2) return s2;
            }
            lyDo = "Kiểu " + dong.Kieu + " chưa chọn mặt bích";
            return null;
        }

        const double DungSaiChiaDotMm = 0.5;

        static bool ChiaTheoPhuBi(string kieu) =>
            string.Equals(kieu, "TDC", StringComparison.OrdinalIgnoreCase)
            || string.Equals(kieu, "C", StringComparison.OrdinalIgnoreCase);

        internal static Func<FamilySymbol, bool> NhanMatBichPhuBi(Document doc)
        {
            var daTra = new Dictionary<ElementId, bool>();
            Dictionary<ElementId, bool> theoBang = null;
            return symbol =>
            {
                if (daTra.TryGetValue(symbol.Id, out bool co)) return co;
                string kieu = DoiKieuOngLuat.GoiYKieuTheoTen(symbol.FamilyName);
                if (kieu == null)
                {
                    if (theoBang == null)
                    {
                        theoBang = new Dictionary<ElementId, bool>();
                        var nguon = NguonBangKieuOng.Doc(doc);
                        if (nguon.Hong == null)
                        {
                            var tenBich = PhuKienTheoKieu.TheoTen(doc);
                            var tenType = DuctTypeTheoTen(doc);
                            foreach (var dong in nguon.Bang.Dong)
                            {
                                var bich = BichCho(dong, tenBich, tenType, out _);
                                if (bich != null && !theoBang.ContainsKey(bich.Id))
                                    theoBang[bich.Id] = ChiaTheoPhuBi(dong.Kieu);
                            }
                        }
                    }
                    co = theoBang.TryGetValue(symbol.Id, out bool phuBi) && phuBi;
                }
                else co = ChiaTheoPhuBi(kieu);
                daTra.Add(symbol.Id, co);
                return co;
            };
        }

        internal static double NuaBichPhuBi(Duct ong, Connector dauBich, Func<FamilySymbol, bool> laBichPhuBi)
        {
            if (dauBich.ConnectorType != ConnectorType.End || !(dauBich.Owner is FamilyInstance bich) ||
                !LaUnion(bich) || bich.Symbol == null || !laBichPhuBi(bich.Symbol)) return 0;
            var ds = DauNoi(bich).ToList();
            if (ds.Count != 2) return 0;
            var kia = XaNhat(ds, dauBich.Origin);
            if (!(Doi(kia)?.Owner is Duct benKia) || benKia.Id.Equals(ong.Id) ||
                !CungTuyen(ong, benKia, (dauBich.Origin + kia.Origin) / 2)) return 0;
            return dauBich.Origin.DistanceTo(kia.Origin) / (2 * MmFt);
        }

        static double BeDayMoi(FamilyInstance u)
        {
            var d = DauNoi(u).ToList();
            return d.Count == 2 ? d[0].Origin.DistanceTo(d[1].Origin) / MmFt : double.NaN;
        }

        /// <summary>Bề dày mặt bích đo từ cái đã có trong mô hình (mỗi family một lần); chưa có cái nào → không có khoá.</summary>
        static Dictionary<long, double> BeDayCoSan(Document doc)
        {
            var kq = new Dictionary<long, double>();
            foreach (var fi in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_DuctFitting).WhereElementIsNotElementType().OfType<FamilyInstance>())
            {
                long k = Compat.Id(fi.Symbol.Id);
                if (kq.ContainsKey(k) || !LaUnion(fi)) continue;
                var dayMm = BeDayMoi(fi);
                if (!double.IsNaN(dayMm)) kq[k] = dayMm;
            }
            return kq;
        }

        /// <summary>Family bích chưa có cái nào trong mô hình: chèn thử 1 cái ở giữa đốt đầu rồi HOÀN TÁC để đo bề dày. true = có đo thêm.</summary>
        static bool DoBeDayThu(Document doc, List<KeHoachTuyen> lam, Dictionary<long, double> beDay)
        {
            bool coDo = false;
            foreach (var g in lam.GroupBy(k => Compat.Id(k.Bich.Id)))
            {
                if (beDay.ContainsKey(g.Key)) continue;
                beDay[g.Key] = double.NaN;
                coDo = true;
                foreach (var kh in g.Where(k => k.T.DotCoSanMm.Count > 0 && k.T.DotCoSanMm[0] > 200).Take(3))
                {
                    bool duoc = false;
                    using (var tr = new Transaction(doc, "XMEP - đo bề dày mặt bích"))
                    {
                        tr.Start();
                        GanBatLoi(tr, new BatLoiRevit());
                        try
                        {
                            if (!kh.Bich.IsActive) { kh.Bich.Activate(); doc.Regenerate(); }
                            var ongs = kh.T.Ong.Select(i => (Duct)doc.GetElement(i)).ToList();
                            var u = ChenMoi(doc, ongs, kh.T.Dau + kh.T.Huong.Multiply(kh.T.DotCoSanMm[0] / 2 * MmFt), kh.Bich, new List<ElementId>(), new List<TapGanLai>());
                            doc.Regenerate();
                            beDay[g.Key] = BeDayMoi(u);
                            duoc = !double.IsNaN(beDay[g.Key]);
                        }
                        catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException || ex is InvalidOperationException)
                        {
                            NhatKy.Loi("Chia đốt: đo bề dày mặt bích " + kh.Bich.FamilyName, ex);
                        }
                        finally { tr.RollBack(); }
                    }
                    if (duoc) break;
                }
            }
            return coDo;
        }

        // ================= làm =================

        /// <summary>Điểm cắt trên trục ống <paramref name="d"/> (chiếu <paramref name="p"/> lên trục): null nếu p không nằm trong ống (cách 2 đầu ≥ 5 mm, lệch trục ≤ 5 mm).</summary>
        static XYZ DiemTren(Duct d, XYZ p)
        {
            if (!(d.Location is LocationCurve lc) || !(lc.Curve is Line ln)) return null;
            var a = ln.GetEndPoint(0);
            var v = ln.GetEndPoint(1) - a;
            double dai = v.GetLength();
            if (dai < 1e-9) return null;
            var u = v / dai;
            double s = (p - a).DotProduct(u);
            if (s < 5 * MmFt || s > dai - 5 * MmFt) return null;
            var chieu = a + u.Multiply(s);
            return chieu.DistanceTo(p) <= 5 * MmFt ? chieu : null;   // ống trong tuyến lệch trục tới 2 mm: cắt đúng trên trục ỐNG, không trên trục tuyến
        }

        /// <summary>
        /// Cắt ống tại <paramref name="p"/> + chèn mặt bích đúng family. Ống mới + bích ghi vào <paramref name="moi"/>. Tap nằm ở phần sẽ thành
        /// ống MỚI (phía đầu 0 của ống — BreakCurve chỉ giữ tap trên ống gốc) được gỡ trước, ghi vào <paramref name="ganLai"/> để gắn lại sau.
        /// </summary>
        /// <summary>Bộ thử / nhật ký: thời gian cộng dồn từng thao tác Revit khi chia (cắt ống, chèn bích, đổi family bích).</summary>
        internal static readonly System.Diagnostics.Stopwatch DoCat = new System.Diagnostics.Stopwatch(), DoBich = new System.Diagnostics.Stopwatch(),
                                                              DoDoiHo = new System.Diagnostics.Stopwatch();

        static FamilyInstance ChenMoi(Document doc, List<Duct> ongs, XYZ p, FamilySymbol bich, List<ElementId> moi, List<TapGanLai> ganLai, KeHoachTuyen kh = null)
        {
            DoCat.Start();
            Duct o = null;
            foreach (var d in ongs)
            {
                var q = DiemTren(d, p);
                if (q != null) { o = d; p = q; break; }
            }
            if (o == null) throw new InvalidOperationException("Không có ống tại điểm chia");
            var ln = (Line)((LocationCurve)o.Location).Curve;
            var e0 = ln.GetEndPoint(0);
            double sCat = (p - e0).DotProduct(ln.Direction);
            // tap TRÀN MÉP trên ống sắp cắt: ở yên phía nào cũng bị Revit báo rời khi chèn bích → gỡ trước, dựng lại / đổi family sau cùng
            GoTapTran(doc, o, ganLai);
            var taps = TapTrenOng(o).Where(x => !ganLai.Any(g => g.Cu.Equals(x.Item1))).ToList();
            var tapDau0 = taps.Where(x => (x.Item2 - e0).DotProduct(ln.Direction) < sCat).ToList();
            var tapDau1 = taps.Where(x => (x.Item2 - e0).DotProduct(ln.Direction) >= sCat).ToList();
            // Ống MỚI luôn là phía KHÔNG có tap (hoặc ít tap hơn) → tap ở yên trên ống gốc, khỏi gỡ / dựng lại (anh 21/11: công cụ khác chia đoạn có tap
            // ngon và nhanh). BreakCurve: ống mới = phía đầu 0. Cắt kiểu chép: ống mới = phía đầu 1 (CatGiuDau0). Chỉ khi 2 phía đều có tap mới gỡ phía ít.
            Duct o2;
            ElementId idMoi;
            if (tapDau0.Count > 0 && tapDau0.Count > tapDau1.Count && !(kh?.ChiCatThuong ?? false))
            {
                foreach (var x in tapDau1) GoTap(doc, x.Item1, ganLai);
                o2 = CatGiuDau0(doc, o, p);
                idMoi = o2.Id;
                if (kh != null) kh.DaCatGiuDau0 = true;
            }
            else
            {
                foreach (var x in tapDau0) GoTap(doc, x.Item1, ganLai);
                // đầu 0 của ống đang cắm vào MIỆNG một tap (tuyến nhánh đi ra từ tap): BreakCurve không chuyển mối nối này sang ống mới
                // (dự án thử 21/11: "Rời đầu tuyến khi chia" / "tap rời ống") → tháo trước, cắt xong nối lại vào ống mới
                var c0 = DauNoi(o).OrderBy(c => c.Origin.DistanceTo(e0)).FirstOrDefault();
                var ben0 = Doi(c0);
                bool miengTap = ben0?.Owner is FamilyInstance fb && PhuKienTheoKieu.Loai(fb) is PartType pt0 && PhuKienTheoKieu.LaTap(pt0);
                if (miengTap) c0.DisconnectFrom(ben0);
                try { idMoi = MechanicalUtils.BreakCurve(doc, o.Id, p); }
                catch (System.Runtime.InteropServices.SEHException) { throw new InvalidOperationException("Revit không cắt được ống"); }
                o2 = (Duct)doc.GetElement(idMoi);
                if (miengTap)
                {
                    var cMoi = DauNoi(o2).OrderBy(c => c.Origin.DistanceTo(ben0.Origin)).First();
                    if (!cMoi.IsConnected && !ben0.IsConnected) cMoi.ConnectTo(ben0);
                }
            }
            ongs.Add(o2);
            moi.Add(idMoi);
            DoCat.Stop();
            var c1 = DauNoi(o).OrderBy(c => c.Origin.DistanceTo(p)).First();
            var c2 = DauNoi(o2).OrderBy(c => c.Origin.DistanceTo(p)).First();
            DoBich.Start();
            var u = doc.Create.NewUnionFitting(c1, c2);
            DoBich.Stop();
            DoDoiHo.Start();
            if (!u.Symbol.Id.Equals(bich.Id)) u.ChangeTypeId(bich.Id);
            DoDoiHo.Stop();
            moi.Add(u.Id);
            return u;
        }

        /// <summary>
        /// Cắt ống tại <paramref name="p"/> mà GIỮ phía đầu 0 trên ống gốc (ngược BreakCurve): tháo đầu 1 khỏi phần tử bên, chép ống làm đoạn
        /// [p, đầu 1], co ống gốc về [đầu 0, p], nối lại đầu 1. Tap trên đoạn [đầu 0, p] ở yên trên ống gốc. Trả đoạn ống mới.
        /// </summary>
        static Duct CatGiuDau0(Document doc, Duct o, XYZ p)
        {
            var lc = (LocationCurve)o.Location;
            var ln = (Line)lc.Curve;
            XYZ e0 = ln.GetEndPoint(0), e1 = ln.GetEndPoint(1);
            var c1 = DauNoi(o).OrderBy(c => c.Origin.DistanceTo(e1)).First();
            var ben1 = Doi(c1);
            if (ben1 != null) c1.DisconnectFrom(ben1);
            var idChep = ElementTransformUtils.CopyElement(doc, o.Id, XYZ.Zero).FirstOrDefault(i => doc.GetElement(i) is Duct)
                         ?? throw new InvalidOperationException("Revit không chép được ống để cắt");
            var o2 = (Duct)doc.GetElement(idChep);
            ((LocationCurve)o2.Location).Curve = Line.CreateBound(p, e1);
            lc.Curve = Line.CreateBound(e0, p);
            doc.Regenerate();
            if (ben1 != null)
            {
                var c2 = DauNoi(o2).OrderBy(c => c.Origin.DistanceTo(e1)).First();
                if (!c2.IsConnected && !ben1.IsConnected) c2.ConnectTo(ben1);
                if (!c2.IsConnected) throw new InvalidOperationException("Không nối lại được đầu ống sau khi cắt");
            }
            if (ChanDoanThu != null)
            {
                var fb = ben1?.Owner as FamilyInstance;
                ChanDoanThu.Add(Compat.Id(o.Id) + ": cắt giữ đầu 0 · đầu 1 nối " + (ben1 == null ? "HỞ" : fb != null ? fb.Symbol.FamilyName + " (" + (PhuKienTheoKieu.Loai(fb)?.ToString() ?? fb.Category?.Name) + ")"
                                 : ben1.Owner.GetType().Name + " " + Compat.Id(ben1.Owner.Id)) + " · tap trên ống gốc " + TapTrenOng(o).Count());
            }
            return o2;
        }

        /// <summary>
        /// Lệnh Đặt giá đỡ dùng chung cách dựng tuyến (ống thẳng hàng cùng cỡ nối qua mặt bích: mối bích, tap, 2 đầu). Đầu tuyến = đầu gần đầu 0
        /// của ống (giá đỡ không cần phía máy — khỏi đi dò mạng ống).
        /// </summary>
        internal static TuyenOng TuyenCua(Duct o, HashSet<long> daXet)
        {
            if (!(o.Location is LocationCurve lc) || !(lc.Curve is Line ln)) return null;
            return DungTuyen(o, daXet, ln.GetEndPoint(0));
        }

        /// <summary>Bộ thử: gọi thẳng cách cắt giữ phía đầu 0.</summary>
        internal static Duct CatGiuDau0Thu(Document doc, Duct o, XYZ p) => CatGiuDau0(doc, o, p);

        /// <summary>
        /// Bộ thử (anh 21/11 22:30: ống RAD 600x350 tầng 7 có tap Beveled vẫn không chia được; công cụ khác "chia được" vì xoá tap — journal):
        /// thử TỪNG thao tác trên một ống, mỗi thao tác một giao dịch LƯU THẬT (bắt lỗi Revit lúc lưu) rồi hoàn tác cả nhóm → biết thao tác nào
        /// làm Revit báo "Tap must be attached". Vị trí cắt tính từ đầu 0 của ống: s2 = ngoài mọi tap, s1 = giữa 2 tap xa nhau nhất.
        /// </summary>
        internal static List<string> ThiNghiemTapThu(Document doc, ElementId idOng)
        {
            var kq = new List<string>();
            if (!(doc.GetElement(idOng) is Duct o0) || !(o0.Location is LocationCurve lc0) || !(lc0.Curve is Line ln0)) { kq.Add("không phải ống thẳng"); return kq; }
            double L = ln0.Length / MmFt;
            var sTap = TapTrenOng(o0).Select(x => Tuple.Create(x.Item1, (x.Item2 - ln0.GetEndPoint(0)).DotProduct(ln0.Direction) / MmFt)).OrderBy(x => x.Item2).ToList();
            kq.Add("ống " + Compat.Id(idOng) + " dài " + Math.Round(L) + " · tap (từ đầu 0): " + string.Join(", ", sTap.Select(x => Math.Round(x.Item2) + " " + ((doc.GetElement(x.Item1) as FamilyInstance)?.Symbol.FamilyName ?? "?") + " " + Compat.Id(x.Item1))));
            if (sTap.Count == 0) return kq;
            double sMin = sTap.First().Item2, sMax = sTap.Last().Item2;
            bool tapPhiaDau0 = L - sMax > sMin;   // khoảng trống lớn hơn ở phía đầu 1 → cắt ngoài mọi tap ở đó, tap nằm phía đầu 0
            double s2 = tapPhiaDau0 ? (sMax + L) / 2 : sMin / 2;
            double s1 = -1, gap = 0;
            for (int i = 1; i < sTap.Count; i++)
                if (sTap[i].Item2 - sTap[i - 1].Item2 > gap) { gap = sTap[i].Item2 - sTap[i - 1].Item2; s1 = (sTap[i].Item2 + sTap[i - 1].Item2) / 2; }

            void Xoa()
            {
                CachDung.Clear(); CachLyDo.Clear(); TapLenhDaXoa.Clear(); HoTapHong.Clear(); HoTapTot.Clear(); SoLanHong.Clear(); HoTapDuoc.Clear();
            }
            void Thu(string ten, Action<Duct, List<TapGanLai>, List<Duct>> lam)
            {
                var ghi = new List<string>();
                Xoa();
                using (var tg = new TransactionGroup(doc, "X-MEP thí nghiệm"))
                {
                    tg.Start();
                    try
                    {
                        using (var t = new Transaction(doc, "X-MEP thí nghiệm"))
                        {
                            t.Start();
                            var bat = new BatLoiRevit(CanhBaoLaLoi);
                            var opt = t.GetFailureHandlingOptions();
                            opt.SetFailuresPreprocessor(bat);
                            opt.SetClearAfterRollback(true);
                            t.SetFailureHandlingOptions(opt);
                            ChanDoanThu = new List<string>();
                            bool lamDuoc = true;
                            try
                            {
                                var o = (Duct)doc.GetElement(idOng);
                                var ganLai = new List<TapGanLai>();
                                var ongs = new List<Duct> { o };
                                lam(o, ganLai, ongs);
                                if (ganLai.Count > 0)
                                {
                                    var tuyen = new TuyenOng();
                                    tuyen.Ong.Add(idOng);
                                    GanLaiTap(doc, ganLai, ongs, new KeHoachTuyen { T = tuyen });
                                }
                                doc.Regenerate();
                            }
                            catch (Exception ex) { lamDuoc = false; ghi.Add("LỖI LÚC LÀM: " + ex.GetType().Name + " — " + ex.Message); }
                            if (lamDuoc)
                            {
                                var st = t.Commit();
                                ghi.Add(st == TransactionStatus.Committed ? "LƯU ĐƯỢC" : "REVIT TỪ CHỐI LƯU");
                                foreach (var l in bat.Loi)
                                    ghi.Add("lỗi: " + CauRevit.Ngan(l.NoiDung) + " [" + string.Join(", ", l.Ids.Take(4).Select(i => i + " " + ((doc.GetElement(Compat.Id(i)) as FamilyInstance)?.Symbol.FamilyName ?? doc.GetElement(Compat.Id(i))?.GetType().Name ?? "đã mất"))) + "]");
                            }
                            else t.RollBack();
                            ghi.AddRange(ChanDoanThu.Select(s => "· " + s));
                        }
                    }
                    catch (Exception ex) { ghi.Add("LỖI: " + ex.Message); }
                    finally
                    {
                        ChanDoanThu = null;
                        if (tg.HasStarted() && !tg.HasEnded()) tg.RollBack();
                    }
                }
                kq.Add(ten + " → " + string.Join(" | ", ghi));
            }
            Connector Ben(Duct o, XYZ dau, out Connector c)
            {
                c = DauNoi(o).OrderBy(k => k.Origin.DistanceTo(dau)).First();
                return Doi(c);
            }
            void Co(Duct o, bool dau1)
            {
                var lc = (LocationCurve)o.Location;
                var ln = (Line)lc.Curve;
                XYZ e0 = ln.GetEndPoint(0), e1 = ln.GetEndPoint(1), u = ln.Direction;
                var ben = Ben(o, dau1 ? e1 : e0, out var c);
                if (ben != null) c.DisconnectFrom(ben);
                lc.Curve = dau1 ? Line.CreateBound(e0, e1 - u.Multiply(10 * MmFt)) : Line.CreateBound(e0 + u.Multiply(10 * MmFt), e1);
            }
            // cắt tại s (từ đầu 0); giuDau0 = ống gốc giữ phía đầu 0 (chép ống), không thì BreakCurve (ống gốc giữ phía đầu 1).
            // Tap phía thành ống mới: gỡ trước, gắn lại sau. Chèn mặt bích Revit tự chọn (không đổi family).
            void Cat(Duct o, double s, bool giuDau0, List<TapGanLai> ganLai, List<Duct> ongs)
            {
                var ln = (Line)((LocationCurve)o.Location).Curve;
                var e0 = ln.GetEndPoint(0);
                var p = e0 + ln.Direction.Multiply(s * MmFt);
                foreach (var x in TapTrenOng(o).ToList())
                {
                    double sx = (x.Item2 - e0).DotProduct(ln.Direction) / MmFt;
                    if (giuDau0 ? sx >= s : sx < s) GoTap(doc, x.Item1, ganLai);
                }
                Duct o2 = giuDau0 ? CatGiuDau0(doc, o, p) : (Duct)doc.GetElement(MechanicalUtils.BreakCurve(doc, o.Id, p));
                ongs.Add(o2);
                var c1 = DauNoi(o).OrderBy(c => c.Origin.DistanceTo(p)).First();
                var c2 = DauNoi(o2).OrderBy(c => c.Origin.DistanceTo(p)).First();
                doc.Create.NewUnionFitting(c1, c2);
            }

            // nhánh của từng tap: cỡ + tâm lệch trục ống chủ (theo phương đứng / ngang của mặt) → tràn mép mặt ống bao nhiêu
            {
                var u = ln0.Direction;
                var len = Math.Abs(u.Z) > 0.9 ? XYZ.BasisX : XYZ.BasisZ;   // ống ngang: "lên" = Z; ống đứng: lấy X
                var ngang = u.CrossProduct(len).Normalize();
                len = ngang.CrossProduct(u).Normalize();
                double R = (o0.get_Parameter(BuiltInParameter.RBS_CURVE_WIDTH_PARAM)?.AsDouble() ?? 0) / MmFt, C = (o0.get_Parameter(BuiltInParameter.RBS_CURVE_HEIGHT_PARAM)?.AsDouble() ?? 0) / MmFt;
                foreach (var x in sTap)
                {
                    if (!(doc.GetElement(x.Item1) is FamilyInstance tf) || tf.MEPModel?.ConnectorManager == null) continue;
                    foreach (Connector k in tf.MEPModel.ConnectorManager.Connectors)
                    {
                        if (!PhuKienTheoKieu.LaVatLy(k) || k.ConnectorType != ConnectorType.End) continue;
                        bool noiOngChu = false;
                        if (k.IsConnected) foreach (Connector r in k.AllRefs) if (r.Owner != null && r.Owner.Id.Equals(idOng)) noiOngChu = true;
                        if (noiOngChu) continue;
                        var cs = k.CoordinateSystem;
                        double w = k.Shape == ConnectorProfileType.Round ? 2 * k.Radius : k.Width, h = k.Shape == ConnectorProfileType.Round ? 2 * k.Radius : k.Height;
                        // nửa bề cao / bề ngang của nhánh chiếu lên 2 phương của mặt ống
                        double nuaLen = (Math.Abs(cs.BasisX.DotProduct(len)) * w + Math.Abs(cs.BasisY.DotProduct(len)) * h) / 2 / MmFt;
                        double nuaNgang = (Math.Abs(cs.BasisX.DotProduct(ngang)) * w + Math.Abs(cs.BasisY.DotProduct(ngang)) * h) / 2 / MmFt;
                        var d = k.Origin - ln0.GetEndPoint(0);
                        double zl = d.DotProduct(len) / MmFt, yn = d.DotProduct(ngang) / MmFt;
                        bool matBen = Math.Abs(cs.BasisZ.DotProduct(ngang)) > 0.7;   // nhánh đi ngang ra mặt bên → mặt cao C; không thì mặt trên / dưới → mặt rộng R
                        double nuaMat = matBen ? C / 2 : R / 2, lech = matBen ? zl : yn, nuaNhanh = matBen ? nuaLen : nuaNgang;
                        double tran = Math.Abs(lech) + nuaNhanh - nuaMat;
                        kq.Add("   tap " + Compat.Id(x.Item1) + ": nhánh " + k.Shape + " " + Math.Round(w / MmFt) + "x" + Math.Round(h / MmFt) + " · mặt " + (matBen ? "bên" : "trên/dưới")
                               + " · tâm nhánh lệch " + Math.Round(lech) + " · " + (tran > 0.5 ? "TRÀN mép mặt ống " + Math.Round(tran) + " mm" : "nằm gọn trong mặt (cách mép " + Math.Round(-tran) + ")"));
                    }
                }
            }

            Thu("0) đổi Comments (đối chứng)", (o, g, ongs) => o.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.Set("X-MEP thử"));
            Thu("8) ngắt + nối lại đầu 1 (không đổi hình)", (o, g, ongs) =>
            {
                var ln = (Line)((LocationCurve)o.Location).Curve;
                var ben = Ben(o, ln.GetEndPoint(1), out var c);
                if (ben == null) throw new InvalidOperationException("đầu 1 hở");
                c.DisconnectFrom(ben);
                c.ConnectTo(ben);
            });
            Thu("9) đổi rộng ống +1 mm", (o, g, ongs) =>
            {
                var p = o.get_Parameter(BuiltInParameter.RBS_CURVE_WIDTH_PARAM);
                p.Set(p.AsDouble() + 1 * MmFt);
            });
            Thu("10) đổi rộng +1 mm rồi trả lại", (o, g, ongs) =>
            {
                var p = o.get_Parameter(BuiltInParameter.RBS_CURVE_WIDTH_PARAM);
                double v = p.AsDouble();
                p.Set(v + 1 * MmFt);
                doc.Regenerate();
                p.Set(v);
            });
            Thu("1) co ống 10 mm ở đầu 1", (o, g, ongs) => Co(o, true));
            Thu("2) co ống 10 mm ở đầu 0", (o, g, ongs) => Co(o, false));
            Thu("3) cắt tại " + Math.Round(s2) + " ngoài mọi tap, tap ở yên ống gốc (" + (tapPhiaDau0 ? "chép ống" : "BreakCurve") + ")",
                (o, g, ongs) => Cat(o, s2, tapPhiaDau0, g, ongs));
            Thu("4) cắt tại " + Math.Round(s2) + " ngoài mọi tap, tap sang ống mới (gỡ + gắn lại hết)", (o, g, ongs) => Cat(o, s2, !tapPhiaDau0, g, ongs));
            if (s1 > 0)
            {
                Thu("5) cắt giữa 2 tap tại " + Math.Round(s1) + " — BreakCurve (gỡ + gắn lại tap phía đầu 0)", (o, g, ongs) => Cat(o, s1, false, g, ongs));
                Thu("6) cắt giữa 2 tap tại " + Math.Round(s1) + " — chép ống (gỡ + gắn lại tap phía đầu 1)", (o, g, ongs) => Cat(o, s1, true, g, ongs));
            }
            foreach (var x in sTap)
                Thu("7) gỡ + gắn lại tại chỗ tap " + Compat.Id(x.Item1) + " (không cắt)", (o, g, ongs) => GoTap(doc, x.Item1, g));
            Xoa();
            return kq;
        }

        /// <summary>Làm một tuyến theo kế hoạch (đọc lại tuyến từ mô hình — GiaoDich có thể làm lại lô sau khi hoàn tác).</summary>
        static void ThucHien(Document doc, KeHoachTuyen kh)
        {
            kh.Moi.Clear();
            kh.TapMoi.Clear();
            kh.TapThay.Clear();
            kh.TapNan.Clear();
            kh.DaXoa.Clear();
            kh.NhanhTap.Clear();
            kh.DangCho = false;   // chỉ KiemSau đạt mới bật lại
            kh.DaGop = 0;
            kh.DaCatGiuDau0 = false;
            var o = doc.GetElement(kh.T.DaiDien) as Duct ?? throw new InvalidOperationException(MAT_KHOI_MO_HINH);
            var t = DungTuyen(o, null, kh.T.Dau) ?? throw new InvalidOperationException("Không đọc được tuyến");
            var ganLai = new List<TapGanLai>();
            List<Duct> ongs = null;
            try
            {
                if (!kh.Bich.IsActive) { kh.Bich.Activate(); doc.Regenerate(); }
                // tap phải XOÁ (thò quá mức nắn / Revit đã từ chối ĐÚNG tap này lúc lưu ở lượt trước): xoá trước mọi thao tác, nhánh để hở (anh 23:45)
                foreach (var id in t.Tap.ToList())
                {
                    long so = Compat.Id(id);
                    if (kh.TapXoa.TryGetValue(so, out var lyDoXoa)) XoaTap(doc, id, lyDoXoa, kh);
                    else if (TapXoaHan.Contains(so)) XoaTap(doc, id, LY_DO_XOA_LUU, kh);
                }
                if (kh.DaXoa.Count > 0) { doc.Regenerate(); t = DungTuyen(o, null, kh.T.Dau) ?? throw new InvalidOperationException("Không đọc được tuyến sau khi xoá tap"); }
                // tap Revit đã từ chối lúc lưu ở lượt trước (tap rời khi ống chủ có mối mới): gỡ trước mọi thao tác, dựng lại / đổi family sau cùng
                foreach (var id in t.Tap) if (TapPhaiThay.Contains(Compat.Id(id))) GoTap(doc, id, ganLai);
                // 0) gộp bớt mối cũ thừa: bỏ mặt bích, nối liền 2 ống hai bên thành một (tap trên ống bị bỏ gỡ ra, gắn lại sau cùng) → đọc lại tuyến
                if (kh.BoMoi.Count > 0)
                {
                    if (kh.BoMoi.Any(i => i < 0 || i >= t.Moi.Count)) throw new InvalidOperationException("Tuyến đổi từ lúc lập kế hoạch — chạy lại");
                    foreach (var uId in kh.BoMoi.Select(i => t.Moi[i]).ToList()) { GopMoi(doc, uId, kh.T.DaiDien, ganLai); kh.DaGop++; }
                    doc.Regenerate();
                    t = DungTuyen(o, null, kh.T.Dau) ?? throw new InvalidOperationException("Không đọc được tuyến sau khi gộp mối");
                    if (t.Moi.Count != kh.Kq.SoMoi) throw new InvalidOperationException("Gộp mối cũ còn " + t.Moi.Count + "/" + kh.Kq.SoMoi + " mối");
                }
                // 1) mặt bích có sẵn: đúng family (đổi family bích = nối lại 2 ống hai bên → tap tràn mép trên 2 ống đó gỡ trước)
                foreach (var id in t.Moi)
                {
                    var u = (FamilyInstance)doc.GetElement(id);
                    if (u.Symbol.Id.Equals(kh.Bich.Id)) continue;
                    foreach (var c in DauNoi(u).ToList()) if (Doi(c)?.Owner is Duct ben) GoTapTran(doc, ben, ganLai);
                    u.ChangeTypeId(kh.Bich.Id);
                }
                if (kh.ChiDoiHo)
                {
                    if (ganLai.Count > 0)
                    {
                        GanLaiTap(doc, ganLai, t.Ong.Select(i => (Duct)doc.GetElement(i)).ToList(), kh);
                        foreach (var i in kh.Moi) ThuocTuyen[Compat.Id(i)] = kh.T.DaiDien;
                        foreach (var g in ganLai) GhiNhanhThuoc(kh, g.Nhanh);
                    }
                    GhiNhanhDaXoa(kh);
                    return;
                }
                // 2) dời mối có sẵn tới vị trí mới (dời lùi: đầu → cuối; dời tới: cuối → đầu — không đè nhau).
                //    Tap nằm giữa chỗ cũ và chỗ mới sẽ đổi ống chủ → gỡ trước, gắn lại sau cùng
                var dich = kh.Kq.MoiNoiMm;
                int n = Math.Min(t.Moi.Count, dich.Count);
                for (int i = 0; i < n; i++)
                {
                    double a = Math.Min(t.MoiCoSanMm[i], dich[i]), b = Math.Max(t.MoiCoSanMm[i], dich[i]);
                    if (b - a < 0.5) continue;
                    for (int j = 0; j < t.Tap.Count; j++)
                        if (t.TapMm[j] > a && t.TapMm[j] < b) GoTap(doc, t.Tap[j], ganLai);
                }
                var thuTu = Enumerable.Range(0, n).Where(i => dich[i] < t.MoiCoSanMm[i] - 0.5)
                    .Concat(Enumerable.Range(0, n).Where(i => dich[i] > t.MoiCoSanMm[i] + 0.5).Reverse()).ToList();
                foreach (var i in thuTu) ElementTransformUtils.MoveElement(doc, t.Moi[i], t.Huong.Multiply((dich[i] - t.MoiCoSanMm[i]) * MmFt));
                if (n > 0) doc.Regenerate();
                if (ChanDoanThu != null)
                    foreach (var i in thuTu)
                    {
                        // bộ thử: mối có sẵn có về đúng chỗ không (TẦNG 6 thử 21/11: mối sát tap chỉ dời được 25 / 460 mm)
                        var dm = DauNoi(doc.GetElement(t.Moi[i])).ToList();
                        if (dm.Count != 2) continue;
                        double that = ((dm[0].Origin + dm[1].Origin) / 2 - t.Dau).DotProduct(t.Huong) / MmFt;
                        if (Math.Abs(that - dich[i]) > 2)
                            ChanDoanThu.Add(Compat.Id(kh.T.DaiDien) + ": mối cũ " + i + " dời " + Math.Round(t.MoiCoSanMm[i]) + " → " + Math.Round(dich[i]) + " nhưng tới " + Math.Round(that)
                                            + " · đã gỡ " + ganLai.Count + " tap (" + string.Join(",", ganLai.Select(x => x.Ho)) + ")");
                    }
                // 3) mối mới: cắt ống tại từng vị trí còn lại + chèn mặt bích
                ongs = t.Ong.Select(i => (Duct)doc.GetElement(i)).ToList();
                for (int j = n; j < dich.Count; j++) ChenMoi(doc, ongs, t.Dau + t.Huong.Multiply(dich[j] * MmFt), kh.Bich, kh.Moi, ganLai, kh);
            }
            // tài liệu hỏng sau regenerate: KHÔNG bọc thành lỗi một tuyến — để thoát ra cho khung hoàn tác cả giao dịch
            catch (Autodesk.Revit.Exceptions.ApplicationException ex) when (!(ex is Autodesk.Revit.Exceptions.RegenerationFailedException))
            {
                throw new InvalidOperationException("Revit không chèn được bích (" + CauRevit.Ngan(ex.Message) + ")");
            }
            // 4) tap đã gỡ: dựng lại đúng type trên đốt chứa nó (không dựng được family cũ → đổi sang tap Revit dựng được), nối lại nhánh cũ
            if (ganLai.Count > 0) GanLaiTap(doc, ganLai, ongs ?? t.Ong.Select(i => (Duct)doc.GetElement(i)).ToList(), kh);
            // phần tử mới + nhánh tap thuộc tuyến này: Revit từ chối lưu vì chúng thì tách đúng tuyến
            foreach (var i in kh.Moi) ThuocTuyen[Compat.Id(i)] = kh.T.DaiDien;
            foreach (var g in ganLai) GhiNhanhThuoc(kh, g.Nhanh);
            GhiNhanhDaXoa(kh);
        }

        /// <summary>Nhánh (đang hở) của tap đã xoá cũng thuộc tuyến này: Revit từ chối lưu nêu ống nhánh vừa hở thì tách đúng tuyến, khỏi chia đôi lô.</summary>
        static void GhiNhanhDaXoa(KeHoachTuyen kh)
        {
            foreach (var x in kh.DaXoa) GhiNhanhThuoc(kh, x.Nhanh);
        }

        /// <summary>
        /// Ống nhánh tap → tuyến chứa tap, CHỈ khi nó chưa thuộc tuyến nào: nhánh là ống của tuyến khác đang chia (tuyến nhánh) thì giữ về tuyến
        /// đó — không thì lỗi của chính tuyến nhánh bị quy về tuyến chứa tap (làm lại sai tuyến, xoá oan tap đã dựng lại được).
        /// </summary>
        static void GhiNhanhThuoc(KeHoachTuyen kh, ElementId nhanh)
        {
            if (nhanh != null && !ThuocTuyen.ContainsKey(Compat.Id(nhanh))) ThuocTuyen[Compat.Id(nhanh)] = kh.T.DaiDien;
        }

        /// <summary>Ống nhánh <paramref name="nhanh"/> không thuộc tuyến nào khác <paramref name="kh"/> (chưa ghi, hoặc ghi về chính kh).</summary>
        static bool NhanhCuaRieng(KeHoachTuyen kh, ElementId nhanh)
            => nhanh != null && (!ThuocTuyen.TryGetValue(Compat.Id(nhanh), out var d) || d.Equals(kh.T.DaiDien));

        static readonly HashSet<BuiltInParameter> KhongChepThamSo = new HashSet<BuiltInParameter>
        {
            BuiltInParameter.IFC_GUID, BuiltInParameter.ELEM_PARTITION_PARAM, BuiltInParameter.PHASE_CREATED, BuiltInParameter.PHASE_DEMOLISHED,
            BuiltInParameter.ELEM_FAMILY_AND_TYPE_PARAM, BuiltInParameter.ELEM_FAMILY_PARAM, BuiltInParameter.ELEM_TYPE_PARAM, BuiltInParameter.SYMBOL_ID_PARAM,
            BuiltInParameter.FAMILY_LEVEL_PARAM, BuiltInParameter.INSTANCE_REFERENCE_LEVEL_PARAM, BuiltInParameter.INSTANCE_SCHEDULE_ONLY_LEVEL_PARAM,
            BuiltInParameter.SCHEDULE_LEVEL_PARAM, BuiltInParameter.INSTANCE_ELEVATION_PARAM, BuiltInParameter.INSTANCE_FREE_HOST_OFFSET_PARAM,
            BuiltInParameter.RBS_OFFSET_PARAM, BuiltInParameter.FAMILY_BASE_LEVEL_OFFSET_PARAM, BuiltInParameter.FAMILY_TOP_LEVEL_OFFSET_PARAM,
        };

        /// <summary>
        /// Gộp mối cũ <paramref name="uId"/>: xoá mặt bích + MỘT trong 2 ống hai bên, kéo dài ống còn lại tới đầu xa của ống bị xoá rồi nối lại phần tử
        /// đang cắm ở đó. Giữ ống đại diện của tuyến (GiaoDich theo id này); không thì ống nhiều tap hơn (ít tap phải gắn lại), bằng nhau thì ống dài hơn.
        /// Tap trên ống bị xoá: gỡ (ghi lại) để gắn lại sau cùng. Tag ống bị xoá: dựng lại cho ống giữ ở view chưa có tag của nó.
        /// </summary>
        static void GopMoi(Document doc, ElementId uId, ElementId daiDien, List<TapGanLai> ganLai)
        {
            var u = doc.GetElement(uId) as FamilyInstance ?? throw new InvalidOperationException(MAT_KHOI_MO_HINH);
            var du = DauNoi(u).ToList();
            var r0 = du.Count == 2 ? Doi(du[0]) : null;
            var r1 = du.Count == 2 ? Doi(du[1]) : null;
            if (!(r0?.Owner is Duct a) || !(r1?.Owner is Duct b)) throw new InvalidOperationException("Mặt bích cũ không nối 2 ống — không gộp được");
            bool giuA = a.Id.Equals(daiDien) ? true : b.Id.Equals(daiDien) ? false
                      : TapTrenOng(a).Count() != TapTrenOng(b).Count() ? TapTrenOng(a).Count() > TapTrenOng(b).Count()
                      : ((LocationCurve)a.Location).Curve.Length >= ((LocationCurve)b.Location).Curve.Length;
            var giu = giuA ? a : b;
            var bo = giuA ? b : a;
            var cBoGan = giuA ? r1 : r0;
            var cGiuGan = giuA ? r0 : r1;
            var cBoXa = DauNoi(bo).FirstOrDefault(c => c.Origin.DistanceTo(cBoGan.Origin) > 1 * MmFt) ?? throw new InvalidOperationException("Lỗi đầu nối ống — không gộp được");
            var cGiuXa = DauNoi(giu).FirstOrDefault(c => c.Origin.DistanceTo(cGiuGan.Origin) > 1 * MmFt) ?? throw new InvalidOperationException("Lỗi đầu nối ống — không gộp được");
            var benXa = Doi(cBoXa);
            XYZ diemXa = cBoXa.Origin, diemGiuXa = cGiuXa.Origin;
            // tap trên ống bị bỏ → gắn lại vào ống giữ sau cùng; tap tràn mép trên ống giữ (ống giữ sắp nối thêm) → gỡ luôn
            foreach (var x in TapTrenOng(bo).ToList()) GoTap(doc, x.Item1, ganLai);
            GoTapTran(doc, giu, ganLai);
            // tag của ống bị bỏ (view → tag) để dựng lại cho ống giữ
            var tags = new List<Tuple<ElementId, ElementId, bool, TagOrientation, XYZ>>();
            foreach (var i in bo.GetDependentElements(new ElementClassFilter(typeof(IndependentTag))))
                if (doc.GetElement(i) is IndependentTag tg) tags.Add(Tuple.Create(tg.GetTypeId(), tg.OwnerViewId, tg.HasLeader, tg.TagOrientation, tg.TagHeadPosition));
            if (benXa != null) cBoXa.DisconnectFrom(benXa);
            doc.Delete(new List<ElementId> { u.Id, bo.Id });
            // kéo dài ống giữ tới đầu xa ống bị bỏ, giữ nguyên chiều vẽ (đầu 0 vẫn là đầu 0)
            var lc = (LocationCurve)giu.Location;
            var ln = (Line)lc.Curve;
            bool dau0LaXa = ln.GetEndPoint(0).DistanceTo(diemGiuXa) <= ln.GetEndPoint(1).DistanceTo(diemGiuXa);
            lc.Curve = dau0LaXa ? Line.CreateBound(ln.GetEndPoint(0), diemXa) : Line.CreateBound(diemXa, ln.GetEndPoint(1));
            doc.Regenerate();
            if (benXa != null)
            {
                var cMoi = DauNoi(giu).OrderBy(c => c.Origin.DistanceTo(diemXa)).First();
                if (!cMoi.IsConnected && !benXa.IsConnected) cMoi.ConnectTo(benXa);
                if (!cMoi.IsConnected) throw new InvalidOperationException("Gộp mối cũ: không nối lại được đầu ống");
            }
            if (tags.Count > 0)
            {
                var coTag = new HashSet<long>();
                foreach (var i in giu.GetDependentElements(new ElementClassFilter(typeof(IndependentTag))))
                    if (doc.GetElement(i) is IndependentTag tg) coTag.Add(Compat.Id(tg.OwnerViewId));
                foreach (var tg in tags)
                {
                    if (!coTag.Add(Compat.Id(tg.Item2))) continue;   // view đã có tag ống giữ → không thêm tag trùng
                    try { IndependentTag.Create(doc, tg.Item1, tg.Item2, new Reference(giu), tg.Item3, tg.Item4, tg.Item5); }
                    catch (Autodesk.Revit.Exceptions.ApplicationException) { }
                }
            }
        }

        /// <summary>Family các tap đang gắn trên tuyến.</summary>
        static IEnumerable<string> HoTapCua(Document doc, TuyenOng t)
            => t.Tap.Select(i => (doc.GetElement(i) as FamilyInstance)?.Symbol.FamilyName).Where(h => h != null).Distinct();

        /// <summary>Nhánh tràn mép mặt ống quá mức này (mm) thì coi là tap tràn mép (0 = vừa khít mép, Revit vẫn nhận).</summary>
        const double TranChoPhepMm = 0.5;
        /// <summary>Tap thay có nhánh TRÒN thò quá mức này thì loại ngay (dự án thử 21/11: thò 25 lưu được, 70 bị từ chối) — dưới mức này để lúc lưu quyết.</summary>
        const double TranTronToiDaMm = 30;

        /// <summary>
        /// Nhánh của tap tràn ra NGOÀI mép mặt ống chủ bao nhiêu mm (≤ 0 = nằm gọn trong mặt). Thử trên bản chép dự án thử 21/11 22:45: tap tràn mép
        /// (Beveled nhánh 250x200 lệch 90 trên mặt 350 → tràn 15; ROD2 Ø150 lệch 90 trên mặt 250 → tràn 40; ROD2 Ø300 trên mặt 250 → 25) Revit
        /// để yên thì không sao, nhưng ống chủ vừa có mối nối mới (chèn bích khi cắt, dựng tap khác, đổi family bích bên cạnh) là Revit kiểm lại
        /// và báo "The Tap must be attached to duct" — công cụ khác gặp đúng lỗi này rồi xoá tap (journal anh 22:26). Tap hở nhánh: 0.
        /// </summary>
        static double TranMepMm(FamilyInstance tap, MEPCurve chu) => TranMepMm(tap, chu, out _, out _);

        static double TranMepMm(FamilyInstance tap, MEPCurve chu, out ConnectorProfileType hinhNhanh) => TranMepMm(tap, chu, out hinhNhanh, out _);

        static double TranMepMm(FamilyInstance tap, MEPCurve chu, out ConnectorProfileType hinhNhanh, out Element phanNhanh)
        {
            hinhNhanh = ConnectorProfileType.Invalid;
            phanNhanh = null;
            var cm = tap?.MEPModel?.ConnectorManager;
            var ce = chu == null ? null : DauNoi(chu).FirstOrDefault();
            if (cm == null || ce == null || ce.Shape != ConnectorProfileType.Rectangular || !(chu.Location is LocationCurve lc)) return 0;
            Connector nhanh = null;
            foreach (Connector k in cm.Connectors)
            {
                if (!PhuKienTheoKieu.LaVatLy(k) || k.ConnectorType != ConnectorType.End || !k.IsConnected) continue;
                foreach (Connector r in k.AllRefs)
                    if (r.Owner != null && !r.Owner.Id.Equals(chu.Id) && !r.Owner.Id.Equals(tap.Id) && r.ConnectorType != ConnectorType.Logical
                        && r.ConnectorType != ConnectorType.Curve && !(r.Owner is InsulationLiningBase)) { nhanh = k; phanNhanh = r.Owner; break; }
                if (nhanh != null) break;
            }
            if (nhanh == null) return 0;
            hinhNhanh = nhanh.Shape;
            // tiết diện ống chủ: bề rộng theo BasisX, bề cao theo BasisY của đầu nối ống
            XYZ bx = ce.CoordinateSystem.BasisX, by = ce.CoordinateSystem.BasisY;
            var cs = nhanh.CoordinateSystem;
            // nhánh đi ra theo BasisZ của đầu nối nhánh: pháp tuyến mặt theo bề rộng → mặt đó cao H (cắt ngang theo by), ngược lại mặt rộng W (theo bx)
            bool matCao = Math.Abs(cs.BasisZ.DotProduct(bx)) >= Math.Abs(cs.BasisZ.DotProduct(by));
            var e = matCao ? by : bx;
            double nuaMat = (matCao ? ce.Height : ce.Width) / 2;
            double w = nhanh.Shape == ConnectorProfileType.Round ? 2 * nhanh.Radius : nhanh.Width;
            double h = nhanh.Shape == ConnectorProfileType.Round ? 2 * nhanh.Radius : nhanh.Height;
            double nuaNhanh = (Math.Abs(cs.BasisX.DotProduct(e)) * w + Math.Abs(cs.BasisY.DotProduct(e)) * h) / 2;
            double lech = (nhanh.Origin - lc.Curve.GetEndPoint(0)).DotProduct(e);
            return (Math.Abs(lech) + nuaNhanh - nuaMat) / MmFt;
        }

        /// <summary>Nắn tối đa bấy nhiêu mm (anh 21/11 23:15 "tóm lại tối giờ vẫn chưa xử lý được" → tự nắn nhánh thò ≤ 20 mm).</summary>
        const double NanToiDaMm = 20;

        /// <summary>
        /// NẮN nhánh tap thò ra ngoài mặt ống chủ (tap đã gỡ, đầu ống nhánh đang trống): dời ĐẦU ống nhánh (ống thẳng) cắt ngang mặt ống chủ về phía
        /// trục ống, vừa đủ để nhánh nằm gọn trong mặt (thò + 0,5 mm); đầu kia của ống nhánh giữ nguyên. Cập nhật chỗ dựng tap (đầu nhánh, điểm gắn,
        /// tâm). Không nắn được (thò quá NanToiDaMm, nhánh không phải ống thẳng, đầu nhánh đang nối) → false.
        /// </summary>
        static bool NanNhanh(Document doc, TapGanLai g, MEPCurve chu)
        {
            if (g.NanMm > 0 || g.TranMm <= TranChoPhepMm || g.TranMm > NanToiDaMm) return false;
            if (!(doc.GetElement(g.Nhanh) is Duct nh) || !(nh.Location is LocationCurve lc) || !(lc.Curve is Line ln)) return false;
            if (ln.Length < 300 * MmFt) return false;   // ống nhánh quá ngắn: nắn đầu thì gãy góc ở đầu kia
            var c = DauNoiGan(nh, g.GocNhanh, 5);
            var ce = DauNoi(chu).FirstOrDefault();
            if (c == null || c.IsConnected || ce == null || !(chu.Location is LocationCurve lcChu)) return false;
            XYZ bx = ce.CoordinateSystem.BasisX, by = ce.CoordinateSystem.BasisY, bz = c.CoordinateSystem.BasisZ;
            var e = Math.Abs(bz.DotProduct(bx)) >= Math.Abs(bz.DotProduct(by)) ? by : bx;   // phương cắt ngang mặt ống chủ (như TranMepMm)
            double lech = (c.Origin - lcChu.Curve.GetEndPoint(0)).DotProduct(e);
            double nan = g.TranMm + 0.5;
            var v = e.Multiply((lech > 0 ? -nan : nan) * MmFt);
            XYZ p0 = ln.GetEndPoint(0), p1 = ln.GetEndPoint(1);
            bool dau0 = p0.DistanceTo(c.Origin) <= p1.DistanceTo(c.Origin);
            lc.Curve = dau0 ? Line.CreateBound(p0 + v, p1) : Line.CreateBound(p0, p1 + v);
            doc.Regenerate();
            g.GocNhanh += v;
            if (g.Diem != null) g.Diem += v;
            if (g.ViTri != null) g.ViTri += v;
            g.NanMm = nan;
            ChanDoanThu?.Add("nắn nhánh tap " + g.Ho + " " + Math.Round(nan, 1) + " mm (ống nhánh " + Compat.Id(nh.Id) + ")");
            return true;
        }

        /// <summary>Gỡ (ghi lại để dựng lại / đổi family sau) mọi tap TRÀN MÉP trên ống <paramref name="o"/> — trước khi ống có mối nối mới.</summary>
        static void GoTapTran(Document doc, Duct o, List<TapGanLai> ganLai)
        {
            foreach (var x in TapTrenOng(o).ToList())
                if (!ganLai.Any(g => g.Cu.Equals(x.Item1)) && doc.GetElement(x.Item1) is FamilyInstance ft && TranMepMm(ft, o) > TranChoPhepMm)
                    GoTap(doc, x.Item1, ganLai);
        }

        /// <summary>Tap gắn trên mặt ống <paramref name="o"/> (đầu nối kiểu Curve) + điểm gắn.</summary>
        static IEnumerable<Tuple<ElementId, XYZ>> TapTrenOng(Duct o)
        {
            foreach (Connector k in o.ConnectorManager.Connectors)
            {
                if (k.ConnectorType != ConnectorType.Curve || !k.IsConnected) continue;
                if (Doi(k)?.Owner is FamilyInstance tap) yield return Tuple.Create(tap.Id, k.Origin);
            }
        }

        /// <summary>Ghi lại tap (type, điểm gắn, nhánh, tham số, bảo ôn / lót, tag) rồi xoá — gắn lại bằng <see cref="GanLaiTap"/>.</summary>
        static void GoTap(Document doc, ElementId id, List<TapGanLai> ganLai)
        {
            if (ganLai.Any(g => g.Cu.Equals(id)) || !(doc.GetElement(id) is FamilyInstance tap)) return;
            // (bỏ chặn "family hỏng" 21/11 22:50: tap Revit không dựng lại được thì ĐỔI sang tap Revit dựng được — anh: "sao không đổi nó để loại trừ")
            var g = new TapGanLai { Cu = id, Type = tap.GetTypeId(), Ho = tap.Symbol.FamilyName, Ghim = tap.Pinned, Workset = tap.WorksetId, Pha = tap.CreatedPhaseId };
            g.TranMm = TranMepMm(tap, DoiTapChinh(tap));
            var cm = tap.MEPModel?.ConnectorManager;
            if (cm != null)
                foreach (Connector c in cm.Connectors)
                {
                    if (!PhuKienTheoKieu.LaVatLy(c) || !c.IsConnected) continue;
                    foreach (Connector r in c.AllRefs)
                    {
                        if (r.Owner == null || r.Owner.Id.Equals(id) || r.ConnectorType == ConnectorType.Logical || r.Owner is InsulationLiningBase) continue;
                        if (r.ConnectorType == ConnectorType.Curve) g.Diem = r.Origin;                       // mặt ống chính
                        else if (g.Nhanh == null) { g.Nhanh = r.Owner.Id; g.GocNhanh = r.Origin; }   // đầu nhánh
                    }
                }
            g.ViTri = (tap.Location as LocationPoint)?.Point;
            if (g.Diem == null) g.Diem = g.ViTri;
            // tap hở nhánh: NewTakeoffFitting cần đầu nhánh → nối tạm một đoạn ống 300 vào miệng tap, gắn lại xong thì xoá đoạn tạm
            if (g.Nhanh == null && cm != null)
            {
                Connector mieng = null;
                foreach (Connector c in cm.Connectors)
                    if (PhuKienTheoKieu.LaVatLy(c) && c.ConnectorType == ConnectorType.End && !c.IsConnected) { mieng = c; break; }
                var muc = DoiTapChinh(tap)?.ReferenceLevel?.Id;
                var dt = mieng == null ? null : new FilteredElementCollector(doc).OfClass(typeof(DuctType)).Cast<DuctType>().FirstOrDefault(x => x.Shape == mieng.Shape);
                if (mieng != null && dt != null && muc != null)
                {
                    var tam = Duct.Create(doc, dt.Id, muc, mieng, mieng.Origin + mieng.CoordinateSystem.BasisZ.Multiply(300 * MmFt));
                    g.Tam = g.Nhanh = tam.Id;
                    g.GocNhanh = mieng.Origin;
                }
            }
            if (g.Nhanh == null || g.Diem == null) throw new InvalidOperationException("Tap chưa nối nhánh — chia tay");
            if (ChanDoanThu != null)
            {
                g.ChuoiThamSo = new Dictionary<string, string>();
                foreach (Parameter p in tap.Parameters)
                    if (p?.Definition != null && !g.ChuoiThamSo.ContainsKey(p.Definition.Name)) g.ChuoiThamSo[p.Definition.Name] = p.AsValueString() ?? p.AsString() ?? "";
            }
            foreach (Parameter p in tap.Parameters)
            {
                if (p?.Definition == null || p.IsReadOnly || !p.HasValue) continue;
                var bip = (p.Definition as InternalDefinition)?.BuiltInParameter ?? BuiltInParameter.INVALID;
                // chép CẢ tham số dựng sẵn ghi được (vd "Takeoff Fixed Length" — tap mới lấy mặc định 150 thay vì 100 → đẩy đầu nhánh 50 mm, dự án thử 21/11),
                // trừ nhóm đổi type / mức / cao độ / workset / phase / IFC (đã xử riêng hoặc không được chép)
                if (KhongChepThamSo.Contains(bip)) continue;
                object v;
                switch (p.StorageType)
                {
                    case StorageType.Double: v = p.AsDouble(); break;
                    case StorageType.Integer: v = p.AsInteger(); break;
                    case StorageType.String: v = p.AsString(); break;
                    case StorageType.ElementId: v = p.AsElementId(); break;
                    default: continue;
                }
                g.ThamSo.Add(Tuple.Create(bip, p.IsShared ? p.GUID : (Guid?)null, p.Definition.Name, p.StorageType, v));
            }
            foreach (var i in InsulationLiningBase.GetInsulationIds(doc, id))
                if (doc.GetElement(i) is DuctInsulation di) g.BaoOn.Add(Tuple.Create(di.GetTypeId(), di.Thickness, false));
            foreach (var i in InsulationLiningBase.GetLiningIds(doc, id))
                if (doc.GetElement(i) is DuctLining dl) g.BaoOn.Add(Tuple.Create(dl.GetTypeId(), dl.Thickness, true));
            foreach (var i in tap.GetDependentElements(new ElementClassFilter(typeof(IndependentTag))))
                if (doc.GetElement(i) is IndependentTag tg)
                    g.Tag.Add(Tuple.Create(tg.GetTypeId(), tg.OwnerViewId, tg.HasLeader, tg.TagOrientation, tg.TagHeadPosition));
            if (tap.Pinned) tap.Pinned = false;
            ganLai.Add(g);
            doc.Delete(id);
        }

        /// <summary>Ống chính mà tap đang gắn (qua đầu nối Curve trên mặt ống).</summary>
        static MEPCurve DoiTapChinh(FamilyInstance tap)
        {
            var cm = tap.MEPModel?.ConnectorManager;
            if (cm == null) return null;
            foreach (Connector c in cm.Connectors)
            {
                if (!PhuKienTheoKieu.LaVatLy(c) || !c.IsConnected) continue;
                foreach (Connector r in c.AllRefs)
                    if (r.ConnectorType == ConnectorType.Curve && r.Owner is MEPCurve m) return m;
            }
            return null;
        }

        /// <summary>Dựng lại các tap đã gỡ: NewTakeoffFitting nối đầu nhánh cũ vào đốt ống chứa điểm gắn → đổi về đúng type → trả tham số, bảo ôn, tag.</summary>
        static void GanLaiTap(Document doc, List<TapGanLai> ganLai, List<Duct> ongs, KeHoachTuyen kh)
        {
            doc.Regenerate();
            foreach (var g in ganLai)
            {
                var chu = OngChua(ongs, g.Diem);
                if (chu == null)
                {
                    // điểm gắn tap không còn nằm trên đốt nào (rơi đúng mối / mối cũ dời không tới chỗ): CHƯA gọi NewTakeoffFitting cho tap này
                    // → không được để tap đã xoá: ném, cả tuyến hoàn tác, tap cũ còn nguyên (soát 22/11)
                    DemHong(g.Ho);
                    ChanDoanThu?.Add(Compat.Id(kh.T.DaiDien) + ": tap " + g.Ho + " — không thấy đoạn ống chứa tap, hoàn tác tuyến");
                    throw new InvalidOperationException("Không thấy đoạn ống chứa tap \"" + g.Ho + "\"");
                }
                // dựng lại trong SubTransaction riêng: không dựng được (nắn / đổi tap cũng không) → hoàn tác mọi thứ lần dựng này làm (ống nhánh
                // đã nắn về chỗ cũ, tap thử, luật tạm) và để tap ĐÃ XOÁ, nhánh hở cho anh nối lại (anh 21/11 23:45) — không bỏ cả tuyến nữa.
                // Chỉ khi NewTakeoffFitting đã thật sự được gọi cho CHÍNH tap này (g.DaThuDung); hỏng trước đó → ném, cả tuyến hoàn tác, tap còn nguyên
                FamilyInstance moi;
                string hoTam = null;
                using (var st = new SubTransaction(doc))
                {
                    st.Start();
                    try
                    {
                        moi = DungTap(doc, g, chu, out hoTam);
                        st.Commit();
                    }
                    // tài liệu hỏng sau regenerate (RegenerationFailedException) KHÔNG bắt: thoát ra cho khung hoàn tác cả giao dịch
                    catch (Exception ex) when ((ex is InvalidOperationException || ex is Autodesk.Revit.Exceptions.ApplicationException)
                                               && !(ex is Autodesk.Revit.Exceptions.RegenerationFailedException))
                    {
                        if (st.HasStarted() && !st.HasEnded()) st.RollBack();
                        if (!g.DaThuDung) throw new InvalidOperationException(ex.Message, ex);
                        if (g.Tam != null && doc.GetElement(g.Tam) != null) doc.Delete(g.Tam);
                        kh.DaXoa.Add(new TapDaXoa
                        {
                            Cu = Compat.Id(g.Cu), Ho = g.Ho, LyDo = g.TranMm > TranChoPhepMm ? LY_DO_XOA_THO : LY_DO_XOA_DUNG,
                            Nhanh = g.Tam != null ? null : g.Nhanh, Mieng = g.GocNhanh,
                        });
                        TapLenhDaXoa.Add(Compat.Id(g.Cu));
                        ChanDoanThu?.Add(Compat.Id(kh.T.DaiDien) + ": XOÁ tap " + g.Ho + " — dựng lại không được: " + ex.Message);
                        continue;
                    }
                }
                if (g.Tam != null && doc.GetElement(g.Tam) != null) doc.Delete(g.Tam);   // ống tạm của tap hở nhánh
                // Revit nêu ống nhánh → biết tap nào; nhánh là ống của tuyến khác đang chia thì không (lỗi của tuyến đó không được quy về tap này)
                else if (g.Tam == null && NhanhCuaRieng(kh, g.Nhanh)) kh.NhanhTap[Compat.Id(g.Nhanh)] = Compat.Id(g.Cu);
                // dựng lại được: id tap cũ mất vì được THAY, không phải bị xoá — lần xoá trước (lô đã hoàn tác) hết hiệu lực, KiemSau tuyến nhánh
                // cắm miệng tap này phải coi đầu hở là rời thật
                TapLenhDaXoa.Remove(Compat.Id(g.Cu));
                kh.TapMoi[g.Cu] = moi.Id;
                kh.Moi.Add(moi.Id);
                TapMoiCuaHo[Compat.Id(moi.Id)] = g.Ho;
                TapMoiCuaCu[Compat.Id(moi.Id)] = Compat.Id(g.Cu);
                if (g.HoThay != null) kh.TapThay.Add(Tuple.Create(g.Ho, g.HoThay, g.DichNhanhMm, moi.Id));
                if (g.NanMm > 0) kh.TapNan.Add(Tuple.Create(g.Ho, g.NanMm, g.Nhanh, moi.Id));
                TraLaiTap(doc, moi, g);
                if (ChanDoanThu != null)
                {
                    // bộ thử: tap mới có đúng chỗ cũ không (điểm gắn trên ống chính + đầu nhánh)
                    doc.Regenerate();
                    XYZ diem = null, dauNhanh = null;
                    foreach (Connector c in moi.MEPModel.ConnectorManager.Connectors)
                    {
                        if (!PhuKienTheoKieu.LaVatLy(c) || !c.IsConnected) continue;
                        foreach (Connector r in c.AllRefs)
                        {
                            if (r.Owner == null || r.Owner.Id.Equals(moi.Id) || r.ConnectorType == ConnectorType.Logical || r.Owner is InsulationLiningBase) continue;
                            if (r.ConnectorType == ConnectorType.Curve) diem = r.Origin; else if (r.Owner.Id.Equals(g.Nhanh)) dauNhanh = r.Origin;
                        }
                    }
                    var viTri = (moi.Location as LocationPoint)?.Point;
                    ChanDoanThu.Add(Compat.Id(kh.T.DaiDien) + ": gắn lại tap " + g.Ho + (hoTam != null ? " (dựng bằng " + hoTam + " rồi đổi)" : "") + (g.Tam != null ? " (hở nhánh)" : "")
                                    + (moi.GetTypeId().Equals(g.Type) ? "" : " SAI TYPE")
                                    + " · tâm lệch " + (viTri == null || g.ViTri == null ? "?" : Math.Round(viTri.DistanceTo(g.ViTri) / MmFt, 1).ToString()) + " mm · điểm gắn lệch "
                                    + (diem == null ? "?" : Math.Round(diem.DistanceTo(g.Diem) / MmFt, 1).ToString()) + " mm · đầu nhánh lệch "
                                    + (dauNhanh == null ? "RỜI" : Math.Round(dauNhanh.DistanceTo(g.GocNhanh) / MmFt, 1).ToString()) + " mm · nối " + PhuKienTheoKieu.SoNoiTatCa(moi));
                }
            }
        }

        /// <summary>
        /// Dựng tap ĐÚNG type cũ nối đầu nhánh vào ống <paramref name="chu"/>. Lần 1: NewTakeoffFitting (Revit lấy family theo luật Junctions của
        /// Duct Type) rồi đổi type — đổi family phụ kiện MEP có thể THAY phần tử (id mới) hoặc không đổi được. Lần 2 (sai kiểu / Revit không dựng
        /// được): đưa TẠM type tap cũ lên đầu luật Junctions của Duct Type ống chủ → Revit dựng thẳng đúng family, xong trả luật như cũ.
        /// </summary>
        static FamilyInstance DungTap(Document doc, TapGanLai g, Duct chu, out string hoTam)
        {
            hoTam = null;
            string loi = null, hoRevit = null, sai = null;
            var taoRa = new List<ElementId>();   // mọi tap lần này tạo ra (kể cả cái Revit thay khi đổi family) — hỏng thì xoá hết
            FamilyInstance Tao()
            {
                // đầu nhánh: đầu nối trống của phần tử nhánh gần chỗ cũ nhất (lần thử trước có thể đã đẩy nó đi — kiểm Dat sẽ loại)
                var nhanh = DauNoiGan(doc.GetElement(g.Nhanh), g.GocNhanh, 200) ?? throw new InvalidOperationException("Không gắn lại được tap \"" + g.Ho + "\" (mất đầu nhánh)");
                g.DaThuDung = true;   // từ đây hỏng mới được để tap đã xoá (GanLaiTap)
                var m = doc.Create.NewTakeoffFitting(nhanh, chu);
                taoRa.Add(m.Id);
                return m;
            }
            // điểm gắn của tap trên mặt ống chủ (đầu nối Curve của ống chủ nối với tap) — null nếu tap không gắn vào ống chủ
            XYZ DiemGan(FamilyInstance m)
            {
                foreach (Connector k in m.MEPModel.ConnectorManager.Connectors)
                {
                    if (!PhuKienTheoKieu.LaVatLy(k) || !k.IsConnected) continue;
                    foreach (Connector r in k.AllRefs)
                        if (r.ConnectorType == ConnectorType.Curve && r.Owner != null && r.Owner.Id.Equals(chu.Id)) return r.Origin;
                }
                return null;
            }
            // tap mới chỉ được nhận khi: đúng type cũ, nối cả ống chủ lẫn nhánh, tâm + điểm gắn + đầu nhánh không xê dịch — Revit dựng family khác
            // rồi đổi về thường làm rời tap, ĐẨY đầu ống nhánh 50–75 mm hoặc dời điểm gắn 75 mm (dự án thử 21/11 — lúc lưu Revit báo tap rời)
            // → thà hoàn tác tuyến còn hơn làm lệch mô hình. Trước khi kiểm: trả tham số tap cũ (dài cổ "Takeoff Fixed Length"…)
            bool Dat(FamilyInstance m, bool kiemType = true)
            {
                if (m == null || !m.IsValidObject) { sai = "mất"; return false; }
                if (kiemType && !m.GetTypeId().Equals(g.Type)) { sai = "sai type"; return false; }
                if (kiemType) TraThamSo(m, g);
                doc.Regenerate();
                if (PhuKienTheoKieu.SoNoiTatCa(m) < 2) { sai = "nối " + PhuKienTheoKieu.SoNoiTatCa(m); return false; }
                // nhánh đã nắn (ống nhánh hơi xiên): Revit đặt tâm / dài cổ tap lệch 1–3 mm theo độ xiên (dự án thử 21/11: tâm lệch 2, cổ 100 → 102,3)
                // → không xét tâm, điểm gắn cho 3 mm; đầu nhánh vẫn phải đúng chỗ đã nắn
                var vt = (m.Location as LocationPoint)?.Point;
                if (g.NanMm <= 0 && vt != null && g.ViTri != null && vt.DistanceTo(g.ViTri) > 1 * MmFt) { sai = "tâm lệch " + Math.Round(vt.DistanceTo(g.ViTri) / MmFt) + " mm"; return false; }
                var dg = DiemGan(m);
                // nhánh đã nắn: tap vát dựng lại trên nhánh hơi xiên — Revit đặt thân vát khác chỗ cũ 50–100 mm dọc ống (lật tap không về được,
                // dự án thử 21/11 23:32) → điểm gắn cho tới DichGanToiDaMm; đầu nhánh vẫn phải đúng chỗ đã nắn; lúc lưu Revit kiểm tap lần nữa
                double ganChoPhep = (g.NanMm > 0 ? DichGanToiDaMm : 2) * MmFt;
                if (dg == null || (g.Diem != null && dg.DistanceTo(g.Diem) > ganChoPhep)) { sai = dg == null ? "không gắn ống chủ" : "điểm gắn lệch " + Math.Round(dg.DistanceTo(g.Diem) / MmFt) + " mm"; return false; }
                var c = DauNoiGan(doc.GetElement(g.Nhanh), g.GocNhanh, 200);
                double lech = c == null ? double.MaxValue : c.Origin.DistanceTo(g.GocNhanh);
                if (lech > 1 * MmFt) { sai = c == null ? "mất đầu nhánh" : "đầu nhánh lệch " + Math.Round(lech / MmFt) + " mm"; return false; }
                foreach (Connector r in c.AllRefs) if (r.Owner != null && r.Owner.Id.Equals(m.Id)) return true;
                sai = "nhánh không nối tap";
                return false;
            }
            // ĐỔI family (anh 21/11 22:50 "Beveled là gì, sao không đổi nó để loại trừ"): tap Revit chọn theo luật Junctions của ống chủ (tap chuẩn
            // dự án), trả tham số tap cũ; nhận khi nối đủ ống chủ + nhánh, điểm gắn và đầu nhánh dời không quá mức tràn mép + DichThayThemMm
            // (tap cũ tràn mép thì Revit đẩy tap mới vào gọn mặt ống — nhánh dời đúng chừng đó). Bảng kết quả báo đổi gì, dời bao nhiêu.
            bool DatThay(FamilyInstance m)
            {
                if (m == null || !m.IsValidObject) { sai = "mất"; return false; }
                TraThamSo(m, g);
                doc.Regenerate();
                if (PhuKienTheoKieu.SoNoiTatCa(m) < 2) { sai = "tap " + m.Symbol.FamilyName + " nối " + PhuKienTheoKieu.SoNoiTatCa(m); return false; }
                // đầu nhánh = đầu nối của phần tử nhánh ĐANG NỐI với tap mới (nhánh ngắn: đầu kia có khi gần chỗ cũ hơn — dự án thử 21/11)
                Connector c = null;
                var cmNh = (doc.GetElement(g.Nhanh) as MEPCurve)?.ConnectorManager ?? (doc.GetElement(g.Nhanh) as FamilyInstance)?.MEPModel?.ConnectorManager;
                if (cmNh != null)
                    foreach (Connector k in cmNh.Connectors)
                    {
                        if (!PhuKienTheoKieu.LaVatLy(k) || !k.IsConnected) continue;
                        foreach (Connector r in k.AllRefs) if (r.Owner != null && r.Owner.Id.Equals(m.Id)) c = k;
                    }
                if (c == null) { sai = "nhánh không nối tap " + m.Symbol.FamilyName; return false; }
                // nhánh dời DỌC trục nhánh (tap mới dài / ngắn hơn: ống nhánh chỉ dài / ngắn lại) và NGANG (Revit đẩy tap vào gọn mặt ống: ống nhánh lệch)
                var d = c.Origin - g.GocNhanh;
                var bz = c.CoordinateSystem.BasisZ;
                double doc_ = Math.Abs(d.DotProduct(bz)) / MmFt, ngang = (d - bz.Multiply(d.DotProduct(bz))).GetLength() / MmFt;
                double ngangChoPhep = Math.Min(DichNgangToiDaMm, Math.Max(0, g.TranMm) + DichThayThemMm);
                var dg = DiemGan(m);
                double dichGan = dg == null || g.Diem == null ? double.MaxValue : dg.DistanceTo(g.Diem) / MmFt;
                ChanDoanThu?.Add("đổi tap " + g.Ho + " → " + m.Symbol.FamilyName + " · tràn mép " + Math.Round(g.TranMm) + " · nhánh dời dọc " + Math.Round(doc_, 1)
                                 + " ngang " + Math.Round(ngang, 1) + " · điểm gắn dời " + (dg == null ? "?" : Math.Round(dichGan, 1).ToString()) + " mm");
                if (ngang > ngangChoPhep || doc_ > DichDocToiDaMm || dichGan > DichGanToiDaMm)
                {
                    sai = "đổi sang tap " + m.Symbol.FamilyName + " thì nhánh lệch " + Math.Round(ngang > ngangChoPhep ? ngang : doc_ > DichDocToiDaMm ? doc_ : dichGan) + " mm";
                    return false;
                }
                // tap mới VẪN tràn mép: Revit nhận lúc dựng nhưng lúc LƯU báo tap rời (thử 21/11 22:58: Beveled → 01.REC Tap, nhánh 250x200 vẫn thò
                // 15 mm) → loại ngay, khỏi để cả lô bị từ chối. Nhánh TRÒN Revit nới hơn (ROD2 Ø300 thò 25 mm đổi sang 01.REC Tap lưu được, thò 70
                // thì không) → chỉ loại khi thò quá TranTronToiDaMm, còn lại để lúc lưu quyết
                double tranMoi = TranMepMm(m, chu, out var hinhMoi);
                if (tranMoi > (hinhMoi == ConnectorProfileType.Round ? TranTronToiDaMm : TranChoPhepMm))
                {
                    sai = "nhánh thò ra ngoài mặt ống " + Math.Round(tranMoi) + " mm, đổi tap vẫn vậy";
                    return false;
                }
                g.HoThay = m.Symbol.FamilyName;
                g.DichNhanhMm = ngang;
                return true;
            }
            // tap vát dựng lại trên nhánh đã nắn: Revit có khi LẬT chiều vát → điểm gắn lệch 52–80 mm (dự án thử 21/11 23:30). Xoay tap 180° quanh trục
            // nhánh (như nút "Flip Takeoff") rồi kiểm lại; không được thì thôi
            bool LatLai(FamilyInstance m)
            {
                if (g.NanMm <= 0 || m == null || !m.IsValidObject || sai == null || !sai.StartsWith("điểm gắn lệch")) return false;
                try
                {
                    Connector cn = null;
                    foreach (Connector k in m.MEPModel.ConnectorManager.Connectors)
                    {
                        if (!PhuKienTheoKieu.LaVatLy(k) || !k.IsConnected) continue;
                        foreach (Connector r in k.AllRefs) if (r.Owner != null && r.Owner.Id.Equals(g.Nhanh)) cn = k;
                    }
                    if (cn == null) return false;
                    ElementTransformUtils.RotateElement(doc, m.Id, Line.CreateUnbound(cn.Origin, cn.CoordinateSystem.BasisZ), Math.PI);
                    doc.Regenerate();
                    bool ok = Dat(m);
                    ChanDoanThu?.Add("lật tap " + g.Ho + " 180° quanh trục nhánh: " + (ok ? "ĐẠT" : "chưa (" + sai + ")"));
                    return ok;
                }
                catch (Autodesk.Revit.Exceptions.ApplicationException ex) when (!(ex is Autodesk.Revit.Exceptions.RegenerationFailedException)) { sai = "lật tap: " + ex.Message; return false; }
            }
            void BoHet()
            {
                bool xoa = false;
                foreach (var id in taoRa) if (doc.GetElement(id) != null) { doc.Delete(id); xoa = true; }   // tap hỏng: bỏ, đầu nhánh trống lại
                taoRa.Clear();
                if (xoa) doc.Regenerate();   // đầu nhánh hết "đang nối" trước lần dựng sau (không thì Revit báo Failed to insert takeoff)
            }
            FamilyInstance Giu(FamilyInstance m)
            {
                foreach (var id in taoRa) if (!id.Equals(m.Id) && doc.GetElement(id) != null) doc.Delete(id);   // cái tạm Revit để sót
                taoRa.Clear();
                HoTapDuoc.Add(g.Ho);
                return m;
            }

            var dongHo = System.Diagnostics.Stopwatch.StartNew();
            // nhánh thò ra ngoài mặt ống ≤ 20 mm: nắn đầu ống nhánh vào gọn mặt ống trước, rồi dựng tap như tap thường (anh 21/11 23:15)
            NanNhanh(doc, g, chu);
            // cách đã biết trong lệnh này cho (type tap, type ống chủ, dáng nhánh, tràn mép?): A / B / D (đổi family) — CHỈ để chọn thứ tự thử
            // (đã biết D: xét D trước, đạt thì khỏi B chậm ~1 s mỗi tap — dự án thử 21/11: 106 lần / 110 s). Theo LOẠI nên KHÔNG bao giờ kết luận
            // "không dựng được": tap cùng loại khác chỗ vẫn dựng được (ROD 1 hỏng / 29 được) — "không cách nào" ghi theo TỪNG tap cũ (CachLyDo)
            bool tran = g.TranMm > TranChoPhepMm && g.NanMm <= 0;
            var dnBiet = DauNoiGan(doc.GetElement(g.Nhanh), g.GocNhanh, 200);
            // tap đã nắn / còn tràn: khoá RIÊNG — không để cách dựng hỏng của tap nhánh xiên áp sang tap thường cùng family + type ống
            // (dự án thử 21/11 23:17: một Beveled nắn hỏng → 'X' → 4 Beveled bình thường cùng type ống báo "không gắn lại được")
            var khoaCach = Compat.Id(g.Type) + "|" + Compat.Id(chu.GetTypeId()) + "|" + (dnBiet == null ? "?" : dnBiet.Shape.ToString())
                           + (tran ? "|tràn" + Math.Round(g.TranMm) : g.NanMm > 0 ? "|nắn" + Math.Round(g.NanMm) : "");
            CachDung.TryGetValue(khoaCach, out var biet);
            string LyDoCuoi() => tran
                ? LyDoNhanhTho(g.Ho, g.TranMm)
                : "Không gắn lại được tap \"" + g.Ho + "\"" + (sai != null && sai.StartsWith("đổi sang") ? " (" + sai + ")" : loi == null ? "" : " (" + CauRevit.Ngan(loi) + ")");
            // CHÍNH tap này đã thử hết A/B/D trong lượt này mà hỏng (GiaoDich làm lại lô): báo ngay, cùng lý do — lượt sau cắt khác thì thử lại.
            // Khoá theo cả bối cảnh (phần tử nhánh, dài đốt chủ, mức nắn): lần làm lại thiếu tuyến nhánh đã cắt nhánh ngắn đi → nhánh khác → thử thật
            double daiChu = (chu.Location as LocationCurve)?.Curve.Length / MmFt ?? 0;
            var khoaTap = Compat.Id(g.Cu) + "|" + (g.Nhanh == null ? 0 : Compat.Id(g.Nhanh)) + "|" + Math.Round(daiChu) + "|" + Math.Round(g.NanMm, 1);
            if (CachLyDo.TryGetValue(khoaTap, out var lyDoX))
            {
                g.DaThuDung = true;
                throw new InvalidOperationException(lyDoX);
            }
            bool daThuD = false;
            try
            {
                // A) dựng theo luật Junctions sẵn có: Revit chọn đúng family cũ (đa số) → trả tham số → kiểm. Revit chọn family KHÁC mà tap cũ
                //    tràn mép / đã biết phải đổi (D) → xét luôn tap đó làm tap thay (khỏi dựng lại lần nữa)
                if (biet == '\0' || biet == 'A' || biet == 'D')
                {
                    try
                    {
                        var m = Tao();
                        if (m.GetTypeId().Equals(g.Type)) { if (Dat(m) || LatLai(m)) { CachDung[khoaCach] = 'A'; return Giu(m); } }
                        else if (m.IsValidObject)
                        {
                            hoRevit = m.Symbol.FamilyName;
                            // đã nắn nhánh: nhận luôn tap Revit chọn (tap chuẩn dự án) — dựng lại Beveled trên nhánh xiên thì Revit lật chiều vát,
                            // điểm gắn lệch 52–80 mm (dự án thử 21/11 23:28); anh: "đổi nó để loại trừ"
                            if (tran || biet == 'D' || g.NanMm > 0)
                            {
                                daThuD = true;
                                if (DatThay(m)) { CachDung[khoaCach] = 'D'; return Giu(m); }
                            }
                        }
                    }
                    catch (Autodesk.Revit.Exceptions.ApplicationException ex) when (!(ex is Autodesk.Revit.Exceptions.RegenerationFailedException)) { loi = ex.Message; }
                    BoHet();
                }

                // B) Revit chọn family khác: đưa TẠM type tap cũ lên đầu luật Junctions (mọi cỡ) của Duct Type ống chủ → Revit dựng thẳng
                //    đúng family (không đổi family sau — đổi family là tap rời / nhánh bị đẩy), xong trả luật như cũ (cùng giao dịch).
                //    Tap cũ tràn mép: Revit không bao giờ dựng lại đúng family đó ở chỗ đó (thử 21/11) → bỏ B, C, sang D.
                //    Đã biết 'D' theo LOẠI: D chạy trước (trong A); D hỏng cho CHÍNH tap này thì vẫn thử B — 'D' chỉ đổi thứ tự, không loại B
                //    (lý do hỏng như "đầu nhánh lệch 3 mm" là theo từng tap)
                var rpm = (doc.GetElement(chu.GetTypeId()) as DuctType)?.RoutingPreferenceManager;
                if (rpm != null && !tran && g.NanMm <= 0)
                {
                    bool daThem = false;
                    try
                    {
                        var luat = new RoutingPreferenceRule(g.Type, "X-MEP tạm");
                        luat.AddCriterion(PrimarySizeCriterion.All());
                        rpm.AddRule(RoutingPreferenceRuleGroupType.Junctions, luat, 0);
                        daThem = true;
                        var m = Tao();
                        if (m.GetTypeId().Equals(g.Type) && Dat(m)) { CachDung[khoaCach] = 'B'; hoTam = (hoRevit ?? "lỗi") + " → luật tạm"; return Giu(m); }
                        if (m.IsValidObject && !m.GetTypeId().Equals(g.Type)) { hoRevit = m.Symbol.FamilyName; sai = "luật tạm vẫn ra " + hoRevit; }
                    }
                    // tài liệu hỏng sau regenerate: KHÔNG gỡ luật (đọc / sửa tài liệu lúc này là sai — RemoveRule ném thì lỗi gốc bị che); hoàn tác
                    // giao dịch đã bỏ luật tạm
                    catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { daThem = false; throw; }
                    catch (Autodesk.Revit.Exceptions.ApplicationException ex) { loi = ex.Message; }
                    finally
                    {
                        if (daThem) rpm.RemoveRule(RoutingPreferenceRuleGroupType.Junctions, 0);
                    }
                    ChanDoanThu?.Add("gắn lại tap " + g.Ho + " luật tạm chưa đạt: " + (sai ?? "") + (loi == null ? "" : " · " + loi) + ThamSoKhac(doc, g, taoRa));
                    BoHet();
                }

                // (bỏ cách C "dựng family Revit chọn rồi đổi type về family cũ" 21/11 22:55: kiểm ngay thì đạt nhưng lúc LƯU Revit báo
                //  "Changing the family for a MEP fitting…" / tap rời → cả lô bị từ chối. Đổi family = đổi hẳn (D), báo trên bảng kết quả)

                // D) family cũ không dựng lại được ở chỗ này (tap tràn mép, bản nạp trùng "…2", "…1") → đổi sang tap Revit dựng được
                if (!daThuD)
                {
                    try
                    {
                        var m = Tao();
                        if (m.IsValidObject && !m.GetTypeId().Equals(g.Type))
                        {
                            hoRevit = m.Symbol.FamilyName;
                            if (DatThay(m)) { CachDung[khoaCach] = 'D'; return Giu(m); }
                        }
                        else if (m.IsValidObject && (Dat(m) || LatLai(m))) { CachDung[khoaCach] = 'A'; return Giu(m); }
                    }
                    catch (Autodesk.Revit.Exceptions.ApplicationException ex) when (!(ex is Autodesk.Revit.Exceptions.RegenerationFailedException)) { loi = ex.Message; }
                    BoHet();
                }
                // không cách nào cho CHÍNH tap này (đã gọi NewTakeoffFitting): lần làm lại của nó trong lượt này báo ngay, cùng lý do. KHÔNG ghi gì
                // vào CachDung (theo loại) — tap cùng loại khác chỗ vẫn phải được thử thật
                var lyDoCuoi = LyDoCuoi();
                if (g.DaThuDung) CachLyDo[khoaTap] = lyDoCuoi;
                DemHong(g.Ho);
                if (ChanDoanThu != null)
                {
                    var nh = doc.GetElement(g.Nhanh);
                    var dn = DauNoiGan(nh, g.GocNhanh, 200);
                    var lc = chu.Location as LocationCurve;
                    double s = lc == null ? 0 : (g.Diem - lc.Curve.GetEndPoint(0)).DotProduct((lc.Curve.GetEndPoint(1) - lc.Curve.GetEndPoint(0)).Normalize());
                    ChanDoanThu.Add("gắn lại tap " + g.Ho + " KHÔNG ĐẠT: " + (sai ?? "") + (loi == null ? "" : " · " + loi) + (hoRevit == null ? "" : " · Revit dựng " + hoRevit)
                                    + " · nhánh " + (nh?.Category?.Name ?? "?") + " " + (dn == null ? "không đầu nối" : dn.Shape + (dn.IsConnected ? " ĐANG NỐI" : " trống"))
                                    + " · ống chủ dài " + Math.Round((lc?.Curve.Length ?? 0) / MmFt) + ", tap cách đầu 0 " + Math.Round(s / MmFt) + ThamSoKhac(doc, g, taoRa));
                }
                throw new InvalidOperationException(lyDoCuoi);
            }
            finally { ThoiGianGanTap += dongHo.Elapsed; SoTapGan++; }
        }

        /// <summary>Tap đổi family: đầu nhánh được lệch NGANG thêm tối đa bấy nhiêu mm ngoài mức tràn mép (Revit đẩy tap vào gọn mặt ống)…</summary>
        const double DichThayThemMm = 5;
        /// <summary>…nhưng không quá mức này (tràn nhiều = nhánh to hơn mặt ống / đặt lệch hẳn: anh chỉnh tay, tool không tự kéo lệch nhánh).</summary>
        const double DichNgangToiDaMm = 20;
        /// <summary>Đầu nhánh dời DỌC trục nhánh (tap mới dài / ngắn hơn — ống nhánh chỉ dài / ngắn lại, không lệch) tối đa.</summary>
        const double DichDocToiDaMm = 100;
        /// <summary>Điểm gắn trên ống chủ dời tối đa (tap vát / tap thẳng định nghĩa điểm gắn khác nhau — chỉ chặn trường hợp nhảy chỗ).</summary>
        const double DichGanToiDaMm = 150;
        /// <summary>
        /// Tap CŨ đã thử dựng lại thật (NewTakeoffFitting, đủ A/B/D) mà không cách nào → lý do. Khoá: id tap cũ | id phần tử nhánh | dài đốt chủ |
        /// mức nắn — chỉ lần làm lại của CHÍNH tap đó trong cùng bối cảnh (GiaoDich làm lại lô) báo ngay; nhánh / đốt khác thì thử thật.
        /// Xoá đầu mỗi lượt (lượt 2–3 cắt khác → hình học khác).
        /// </summary>
        static readonly Dictionary<string, string> CachLyDo = new Dictionary<string, string>();
        /// <summary>Lượt đang chạy: tuyến → id tap CŨ Revit nêu khi từ chối lưu (nêu thẳng / qua tap dựng lại / qua ống nhánh của nó) — lượt 3 chỉ xoá các tap này.</summary>
        static readonly Dictionary<long, HashSet<long>> TapNeuLuot = new Dictionary<long, HashSet<long>>();
        /// <summary>
        /// Lượt đang chạy: tuyến có phần tử nêu trong câu "Tap must be attached" mà câu đó không quy được về tap nào (của tuyến nào) — lượt 3 lùi về xoá
        /// mọi tap TapPhaiThay của tuyến. Câu kết nối chung / câu đã quy được tap không đưa tuyến vào đây.
        /// </summary>
        static readonly HashSet<long> TuyenTapKhongRo = new HashSet<long>();
        /// <summary>Id tap lệnh này đã xoá (XoaTap / GanLaiTap) — KiemSau: đầu tuyến hở vì tap ở đó đã bị xoá thì không coi là rời đầu.</summary>
        static readonly HashSet<long> TapLenhDaXoa = new HashSet<long>();
        /// <summary>Tap cũ Revit đã từ chối lúc lưu (tap rời khi ống chủ có mối mới) — lượt sau gỡ trước, dựng lại / đổi family sau cùng.</summary>
        static readonly HashSet<long> TapPhaiThay = new HashSet<long>();
        /// <summary>Tuyến Revit từ chối LƯU (không phải lỗi lúc làm) — lượt 2 làm lại.</summary>
        static readonly HashSet<long> TuyenTuChoi = new HashSet<long>();
        /// <summary>Tap dựng lại (id mới) → family tap cũ: Revit từ chối lưu nêu tap mới (đã mất sau hoàn tác) vẫn biết family nào.</summary>
        static readonly Dictionary<long, string> TapMoiCuaHo = new Dictionary<long, string>();
        /// <summary>Tuyến → family tap Revit nêu khi từ chối lưu (câu báo nêu đúng family, không chung chung "tap rời ống").</summary>
        static readonly Dictionary<long, string> TapLoiCuaTuyen = new Dictionary<long, string>();
        /// <summary>Tap dựng lại (id mới) → id tap cũ: Revit từ chối lưu tap dựng lại → lượt sau XOÁ tap cũ đó.</summary>
        static readonly Dictionary<long, long> TapMoiCuaCu = new Dictionary<long, long>();
        /// <summary>
        /// Tap cũ phải XOÁ ở lượt sau — anh 21/11 23:45: tap dựng lại bị Revit từ chối lưu; lượt 3: đúng các tap Revit nêu ở lượt 2 (TapNeuLuot),
        /// chỉ khi câu lỗi tap không quy được về tap nào mới xoá mọi tap TapPhaiThay của tuyến.
        /// </summary>
        static readonly HashSet<long> TapXoaHan = new HashSet<long>();
        /// <summary>Bộ thử: số tap lệnh đã xoá ở các tuyến ĐÃ LƯU (kiểm số tap trước / sau).</summary>
        internal static int SoTapDaXoaThu;

        /// <summary>
        /// Cách dựng lại tap đã biết trong lệnh đang chạy (xoá đầu mỗi lần chia): khoá type tap | type ống chủ | dáng nhánh → A / B / D. Chỉ để chọn
        /// thứ tự thử, không bao giờ làm tap bị xoá khi chưa thử (bỏ 'X' theo loại — soát 22/11).
        /// </summary>
        static readonly Dictionary<string, char> CachDung = new Dictionary<string, char>();
        /// <summary>
        /// Family tap Revit KHÔNG dựng lại được trong lệnh đang chạy (có lần hỏng, không tuyến ĐÃ LƯU nào có tap family này gắn lại — <see cref="HoTapTot"/>):
        /// tuyến hỏng có tap family này báo một câu rõ nguyên nhân. dự án thử 21/11: "04.ROD_Tap (REC -ROD)2" hỏng hẳn (thay bằng ROD thì đầu nhánh
        /// lệch 88–100 mm → không thay); "04.ROD_Tap (REC -ROD)" có 1 cái không dựng được nhưng 29 cái khác được → KHÔNG coi cả family là hỏng.
        /// </summary>
        static readonly HashSet<string> HoTapHong = new HashSet<string>(StringComparer.Ordinal);
        static readonly HashSet<string> HoTapTot = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>Số lần family tap làm hỏng việc (dựng lại không được / Revit báo tap rời lúc lưu) trong lệnh đang chạy.</summary>
        static readonly Dictionary<string, int> SoLanHong = new Dictionary<string, int>(StringComparer.Ordinal);
        /// <summary>Family tap đã dựng lại được ít nhất một lần trong lệnh đang chạy (kể cả ở tuyến sau đó hoàn tác).</summary>
        static readonly HashSet<string> HoTapDuoc = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>Phần tử (ống, bích, tap, phần tử mới, nhánh tap) → ống đại diện của tuyến — tách tuyến lỗi khi Revit từ chối lưu.</summary>
        static readonly Dictionary<long, ElementId> ThuocTuyen = new Dictionary<long, ElementId>();

        /// <summary>
        /// "Hỏng" chỉ khi hỏng từ 2 lần trở lên mà chưa lần nào dựng lại được (anh 21/11: một ống 600x350 tự chọn báo nhầm
        /// "M_Rectangular Tap - Beveled hỏng" vì lệnh chỉ có đúng một lần thử).
        /// </summary>
        static bool LaHoHong(string ho) => SoLanHong.TryGetValue(ho, out var n) && n >= 2 && !HoTapTot.Contains(ho) && !HoTapDuoc.Contains(ho);

        static void DemHong(string ho)
        {
            if (string.IsNullOrEmpty(ho)) return;
            SoLanHong[ho] = SoLanHong.TryGetValue(ho, out var n) ? n + 1 : 1;
            HoTapHong.Add(ho);
        }

        /// <summary>Revit từ chối lưu vì tap rời: đếm family của tap Revit nêu (học family hỏng để tuyến sau thôi cắt sớm).</summary>
        static void HocTapHong(Document doc, BatLoiRevit bat, Dictionary<ElementId, KeHoachTuyen> theoId = null)
        {
            if (ChanDoanThu != null)
                foreach (var l in bat.Loi)
                    ChanDoanThu.Add("Revit từ chối lưu: " + CauRevit.Ngan(l.NoiDung) + " · nêu " + string.Join(", ", l.Ids.Take(6).Select(i =>
                    {
                        var e = doc.GetElement(Compat.Id(i));
                        var ten = e is FamilyInstance f ? f.Symbol.FamilyName : e?.GetType().Name ?? "đã mất";
                        return i + " " + ten + (ThuocTuyen.TryGetValue(i, out var d) ? " (tuyến " + Compat.Id(d) + ")" : " (ngoài tuyến)");
                    })));
            // tap CŨ Revit nêu (tap rời / mất kết nối khi ống chủ có mối mới — vd tap tràn mép mà đo không ra): lượt 2 gỡ trước, dựng lại / đổi family;
            // tuyến chứa phần tử Revit nêu → lượt 2 làm lại (lỗi lúc LƯU, không phải lỗi lúc làm)
            // nhánh hở của tap chính lệnh đã xoá (mọi tuyến trong lô bị từ chối): đã quy — không kéo tuyến nào vào dự phòng xoá thêm tap
            var nhanhHo = theoId == null ? new HashSet<long>()
                : new HashSet<long>(theoId.Values.Where(kt => kt.DangCho).SelectMany(kt => kt.DaXoa).Where(x => x.Nhanh != null).Select(x => Compat.Id(x.Nhanh)));
            foreach (var l in bat.Loi)
            {
                bool tapRoi = (l.NoiDung ?? "").IndexOf("Tap must be attached", StringComparison.OrdinalIgnoreCase) >= 0;
                bool lienTap = tapRoi || (l.NoiDung ?? "").IndexOf("can no longer keep the connectivity", StringComparison.OrdinalIgnoreCase) >= 0;
                // chỉ câu lỗi tap mới quy về tap cũ cụ thể (lượt 3 chỉ xoá đúng tap đó); câu lỗi khác chỉ làm lại tuyến, không xoá tap.
                // Tuyến có phần tử Revit nêu mà không quy được (trừ nhánh hở của tap chính lệnh đã xoá) → dự phòng, xem dưới
                bool coTapCau = false;
                var chuaQuy = new HashSet<long>();
                foreach (var i in l.Ids)
                {
                    bool coTuyen = ThuocTuyen.TryGetValue(i, out var tuyen);
                    if (coTuyen) TuyenTuChoi.Add(Compat.Id(tuyen));
                    if (!lienTap) continue;
                    // chỉ tin TapMoi / NhanhTap / DaXoa của tuyến vừa làm trong lô bị từ chối (DangCho): lần làm đã hoàn tác giữ id cũ, Revit có thể
                    // đã dùng lại id đó cho phần tử khác
                    KeHoachTuyen khT = null;
                    if (coTuyen && theoId != null && theoId.TryGetValue(tuyen, out var k0) && k0.DangCho) khT = k0;
                    if (khT != null)
                    {
                        long dd = Compat.Id(tuyen);
                        long cu = TapCuNeu(doc, i, khT);
                        if (cu != 0)
                        {
                            if (!TapNeuLuot.TryGetValue(dd, out var ds)) TapNeuLuot[dd] = ds = new HashSet<long>();
                            ds.Add(cu);
                            coTapCau = true;
                        }
                        else if (!nhanhHo.Contains(i)) chuaQuy.Add(dd);
                    }
                    if (doc.GetElement(Compat.Id(i)) is FamilyInstance f && PhuKienTheoKieu.Loai(f) is PartType pt && PhuKienTheoKieu.LaTap(pt))
                    {
                        TapPhaiThay.Add(i);   // tap cũ (còn sau hoàn tác)
                        DemHong(f.Symbol.FamilyName);
                        if (coTuyen) TapLoiCuaTuyen[Compat.Id(tuyen)] = f.Symbol.FamilyName;
                    }
                    else if (khT != null)
                    {
                        // tap DỰNG LẠI bị Revit từ chối lúc lưu → lượt sau xoá hẳn tap cũ, nhánh hở (anh 23:45). Tìm tap cũ qua lần làm MỚI NHẤT
                        // của chính tuyến đó (kh.TapMoi cũ → mới) — id phần tử trong giao dịch đã hoàn tác có thể bị Revit dùng lại, không tra bảng chung
                        foreach (var kv in khT.TapMoi)
                            if (Compat.Id(kv.Value) == i)
                            {
                                TapXoaHan.Add(Compat.Id(kv.Key));
                                TapLoiCuaTuyen[Compat.Id(tuyen)] = (doc.GetElement(kv.Key) as FamilyInstance)?.Symbol.FamilyName ?? (TapMoiCuaHo.TryGetValue(i, out var h) ? h : "tap");
                            }
                    }
                }
                // dự phòng (lượt 3 xoá mọi tap TapPhaiThay của tuyến) CHỈ khi câu "Tap must be attached" không quy được về tap nào của tuyến nào:
                // câu đã quy được (vd tap dựng lại của tuyến A, kèm ống mới của tuyến nhánh B) không kéo B vào; câu kết nối chung chỉ xoá tap quy được
                if (tapRoi && !coTapCau) TuyenTapKhongRo.UnionWith(chuaQuy);
            }
            // lô bị từ chối đã hoàn tác: kế hoạch các tuyến trong lô hết hiệu lực để quy lỗi — tuyến làm lại sẽ qua KiemSau bật lại
            if (theoId != null)
                foreach (var k in theoId.Values) k.DangCho = false;
        }

        /// <summary>
        /// Id <paramref name="i"/> Revit nêu trong câu lỗi tap → id tap CŨ của tuyến <paramref name="kh"/>: tap dựng lại ở lần làm cuối (kh.TapMoi), tap
        /// cũ còn nguyên của tuyến, hoặc ống nhánh (không thuộc tuyến khác) của tap đã dựng lại. 0 = không phải tap của tuyến.
        /// </summary>
        static long TapCuNeu(Document doc, long i, KeHoachTuyen kh)
        {
            foreach (var kv in kh.TapMoi)
                if (Compat.Id(kv.Value) == i) return Compat.Id(kv.Key);
            // ống nhánh là ống của tuyến khác đang chia (tuyến nhánh) thì lỗi có thể của chính tuyến đó → không quy về tap này
            if (kh.NhanhTap.TryGetValue(i, out var cu) && ThuocTuyen.TryGetValue(i, out var chuNhanh) && chuNhanh.Equals(kh.T.DaiDien)) return cu;
            if (kh.T.Tap.Any(x => Compat.Id(x) == i) && doc.GetElement(Compat.Id(i)) is FamilyInstance) return i;
            return 0;
        }

        static string LyDoTapHong(string ho) => "Tap \"" + ho + "\" — Revit không giữ khi cắt (đã thử đổi tap), chưa chia";

        /// <summary>Câu báo tuyến không cắt được vì nhánh tap thò ra ngoài mặt ống (anh sửa nhánh / tap cho gọn mặt ống rồi chạy lại).</summary>
        static string LyDoNhanhTho(string ho, double tranMm) => "Tap \"" + ho + "\": nhánh thò ngoài mặt ống " + Math.Round(tranMm) + " mm — Revit không cho cắt, chưa chia";

        // nhóm lý do XOÁ tap (gộp dòng trên bảng kết quả)
        const string LY_DO_XOA_THO = "Nhánh thò ngoài mặt ống, Revit không cho cắt";
        const string LY_DO_XOA_DUNG = "Revit không dựng lại được tap này";
        const string LY_DO_XOA_LUU = "Revit không giữ tap này khi cắt";

        /// <summary>
        /// XOÁ tap <paramref name="id"/> (anh 21/11 23:45: tap làm ống không chia được thì xoá, nhánh để hở cho anh thấy mà nối lại): ghi family + phần tử
        /// nhánh còn lại vào <paramref name="kh"/>.DaXoa rồi xoá. Không xoá gì khác (ống nhánh, ống mềm, miệng gió giữ nguyên).
        /// </summary>
        static void XoaTap(Document doc, ElementId id, string lyDo, KeHoachTuyen kh)
        {
            if (!(doc.GetElement(id) is FamilyInstance tap)) return;
            var ghi = new TapDaXoa { Cu = Compat.Id(id), Ho = tap.Symbol.FamilyName, LyDo = lyDo };
            var chu = DoiTapChinh(tap);
            var cm = tap.MEPModel?.ConnectorManager;
            if (cm != null)
                foreach (Connector c in cm.Connectors)
                {
                    if (!PhuKienTheoKieu.LaVatLy(c) || !c.IsConnected || ghi.Nhanh != null) continue;
                    foreach (Connector r in c.AllRefs)
                        if (r.Owner != null && !r.Owner.Id.Equals(id) && (chu == null || !r.Owner.Id.Equals(chu.Id)) && r.ConnectorType != ConnectorType.Logical
                            && r.ConnectorType != ConnectorType.Curve && !(r.Owner is InsulationLiningBase)) { ghi.Nhanh = r.Owner.Id; ghi.Mieng = r.Origin; break; }
                }
            if (tap.Pinned) tap.Pinned = false;
            doc.Delete(id);
            kh.DaXoa.Add(ghi);
            TapLenhDaXoa.Add(ghi.Cu);
            ChanDoanThu?.Add(Compat.Id(kh.T.DaiDien) + ": XOÁ tap " + ghi.Ho + " (" + lyDo + ")");
        }

        /// <summary>Bộ thử: tổng thời gian dựng lại tap + số lần (đo tốc độ).</summary>
        internal static TimeSpan ThoiGianGanTap;
        internal static int SoTapGan;

        /// <summary>Bộ thử: tham số của tap mới khác tap cũ (tên: cũ → mới, * = chỉ đọc) — tìm vì sao cổ tap / đầu nhánh lệch.</summary>
        static string ThamSoKhac(Document doc, TapGanLai g, List<ElementId> taoRa)
        {
            if (ChanDoanThu == null || g.ChuoiThamSo == null) return "";
            var m = taoRa.Select(doc.GetElement).OfType<FamilyInstance>().LastOrDefault();
            if (m == null) return "";
            var khac = new List<string>();
            foreach (Parameter p in m.Parameters)
            {
                if (p?.Definition == null || !g.ChuoiThamSo.TryGetValue(p.Definition.Name, out var cu)) continue;
                var moi = p.AsValueString() ?? p.AsString() ?? "";
                if (moi != cu) khac.Add(p.Definition.Name + (p.IsReadOnly ? "*" : "") + ": " + cu + " → " + moi);
            }
            return khac.Count == 0 ? "" : " · khác: " + string.Join("; ", khac.Take(8));
        }

        /// <summary>Tham số, workset, phase, ghim, bảo ôn / lót, tag của tap cũ → tap mới (lỗi từng mục thì bỏ qua mục đó).</summary>
        static void TraLaiTap(Document doc, FamilyInstance moi, TapGanLai g)
        {
            TraThamSo(moi, g);
            TraPhanConLai(doc, moi, g);
        }

        /// <summary>Tham số tap cũ → tap mới (chỉ ô ghi được, khác giá trị; lỗi ô nào bỏ ô đó).</summary>
        static void TraThamSo(FamilyInstance moi, TapGanLai g)
        {
            foreach (var ts in g.ThamSo)
            {
                var p = ts.Item1 != BuiltInParameter.INVALID ? moi.get_Parameter(ts.Item1) : ts.Item2.HasValue ? moi.get_Parameter(ts.Item2.Value) : moi.LookupParameter(ts.Item3);
                if (p == null || p.IsReadOnly || p.StorageType != ts.Item4) continue;
                try
                {
                    switch (ts.Item4)
                    {
                        case StorageType.Double: if (Math.Abs(p.AsDouble() - (double)ts.Item5) > 1e-9) p.Set((double)ts.Item5); break;
                        case StorageType.Integer: if (p.AsInteger() != (int)ts.Item5) p.Set((int)ts.Item5); break;
                        case StorageType.String: if ((p.AsString() ?? "") != ((string)ts.Item5 ?? "")) p.Set((string)ts.Item5 ?? ""); break;
                        case StorageType.ElementId: if (!p.AsElementId().Equals((ElementId)ts.Item5)) p.Set((ElementId)ts.Item5); break;
                    }
                }
                catch (Autodesk.Revit.Exceptions.ApplicationException) { }
            }
        }

        /// <summary>Workset, phase, bảo ôn / lót, tag, ghim của tap cũ → tap mới.</summary>
        static void TraPhanConLai(Document doc, FamilyInstance moi, TapGanLai g)
        {
            try
            {
                if (doc.IsWorkshared && g.Workset != null && !moi.WorksetId.Equals(g.Workset))
                {
                    var w = moi.get_Parameter(BuiltInParameter.ELEM_PARTITION_PARAM);
                    if (w != null && !w.IsReadOnly) w.Set(g.Workset.IntegerValue);
                }
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException) { }
            try { if (g.Pha != null && !moi.CreatedPhaseId.Equals(g.Pha) && moi.ArePhasesModifiable()) moi.CreatedPhaseId = g.Pha; }
            catch (Autodesk.Revit.Exceptions.ApplicationException) { }
            // bảo ôn / lót: Revit có thể tự thêm theo ống chủ → chỉ thêm khi tap mới chưa có
            bool coBaoOn = InsulationLiningBase.GetInsulationIds(doc, moi.Id).Count > 0, coLot = InsulationLiningBase.GetLiningIds(doc, moi.Id).Count > 0;
            foreach (var b in g.BaoOn)
            {
                try
                {
                    if (b.Item3 && !coLot) { DuctLining.Create(doc, moi.Id, b.Item1, b.Item2); coLot = true; }
                    else if (!b.Item3 && !coBaoOn) { DuctInsulation.Create(doc, moi.Id, b.Item1, b.Item2); coBaoOn = true; }
                }
                catch (Autodesk.Revit.Exceptions.ApplicationException) { }
            }
            foreach (var tg in g.Tag)
            {
                try { IndependentTag.Create(doc, tg.Item1, tg.Item2, new Reference(moi), tg.Item3, tg.Item4, tg.Item5); }
                catch (Autodesk.Revit.Exceptions.ApplicationException) { }
            }
            if (g.Ghim) moi.Pinned = true;
        }

        /// <summary>Đốt ống (trong <paramref name="ongs"/>) mà điểm gắn tap chiếu lên trục nằm trong đốt — gần trục nhất.</summary>
        static Duct OngChua(List<Duct> ongs, XYZ diem)
        {
            Duct tot = null;
            double gan = double.MaxValue;
            foreach (var d in ongs)
            {
                if (d == null || !d.IsValidObject || !(d.Location is LocationCurve lc) || !(lc.Curve is Line ln)) continue;
                double s = (diem - ln.GetEndPoint(0)).DotProduct(ln.Direction);
                if (s < 1 * MmFt || s > ln.Length - 1 * MmFt) continue;
                double kc = CachDuong(ln, diem);
                if (kc < gan) { gan = kc; tot = d; }
            }
            return tot;
        }

        /// <summary>Đầu nối vật lý của phần tử <paramref name="e"/> gần điểm <paramref name="goc"/> nhất (≤ <paramref name="toiDaMm"/>).</summary>
        static Connector DauNoiGan(Element e, XYZ goc, double toiDaMm = 5)
        {
            var cm = (e as MEPCurve)?.ConnectorManager ?? (e as FamilyInstance)?.MEPModel?.ConnectorManager;
            if (cm == null || goc == null) return null;
            Connector tot = null;
            double gan = toiDaMm * MmFt;
            foreach (Connector c in cm.Connectors)
            {
                if (!PhuKienTheoKieu.LaVatLy(c)) continue;
                double kc = c.Origin.DistanceTo(goc);
                if (kc <= gan) { gan = kc; tot = c; }
            }
            return tot;
        }

        /// <summary>Kiểm tuyến sau khi Revit dựng lại: đủ mặt bích, chiều dài không đổi, 2 đầu + tap còn nối. Sai → ném (hoàn tác riêng tuyến này).</summary>
        static void KiemSau(Document doc, KeHoachTuyen kh)
        {
            var o = doc.GetElement(kh.T.DaiDien) as Duct ?? throw new InvalidOperationException(MAT_KHOI_MO_HINH);
            var t = DungTuyen(o, null, kh.T.Dau) ?? throw new InvalidOperationException("Tuyến bị đứt khi chia");
            if (t.Moi.Count != kh.SoMoiDich)
            {
                ChanDoanThu?.Add(Compat.Id(kh.T.DaiDien) + ": " + ChiTietDut(doc, kh));
                // mặt bích mới có đầu nối không nối được với ống (vd family bích không theo được cỡ) → nói rõ; còn lại: tuyến bị cắt rời ở chỗ khác
                int roi = kh.Moi.Select(i => doc.GetElement(i) as FamilyInstance).Count(u => u != null && LaUnion(u) && DauNoi(u).Any(c => !c.IsConnected));
                throw new InvalidOperationException(roi > 0 ? roi + " mặt bích không nối được với ống" : "Chèn được " + t.Moi.Count + "/" + kh.SoMoiDich + " mặt bích");
            }
            // đầu hở vì CHÍNH lệnh này xoá tap đang cắm ở đó (nhánh của tap bị xoá, đã báo "nhánh đang hở") → không phải rời đầu. Đọc trạng thái
            // mô hình hiện tại (tap đó phải đã mất thật): lô xoá tap bị hoàn tác thì tap sống lại, đầu hở lúc đó vẫn là lỗi thật (BreakCurve làm rời)
            bool doiDai = Math.Abs(t.DaiMm - kh.T.DaiMm) > 1,
                 roiDau = (kh.T.NoiDau0 && !t.NoiDau0 && !HoDoXoaTap(doc, kh.T.BenDau0)) || (kh.T.NoiDau1 && !t.NoiDau1 && !HoDoXoaTap(doc, kh.T.BenDau1));
            if ((doiDai || roiDau) && ChanDoanThu != null)
            {
                // bộ thử: đầu nào xê dịch / rời, đầu đó đang nối gì
                var cuoiCu = kh.T.Dau + kh.T.Huong.Multiply(kh.T.DaiMm * MmFt);
                var cuoiMoi = t.Dau + t.Huong.Multiply(t.DaiMm * MmFt);
                string Ben(XYZ p)
                {
                    foreach (var id in t.Ong)
                        foreach (var c in DauNoi(doc.GetElement(id)))
                            if (c.Origin.DistanceTo(p) < 20 * MmFt)
                            {
                                var r = Doi(c);
                                return r == null ? "hở" : r.Owner is FamilyInstance f ? f.Symbol.FamilyName + " (" + (PhuKienTheoKieu.Loai(f)?.ToString() ?? f.Category?.Name) + ")" : r.Owner.GetType().Name;
                            }
                    return "?";
                }
                ChanDoanThu.Add(Compat.Id(kh.T.DaiDien) + ": đầu chia lệch " + Math.Round(t.Dau.DistanceTo(kh.T.Dau) / MmFt, 1) + " mm (" + (kh.T.NoiDau0 ? "nối" : "hở") + "→" + (t.NoiDau0 ? "nối" : "HỞ")
                                 + ", " + Ben(t.Dau) + ") · đầu cuối lệch " + Math.Round(cuoiMoi.DistanceTo(cuoiCu) / MmFt, 1) + " mm (" + (kh.T.NoiDau1 ? "nối" : "hở") + "→" + (t.NoiDau1 ? "nối" : "HỞ")
                                 + ", " + Ben(cuoiMoi) + ")");
            }
            if (doiDai) throw new InvalidOperationException("Chiều dài tuyến đổi " + Math.Round(t.DaiMm - kh.T.DaiMm) + " mm");
            if (roiDau) throw new InvalidOperationException("Rời đầu tuyến khi chia");
            for (int i = 0; i < kh.T.Tap.Count; i++)
            {
                long cu = Compat.Id(kh.T.Tap[i]);
                if (kh.DaXoa.Any(x => x.Cu == cu)) continue;   // tap đã xoá có chủ đích (nhánh hở, báo anh nối lại)
                var id = kh.TapMoi.TryGetValue(kh.T.Tap[i], out var m) ? m : kh.T.Tap[i];   // tap gắn lại: kiểm cái mới
                if (!(doc.GetElement(id) is FamilyInstance tap) || PhuKienTheoKieu.SoNoiTatCa(tap) < kh.T.NoiTap[i])
                {
                    ChanDoanThu?.Add(Compat.Id(kh.T.DaiDien) + ": tap " + (doc.GetElement(id) is FamilyInstance tt ? tt.Symbol.FamilyName + " nối " + PhuKienTheoKieu.SoNoiTatCa(tt) + "/" + kh.T.NoiTap[i] : "MẤT")
                                     + (kh.TapMoi.ContainsKey(kh.T.Tap[i]) ? " (gắn lại)" : ""));
                    throw new InvalidOperationException("Tap rời ống khi chia");
                }
            }
            kh.LechMm = kh.ChiDoiHo ? 0 : t.DotCoSanMm.Zip(kh.Kq.DotMm, (a, b) => Math.Abs(a - b)).DefaultIfEmpty(0).Max();
            if (ChiaTheoPhuBi(kh.Dong.Kieu) && kh.LechMm > DungSaiChiaDotMm)
                throw new InvalidOperationException("Đốt "+kh.Dong.Kieu+" lệch kế hoạch phủ bì " + Math.Round(kh.LechMm, 2) + " mm");
            if (kh.LechMm > 5)
                ChanDoanThu?.Add(Compat.Id(kh.T.DaiDien) + ": đốt lệch — kế hoạch " + string.Join("+", kh.Kq.DotMm.Select(d => Math.Round(d))) + " (" + kh.Kq.Cach + ", mối cũ "
                                 + kh.T.Moi.Count + " ở " + string.Join(",", kh.T.MoiCoSanMm.Select(d => Math.Round(d))) + ") · thật " + string.Join("+", t.DotCoSanMm.Select(d => Math.Round(d)))
                                 + " · tap " + string.Join(",", kh.T.TapMm.Select(d => Math.Round(d))));
            kh.DangCho = true;   // lần làm này vào lô chờ lưu: Revit từ chối thì quy lỗi theo kế hoạch lần này
        }

        /// <summary>Phần tử <paramref name="ben"/> (đang cắm ở đầu tuyến lúc lập kế hoạch) là tap lệnh này đã xoá và nay đã mất thật.</summary>
        /// <remarks>Tap dựng lại được (id cũ mất vì được thay) đã gỡ khỏi TapLenhDaXoa ở GanLaiTap → không lọt vào đây.</remarks>
        static bool HoDoXoaTap(Document doc, ElementId ben) => ben != null && TapLenhDaXoa.Contains(Compat.Id(ben)) && doc.GetElement(ben) == null;

        /// <summary>
        /// Phần tử đang hở ở miệng tap đã xoá <paramref name="x"/>: phần tử nhánh ghi lúc xoá nếu đầu nối trống của nó còn ở đó, không thì ống mới
        /// (tuyến nhánh chia sau khi xoá — BreakCurve / chép ống đưa đầu đó sang ống mới) có đầu nối trống tại miệng tap. Không thấy → giữ như cũ.
        /// </summary>
        static ElementId NhanhDangHo(Document doc, TapDaXoa x, IList<ElementId> ungVien)
        {
            if (x.Nhanh == null || x.Mieng == null) return x.Nhanh;
            bool HoTaiMieng(ElementId id)
            {
                var c = DauNoiGan(doc.GetElement(id), x.Mieng, 5);
                return c != null && !c.IsConnected;
            }
            if (HoTaiMieng(x.Nhanh)) return x.Nhanh;
            foreach (var id in ungVien) if (doc.GetElement(id) is MEPCurve && HoTaiMieng(id)) return id;
            return x.Nhanh;
        }

        /// <summary>Bộ thử bật: chi tiết tuyến bị đứt sau khi chèn bích (mặt bích nối gì 2 phía, lệch trục, cỡ) — để dò lỗi trên mô hình thật.</summary>
        internal static List<string> ChanDoanThu;

        static string ChiTietDut(Document doc, KeHoachTuyen kh)
        {
            var ds = new List<string>();
            foreach (var id in kh.Moi)
            {
                if (!(doc.GetElement(id) is FamilyInstance u) || !LaUnion(u)) continue;
                var du = DauNoi(u).ToList();
                var ben = du.Select(c => Doi(c)?.Owner).ToList();
                var s = "bích " + Compat.Id(id) + " " + u.Symbol.FamilyName + ": "
                        + string.Join(" | ", du.Select((c, i) => (c.IsConnected ? "nối " : "RỜI ") + (ben[i] == null ? "-" : ben[i].GetType().Name + " " + Compat.Id(ben[i].Id))));
                if (du.Count == 2 && ben[0] is Duct a && ben[1] is Duct b && a.Location is LocationCurve la && la.Curve is Line l1 && b.Location is LocationCurve lb && lb.Curve is Line l2)
                {
                    var tam = (du[0].Origin + du[1].Origin) / 2;
                    s += " · cùng tuyến " + CungTuyen(a, b, tam) + " · lệch trục " + Math.Round(CachDuong(l1, tam) / MmFt, 1) + "/" + Math.Round(CachDuong(l2, tam) / MmFt, 1)
                         + " mm · góc " + Math.Round(Math.Acos(Math.Min(1, Math.Abs(l1.Direction.DotProduct(l2.Direction)))) * 180 / Math.PI, 2) + "° · cỡ "
                         + Math.Round(CoOng(a, BuiltInParameter.RBS_CURVE_WIDTH_PARAM) / MmFt) + "x" + Math.Round(CoOng(a, BuiltInParameter.RBS_CURVE_HEIGHT_PARAM) / MmFt) + "/"
                         + Math.Round(CoOng(b, BuiltInParameter.RBS_CURVE_WIDTH_PARAM) / MmFt) + "x" + Math.Round(CoOng(b, BuiltInParameter.RBS_CURVE_HEIGHT_PARAM) / MmFt);
                }
                ds.Add(s);
            }
            return ds.Count == 0 ? "không có bích mới" : string.Join(" ; ", ds.Take(4));
        }

        /// <summary>Bộ thử: kế hoạch chia của tuyến chứa ống <paramref name="id"/> (chưa sửa gì) — dài, cách chia, mối, tap, vùng cấm.</summary>
        internal static string KeHoachThu(Document doc, ElementId id, BangKieuOng bang, double lNhoNhat)
        {
            if (!(doc.GetElement(id) is Duct o)) return "không còn";
            var t = DungTuyen(o, null);
            if (t == null) return "không đọc được tuyến";
            var kh = LapKeHoach(t, bang, PhuKienTheoKieu.TheoTen(doc), DuctTypeTheoTen(doc), BeDayCoSan(doc), false, lNhoNhat);
            return "L " + Math.Round(t.DaiMm) + " · " + Math.Round(t.RongMm) + "x" + Math.Round(t.CaoMm) + (t.Dung ? " đứng" : "") + " · "
                   + (kh.BoQua ?? (kh.Giu ? "giữ" : kh.Kq.Cach + " [" + kh.Kq + "] mối " + string.Join(",", kh.Kq.MoiNoiMm.Select(m => Math.Round(m)))))
                   + " · tap " + string.Join(",", t.TapMm.Select((m, i) =>
                   {
                       var f = doc.GetElement(t.Tap[i]) as FamilyInstance;
                       var lp = (f?.Location as LocationPoint)?.Point;
                       var ngang = t.Huong.CrossProduct(XYZ.BasisZ);
                       string vt = lp == null || ngang.GetLength() < 1e-6 ? "" : " ngang " + Math.Round((lp - t.Dau).DotProduct(ngang.Normalize()) / MmFt) + " đứng " + Math.Round((lp - t.Dau).Z / MmFt);
                       double tr = f == null ? 0 : TranMepMm(f, DoiTapChinh(f));
                       return Math.Round(m) + "(" + Compat.Id(t.Tap[i]) + " " + f?.Symbol.FamilyName + vt + (tr > TranChoPhepMm ? " TRÀN " + Math.Round(tr) : "") + ")";
                   }))
                   + " · cấm " + string.Join(",", t.Cam.Select(v => Math.Round(v.TuMm) + "–" + Math.Round(v.DenMm)))
                   + " · ống " + string.Join(",", t.Ong.Select(i => Compat.Id(i) + (doc.GetElement(i)?.Location is LocationCurve lc && lc.Curve is Line ln
                        ? (ln.Direction.DotProduct(t.Huong) > 0 ? " xuôi" : " NGƯỢC") : "")));
        }

        /// <summary>Bộ thử: chi tiết phép đo nhánh thò của từng tap trên tuyến chứa ống <paramref name="id"/> (dò đo sai — anh 23:25 ống gót giày).</summary>
        internal static List<string> TranChiTietThu(Document doc, ElementId id)
        {
            var kq = new List<string>();
            if (!(doc.GetElement(id) is Duct o)) return kq;
            var t = DungTuyen(o, null);
            if (t == null) return kq;
            for (int i = 0; i < t.Tap.Count; i++)
            {
                if (!(doc.GetElement(t.Tap[i]) is FamilyInstance tap)) continue;
                var chu = DoiTapChinh(tap);
                var ce = chu == null ? null : DauNoi(chu).FirstOrDefault();
                var s = "tap " + Compat.Id(tap.Id) + " " + tap.Symbol.FamilyName + " · thò " + Math.Round(t.TapTranMm[i], 1) + " · nhánh " + (t.TapNhanhThang[i] ? "ống thẳng" : t.TapNhanhTron[i] ? "tròn" : "khác");
                if (ce != null)
                    s += " · ống chủ " + Math.Round(ce.Width / MmFt) + "x" + Math.Round(ce.Height / MmFt) + " bx(" + Math.Round(ce.CoordinateSystem.BasisX.X, 2) + "," + Math.Round(ce.CoordinateSystem.BasisX.Y, 2) + "," + Math.Round(ce.CoordinateSystem.BasisX.Z, 2) + ")";
                foreach (Connector k in tap.MEPModel.ConnectorManager.Connectors)
                {
                    if (!PhuKienTheoKieu.LaVatLy(k)) continue;
                    string ben = "";
                    if (k.IsConnected) foreach (Connector r in k.AllRefs) if (r.Owner != null && !r.Owner.Id.Equals(tap.Id) && r.ConnectorType != ConnectorType.Logical) ben = r.Owner.GetType().Name + (r.ConnectorType == ConnectorType.Curve ? "(mặt)" : "");
                    var z = k.CoordinateSystem.BasisZ;
                    s += " | đầu " + k.ConnectorType + " " + k.Shape + " " + (k.Shape == ConnectorProfileType.Round ? "Ø" + Math.Round(2 * k.Radius / MmFt) : Math.Round(k.Width / MmFt) + "x" + Math.Round(k.Height / MmFt))
                         + " hướng(" + Math.Round(z.X, 2) + "," + Math.Round(z.Y, 2) + "," + Math.Round(z.Z, 2) + ")" + (ben == "" ? " trống" : " nối " + ben);
                }
                kq.Add(s);
            }
            return kq;
        }

        /// <summary>Bộ thử: family các mặt bích của tuyến chứa ống <paramref name="id"/>.</summary>
        internal static List<string> HoMatBichThu(Document doc, ElementId id)
        {
            var t = doc.GetElement(id) is Duct o ? DungTuyen(o, null) : null;
            return t == null ? new List<string>() : t.HoMoiCoSan.Distinct().ToList();
        }

        /// <summary>Bộ thử: đốt (mm, từ đầu chia) + số mặt bích + chiều dài của tuyến chứa ống <paramref name="id"/>.</summary>
        internal static Tuple<List<double>, int, double> TuyenThu(Document doc, ElementId id)
        {
            var t = doc.GetElement(id) is Duct o ? DungTuyen(o, null) : null;
            return t == null ? Tuple.Create(new List<double>(), 0, 0.0) : Tuple.Create(t.DotCoSanMm.ToList(), t.Moi.Count, t.DaiMm);
        }

        // ================= số dự kiến (hộp thoại) =================

        /// <summary>
        /// Số tuyến / mối dự kiến cho vùng Chia đốt — chỉ đọc mô hình. <paramref name="cacheTuyen"/>: tuyến theo phạm vi (cả view / tự chọn) gom một lần
        /// cho cả phiên hộp thoại — sửa bảng chỉ lập lại kế hoạch, không đi lại mạng ống.
        /// </summary>
        internal static XemTruocChia XemTruoc(UIDocument uidoc, TuyChonDoiKieu tc, BangKieuOng bang, Dictionary<bool, List<TuyenOng>> cacheTuyen = null)
        {
            var doc = uidoc.Document;
            var x = new XemTruocChia();
            if (cacheTuyen == null || !cacheTuyen.TryGetValue(tc.CaView, out var tuyen))
            {
                List<Duct> ongs;
                if (tc.CaView)
                {
                    var view = uidoc.ActiveView;
                    if (view == null || view.IsTemplate || view is ViewSheet || view is ViewSchedule) { x.KhongCo = "View này không có ống gió"; return x; }
                    ongs = new FilteredElementCollector(doc, view.Id).OfClass(typeof(Duct)).Cast<Duct>().Where(e => LaOngGioChuNhat(e, doc)).ToList();
                }
                else ongs = uidoc.Selection.GetElementIds().Select(doc.GetElement).OfType<Duct>().Where(e => LaOngGioChuNhat(e, doc)).ToList();
                tuyen = GomTuyen(ongs, out _);
                if (cacheTuyen != null) cacheTuyen[tc.CaView] = tuyen;
            }
            if (tuyen.Count == 0) { x.KhongCo = tc.CaView ? "View này không có ống gió chữ nhật" : "Chọn ống sau khi bấm Chia"; return x; }

            var bichTheoTen = PhuKienTheoKieu.TheoTen(doc);
            var typeTheoTen = DuctTypeTheoTen(doc);
            var beDay = BeDayCoSan(doc);
            var ds = tuyen.Select(t => LapKeHoach(t, bang, bichTheoTen, typeTheoTen, beDay, tc.DuODau, LNhoNhat(tc))).ToList();
            var lam = ds.Where(k => k.CanLam).ToList();
            x.SoTuyen = lam.Count;
            x.SoMoi = lam.Sum(k => k.SoMoiDich);
            x.SoGiu = ds.Count(k => k.Giu);
            x.SoBoQua = ds.Count(k => k.BoQua != null);
            if (lam.Count == 0)
                x.KhongCo = x.SoGiu > 0 ? "Đã chia đúng — không cần chia thêm"
                          : x.SoBoQua > 0 ? ds.First(k => k.BoQua != null).BoQua
                          : "Ống ngắn hơn dài đốt — không cần chia";
            return x;
        }
    }
}
