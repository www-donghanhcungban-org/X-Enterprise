using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using System.Windows.Threading;
using Autodesk.Revit.UI;
using XMEP.Core.KetQua;
using XMEP.Core.Luat;
using XMEP.Revit.Khung;
using ComboBox = System.Windows.Controls.ComboBox;
using Control = System.Windows.Controls.Control;
using Grid = System.Windows.Controls.Grid;
using TextBox = System.Windows.Controls.TextBox;
using ToggleButton = System.Windows.Controls.Primitives.ToggleButton;

namespace XMEP.Revit.Lenh
{
    /// <summary>
    /// VÙNG của lệnh Đặt giá đỡ — MỘT nút, các vùng ở đỉnh hộp thoại, bấm vùng nào hiện việc vùng đó (anh 21/11: lệnh cùng nhóm gộp vào hộp có sẵn,
    /// không thêm nút). Mỗi vùng một bảng giá lưu riêng khoá (DatGiaDo.KhoaCua) — bảng ống gió anh đã lưu không đổi.
    /// </summary>
    public enum VungGiaDo
    {
        OngGio,
        OngNuoc,
        MangCap,
    }

    /// <summary>
    /// Phần giá đặt lần này (anh 23/11: "tách phần ống đứng riêng, sp ngang riêng, bấm vào đâu thì hiện nội dung của phần đó"): Ngang = giá ống
    /// ngang (giá V, đai, quang treo, 2 lớp…); Đứng = khung V trên sàn + ê ke tường của ống đứng; CaHai = cả hai (bộ thử / hợp đồng cũ).
    /// </summary>
    public enum PhanGiaDo
    {
        CaHai,
        Ngang,
        Dung,
    }

    /// <summary>Kết quả hộp thoại Đặt giá đỡ. PUBLIC để lệnh / bộ thử / XmlSerializer dùng được.</summary>
    public sealed class TuyChonGiaDo
    {
        /// <summary>Phần anh chọn ở hộp thoại (Ngang / Đứng) — lệnh chỉ đặt giá phần đó.</summary>
        public PhanGiaDo Phan { get; set; } = PhanGiaDo.CaHai;

        /// <summary>true = mọi đối tượng ngang của vùng đang hiện trong view đang mở; false = tự chọn (đang chọn / quét chọn).</summary>
        public bool CaView { get; set; } = true;

        /// <summary>Vùng anh chọn chạy (ống gió / ống nước / máng cáp).</summary>
        public VungGiaDo Vung { get; set; } = VungGiaDo.OngGio;

        /// <summary>Vùng ống nước: các nhóm hệ được đặt lần này (chip: OngChiller, OngCapNuoc, OngThoatNuoc, OngPCCC, OngNuocKhac). Rỗng = mọi nhóm.</summary>
        public List<LoaiGiaDo> NhomOng { get; set; } = new List<LoaiGiaDo>();

        /// <summary>Bảng giá CỦA VÙNG đã chạy, anh đã sửa trong hộp thoại (BẢN SAO — bảng của dự án truyền vào giữ nguyên).</summary>
        public BangGiaDo Bang { get; set; }

        public bool XemTruoc { get; set; }
    }

    /// <summary>
    /// Lựa chọn hộp thoại Đặt giá đỡ nhớ cho lần sau (cấp người dùng, khoá "DatGiaDo.TuyChon"): vùng đã chạy + chip nhóm hệ ống nước.
    /// PUBLIC vì XmlSerializer (CaiDat) chỉ ghi được kiểu public.
    /// </summary>
    public sealed class NhoGiaDo
    {
        public VungGiaDo Vung { get; set; } = VungGiaDo.OngGio;

        /// <summary>Chip nhóm hệ đang bật (OngChiller … OngNuocKhac). Rỗng / không còn nhóm hợp lệ = bật mọi nhóm.</summary>
        public List<LoaiGiaDo> NhomOng { get; set; } = new List<LoaiGiaDo>();

        /// <summary>Lần trước anh chạy phần Đứng (false = Ngang).</summary>
        public bool Dung { get; set; }
    }

    /// <summary>
    /// Hộp thoại chạy lệnh "Đặt giá đỡ" — MỘT nút, 3 VÙNG ở đỉnh (anh 21/11: "một nút, các vùng ở đỉnh, bấm vùng nào hiện việc vùng đó";
    /// 22/11 "các hệ"): Ống gió | Ống nước | Máng cáp. Cùng phong cách cực quang với hộp thoại ống gió theo bảng kiểu nối:
    ///  - đầu cực quang: ảnh lệnh + tên + dòng trạng thái của vùng đang chọn (sẵn sàng / còn N chỗ cần sửa);
    ///  - 3 thẻ vùng (chọn một; nhớ vùng + chip lần trước). Mỗi vùng giữ BẢN SAO bảng riêng — chuyển vùng không mất chữ đang sửa;
    ///  - vùng Ống nước: chip nhóm hệ (chọn nhiều, ít nhất 1) — bảng chỉ hiện dòng các nhóm đang bật + "Nhiều ống"; dòng nhóm tắt giữ nguyên;
    ///  - nút gạt phạm vi Cả view | Tự chọn (nhớ lần trước trong phiên Revit);
    ///  - thẻ "Bảng chọn giá" chia NHÓM theo loại giá (anh 23/11: "ô Loại dư"): mỗi nhóm tiêu đề cố định (tên + dùng cho trường hợp nào + cỡ tính
    ///    theo gì) + các dòng khoảng cỡ → giá (Family : Type), khoảng tối đa, ty + nút Thêm dòng riêng; kiểm chồng cỡ trong nhóm. Vùng / phần chỉ có
    ///    MỘT nhóm (máng cáp ngang) thì không hiện tiêu đề nhóm. Sửa ngay trong ô, kiểm ngay khi gõ;
    ///  - thẻ "Thông số" theo vùng: chung + ống gió 2 lớp / ống nước dốc + nhiều ống / máng nhiều máng;
    ///  - chân: family X-MEP mà bảng VÙNG đang chọn sẽ nạp (không nạp im lặng) + Huỷ / Chạy. Chạy khoá tới khi bảng vùng đó hết chỗ cần sửa.
    /// Dòng có loại không thuộc vùng (bảng sửa tay / bản X-MEP khác) giữ nguyên, ẩn, trả lại nguyên khi chạy — không ép thành loại đầu.
    /// Hợp đồng cũ một vùng (ống gió) giữ nguyên, không hiện thẻ vùng. Enter = Chạy (Enter trong ô số chỉ ghi ô), Esc = Huỷ.
    /// </summary>
    internal static class CuaSoGiaDo
    {
        /// <summary>Khoá cài đặt cấp người dùng: vùng + chip nhóm hệ lần trước (<see cref="NhoGiaDo"/>).</summary>
        public const string KhoaTuyChon = "DatGiaDo.TuyChon";

        /// <summary>Phạm vi lần trước (trong phiên Revit) — anh chạy nhiều lượt liền nhau thường cùng một cách chọn.</summary>
        static bool _caViewLanTruoc = true;

        /// <summary>Vùng + chip lần trước trong phiên Revit (null = chưa chạy lần nào trong phiên → đọc cài đặt).</summary>
        static NhoGiaDo _nhoPhien;

        /// <summary>Mở hộp thoại MỘT vùng ống gió (hợp đồng cũ, modal, trên Revit). null = anh bấm Huỷ / Esc.</summary>
        /// <param name="bang">Bảng của dự án — hộp thoại sửa trên BẢN SAO, trả bản sao trong kết quả.</param>
        /// <param name="dsGia">"Family : Type" giá có trong dự án + thư viện X-MEP (cho ô chọn giá).</param>
        /// <param name="thieu">Family X-MEP chưa có trong dự án (chân hiện những family bảng có dùng — sẽ nạp khi chạy).</param>
        public static TuyChonGiaDo Hoi(UIApplication app, BangGiaDo bang, IList<string> dsGia, IList<string> thieu, string tenView)
        {
            // đang chọn sẵn → mặc định Tự chọn (lệnh nhắc "chọn cả 2 ống" — chọn rồi Enter không được chạy cả view)
            int soDangChon = app?.ActiveUIDocument?.Selection.GetElementIds().Count ?? 0;
            var w = new CuaSo(BangMau.TheoRevit(), bang, dsGia, thieu, tenView, _caViewLanTruoc, soDangChon);
            if (app != null) new WindowInteropHelper(w).Owner = app.MainWindowHandle;
            w.CanGiua(app?.MainWindowHandle ?? IntPtr.Zero);
            w.ShowDialog();
            if (w.KetQua != null) _caViewLanTruoc = w.KetQua.CaView;
            return w.KetQua;
        }

        /// <summary>Bộ thử: dựng cửa sổ MỘT vùng (hợp đồng cũ) KHÔNG hiện modal — bộ thử Show() + GiaoDien.ChupAnh(...) + Close().</summary>
        internal static Window TaoThu(BangGiaDo bang, IList<string> dsGia, IList<string> thieu, string tenView, bool toi)
        {
            var w = new CuaSo(toi ? BangMau.MauToi : BangMau.MauSang, bang, dsGia, thieu, tenView, _caViewLanTruoc, 0);
            w.CanGiua(IntPtr.Zero);   // màn có cửa sổ Revit thử (laptop) — như lệnh thật
            return w;
        }

        /// <summary>
        /// Hộp thoại NHIỀU VÙNG (22/11 "các hệ"): mỗi vùng bảng + danh sách giá + family X-MEP chưa có của vùng đó. Mở ở vùng lần trước (phiên → cài đặt
        /// người dùng); chưa có lần trước mới mở <paramref name="vungMo"/>. Trả null = Huỷ; ngược lại <see cref="TuyChonGiaDo.Vung"/> = vùng anh chạy,
        /// <see cref="TuyChonGiaDo.Bang"/> = bảng vùng đó (bản sao đã sửa, gồm cả dòng đang ẩn), <see cref="TuyChonGiaDo.NhomOng"/> = chip nhóm hệ đang bật
        /// (vùng ống nước; vùng khác rỗng). Lệnh lưu Bang theo DatGiaDo.KhoaCua(Vung); hộp thoại tự nhớ vùng + chip.
        /// </summary>
        public static TuyChonGiaDo Hoi(UIApplication app, IDictionary<VungGiaDo, BangGiaDo> bang, VungGiaDo vungMo,
            IDictionary<VungGiaDo, IList<string>> dsGia, IDictionary<VungGiaDo, IList<string>> thieu, string tenView)
        {
            int soDangChon = app?.ActiveUIDocument?.Selection.GetElementIds().Count ?? 0;
            var nho = _nhoPhien ?? DocNho();
            var coVung = (bang?.Keys ?? Enumerable.Empty<VungGiaDo>()).ToList();
            var w = new CuaSo(BangMau.TheoRevit(), bang, VungMoDau(nho, vungMo, coVung), nho?.NhomOng, dsGia, thieu, tenView, _caViewLanTruoc, soDangChon,
                              nho?.Dung ?? false);
            if (app != null) new WindowInteropHelper(w).Owner = app.MainWindowHandle;
            w.CanGiua(app?.MainWindowHandle ?? IntPtr.Zero);
            w.ShowDialog();
            if (w.KetQua != null)
            {
                _caViewLanTruoc = w.KetQua.CaView;
                _nhoPhien = new NhoGiaDo { Vung = w.KetQua.Vung, NhomOng = w.ChipBat, Dung = w.KetQua.Phan == PhanGiaDo.Dung };
                try { LuuNho(_nhoPhien); }
                catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException)
                {
                    // chỉ là tiện ích nhớ vùng / hệ cho lần sau (phiên này vẫn nhớ qua biến tĩnh) — ghi loi.txt, không chặn lệnh anh vừa bấm Chạy
                    NhatKy.Loi("Lưu vùng / hệ lần trước của hộp thoại đặt giá đỡ", ex);
                }
            }
            return w.KetQua;
        }

        /// <summary>Bộ thử: dựng cửa sổ NHIỀU VÙNG không modal, mở ở <paramref name="vungMo"/> với chip <paramref name="chip"/> (null = mọi nhóm).</summary>
        internal static CuaSo TaoThu(IDictionary<VungGiaDo, BangGiaDo> bang, VungGiaDo vungMo, IDictionary<VungGiaDo, IList<string>> dsGia,
                                     IDictionary<VungGiaDo, IList<string>> thieu, string tenView, bool toi, IEnumerable<LoaiGiaDo> chip = null, bool dung = false)
        {
            var w = new CuaSo(toi ? BangMau.MauToi : BangMau.MauSang, bang, vungMo, chip, dsGia, thieu, tenView, _caViewLanTruoc, 0, dung);
            w.CanGiua(IntPtr.Zero);   // màn có cửa sổ Revit thử (laptop) — như lệnh thật
            return w;
        }

        /// <summary>Vùng + chip lần trước đã lưu (cấp người dùng); null = chưa có / tệp hỏng (CaiDat đã ghi loi.txt) → mở như lần đầu.</summary>
        internal static NhoGiaDo DocNho()
        {
            var n = CaiDat.DocCap<NhoGiaDo>(KhoaTuyChon, null, false, out _, out var loi);
            return loi == null ? n : null;
        }

        /// <summary>Lưu vùng + chip cho lần sau (cấp người dùng). Ném lỗi ghi tệp — người gọi quyết.</summary>
        internal static void LuuNho(NhoGiaDo n) => CaiDat.Luu(KhoaTuyChon, n, null, false);

        /// <summary>Vùng mở đầu: lần trước (nếu vùng đó có trong hộp thoại) → vùng lệnh đề nghị → vùng đầu tiên có.</summary>
        internal static VungGiaDo VungMoDau(NhoGiaDo nho, VungGiaDo vungMo, ICollection<VungGiaDo> coVung)
        {
            if (coVung == null || coVung.Count == 0) return vungMo;
            if (nho != null && coVung.Contains(nho.Vung)) return nho.Vung;
            return coVung.Contains(vungMo) ? vungMo : coVung.OrderBy(v => (int)v).First();
        }

        /// <summary>
        /// Bản sao sâu của bảng. Chép MỌI thuộc tính số / chữ / enum bằng phản chiếu (không liệt kê tay) — bảng còn được thêm thông số mới,
        /// liệt kê tay thì thông số mới bị mất lặng lẽ khi qua hộp thoại.
        /// </summary>
        internal static BangGiaDo Sao(BangGiaDo b)
        {
            var s = new BangGiaDo();
            ChepGiaTri(b, s);
            s.Dong = (b?.Dong ?? new List<DongGiaDo>()).Where(d => d != null).Select(SaoDong).ToList();
            return s;
        }

        static DongGiaDo SaoDong(DongGiaDo d)
        {
            var c = new DongGiaDo();
            ChepGiaTri(d, c);
            return c;
        }

        static void ChepGiaTri<T>(T tu, T toi) where T : class
        {
            if (tu == null) return;
            foreach (var p in typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance))
                if (p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0 && (p.PropertyType.IsValueType || p.PropertyType == typeof(string)))
                    p.SetValue(toi, p.GetValue(tu));
        }

        static List<string> Lay(IDictionary<VungGiaDo, IList<string>> d, VungGiaDo v)
            => d != null && d.TryGetValue(v, out var ds) && ds != null ? ds.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim()).ToList() : new List<string>();

        /// <summary>Cửa sổ thật. internal để bộ thử ép kiểu từ <see cref="TaoThu(BangGiaDo, IList{string}, IList{string}, string, bool)"/> và dùng các móc thử.</summary>
        internal sealed class CuaSo : Window
        {
            /// <summary>Mốc "không giới hạn" của cột Đến (bảng mặc định ghi 99999); ô Đến để trống = mốc này.</summary>
            const double VoHan = 99999;
            const double CaoHang = 38;
            /// <summary>Khoảng giá: dưới mức tối thiểu giữa 2 giá của luật rải là chặn; trên mức cảnh báo của vùng là vàng (vẫn chạy).</summary>
            static readonly double KhoangMin = new LuatRaiGiaDo().CachGiaToiThieuMm;
            /// <summary>Tooltip ô Ty (luật anh 22/11 19:30 — Core TyGiaDo).</summary>
            const string GoiYTy = "Đường kính ty ren M6 … M16 — M16 là cỡ lớn nhất (chuẩn MSS ghi M20 cho ống thép lớn → lấy M16)";

            /// <summary>Hồ sơ cố định của một vùng: chữ, ảnh thẻ, các loại dòng, ngưỡng cảnh báo khoảng.</summary>
            sealed class HoSo
            {
                public VungGiaDo Ma;
                public string Ten, MoTa, GoiY, Icon, DoiTuong, GoiYCaView, PhuBang, GoiYMacDinh;
                /// <summary>Hình minh hoạ thông số (gói ICON_REVIT minh_hoa, anh duyệt 23/11 — làm lại bộ v1): cách đầu, khoảng theo bảng, ty, sàn / dầm.</summary>
                public string MinhHoa;
                /// <summary>Các loại dòng của vùng = các NHÓM của bảng (thứ tự nhóm). Dòng loại khác = loại lạ, giữ nguyên ẩn.</summary>
                public LoaiGiaDo[] CacLoai;
                /// <summary>Khoảng &gt; mức này: vàng "xem lại" (ống gió / máng 3000; ống nước thép DN lớn hợp lệ tới 6000 — THIET_KE mục 1).</summary>
                public double KhoangCanhBao;

                public static HoSo Cua(VungGiaDo v)
                {
                    switch (v)
                    {
                        case VungGiaDo.OngNuoc:
                            return new HoSo
                            {
                                Ma = v, Ten = "Ống nước", MoTa = "Quang treo · giá V chung", Icon = "gia_do_ong_nuoc", MinhHoa = "minh_hoa_ong_nuoc", DoiTuong = "ống",
                                GoiY = "Ống nước ngang theo hệ: 1 ống → quang treo; nhiều ống song song cùng hệ, cùng đáy → chung một giá V",
                                GoiYCaView = "Mọi ống nước (ngang + đứng) của các hệ đang bật, đang hiện trong view",
                                PhuBang = "mm",
                                GoiYMacDinh = "Đưa các hệ đang hiện về mặc định X-MEP theo tiêu chuẩn (thép MSS · PP-R · uPVC · HDPE · PCCC NFPA 13; nhiều ống: giá V40x4 / V50x5 / V63x6 theo DN lớn nhất) — hệ đang tắt giữ nguyên",
                                CacLoai = NhomHe.OngNuoc.Concat(new[] { LoaiGiaDo.OngNuocChung, LoaiGiaDo.KhungDung, LoaiGiaDo.EkeTuong }).ToArray(),
                                KhoangCanhBao = 6000,
                                // anh 23/11: "vật liệu bỏ — vô nghĩa" (hệ đã tách bằng chip, ống chọn bằng Cả view / Tự chọn) → không cột Vật liệu
                            };
                        case VungGiaDo.MangCap:
                            return new HoSo
                            {
                                Ma = v, Ten = "Máng cáp", MoTa = "Giá V · nhiều máng chung", Icon = "gia_do_mang_cap", MinhHoa = "minh_hoa_mang_cap", DoiTuong = "máng",
                                GoiY = "Máng cáp ngang: giá V + 2 ty; nhiều máng sát nhau, cùng đáy → chung một giá V",
                                GoiYCaView = "Mọi máng cáp (ngang + đứng) đang hiện trong view",
                                PhuBang = "mm",
                                GoiYMacDinh = "Đưa bảng về mặc định X-MEP (giá V40x4 / V50x5 / V63x6 · khoảng 1500)",
                                CacLoai = new[] { LoaiGiaDo.MangCap, LoaiGiaDo.KhungDung, LoaiGiaDo.EkeTuong },
                                KhoangCanhBao = 3000,
                            };
                        default:
                            return new HoSo
                            {
                                Ma = VungGiaDo.OngGio, Ten = "Ống gió", MoTa = "Giá V · đai tròn · 2 lớp",
                                Icon = BieuTuong.IconChoLenh(typeof(DatGiaDo)) ?? "hvac_gia_do", MinhHoa = "minh_hoa_ong_gio", DoiTuong = "ống",
                                GoiY = "Ống gió ngang: chữ nhật → giá V + 2 ty · tròn → đai treo · 2 ống chồng nhau → giá chung 2 lớp",
                                GoiYCaView = "Mọi ống gió (ngang + đứng) đang hiện trong view",
                                PhuBang = "mm",
                                GoiYMacDinh = "Đưa bảng về mặc định X-MEP (V40x4 / V50x5, đai tròn, giá 2 lớp V50x5 · khoảng 1700)",
                                CacLoai = new[] { LoaiGiaDo.OngGioChuNhat, LoaiGiaDo.OngGioTron, LoaiGiaDo.OngGio2Lop, LoaiGiaDo.KhungDung, LoaiGiaDo.EkeTuong },
                                KhoangCanhBao = 3000,
                            };
                    }
                }
            }

            sealed class Hang
            {
                /// <summary>Dòng gốc (giữ các thuộc tính hộp thoại không hiện khi ghi ra).</summary>
                public DongGiaDo Goc;
                /// <summary>Loại giá của dòng = nhóm chứa dòng (cố định — đổi loại = xoá ở nhóm này, thêm ở nhóm kia).</summary>
                public LoaiGiaDo Loai;
                /// <summary>Loại không thuộc vùng (bảng sửa tay / bản X-MEP khác): không dựng ô, không hiện, chạy trả lại NGUYÊN dòng gốc.</summary>
                public bool La;
                public ComboBox ChonGia, Ty;
                public TextBox OTu, ODen, OGia, OKhoang;
                public TextBlock VoHanChu;
                public Button Xoa;
                /// <summary>Phần tử của dòng + cột trong lưới nhóm (dựng lại lưới khi thêm / xoá dòng mà không tạo lại ô).</summary>
                public readonly List<KeyValuePair<UIElement, int>> O = new List<KeyValuePair<UIElement, int>>();
            }

            /// <summary>
            /// Một NHÓM của bảng = một loại giá (anh 23/11 "ô Loại ở từng dòng dư"): tiêu đề cố định (nhãn màu + dùng khi nào + cỡ tính theo gì) +
            /// lưới các dòng + nút Thêm dòng riêng + chữ "chưa có dòng". Tiêu đề ẩn khi vùng / phần chỉ có một nhóm.
            /// </summary>
            sealed class NhomDong
            {
                public LoaiGiaDo Loai;
                public StackPanel Khung;
                public FrameworkElement Dau;
                public readonly Grid Luoi = new Grid();
                public TextBlock Trong;
                public Button Them;
            }

            sealed class ThongSo
            {
                public string Nhan, GoiY, DonVi = "mm";
                public Func<BangGiaDo, double> Doc;
                public Action<BangGiaDo, double> Ghi;
                /// <summary>Giá trị nhỏ nhất; <see cref="Ngat"/> = phải LỚN HƠN hẳn mức này.</summary>
                public double Min;
                public bool Ngat;
                /// <summary>Giá trị lớn nhất (gồm mốc); vô cực = không giới hạn.</summary>
                public double Max = double.PositiveInfinity;
                public TextBox O;
            }

            /// <summary>Một vùng trong cửa sổ: bản sao bảng, mọi dòng (kể cả dòng ẩn), ô thông số, lưới + dòng báo riêng — chuyển vùng chỉ đổi phần hiện.</summary>
            sealed class KhuVung
            {
                public HoSo Ho;
                public BangGiaDo Goc;
                public List<string> DsGia, Thieu;
                public HashSet<string> CoGia;
                /// <summary>Mọi dòng theo thứ tự bảng — gồm dòng nhóm hệ đang tắt (ẩn, giữ ô) và dòng loại lạ (không ô).</summary>
                public readonly List<Hang> DsHang = new List<Hang>();
                public readonly List<ThongSo> Ts = new List<ThongSo>();
                /// <summary>Các nhóm của bảng theo thứ tự <see cref="HoSo.CacLoai"/> (nhóm của phần / hệ khác ẩn).</summary>
                public readonly List<NhomDong> DsNhom = new List<NhomDong>();
                /// <summary>Nút "Thêm dòng" trên tiêu đề bảng — chỉ hiện khi đang có MỘT nhóm (không có tiêu đề nhóm để đặt nút).</summary>
                public Button NutThemChung;
                public TextBlock ChuPhuBang;
                public ScrollViewer Cuon;
                public StackPanel Than;
                public TextBlock ChuLoi, ChuCanhBao, ChuLuuY, ChuLoiTs, ThePhu;
                public DockPanel DongLoi, DongCanhBao, DongLuuY, DongLoiTs;
                /// <summary>Tiêu đề + thẻ Thông số (thông số ty / tuyến ngang — phần Đứng ẩn).</summary>
                public FrameworkElement TieuDeTs, TheTs;
                /// <summary>Ảnh minh hoạ thông số trong thẻ Thông số (null = DLL không có ảnh).</summary>
                public FrameworkElement AnhMinhHoa;
                public Border The;
                public string Ghi;
                public int SoCanSua, SoCanXem;
            }

            readonly BangMau _m;
            readonly ControlTemplate _mauOGia, _mauChip;
            readonly List<KhuVung> _dsVung = new List<KhuVung>();
            readonly bool _nhieuVung;
            readonly HashSet<LoaiGiaDo> _chip = new HashSet<LoaiGiaDo>();
            readonly Dictionary<LoaiGiaDo, ToggleButton> _nutChip = new Dictionary<LoaiGiaDo, ToggleButton>();
            readonly Grid _dau;
            readonly StackPanel _than, _hangChip;
            readonly ScrollViewer _cuonThan;
            readonly DockPanel _chan, _ghiNap;
            readonly RadioButton _caView, _tuChon, _ngang, _dungNut;
            readonly TextBlock _camXuc, _phu, _chuNap;
            readonly Button _nutChay, _nutXemTruoc, _nutTuDong;
            readonly string _tenView;
            readonly int _soDangChon;
            readonly Grid _goc;
            KhuVung _cur;
            bool _dangDung = true, _dongBo;
            /// <summary>Phần đang chọn: true = Đứng (khung V trên sàn + ê ke tường), false = Ngang.</summary>
            bool _dung;

            /// <summary>Kết quả: null = Huỷ.</summary>
            public TuyChonGiaDo KetQua { get; private set; }

            /// <summary>Chip nhóm hệ ống nước đang bật (thứ tự NhomHe.OngNuoc).</summary>
            public List<LoaiGiaDo> ChipBat => NhomHe.OngNuoc.Where(_chip.Contains).ToList();

            /// <summary>Hộp thoại MỘT vùng ống gió (hợp đồng cũ): không hiện thẻ vùng.</summary>
            /// <param name="soDangChon">Số phần tử đang chọn trong Revit: &gt; 0 thì mặc định Tự chọn.</param>
            public CuaSo(BangMau m, BangGiaDo bang, IList<string> dsGia, IList<string> thieu, string tenView, bool caView, int soDangChon = 0)
                : this(m, new Dictionary<VungGiaDo, BangGiaDo> { [VungGiaDo.OngGio] = bang }, VungGiaDo.OngGio, null,
                       new Dictionary<VungGiaDo, IList<string>> { [VungGiaDo.OngGio] = dsGia },
                       new Dictionary<VungGiaDo, IList<string>> { [VungGiaDo.OngGio] = thieu }, tenView, caView, soDangChon)
            {
            }

            /// <summary>Hộp thoại các vùng có trong <paramref name="bang"/> (≥ 2 vùng thì hiện thẻ vùng ở đỉnh).</summary>
            /// <param name="chip">Nhóm hệ ống nước bật sẵn (null / rỗng = mọi nhóm).</param>
            public CuaSo(BangMau m, IDictionary<VungGiaDo, BangGiaDo> bang, VungGiaDo vungMo, IEnumerable<LoaiGiaDo> chip,
                         IDictionary<VungGiaDo, IList<string>> dsGia, IDictionary<VungGiaDo, IList<string>> thieu,
                         string tenView, bool caView, int soDangChon = 0, bool dung = false)
            {
                _m = m ?? BangMau.MauSang;
                var coVung = (bang?.Keys ?? Enumerable.Empty<VungGiaDo>()).Distinct().OrderBy(v => (int)v).ToList();
                if (coVung.Count == 0) coVung.Add(VungGiaDo.OngGio);
                _nhieuVung = coVung.Count > 1;
                _tenView = string.IsNullOrWhiteSpace(tenView) ? "?" : tenView;
                _soDangChon = soDangChon;
                _dung = dung;
                foreach (var l in (chip ?? Enumerable.Empty<LoaiGiaDo>()).Where(NhomHe.LaOngNuoc)) _chip.Add(l);
                if (_chip.Count == 0) foreach (var l in NhomHe.OngNuoc) _chip.Add(l);

                Title = _nhieuVung ? "X-MEP – Đặt giá đỡ" : "X-MEP – Đặt giá đỡ ống gió";
                // anh 23/11 bỏ cột Vật liệu + ô Loại (nhóm có tiêu đề) → hẹp hơn bản 1010 / 900; phần rộng còn lại cho ảnh minh hoạ bên trái thẻ Thông số
                // (nhãn thông số dài nhất "Nhiều ống: đi chung tối thiểu" vẫn đủ chỗ)
                RongChuan = _nhieuVung ? 960 : 880;
                Width = RongChuan;
                SizeToContent = SizeToContent.Height;
                ResizeMode = ResizeMode.NoResize;
                // vị trí + cỡ theo MÀN đang có Revit (ViTriCuaSo.CanGiua — người gọi gọi trước khi hiện); chưa gọi thì giữa màn chính
                MaxHeight = SystemParameters.WorkArea.Height;
                WindowStartupLocation = WindowStartupLocation.CenterScreen;
                ShowInTaskbar = false;
                GiaoDien.ApDung(this, _m);
                Background = _m.NenThan;
                _mauOGia = TaoMauOGia();
                _mauChip = TaoMauChip();

                // ---- đầu cực quang ----
                _dau = GiaoDien.DauCucQuang(this, _m, AnhLenh(), GiaoDien.KhBang, _nhieuVung ? "Đặt giá đỡ" : "Đặt giá đỡ ống gió", false,
                    out _, out _phu, out _camXuc, out _);
                _phu.Text = _nhieuVung ? "Ống gió · ống nước · máng cáp — ngang và đứng" : "Ống gió ngang · giá V, đai ống tròn, giá chung 2 lớp";

                // ---- phạm vi (chữ theo vùng — ChonVung) ----
                _caView = Doan("Cả view", null);
                _tuChon = Doan("Tự chọn", null);
                // đang chọn sẵn → Tự chọn; còn lại theo lần trước
                (soDangChon <= 0 && caView ? _caView : _tuChon).IsChecked = true;
                var khungDoan = KhungDoan(_caView, _tuChon);
                // ---- phần Ngang | Đứng (anh 23/11: "tách phần ống đứng riêng, sp ngang riêng — bấm vào đâu thì hiện nội dung của phần đó"): bảng chỉ
                // hiện dòng của phần đang chọn, phần Đứng không có thông số ty → ẩn thẻ Thông số; Chạy chỉ đặt giá phần đó
                _ngang = Doan("Ngang", null, "phanGiaDo");
                _dungNut = Doan("Đứng", null, "phanGiaDo");
                (_dung ? _dungNut : _ngang).IsChecked = true;
                _ngang.Checked += (s, e) => AnToan(() => DoiPhan(false));
                _dungNut.Checked += (s, e) => AnToan(() => DoiPhan(true));
                var khungPhan = KhungDoan(_ngang, _dungNut);
                khungPhan.Margin = new Thickness(12, 0, 0, 0);
                var hangPham = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 16) };
                hangPham.Children.Add(khungDoan);
                hangPham.Children.Add(khungPhan);

                // ---- mỗi vùng: bảng + thông số + dòng báo riêng ----
                foreach (var v in coVung)
                    _dsVung.Add(DungVung(v, bang != null && bang.TryGetValue(v, out var b) ? b : null, Lay(dsGia, v), Lay(thieu, v)));

                // ---- thẻ vùng ở đỉnh thân ----
                var theVung = new Grid { Margin = new Thickness(0, 0, 0, 16), Visibility = _nhieuVung ? Visibility.Visible : Visibility.Collapsed };
                for (int i = 0; i < _dsVung.Count; i++)
                {
                    if (i > 0) theVung.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
                    theVung.ColumnDefinitions.Add(new ColumnDefinition());
                    var kv = _dsVung[i];
                    kv.The = TheVung(kv);
                    Grid.SetColumn(kv.The, i * 2);
                    theVung.Children.Add(kv.The);
                }

                // ---- chip nhóm hệ (chỉ vùng ống nước; thứ tự chuẩn hộp thoại v4: Hệ → Phạm vi) ----
                _hangChip = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14), Visibility = Visibility.Collapsed };
                var nhanHe = GiaoDien.Chu("Hệ", 13, _m.ChuPhu, dam: true, xuongDong: false);
                nhanHe.VerticalAlignment = VerticalAlignment.Center;
                nhanHe.Margin = new Thickness(2, 0, 12, 0);
                _hangChip.Children.Add(nhanHe);
                foreach (var l in NhomHe.OngNuoc)
                {
                    var nut = TaoChip(l);
                    _nutChip[l] = nut;
                    _hangChip.Children.Add(nut);
                }
                VeChip();

                // ---- chân: family sẽ nạp (theo bảng vùng đang chọn) | Huỷ + Chạy ----
                _chan = new DockPanel { Margin = new Thickness(24, 18, 24, 20) };
                var phai = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                var huy = GiaoDien.Nut(this, "Huỷ");
                huy.ToolTip = "Đóng, không đặt giá (Esc)";
                huy.Click += (s, e) => Close();
                _nutChay = GiaoDien.Nut(this, "Chạy", GiaoDien.KhXong, "NutRuc");
                _nutChay.Margin = new Thickness(8, 0, 0, 0);
                ToolTipService.SetShowOnDisabled(_nutChay, true);   // nút khoá vẫn nói vì sao khoá
                _nutChay.Click += (s, e) => AnToan(() => Chay());
                _nutXemTruoc = GiaoDien.Nut(this, "Xem trước");
                _nutXemTruoc.Margin = new Thickness(8, 0, 0, 0);
                _nutXemTruoc.ToolTip = "Tính khung và ê ke, chưa đặt giá vào mô hình";
                _nutXemTruoc.Click += (s, e) => AnToan(() => Chay(xemTruoc: true));
                phai.Children.Add(huy);
                phai.Children.Add(_nutXemTruoc);
                phai.Children.Add(_nutChay);
                _nutTuDong = GiaoDien.Nut(this, "Đặt tự động");
                _nutTuDong.Margin = new Thickness(8, 0, 0, 0);
                ToolTipService.SetShowOnDisabled(_nutTuDong, true);
                _nutTuDong.Click += (s, e) => AnToan(DatTuDong);
                phai.Children.Add(_nutTuDong);
                DockPanel.SetDock(phai, Dock.Right);
                _chan.Children.Add(phai);
                // QUY_UOC: không nạp family im lặng — nói trước family nào sẽ vào dự án
                _ghiNap = new DockPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 12, 0), Visibility = Visibility.Collapsed };
                var kNap = GiaoDien.KyHieu(GiaoDien.KhThongTin, 12.5, _m.ChuMo);
                kNap.Margin = new Thickness(0, 1, 8, 0);
                DockPanel.SetDock(kNap, Dock.Left);
                _ghiNap.Children.Add(kNap);
                _chuNap = GiaoDien.Chu("", 12, _m.ChuMo, xuongDong: false);
                _chuNap.VerticalAlignment = VerticalAlignment.Center;
                _ghiNap.Children.Add(_chuNap);
                _chan.Children.Add(_ghiNap);

                _than = new StackPanel { Margin = new Thickness(24, 16, 24, 0) };
                _than.Children.Add(theVung);
                _than.Children.Add(_hangChip);
                _than.Children.Add(hangPham);
                foreach (var kv in _dsVung) _than.Children.Add(kv.Than);
                // thân dài hơn màn (laptop 150 %, bảng ống nước nhiều dòng) thì CUỘN — chân Huỷ / Chạy luôn thấy, không chui dưới taskbar
                _cuonThan = new ScrollViewer
                {
                    Content = _than, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false,
                };

                var goc = new Grid();
                goc.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                goc.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                goc.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Grid.SetRow(_dau, 0);
                Grid.SetRow(_cuonThan, 1);
                Grid.SetRow(_chan, 2);
                goc.Children.Add(_dau);
                goc.Children.Add(_cuonThan);
                goc.Children.Add(_chan);
                Content = goc;
                _goc = goc;
                GiaoDien.KhungMem(this, goc);

                KeyDown += (s, e) =>
                {
                    if (e.Key != Key.Escape && e.Key != Key.Enter) return;
                    e.Handled = true;
                    // danh sách đang mở: Esc / Enter chỉ đóng danh sách, không đóng / chạy cả hộp thoại
                    var mo = _cur?.DsHang.FirstOrDefault(h => !h.La && (h.ChonGia.IsDropDownOpen || h.Ty.IsDropDownOpen));
                    if (mo != null) { mo.ChonGia.IsDropDownOpen = mo.Ty.IsDropDownOpen = false; return; }
                    if (e.Key == Key.Escape) Close();
                    else AnToan(() => Chay());
                };
                // đổi cao (đổi vùng / phần / thêm dòng / dòng báo): ViTriCuaSo.CanGiua giữ GIỮA màn đang có Revit (bản cũ kéo theo vùng làm việc màn
                // CHÍNH — Revit ở màn rời thì hộp thoại bị đẩy lên sát mép trên, anh báo 23/11)
                _dangDung = false;
                ApPhan();
                ChonVung(VungMoDau(null, vungMo, coVung));
            }

            /// <summary>Rộng thiết kế (DIP, trước khi co / giãn theo màn hình).</summary>
            internal double RongChuan { get; }

            /// <summary>Cao thiết kế điển hình (DIP) để tính tỉ lệ cân đối — bảng ống gió phần Ngang + thông số.</summary>
            internal const double CaoChuan = 860;

            /// <summary>Đặt giữa màn hình đang có cửa sổ <paramref name="owner"/> (0 = Revit), co / giãn cân đối theo màn (100 % / 150 %). Trả tỉ lệ.</summary>
            internal double CanGiua(IntPtr owner) => ViTriCuaSo.CanGiua(this, _goc, owner, RongChuan, CaoChuan);

            /// <summary>Tỉ lệ co / giãn đang áp (theo màn hình hoặc người dùng chọn; 1 = chưa áp) — đổi tỷ lệ khi đang mở thì cập nhật theo.</summary>
            internal double TiLeManHinh => ViTriCuaSo.LayTiLe(this);

            // ================= dựng =================

            static string So(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

            static string Ngan(string s, int n) => s.Length <= n ? s : s.Substring(0, n - 1) + "…";

            /// <summary>Ảnh lệnh theo Icons\gan_lenh.txt (dự phòng "hvac_gia_do"); gói icon chưa có ảnh → icon chữ "GĐ" màu HVAC như nút ribbon.</summary>
            static ImageSource AnhLenh()
            {
                var ten = BieuTuong.IconChoLenh(typeof(DatGiaDo)) ?? "hvac_gia_do";
                return (ImageSource)BieuTuong.Nap(ten + "_tooltip") ?? BieuTuong.Tao("GĐ", BieuTuong.Hvac, 40);
            }

            RadioButton Doan(string chu, string goiY, string nhom = "phamViGiaDo")
                => new RadioButton { Content = chu, GroupName = nhom, Style = (Style)FindResource("Doan"), ToolTip = goiY };

            Border KhungDoan(RadioButton a, RadioButton b)
            {
                var sp = new StackPanel { Orientation = Orientation.Horizontal };
                sp.Children.Add(a);
                sp.Children.Add(b);
                return new Border
                {
                    CornerRadius = new CornerRadius(16), Padding = new Thickness(2), BorderThickness = new Thickness(1), BorderBrush = _m.VienMem, Child = sp,
                    Background = new SolidColorBrush(_m.Toi ? Color.FromArgb(0x14, 255, 255, 255) : Color.FromArgb(0xC0, 255, 255, 255)),
                };
            }

            /// <summary>Phần riêng của một vùng: thẻ Bảng chọn giá + dòng báo, thẻ Thông số + dòng lỗi; dựng sẵn mọi dòng (ẩn theo chip / loại lạ khi đặt lưới).</summary>
            KhuVung DungVung(VungGiaDo ma, BangGiaDo bang, List<string> dsGia, List<string> thieu)
            {
                var kv = new KhuVung { Ho = HoSo.Cua(ma) };
                kv.Goc = Sao(bang ?? DatGiaDo.MacDinhCua(ma));
                kv.DsGia = dsGia.Distinct(StringComparer.Ordinal).OrderBy(t => t, StringComparer.Ordinal).ToList();
                kv.CoGia = new HashSet<string>(kv.DsGia, StringComparer.Ordinal);
                kv.Thieu = thieu.Distinct(StringComparer.Ordinal).ToList();

                // ---- thẻ Bảng chọn giá: các NHÓM theo loại giá (anh 23/11 "ô Loại dư") ----
                kv.NutThemChung = NutVien("Thêm dòng", GiaoDien.KhThem, "Thêm dòng cuối, cỡ nối tiếp dòng cuối — sửa mốc ngay sau đó",
                    () => ThemDong(kv, kv.DsNhom.FirstOrDefault(n => LoaiDangHien(kv, n.Loai))));
                var tieuDeBang = TieuDeMuc("Bảng chọn giá", kv.Ho.PhuBang, out kv.ChuPhuBang, kv.NutThemChung,
                    NutVien("Mặc định", GiaoDien.KhLamMoi, kv.Ho.GoiYMacDinh, () => MacDinhBang(kv)));
                // cột: Cỡ | Giá | Khoảng | Ty | xoá — mọi nhóm cùng bề rộng cột (cùng StackPanel → cột * bằng nhau, thẳng hàng với nhãn cột)
                // anh 23/11 "bỏ ghi chú": nhãn cột không còn tooltip dài
                var rongCot = new[] { new GridLength(166), new GridLength(1, GridUnitType.Star), new GridLength(92), new GridLength(86), new GridLength(34) };
                var dauCot = new Grid { Height = 24 };
                foreach (var rong in rongCot) dauCot.ColumnDefinitions.Add(new ColumnDefinition { Width = rong });
                NhanCot(dauCot, "Cỡ từ – đến", 0, null);
                NhanCot(dauCot, "Giá (Family : Type)", 1, null);
                NhanCot(dauCot, "Bước tối đa", 2, null);
                NhanCot(dauCot, "Ty", 3, null);
                var bangNhom = new StackPanel();
                foreach (var l in kv.Ho.CacLoai)
                {
                    var n = TaoNhom(kv, l, rongCot);
                    kv.DsNhom.Add(n);
                    bangNhom.Children.Add(n.Khung);
                }
                var cuon = new ScrollViewer
                {
                    Content = bangNhom, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    // ~9 dòng (kể cả tiêu đề nhóm) không cuộn — ống gió 3 nhóm 4 dòng không cuộn; ống nước 6 nhóm ~37 dòng mới cuộn (cửa sổ không vượt màn laptop)
                    MaxHeight = 9 * CaoHang + 4,
                };
                kv.Cuon = cuon;
                // thanh cuộn dọc lấy chỗ cột * → nhãn cột lùi theo để khớp ô bên dưới
                cuon.ScrollChanged += (s, e) =>
                    dauCot.Margin = new Thickness(0, 0, cuon.ComputedVerticalScrollBarVisibility == Visibility.Visible ? 10 : 0, 0);
                var noiBang = new StackPanel();
                noiBang.Children.Add(dauCot);
                noiBang.Children.Add(cuon);
                var theBang = GiaoDien.The(_m, noiBang, new Thickness(14, 6, 8, 8));
                theBang.CornerRadius = new CornerRadius(14);
                // 2 mức như bảng kiểu nối: đỏ = chặn Chạy · vàng = cần xem, vẫn chạy được
                var (_, chuDo, _) = _m.TheoMuc(Muc.KhongLam);
                var (_, chuVang, _) = _m.TheoMuc(Muc.CanKiem);
                kv.DongLoi = DongBao(GiaoDien.KhCam, chuDo, out kv.ChuLoi);
                kv.DongCanhBao = DongBao(GiaoDien.KhCanhBao, chuVang, out kv.ChuCanhBao);
                kv.DongLuuY = DongBao(GiaoDien.KhThongTin, _m.ChuPhu, out kv.ChuLuuY);

                // ---- thẻ Thông số ----
                ThemThongSo(kv);
                var tieuDeTs = TieuDeMuc("Thông số", ma == VungGiaDo.OngNuoc ? "mm · dốc %" : "mm",
                    NutVien("Mặc định", GiaoDien.KhLamMoi, "Đưa các thông số về mặc định X-MEP", () => MacDinhTs(kv)));
                tieuDeTs.Margin = new Thickness(0, 18, 0, 8);
                var luoiTs = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
                foreach (var t in kv.Ts) luoiTs.Children.Add(DungOThongSo(kv, t));
                // hình minh hoạ thông số bên trái (anh 23/11 "lấy bộ V1 và cải cách nó lại" — phiên icon làm, anh duyệt): rê chuột xem cỡ thật
                FrameworkElement noiTs = luoiTs;
                kv.AnhMinhHoa = TaoMinhHoa(kv.Ho.MinhHoa);
                if (kv.AnhMinhHoa != null)
                {
                    var dpTs = new DockPanel();
                    DockPanel.SetDock(kv.AnhMinhHoa, Dock.Left);
                    dpTs.Children.Add(kv.AnhMinhHoa);
                    dpTs.Children.Add(luoiTs);
                    noiTs = dpTs;
                }
                var theTs = GiaoDien.The(_m, noiTs, new Thickness(16, 8, 12, 8));
                theTs.CornerRadius = new CornerRadius(14);
                kv.DongLoiTs = DongBao(GiaoDien.KhCam, chuDo, out kv.ChuLoiTs);
                kv.TieuDeTs = tieuDeTs;
                kv.TheTs = theTs;

                kv.Than = new StackPanel { Visibility = Visibility.Collapsed };
                kv.Than.Children.Add(tieuDeBang);
                kv.Than.Children.Add(theBang);
                kv.Than.Children.Add(kv.DongLoi);
                kv.Than.Children.Add(kv.DongCanhBao);
                kv.Than.Children.Add(kv.DongLuuY);
                kv.Than.Children.Add(tieuDeTs);
                kv.Than.Children.Add(theTs);
                kv.Than.Children.Add(kv.DongLoiTs);

                // anh 23/11 "vật liệu bỏ": dòng có mẫu vật liệu (bảng lưu trước — PPR / PVC / HDPE) bỏ khỏi bảng (Chạy ghi lại bảng không còn dòng đó)
                foreach (var d in kv.Goc.Dong.Where(d => d == null || string.IsNullOrWhiteSpace(d.VatLieu))) kv.DsHang.Add(TaoHang(kv, d));
                DungLuoi(kv);
                return kv;
            }

            /// <summary>
            /// Thông số theo vùng (THIET_KE mục 1): CHUNG (cách phụ kiện, né mối, tim ty cách mép, ty cách đầu thanh, ty dài nhất, ty mặc định, làm tròn ty)
            /// + ống gió 3 thông số 2 lớp (y hệt hộp cũ) / ống nước dốc tối đa + 3 thông số nhiều ống / máng 3 thông số nhiều máng.
            /// </summary>
            static void ThemThongSo(KhuVung kv)
            {
                switch (kv.Ho.Ma)
                {
                    case VungGiaDo.OngNuoc:
                        ThemTs(kv, "Cách phụ kiện", "Giá đầu / cuối tuyến cách phụ kiện, van (cút, tê, côn, van…)", b => b.CachPhuKienMm, (b, v) => b.CachPhuKienMm = v, 0, true);
                        ThemTs(kv, "Né mối nối", "Không đặt giá trong ± khoảng này quanh mối nối, thân tê, đầu nhánh", b => b.NeMoiMm, (b, v) => b.NeMoiMm = v, 0, false);
                        ThemChungTy(kv, "Tim ty cách mép ống", "Giá V chung: tim ty cách mép ngoài ống ngoài cùng (gồm bảo ôn), ≥ 10 để ty không chạm ống",
                            "Giá V chung: tim ty cách đầu thanh V");
                        ThemTs(kv, "Dốc tối đa", "Ống dốc hơn mức này là ống xiên — bước sau. Thoát nước dốc 1–2,5 % vẫn đặt quang treo theo dốc",
                            b => b.DocToiDaPhanTram, (b, v) => b.DocToiDaPhanTram = v, 0, true, 10, "%");
                        ThemTs(kv, "Nhiều ống: khe tối đa", "Khe ngang tối đa giữa mặt ngoài 2 ống kề nhau (gồm bảo ôn) để chung một giá V",
                            b => b.NhomKheMaxMm, (b, v) => b.NhomKheMaxMm = v, 0, false);
                        ThemTs(kv, "Nhiều ống: đáy lệch tối đa", "Đáy ngoài (gồm bảo ôn) các ống lệch nhau quá mức này → mỗi ống quang treo riêng",
                            b => b.NhomLechDayMm, (b, v) => b.NhomLechDayMm = v, 0, false);
                        ThemTs(kv, "Nhiều ống: đi chung tối thiểu", "Đoạn các ống đi cùng nhau ngắn hơn mức này → không làm giá chung, mỗi ống quang treo riêng",
                            b => b.NhomChongMinMm, (b, v) => b.NhomChongMinMm = v, 0, false);
                        break;
                    case VungGiaDo.MangCap:
                        ThemTs(kv, "Cách phụ kiện", "Giá đầu / cuối tuyến cách phụ kiện máng (co, tê, chuyển cỡ…)", b => b.CachPhuKienMm, (b, v) => b.CachPhuKienMm = v, 0, true);
                        ThemTs(kv, "Né mối nối", "Không đặt giá trong ± khoảng này quanh tấm nối máng", b => b.NeMoiMm, (b, v) => b.NeMoiMm = v, 0, false);
                        ThemChungTy(kv, "Tim ty cách mép máng", "Tim ty ren cách mép ngoài máng, ≥ 10 để ty không chạm máng", "Tim ty cách đầu thanh V");
                        ThemTs(kv, "Nhiều máng: khe tối đa", "Khe ngang tối đa giữa 2 máng kề nhau để chung một giá V",
                            b => b.NhomKheMaxMm, (b, v) => b.NhomKheMaxMm = v, 0, false);
                        ThemTs(kv, "Nhiều máng: đáy lệch tối đa", "Đáy các máng lệch nhau quá mức này → mỗi máng giá riêng",
                            b => b.NhomLechDayMm, (b, v) => b.NhomLechDayMm = v, 0, false);
                        ThemTs(kv, "Nhiều máng: đi chung tối thiểu", "Đoạn các máng đi cùng nhau ngắn hơn mức này → không làm giá chung",
                            b => b.NhomChongMinMm, (b, v) => b.NhomChongMinMm = v, 0, false);
                        break;
                    default:
                        // ống gió: Y HỆT hộp thoại 22/11 (nhãn, gợi ý, ngưỡng, thứ tự)
                        ThemTs(kv, "Cách phụ kiện", "Giá đầu / cuối tuyến cách phụ kiện (cút, tê, côn…)", b => b.CachPhuKienMm, (b, v) => b.CachPhuKienMm = v, 0, true);
                        ThemTs(kv, "Né mối bích", "Không đặt giá trong ± khoảng này quanh mối bích", b => b.NeMoiMm, (b, v) => b.NeMoiMm = v, 0, false);
                        ThemChungTy(kv, "Tim ty cách mép ống", "Tim ty ren cách mép ngoài ống (gồm bảo ôn), ≥ 10 để ty không chạm ống", "Tim ty cách đầu thanh V");
                        ThemTs(kv, "2 lớp: khe đứng tối đa", "Khe đứng giữa đáy ống trên và đỉnh ống dưới — lớn hơn thì không làm giá chung", b => b.HaiLopCachMaxMm, (b, v) => b.HaiLopCachMaxMm = v, 0, true);
                        ThemTs(kv, "2 lớp: chồng tối thiểu", "Đoạn 2 ống chồng nhau (dọc tuyến) ngắn hơn mức này thì không làm giá chung — lệnh dùng tối thiểu 400", b => b.HaiLopChongMinMm, (b, v) => b.HaiLopChongMinMm = v, 0, false);
                        ThemTs(kv, "2 lớp: mép lệch tối đa", "2 ống lệch ngang: mép cách nhau dưới mức này vẫn tính là chồng (ty ống dưới vướng ống trên)", b => b.HaiLopSatMm, (b, v) => b.HaiLopSatMm = v, 0, false);
                        break;
                }
            }

            /// <summary>Thông số ty chung mọi vùng (theo thứ tự hộp thoại ống gió): tim ty cách mép, ty cách đầu thanh, ty dài nhất, ty mặc định, làm tròn ty.</summary>
            static void ThemChungTy(KhuVung kv, string nhanMep, string goiYMep, string goiYDau)
            {
                ThemTs(kv, nhanMep, goiYMep, b => b.TimTyCachMepMm, (b, v) => b.TimTyCachMepMm = v, 10, false);
                ThemTs(kv, "Ty cách đầu thanh", goiYDau, b => b.TyCachDauThanhMm, (b, v) => b.TyCachDauThanhMm = v, 0, false);
                ThemTs(kv, "Ty dài nhất (dò sàn)", "Dò sàn / dầm / mái phía trên trong khoảng này", b => b.TyMaxMm, (b, v) => b.TyMaxMm = v, 0, true);
                ThemTs(kv, "Ty mặc định", "Ty khi không thấy sàn / dầm phía trên — giá ghi Cần kiểm", b => b.TyMacDinhMm, (b, v) => b.TyMacDinhMm = v, 0, true);
                ThemTs(kv, "Làm tròn ty", "Làm tròn XUỐNG chiều dài ty (1–50) — ít bộ hình học, Revit đặt nhanh hơn", b => b.TyLamTronMm, (b, v) => b.TyLamTronMm = v, 1, false, 50);
            }

            static void ThemTs(KhuVung kv, string nhan, string goiY, Func<BangGiaDo, double> doc, Action<BangGiaDo, double> ghi, double min, bool ngat,
                               double max = double.PositiveInfinity, string donVi = "mm")
                => kv.Ts.Add(new ThongSo { Nhan = nhan, GoiY = goiY, Doc = doc, Ghi = ghi, Min = min, Ngat = ngat, Max = max, DonVi = donVi });

            /// <summary>Thẻ vùng ở đỉnh: ảnh + tên + mô tả ngắn (giải thích dài ở tooltip). Thẻ đang chọn sáng + viền màu trạng thái bảng.</summary>
            Border TheVung(KhuVung kv)
            {
                var oAnh = new Border
                {
                    Width = 44, Height = 44, CornerRadius = new CornerRadius(14), Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center,
                    Background = new SolidColorBrush(_m.Toi ? Color.FromArgb(30, 255, 255, 255) : Color.FromArgb(200, 255, 255, 255)),
                    BorderBrush = new SolidColorBrush(_m.Toi ? Color.FromArgb(44, 255, 255, 255) : Colors.White), BorderThickness = new Thickness(1),
                };
                GiaoDien.DatAnh(oAnh, BieuTuong.Nap(kv.Ho.Icon + "_tooltip"), GiaoDien.KhBang, _m);
                var dp = new DockPanel();
                DockPanel.SetDock(oAnh, Dock.Left);
                dp.Children.Add(oAnh);
                var cot = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                cot.Children.Add(GiaoDien.Chu(kv.Ho.Ten, 16, _m.Chu, dam: true, xuongDong: false));
                kv.ThePhu = new TextBlock { Text = kv.Ho.MoTa, FontSize = 12.5, Margin = new Thickness(0, 3, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, Foreground = _m.ChuMo };
                cot.Children.Add(kv.ThePhu);
                dp.Children.Add(cot);
                var the = new Border
                {
                    CornerRadius = new CornerRadius(18), Padding = new Thickness(12, 10, 14, 10), BorderThickness = new Thickness(1.5), Cursor = Cursors.Hand,
                    Child = dp, ToolTip = kv.Ho.GoiY, Background = Brushes.Transparent, BorderBrush = _m.VienMem, Opacity = 0.78,
                };
                // thẻ ở đỉnh cửa sổ: bấm được CẢ thẻ, kể cả phần lọt dải kéo 44 px của WindowChrome (anh 21/11: "chỉ nửa dưới thẻ bấm được")
                WindowChrome.SetIsHitTestVisibleInChrome(the, true);
                var ma = kv.Ho.Ma;
                the.MouseLeftButtonUp += (s, e) => AnToan(() => ChonVung(ma));
                the.MouseEnter += (s, e) => { if (_cur != kv) the.Opacity = 0.95; };
                the.MouseLeave += (s, e) => { if (_cur != kv) the.Opacity = 0.78; };
                return the;
            }

            /// <summary>Màu ánh theo trạng thái (như hộp thoại ống gió theo bảng kiểu nối): xanh ngọc sẵn sàng · hổ phách cần xem · hồng đỏ lỗi chặn.</summary>
            static Color[] MauAnh(Muc m)
            {
                switch (m)
                {
                    case Muc.Xong: return new[] { BangMau.Mau(0x34D399), BangMau.Mau(0x14B8A6), BangMau.Mau(0xA78BFA) };
                    case Muc.CanKiem: return new[] { BangMau.Mau(0xFBBF24), BangMau.Mau(0xF08A2E), BangMau.Mau(0xFF77A8) };
                    default: return new[] { BangMau.Mau(0xFF77A8), BangMau.Mau(0xEF4444), BangMau.Mau(0xA78BFA) };
                }
            }

            void VeThe()
            {
                if (!_nhieuVung || _cur == null) return;
                var mau = MauAnh(_cur.SoCanSua > 0 ? Muc.KhongLam : _cur.SoCanXem > 0 ? Muc.CanKiem : Muc.Xong);
                var vienChon = new LinearGradientBrush(Color.FromArgb(0xD0, mau[0].R, mau[0].G, mau[0].B), Color.FromArgb(0xD0, mau[2].R, mau[2].G, mau[2].B), 0);
                var nenChon = new SolidColorBrush(_m.Toi ? Color.FromArgb(0x22, 255, 255, 255) : Color.FromArgb(0xEE, 255, 255, 255));
                foreach (var kv in _dsVung)
                {
                    bool chon = kv == _cur;
                    kv.The.BorderBrush = chon ? (Brush)vienChon : _m.VienMem;
                    kv.The.Background = chon ? (Brush)nenChon : Brushes.Transparent;
                    kv.The.Opacity = chon ? 1 : 0.78;
                    kv.ThePhu.Foreground = chon ? _m.ChuPhu : _m.ChuMo;
                }
            }

            /// <summary>Chữ chip nhóm hệ (thuật ngữ anh 10/11: nước lạnh / giải nhiệt, không ghi "Chiller").</summary>
            static string TenChip(LoaiGiaDo l)
            {
                switch (l)
                {
                    case LoaiGiaDo.OngChiller: return "Nước lạnh / GN";
                    case LoaiGiaDo.OngNuocKhac: return "Khác";
                    default: return NhomHe.Ten(l);
                }
            }

            static string GoiYChip(LoaiGiaDo l)
            {
                switch (l)
                {
                    case LoaiGiaDo.OngChiller: return "Nước lạnh, nước giải nhiệt: hệ Hydronic hoặc tên hệ CHWS / CWS / CDWS…";
                    case LoaiGiaDo.OngCapNuoc: return "Cấp nước lạnh / nóng (Domestic, CW / HW)";
                    case LoaiGiaDo.OngThoatNuoc: return "Thoát nước, thông hơi (Sanitary / Vent) — ống dốc vẫn đặt quang treo theo dốc";
                    case LoaiGiaDo.OngPCCC: return "Chữa cháy (Fire Protection: sprinkler, họng nước)";
                    default: return "Ống nước hệ khác / chưa nhận ra hệ — giá theo dòng Ống khác, kết quả ghi Cần kiểm";
                }
            }

            /// <summary>Màu hệ (chuẩn hộp thoại v4 HINH_API): HVAC #1E88E5 · CTN #00A39A · PCCC #E5482A · ĐIỆN #F5A300; ống khác xám.</summary>
            static Color MauHe(LoaiGiaDo l)
            {
                switch (l)
                {
                    case LoaiGiaDo.OngChiller: return BangMau.Mau(0x1E88E5);
                    case LoaiGiaDo.OngCapNuoc:
                    case LoaiGiaDo.OngThoatNuoc: return BangMau.Mau(0x00A39A);
                    case LoaiGiaDo.OngPCCC: return BangMau.Mau(0xE5482A);
                    case LoaiGiaDo.MangCap: return BangMau.Mau(0xF5A300);
                    default: return BangMau.Mau(0x8A8F98);
                }
            }

            /// <summary>Nền + chữ nhãn loại (ô Loại, chip) theo loại và giao diện sáng / tối — chữ đủ tương phản trên mặt thẻ (≥ 4,5).</summary>
            (string nen, string chu) MauNhan(LoaiGiaDo l)
            {
                bool t = _m.Toi;
                switch (l)
                {
                    case LoaiGiaDo.OngGioChuNhat: return t ? ("#2EF08A2E", "#FDBA74") : ("#26E07A1F", "#9A4A0B");
                    case LoaiGiaDo.OngGioTron: return t ? ("#2634D399", "#7EE2B8") : ("#2610B981", "#0F7A55");
                    case LoaiGiaDo.OngGio2Lop:
                    case LoaiGiaDo.OngNuocChung: return t ? ("#2EA78BFA", "#C4B5FD") : ("#268B5CF6", "#5B3FC4");
                    case LoaiGiaDo.OngChiller: return t ? ("#3A1E88E5", "#90CAF9") : ("#241E88E5", "#155FA8");
                    case LoaiGiaDo.OngCapNuoc:
                    case LoaiGiaDo.OngThoatNuoc: return t ? ("#3800A39A", "#6EE7DC") : ("#2400A39A", "#00706A");
                    case LoaiGiaDo.OngPCCC: return t ? ("#3AE5482A", "#FCA393") : ("#24E5482A", "#B0341B");
                    case LoaiGiaDo.MangCap: return t ? ("#38F5A300", "#FCD34D") : ("#29F5A300", "#875800");
                    case LoaiGiaDo.KhungDung: return t ? ("#33F472B6", "#F9A8D4") : ("#24DB2777", "#9D174D");
                    case LoaiGiaDo.EkeTuong: return t ? ("#3322D3EE", "#67E8F9") : ("#240891B2", "#0E6377");
                    default: return t ? ("#339CA3AF", "#D1D5DB") : ("#1F6B7280", "#4B5563");
                }
            }

            /// <summary>Chip nhóm hệ: chấm màu hệ + tên; bật = nền màu hệ dịu, tắt = mờ. Space / bấm chuột đổi.</summary>
            ToggleButton TaoChip(LoaiGiaDo l)
            {
                var sp = new StackPanel { Orientation = Orientation.Horizontal };
                sp.Children.Add(new System.Windows.Shapes.Ellipse
                {
                    Width = 8, Height = 8, Fill = BangMau.Co(MauHe(l)), Margin = new Thickness(0, 1, 7, 0), VerticalAlignment = VerticalAlignment.Center,
                });
                sp.Children.Add(new TextBlock { Text = TenChip(l), FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center });
                var nut = new ToggleButton
                {
                    Content = sp, Template = _mauChip, Padding = new Thickness(11, 4, 13, 5), Margin = new Thickness(0, 0, 8, 0), Cursor = Cursors.Hand,
                    FocusVisualStyle = null, IsChecked = _chip.Contains(l), VerticalAlignment = VerticalAlignment.Center,
                };
                nut.Click += (s, e) => AnToan(() => DoiChip(l, nut.IsChecked == true));
                nut.MouseEnter += (s, e) => { if (!_chip.Contains(l)) nut.Opacity = 0.85; };
                nut.MouseLeave += (s, e) => nut.Opacity = _chip.Contains(l) ? 1 : 0.55;
                return nut;
            }

            void VeChip()
            {
                foreach (var kv in _nutChip)
                {
                    bool bat = _chip.Contains(kv.Key);
                    var nut = kv.Value;
                    if (nut.IsChecked != bat) nut.IsChecked = bat;
                    var g = MauHe(kv.Key);
                    nut.Background = bat ? BangMau.Co(Color.FromArgb(_m.Toi ? (byte)0x38 : (byte)0x22, g.R, g.G, g.B)) : Brushes.Transparent;
                    nut.BorderBrush = bat ? BangMau.Co(Color.FromArgb(0xCC, g.R, g.G, g.B)) : _m.VienMem;
                    nut.Foreground = bat ? BangMau.Co((Color)ColorConverter.ConvertFromString(MauNhan(kv.Key).chu)) : _m.ChuMo;
                    nut.FontWeight = bat ? FontWeights.SemiBold : FontWeights.Normal;
                    nut.Opacity = bat ? 1 : 0.55;
                }
            }

            DockPanel TieuDeMuc(string ten, string phu, params Button[] nut) => TieuDeMuc(ten, phu, out _, nut);

            DockPanel TieuDeMuc(string ten, string phu, out TextBlock chuPhu, params Button[] nut)
            {
                var dp = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
                var spNut = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                foreach (var b in nut) spNut.Children.Add(b);
                DockPanel.SetDock(spNut, Dock.Right);
                dp.Children.Add(spNut);
                var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                sp.Children.Add(GiaoDien.Chu(ten, 13.5, _m.Chu, dam: true, xuongDong: false));
                var p = GiaoDien.Chu(phu, 12, _m.ChuMo, xuongDong: false);
                p.Margin = new Thickness(8, 1, 0, 0);
                p.VerticalAlignment = VerticalAlignment.Center;
                p.TextTrimming = TextTrimming.CharacterEllipsis;
                sp.Children.Add(p);
                dp.Children.Add(sp);
                chuPhu = p;
                return dp;
            }

            /// <summary>
            /// Nhóm của bảng: tiêu đề (nhãn màu loại + dùng khi nào · cỡ tính theo gì + nút Thêm dòng của nhóm) + lưới dòng + chữ "Chưa có dòng".
            /// Nhãn cùng màu chip hệ / màu loại cũ (ống gió: chữ nhật cam · tròn xanh ngọc · 2 lớp tím; ống nước màu hệ; khung hồng; ê ke xanh lơ).
            /// </summary>
            NhomDong TaoNhom(KhuVung kv, LoaiGiaDo l, IEnumerable<GridLength> rongCot)
            {
                var n = new NhomDong { Loai = l };
                foreach (var r in rongCot) n.Luoi.ColumnDefinitions.Add(new ColumnDefinition { Width = r });
                var (nen, chu) = MauNhan(l);
                var nhan = new Border
                {
                    CornerRadius = new CornerRadius(6), Padding = new Thickness(9, 1, 9, 2), VerticalAlignment = VerticalAlignment.Center,
                    Background = BangMau.Co((Color)ColorConverter.ConvertFromString(nen)),
                    Child = new TextBlock { Text = NhomHe.Ten(l), FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = BangMau.Co((Color)ColorConverter.ConvertFromString(chu)) },
                };
                var moTa = GiaoDien.Chu(MoTaNhom(kv, l), 12, _m.ChuMo, xuongDong: false);
                moTa.VerticalAlignment = VerticalAlignment.Center;
                moTa.Margin = new Thickness(10, 1, 0, 0);
                moTa.TextTrimming = TextTrimming.CharacterEllipsis;
                n.Them = NutVien("Thêm dòng", GiaoDien.KhThem, "Thêm dòng " + NhomHe.Ten(l) + " — cỡ nối tiếp dòng cuối của nhóm, sửa mốc ngay sau đó", () => ThemDong(kv, n));
                n.Them.Padding = new Thickness(9, 2, 11, 2);
                n.Them.FontSize = 11.5;
                n.Them.Margin = new Thickness(6, 0, 8, 0);
                var dau = new DockPanel { Margin = new Thickness(0, 8, 0, 4) };
                DockPanel.SetDock(n.Them, Dock.Right);
                dau.Children.Add(n.Them);
                var trai = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                trai.Children.Add(nhan);
                trai.Children.Add(moTa);
                dau.Children.Add(trai);
                n.Dau = dau;
                n.Trong = GiaoDien.Chu(LaTuyChon(l) ? "Chưa có dòng — không đặt " + (l == LoaiGiaDo.KhungDung ? "khung trên sàn" : "ê ke tường") : "Chưa có dòng",
                                       12, _m.ChuMo, xuongDong: false);
                n.Trong.FontStyle = FontStyles.Italic;
                n.Trong.Margin = new Thickness(4, 0, 0, 6);
                n.Khung = new StackPanel();
                n.Khung.Children.Add(dau);
                n.Khung.Children.Add(n.Luoi);
                n.Khung.Children.Add(n.Trong);
                return n;
            }

            /// <summary>
            /// Ảnh minh hoạ thông số (nhúng "XMEP.MinhHoa.&lt;tên&gt;.png", 480×270 DIP): khung bo góc 232 DIP bên trái thẻ Thông số, rê chuột hiện cỡ thật.
            /// Nền ảnh trắng (cả giao diện tối — như một tấm hình). null = DLL không có ảnh (không chặn hộp thoại).
            /// </summary>
            FrameworkElement TaoMinhHoa(string ten)
            {
                var anh = string.IsNullOrEmpty(ten) ? null : BieuTuong.NapMinhHoa(ten);
                if (anh == null || anh.Width <= 0) return null;
                const double Rong = 232;
                var khung = new Border
                {
                    Width = Rong, Height = Math.Round(Rong * anh.Height / anh.Width, 1), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1),
                    BorderBrush = _m.VienMem, Margin = new Thickness(0, 6, 16, 6), VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Help,
                    Background = new ImageBrush(anh) { Stretch = Stretch.UniformToFill },
                };
                RenderOptions.SetBitmapScalingMode(khung, BitmapScalingMode.HighQuality);
                var lon = new Border
                {
                    CornerRadius = new CornerRadius(12), Background = Brushes.White, Padding = new Thickness(4),
                    Child = new System.Windows.Controls.Image { Source = anh, Width = anh.Width, Height = anh.Height, Stretch = Stretch.Uniform },
                };
                khung.ToolTip = new System.Windows.Controls.ToolTip { Content = lon, Padding = new Thickness(0), Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
                ToolTipService.SetInitialShowDelay(khung, 200);
                ToolTipService.SetShowDuration(khung, 60000);
                return khung;
            }

            /// <summary>Giá của nhóm dùng khi nào + cỡ tính theo gì (chữ ngắn ở tiêu đề nhóm — thay ô Loại + tooltip cột Cỡ cũ).</summary>
            static string MoTaNhom(KhuVung kv, LoaiGiaDo l)
            {
                var dt = kv.Ho.DoiTuong;
                switch (l)
                {
                    case LoaiGiaDo.OngGioChuNhat: return "thanh V + 2 ty · cỡ = bề rộng ống";
                    case LoaiGiaDo.OngGioTron: return "đai treo · cỡ = đường kính";
                    case LoaiGiaDo.OngGio2Lop: return "2 ống chồng nhau, chung ty · cỡ = ống rộng hơn";
                    case LoaiGiaDo.OngNuocChung: return "các ống song song cùng hệ, cùng đáy · chung giá V · cỡ = DN lớn nhất";
                    case LoaiGiaDo.MangCap: return "giá V + 2 ty · máng sát nhau cùng đáy chung giá · cỡ = bề rộng máng";
                    case LoaiGiaDo.KhungDung: return "khung V trên mặt sàn mỗi tầng · cỡ = bề rộng ô (" + dt + " + khe)";
                    case LoaiGiaDo.EkeTuong:
                        return dt + " đứng giữa 2 sàn, dọc tường · khoảng theo phương đứng · cỡ = " + (kv.Ho.Ma == VungGiaDo.OngNuoc ? "DN" : "bề rộng ô");
                    default: return "một ống · quang treo · cỡ = DN";   // các hệ ống nước (chip)
                }
            }

            /// <summary>Khung trên sàn / ê ke tường: xoá hết dòng = không đặt loại đó (lệnh nêu ống đứng chưa có) — không bắt "có dòng", xoá được dòng cuối.</summary>
            static bool LaTuyChon(LoaiGiaDo l) => LaDung(l);

            Button NutVien(string chu, string kh, string goiY, Action bam)
            {
                var b = GiaoDien.Nut(this, chu, kh, "NutMem");
                b.Padding = new Thickness(11, 3, 13, 3);
                b.FontSize = 12;
                b.Margin = new Thickness(6, 0, 0, 0);
                b.ToolTip = goiY;
                b.Click += (s, e) => AnToan(bam);
                return b;
            }

            void NhanCot(Grid g, string chu, int cot, string goiY)
            {
                var t = GiaoDien.Chu(chu, 11.5, _m.ChuMo, xuongDong: false);
                t.VerticalAlignment = VerticalAlignment.Center;
                if (!string.IsNullOrEmpty(goiY)) t.ToolTip = goiY;
                Grid.SetColumn(t, cot);
                g.Children.Add(t);
            }

            DockPanel DongBao(string kh, Brush mau, out TextBlock chu)
            {
                var dp = new DockPanel { Margin = new Thickness(4, 8, 0, 0), Visibility = Visibility.Collapsed };
                var k = GiaoDien.KyHieu(kh, 12.5, mau);
                k.Margin = new Thickness(0, 1, 8, 0);
                k.VerticalAlignment = VerticalAlignment.Top;
                DockPanel.SetDock(k, Dock.Left);
                dp.Children.Add(k);
                chu = GiaoDien.Chu("", 12.5, mau);
                dp.Children.Add(chu);
                return dp;
            }

            /// <summary>Ô số: kiểm ngay khi gõ (nút Chạy mở / khoá theo chữ đang gõ — ô chưa mất tiêu điểm vẫn tính); chuẩn hoá chữ khi rời ô / Enter.</summary>
            TextBox ONhap(string chu, double rong, string goiY, bool laDen = false)
            {
                // anh 23/11 "bỏ ghi chú": ô nhập không hiện tooltip (goiY chỉ còn làm chú thích mã)
                var o = new TextBox
                {
                    Text = chu, Width = rong, FontSize = 12.5, HorizontalContentAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                o.TextChanged += (s, e) => AnToan(KiemLai);
                o.LostKeyboardFocus += (s, e) => AnToan(() => ChuanHoa(o, laDen));
                o.KeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; AnToan(() => ChuanHoa(o, laDen)); } };
                return o;
            }

            /// <summary>"1.500" → "1500"; ô Đến ≥ 99999 → trống (= ∞). Chữ không đọc được giữ nguyên để anh sửa.</summary>
            static void ChuanHoa(TextBox o, bool laDen)
            {
                var s = o.Text.Trim();
                if (s.Length == 0 || !BangKieuNoiSua.DocSo(s, out var v)) return;
                var chuan = laDen && v >= VoHan - 1e-6 ? "" : So(v);
                if (o.Text != chuan) o.Text = chuan;
            }

            Hang TaoHang(KhuVung kv, DongGiaDo d)
            {
                var h = new Hang { Goc = d, Loai = d.Loai };
                // loại không thuộc vùng (bảng sửa tay / bản X-MEP khác): giữ nguyên, ẩn — KHÔNG ép thành loại đầu (ép rồi ghi lại = đổi loại lặng lẽ)
                if (Array.IndexOf(kv.Ho.CacLoai, d.Loai) < 0) { h.La = true; return h; }
                // loại = nhóm chứa dòng (tiêu đề nhóm) — không còn ô Loại ở từng dòng (anh 23/11 "dư")

                // cỡ: Từ – Đến (Đến trống = ∞)
                var co = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                h.OTu = ONhap(So(Math.Max(0, d.TuMm)), 60, "Cỡ từ (không gồm mốc này); 0 = từ cỡ nhỏ nhất");
                co.Children.Add(h.OTu);
                var gach = GiaoDien.Chu("–", 12.5, _m.ChuMo, xuongDong: false);
                gach.VerticalAlignment = VerticalAlignment.Center;
                gach.Margin = new Thickness(6, 0, 6, 0);
                co.Children.Add(gach);
                var oDen = new Grid { Width = 66 };
                h.ODen = ONhap(d.DenMm >= VoHan - 1e-6 ? "" : So(d.DenMm), 66, "Cỡ đến (gồm mốc này). Để trống = không giới hạn", laDen: true);
                h.VoHanChu = new TextBlock
                {
                    Text = "∞", Foreground = _m.ChuMo, FontSize = 14, IsHitTestVisible = false,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                };
                h.ODen.TextChanged += (s, e) => h.VoHanChu.Visibility = h.ODen.Text.Trim().Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                h.VoHanChu.Visibility = h.ODen.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                oDen.Children.Add(h.ODen);
                oDen.Children.Add(h.VoHanChu);
                co.Children.Add(oDen);
                h.O.Add(new KeyValuePair<UIElement, int>(co, 0));

                // giá: ô chọn (danh sách) + ô gõ đè lên phần chữ — gõ được tên chưa có trong danh sách mà vẫn giữ kiểu ô chọn ngầm của X-MEP
                var oGia = new Grid { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
                h.ChonGia = new ComboBox { ItemsSource = kv.DsGia, IsTabStop = false };
                h.OGia = new TextBox
                {
                    Text = d.Gia ?? "", Template = _mauOGia, Background = _m.OMoNhap, MinHeight = 0, Padding = new Thickness(8, 0, 4, 0),
                    Margin = new Thickness(1, 1, 26, 1), VerticalContentAlignment = VerticalAlignment.Center, FontSize = 12.5,
                };
                h.ChonGia.SelectedItem = kv.CoGia.Contains(h.OGia.Text.Trim()) ? h.OGia.Text.Trim() : null;
                h.ChonGia.SelectionChanged += (s, e) => AnToan(() =>
                {
                    if (_dongBo || !(h.ChonGia.SelectedItem is string chon) || chon == h.OGia.Text) return;
                    h.OGia.Text = chon;
                    h.OGia.Focus();
                    h.OGia.CaretIndex = chon.Length;
                });
                h.OGia.TextChanged += (s, e) => AnToan(() =>
                {
                    // giữ mục đang chọn trong danh sách khớp chữ đang gõ (danh sách thả xuống tô đúng mục) — cờ chặn vòng lặp 2 chiều
                    _dongBo = true;
                    try
                    {
                        var t = h.OGia.Text.Trim();
                        var muon = kv.CoGia.Contains(t) ? t : null;
                        if (!Equals(h.ChonGia.SelectedItem, muon)) h.ChonGia.SelectedItem = muon;
                    }
                    finally { _dongBo = false; }
                    KiemLai();
                });
                h.OGia.KeyDown += (s, e) =>
                {
                    // tiêu điểm vào danh sách: chữ gõ không có trong danh sách thì ComboBox không tự đưa vào → ↑↓ / Esc vẫn ở ô gõ
                    if (e.Key == Key.F4) { e.Handled = true; h.ChonGia.IsDropDownOpen = true; h.ChonGia.Focus(); }
                    else if (e.Key == Key.Enter) { e.Handled = true; h.OGia.Text = h.OGia.Text.Trim(); }
                };
                h.ChonGia.DropDownClosed += (s, e) => { if (h.ChonGia.IsKeyboardFocusWithin) h.OGia.Focus(); };
                h.OGia.GotKeyboardFocus += (s, e) => AnToan(KiemLai);
                h.OGia.LostKeyboardFocus += (s, e) => AnToan(KiemLai);
                oGia.Children.Add(h.ChonGia);
                oGia.Children.Add(h.OGia);
                h.O.Add(new KeyValuePair<UIElement, int>(oGia, 1));

                h.OKhoang = ONhap(d.KhoangMaxMm > 0 ? So(d.KhoangMaxMm) : "", 72, "Khoảng cách tối đa giữa 2 giá liền nhau (mm)");
                h.OKhoang.HorizontalAlignment = HorizontalAlignment.Left;
                h.O.Add(new KeyValuePair<UIElement, int>(h.OKhoang, 2));

                // ty: M6 … M16 (luật anh 22/11 19:30 — Core TyGiaDo), mọi vùng. Bảng đã lưu ghi ty lạ (vd M20) → GIỮ trong ô để anh sửa, không tự đổi
                var cacTy = TyGiaDo.CacCo.Select(TyGiaDo.Ten).ToList();
                var tyDangCo = TyGiaDo.Ten(d.DkTyMm > 0 ? d.DkTyMm : 10);
                if (!cacTy.Contains(tyDangCo)) cacTy.Add(tyDangCo);
                h.Ty = new ComboBox
                {
                    ItemsSource = cacTy, SelectedItem = tyDangCo, Width = 74, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
                };
                h.Ty.SelectionChanged += (s, e) => AnToan(KiemLai);
                h.O.Add(new KeyValuePair<UIElement, int>(h.Ty, 3));

                h.Xoa = new Button { Style = (Style)FindResource("NutKhung"), Content = GiaoDien.KhXoa, ToolTip = "Xoá dòng", Width = 28, Height = 28, FontSize = 12 };
                h.Xoa.Click += (s, e) => AnToan(() => XoaDong(kv, h));
                h.O.Add(new KeyValuePair<UIElement, int>(h.Xoa, 4));
                return h;
            }

            /// <summary>Dòng (không lạ) của nhóm loại <paramref name="l"/> theo thứ tự bảng — kể cả khi nhóm đang ẩn.</summary>
            static IEnumerable<Hang> DongNhom(KhuVung kv, LoaiGiaDo l) => kv.DsHang.Where(h => !h.La && h.Loai == l);

            /// <summary>Các nhóm đang hiện (phần + chip đang chọn) theo thứ tự nhóm.</summary>
            List<NhomDong> NhomHienCua(KhuVung kv) => kv.DsNhom.Where(n => LoaiDangHien(kv, n.Loai)).ToList();

            /// <summary>
            /// Đặt ô của mỗi dòng vào lưới NHÓM của nó (ô giữ nguyên — chữ đang gõ không mất). Bấm chip / đổi phần chỉ ẩn / hiện cả nhóm (anh 23/11 "bấm
            /// chọn các hệ bị lác chậm"); chỉ nhóm có dòng thêm / xoá mới xếp lại ô (thứ tự Tab theo Children). Một nhóm đang hiện → ẩn tiêu đề nhóm,
            /// hiện nút Thêm dòng trên tiêu đề bảng + mô tả nhóm ở chữ phụ của bảng; nhiều nhóm → mỗi nhóm tiêu đề + nút riêng.
            /// </summary>
            void DungLuoi(KhuVung kv)
            {
                var nhomHien = NhomHienCua(kv);
                bool motNhom = nhomHien.Count == 1;
                foreach (var n in kv.DsNhom)
                {
                    var dong = DongNhom(kv, n.Loai).ToList();
                    var dangCo = n.Luoi.Children.Cast<UIElement>().ToList();
                    var can = dong.SelectMany(h => h.O.Select(o => o.Key)).ToList();
                    if (dangCo.Count != can.Count || !new HashSet<UIElement>(dangCo).SetEquals(can))
                    {
                        n.Luoi.Children.Clear();
                        foreach (var h in dong)
                            foreach (var o in h.O)
                            {
                                Grid.SetColumn(o.Key, o.Value);
                                n.Luoi.Children.Add(o.Key);
                            }
                    }
                    while (n.Luoi.RowDefinitions.Count < dong.Count) n.Luoi.RowDefinitions.Add(new RowDefinition { Height = new GridLength(CaoHang) });
                    while (n.Luoi.RowDefinitions.Count > dong.Count) n.Luoi.RowDefinitions.RemoveAt(n.Luoi.RowDefinitions.Count - 1);
                    for (int i = 0; i < dong.Count; i++)
                    {
                        foreach (var o in dong[i].O)
                        {
                            Grid.SetRow(o.Key, i);
                            if (o.Key.Visibility != Visibility.Visible) o.Key.Visibility = Visibility.Visible;
                        }
                        // dòng cuối của nhóm BẮT BUỘC (giá ngang) không xoá được — xoá là cả loại đó không có giá; khung / ê ke xoá hết = không đặt
                        dong[i].Xoa.Visibility = dong.Count > 1 || LaTuyChon(n.Loai) ? Visibility.Visible : Visibility.Collapsed;
                    }
                    bool hien = nhomHien.Contains(n);
                    n.Khung.Visibility = hien ? Visibility.Visible : Visibility.Collapsed;
                    n.Dau.Visibility = hien && !motNhom ? Visibility.Visible : Visibility.Collapsed;
                    n.Trong.Visibility = dong.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                }
                kv.NutThemChung.Visibility = motNhom ? Visibility.Visible : Visibility.Collapsed;
                kv.ChuPhuBang.Text = motNhom ? MoTaNhom(kv, nhomHien[0].Loai) + " · mm" : kv.Ho.PhuBang;
            }

            FrameworkElement DungOThongSo(KhuVung kv, ThongSo t)
            {
                var dp = new DockPanel { Height = 36, Margin = new Thickness(0, 0, 18, 0) };
                var dv = GiaoDien.Chu(t.DonVi, 12, _m.ChuMo, xuongDong: false);
                dv.VerticalAlignment = VerticalAlignment.Center;
                dv.Margin = new Thickness(6, 0, 0, 0);
                dv.Width = 24;   // "mm" và "%" cùng bề rộng → ô số các hàng thẳng cột (24: "mm" Segoe 12 rộng ~20, không bị cắt "…")
                DockPanel.SetDock(dv, Dock.Right);
                t.O = ONhap(So(t.Doc(kv.Goc)), 72, t.GoiY);
                DockPanel.SetDock(t.O, Dock.Right);
                var nhan = GiaoDien.Chu(t.Nhan, 12.5, _m.Chu, xuongDong: false);
                nhan.VerticalAlignment = VerticalAlignment.Center;
                nhan.ToolTip = t.GoiY;
                dp.Children.Add(dv);
                dp.Children.Add(t.O);
                dp.Children.Add(nhan);
                return dp;
            }

            // ================= vùng, chip =================

            /// <summary>
            /// Loại <paramref name="l"/> đang hiện trong vùng: thuộc vùng, thuộc PHẦN đang chọn (Đứng = khung V trên sàn + ê ke tường; Ngang = còn lại),
            /// và (vùng ống nước, phần Ngang) là "Nhiều ống" hoặc nhóm có chip bật.
            /// </summary>
            bool LoaiDangHien(KhuVung kv, LoaiGiaDo l)
                => Array.IndexOf(kv.Ho.CacLoai, l) >= 0 && LaDung(l) == _dung
                   && (kv.Ho.Ma != VungGiaDo.OngNuoc || l == LoaiGiaDo.OngNuocChung || LaDung(l) || _chip.Contains(l));

            /// <summary>Loại dòng của phần Đứng (ống đứng).</summary>
            static bool LaDung(LoaiGiaDo l) => l == LoaiGiaDo.KhungDung || l == LoaiGiaDo.EkeTuong;

            /// <summary>Đổi phần Ngang / Đứng: mọi vùng dựng lại lưới (ô Loại chỉ loại của phần), ẩn / hiện thẻ Thông số, kiểm lại.</summary>
            void DoiPhan(bool dung)
            {
                if (_dangDung || _dung == dung) return;
                _dung = dung;
                foreach (var kv in _dsVung)
                {
                    kv.Ghi = null;
                    DungLuoi(kv);   // chỉ ẩn / hiện nhóm của phần
                }
                ApPhan();
                KiemLai();
            }

            /// <summary>Thẻ Thông số (ty, mối, 2 lớp, dốc… — chỉ giá ngang) ẩn ở phần Đứng; chữ + gợi ý hai nút theo vùng.</summary>
            void ApPhan()
            {
                foreach (var kv in _dsVung)
                {
                    var hien = _dung ? Visibility.Collapsed : Visibility.Visible;
                    if (kv.TieuDeTs != null) kv.TieuDeTs.Visibility = hien;
                    if (kv.TheTs != null) kv.TheTs.Visibility = hien;
                    if (_dung) kv.DongLoiTs.Visibility = Visibility.Collapsed;
                }
            }

            /// <summary>Dòng đang hiện (sửa, kiểm, móc thử) theo thứ tự TRÊN MÀN: từng nhóm đang hiện, trong nhóm theo thứ tự bảng.</summary>
            List<Hang> Hien(KhuVung kv) => NhomHienCua(kv).SelectMany(n => DongNhom(kv, n.Loai)).ToList();

            void ChonVung(VungGiaDo v)
            {
                var kv = _dsVung.FirstOrDefault(k => k.Ho.Ma == v);
                if (kv == null) return;
                _cur = kv;
                foreach (var k in _dsVung) k.Than.Visibility = k == kv ? Visibility.Visible : Visibility.Collapsed;
                _hangChip.Visibility = v == VungGiaDo.OngNuoc ? Visibility.Visible : Visibility.Collapsed;
                _caView.Content = "Cả view \"" + Ngan(_tenView, 34) + "\"";
                _caView.ToolTip = kv.Ho.GoiYCaView + " \"" + _tenView + "\"";
                _tuChon.Content = "Tự chọn " + kv.Ho.DoiTuong + (_soDangChon > 0 ? " · " + _soDangChon : "");
                _tuChon.ToolTip = _soDangChon > 0 ? "Dùng " + _soDangChon + " phần tử đang chọn" : "Quét chọn " + kv.Ho.DoiTuong + " sau khi bấm Chạy";
                var dt = kv.Ho.DoiTuong.Length > 0 ? char.ToUpper(kv.Ho.DoiTuong[0], CultureInfo.CurrentCulture) + kv.Ho.DoiTuong.Substring(1) : "";
                _ngang.Content = dt + " ngang";
                _ngang.ToolTip = "Giá " + kv.Ho.DoiTuong + " ngang — " + kv.Ho.GoiY + ". Bảng chỉ hiện dòng giá ngang; Chạy chỉ đặt giá ngang";
                _dungNut.Content = dt + " đứng";
                _dungNut.ToolTip = dt + " đứng: khung V trên mặt sàn mỗi tầng + ê ke tường giữa 2 sàn. Bảng chỉ hiện nhóm Khung trên sàn / Ê ke tường; Chạy chỉ đặt giá "
                                 + kv.Ho.DoiTuong + " đứng";
                KiemLai();
            }

            /// <summary>
            /// Bật / tắt chip nhóm hệ: nhóm của hệ tắt ẩn (dòng giữ nguyên trong bảng, trả lại khi chạy), không bắt "có dòng"; giữ ít nhất 1 chip. Anh 23/11
            /// "bấm chọn các hệ bị lác chậm, không mềm mại": chip đổi màu NGAY; lưới + kiểm chạy sau khung vẽ (Background) và chỉ ẩn / hiện nhóm
            /// (DungLuoi); bỏ dòng ghi chú "Tắt …: N dòng ẩn".
            /// </summary>
            void DoiChip(LoaiGiaDo nhom, bool bat, bool ngay = false)
            {
                if (!NhomHe.LaOngNuoc(nhom)) return;
                var kv = _dsVung.FirstOrDefault(k => k.Ho.Ma == VungGiaDo.OngNuoc);
                if (kv != null) kv.Ghi = null;
                if (bat) _chip.Add(nhom);
                else if (_chip.Contains(nhom))
                {
                    if (_chip.Count <= 1) { if (kv != null) kv.Ghi = "Cần ít nhất 1 hệ."; }
                    else _chip.Remove(nhom);
                }
                VeChip();
                void Ve()
                {
                    if (kv != null) DungLuoi(kv);
                    KiemLai();
                }
                if (ngay) Ve();
                else
                {
                    _soLanChip++;
                    int lan = _soLanChip;
                    // bấm liên tiếp nhiều chip: chỉ dựng lần cuối
                    Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => { if (lan == _soLanChip) AnToan(Ve); }));
                }
            }

            int _soLanChip;

            /// <summary>QUY_UOC: không nạp family im lặng — chân nói trước family X-MEP nào bảng VÙNG đang chọn (dòng đang hiện) sẽ đưa vào dự án.</summary>
            void CapNhatNap(KhuVung kv)
            {
                var dung = Hien(kv).Select(h => h.OGia.Text.Trim()).ToList();
                var nap = kv.Thieu.Where(f => dung.Any(g => g.StartsWith(f + " : ", StringComparison.Ordinal))).ToList();
                _chuNap.Text = nap.Count > 0 ? "Sẽ nạp: " + string.Join(", ", nap) : "";
                _chuNap.ToolTip = nap.Count > 0 ? "Family X-MEP chưa có trong dự án — nạp khi bấm Chạy:\n" + string.Join("\n", nap) : null;
                _ghiNap.Visibility = nap.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            }

            // ================= sửa bảng =================

            static double TyCua(Hang h)
                => h.Ty.SelectedItem is string s && s.Length > 1 && BangKieuNoiSua.DocSo(s.Substring(1), out var v) && v > 0 ? v : 10;

            static double DocHoac(TextBox o, double macDinh)
                => BangKieuNoiSua.DocSo(o.Text, out var v) ? v : macDinh;

            static double DenCua(Hang h)
            {
                var s = h.ODen.Text.Trim();
                return s.Length == 0 || !BangKieuNoiSua.DocSo(s, out var v) ? VoHan : v;
            }

            /// <summary>
            /// Thêm dòng vào NHÓM <paramref name="n"/>: nối tiếp dòng cuối của nhóm (cùng giá / khoảng / ty, cỡ từ mốc trên của nó; dòng cuối đang tới ∞
            /// thì cắt ở mốc tạm để 2 dòng không chồng cỡ). Nhóm trống: dòng đầu của loại đó trong bảng mặc định của vùng. Con trỏ vào ô Đến để sửa mốc.
            /// </summary>
            void ThemDong(KhuVung kv, NhomDong n)
            {
                if (n == null || !LoaiDangHien(kv, n.Loai)) return;
                var dong = DongNhom(kv, n.Loai).ToList();
                Hang moi;
                TextBox oSua;
                int viTri;
                if (dong.Count == 0)
                {
                    var md = DatGiaDo.MacDinhCua(kv.Ho.Ma).Dong.FirstOrDefault(d => d.Loai == n.Loai)
                             ?? new DongGiaDo { Loai = n.Loai, TuMm = 0, DenMm = VoHan, Gia = "", KhoangMaxMm = 1700, DkTyMm = 10 };
                    moi = TaoHang(kv, SaoDong(md));
                    oSua = moi.ODen;
                    viTri = ViTriChen(kv, n.Loai);
                }
                else
                {
                    var cuoi = dong[dong.Count - 1];
                    double tu = Math.Max(0, DocHoac(cuoi.OTu, 0)), den = DenCua(cuoi), moc = den;
                    oSua = cuoi.ODen;
                    if (den >= VoHan - 1e-6)
                    {
                        moc = tu > 0 ? tu + 500 : 1000;
                        cuoi.ODen.Text = So(moc);
                    }
                    var d = SaoDong(cuoi.Goc);
                    d.Loai = n.Loai;
                    d.TuMm = moc;
                    d.DenMm = VoHan;
                    d.Gia = cuoi.OGia.Text.Trim();
                    var kh = DocHoac(cuoi.OKhoang, 0);
                    d.KhoangMaxMm = kh > 0 ? kh : 1700;   // dòng cuối đang gõ sai thì dòng mới không chép cái sai
                    d.DkTyMm = TyCua(cuoi);
                    moi = TaoHang(kv, d);
                    viTri = kv.DsHang.IndexOf(cuoi) + 1;
                }
                kv.DsHang.Insert(viTri, moi);
                DungLuoi(kv);
                kv.Ghi = "Đã thêm dòng" + (NhomHienCua(kv).Count > 1 ? " " + NhomHe.Ten(n.Loai) : "") + " — sửa mốc nếu cần.";
                KiemLai();
                // đặt con trỏ sau khi lưới dựng xong (ô mới chưa có kích thước thì cuộn tới không được)
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
                {
                    oSua.BringIntoView();
                    oSua.Focus();
                    oSua.SelectAll();
                }));
            }

            /// <summary>Chỗ chèn dòng đầu của một nhóm đang trống: sau dòng cuối của các nhóm đứng trước nó (thứ tự nhóm) — bảng ghi ra vẫn theo nhóm.</summary>
            static int ViTriChen(KhuVung kv, LoaiGiaDo l)
            {
                int thu = Array.IndexOf(kv.Ho.CacLoai, l), viTri = 0;
                for (int i = 0; i < kv.DsHang.Count; i++)
                {
                    var h = kv.DsHang[i];
                    if (!h.La && Array.IndexOf(kv.Ho.CacLoai, h.Loai) <= thu) viTri = i + 1;
                }
                return viTri;
            }

            /// <summary>Xoá được: dòng đang hiện; dòng cuối của nhóm giá NGANG giữ lại (xoá là cả loại đó không có giá), khung / ê ke xoá hết được.</summary>
            bool XoaDuoc(KhuVung kv, Hang h)
                => h != null && !h.La && LoaiDangHien(kv, h.Loai) && (LaTuyChon(h.Loai) || DongNhom(kv, h.Loai).Count() > 1);

            void XoaDong(KhuVung kv, Hang h)
            {
                if (!XoaDuoc(kv, h)) return;
                kv.DsHang.Remove(h);
                DungLuoi(kv);
                kv.Ghi = "Đã xoá 1 dòng" + (NhomHienCua(kv).Count > 1 ? " " + NhomHe.Ten(h.Loai) : "") + ".";
                KiemLai();
            }

            /// <summary>Mặc định X-MEP của VÙNG (DatGiaDo.MacDinhCua) cho các dòng đang hiện; dòng hệ đang tắt + dòng loại lạ giữ nguyên.</summary>
            void MacDinhBang(KhuVung kv)
            {
                var hien = Hien(kv);
                int viTri = hien.Count > 0 ? kv.DsHang.IndexOf(hien[0]) : kv.DsHang.Count;
                foreach (var h in hien) kv.DsHang.Remove(h);
                var moi = DatGiaDo.MacDinhCua(kv.Ho.Ma).Dong.Where(d => LoaiDangHien(kv, d.Loai)).Select(d => TaoHang(kv, d)).ToList();
                kv.DsHang.InsertRange(Math.Min(viTri, kv.DsHang.Count), moi);
                DungLuoi(kv);
                kv.Ghi = "Đã đưa bảng về mặc định XMEP.";
                KiemLai();
            }

            void MacDinhTs(KhuVung kv)
            {
                var md = DatGiaDo.MacDinhCua(kv.Ho.Ma);
                foreach (var t in kv.Ts) t.O.Text = So(t.Doc(md));
                kv.Ghi = "Đã đưa thông số về mặc định XMEP.";
                KiemLai();
            }

            // ================= kiểm =================

            /// <summary>Kiểm vùng đang chọn theo chữ đang hiện trong ô (rẻ, chạy mỗi lần gõ); tô ô, ghi các dòng báo, mở / khoá nút Chạy.</summary>
            void KiemLai()
            {
                if (_dangDung || _cur == null) return;
                var kv = _cur;
                var hien = Hien(kv);
                var loi = new List<string>();       // chặn Chạy (đỏ)
                var canhBao = new List<string>();   // cần xem, vẫn chạy được (vàng)
                var luuY = new List<string>();
                var loiTs = new List<string>();
                var to = new Dictionary<Control, Muc>();
                void Danh(Control c, Muc muc)
                {
                    if (!to.TryGetValue(c, out var cu) || cu != Muc.KhongLam) to[c] = muc;
                }

                if (hien.Count == 0) loi.Add("Bảng trống — bấm Thêm dòng");
                // kiểm TỪNG NHÓM (anh 23/11: "Dòng 5 và 10: cỡ chồng nhau" là do 2 loại nằm lẫn một bảng): dòng đánh số trong nhóm, câu báo mang tên
                // nhóm; chỉ một nhóm đang hiện (không tiêu đề nhóm) thì "Dòng n" như bảng một loại
                var nhomHien = NhomHienCua(kv);
                bool motNhom = nhomHien.Count == 1;
                foreach (var n in nhomHien)
                {
                    var dong = DongNhom(kv, n.Loai).ToList();
                    var tenNhom = NhomHe.Ten(n.Loai);
                    string Ten(int j) => (motNhom ? "Dòng " : tenNhom + " · dòng ") + (j + 1);
                    var khoang = new List<Tuple<int, double, double>>();   // (dòng trong nhóm, từ, đến) của các dòng đọc được cỡ
                    for (int i = 0; i < dong.Count; i++)
                    {
                        var h = dong[i];
                        var ten = Ten(i);
                        bool coTu = true, coDen = true;
                        double tu = 0, den = VoHan;
                        var sTu = h.OTu.Text.Trim();
                        if (sTu.Length > 0 && !BangKieuNoiSua.DocSo(sTu, out tu)) { loi.Add(ten + ": Từ không phải số"); Danh(h.OTu, Muc.KhongLam); coTu = false; }
                        else if (tu < 0) { loi.Add(ten + ": Từ phải ≥ 0"); Danh(h.OTu, Muc.KhongLam); coTu = false; }
                        var sDen = h.ODen.Text.Trim();
                        if (sDen.Length > 0 && !BangKieuNoiSua.DocSo(sDen, out den)) { loi.Add(ten + ": Đến không phải số"); Danh(h.ODen, Muc.KhongLam); coDen = false; }
                        else if (sDen.Length > 0 && den <= 0) { loi.Add(ten + ": Đến phải > 0"); Danh(h.ODen, Muc.KhongLam); coDen = false; }
                        if (coTu && coDen)
                        {
                            if (den <= tu) { loi.Add(ten + ": Từ phải nhỏ hơn Đến"); Danh(h.ODen, Muc.KhongLam); }
                            else khoang.Add(Tuple.Create(i, tu, den));
                        }
                        // ty ngoài bộ M6–M16 (bảng lưu trước luật 22/11 19:30, vd M20): giữ để anh sửa — vàng, vẫn chạy được (lệnh báo Cần kiểm)
                        var ty = TyCua(h);
                        if (!TyGiaDo.LaCoChuan(ty)) { canhBao.Add(ten + ": ty " + TyGiaDo.Ten(ty) + " ngoài M6–M16"); Danh(h.Ty, Muc.CanKiem); }

                        var gia = h.OGia.Text.Trim();
                        if (gia.Length == 0) { loi.Add(ten + ": chưa chọn giá"); Danh(h.ChonGia, Muc.KhongLam); }
                        // danh sách rỗng = không biết dự án có gì (bộ thử / đọc lỗi) → không kết tội mọi dòng.
                        // Chỉ cảnh báo, không chặn: lệnh tìm trong MỌI FamilySymbol của dự án (vd type v1 nhóm Generic Model), danh sách có thể thiếu.
                        else if (kv.CoGia.Count > 0 && !kv.CoGia.Contains(gia)) { canhBao.Add(ten + ": dự án chưa có type này"); Danh(h.ChonGia, Muc.CanKiem); }

                        // Khoảng < mức tối thiểu giữa 2 giá: luật rải đặt 1 giá mỗi Khoảng mm (gõ "170" thay "1700" = gấp 10 lần số giá)
                        var sKh = h.OKhoang.Text.Trim();
                        if (!BangKieuNoiSua.DocSo(sKh, out var kh)) { loi.Add(ten + ": Khoảng phải là số"); Danh(h.OKhoang, Muc.KhongLam); }
                        else if (kh < KhoangMin - 1e-6) { loi.Add(ten + ": Khoảng phải ≥ " + So(KhoangMin)); Danh(h.OKhoang, Muc.KhongLam); }
                        else if (kh > kv.Ho.KhoangCanhBao + 1e-6) { canhBao.Add(ten + ": Khoảng > " + So(kv.Ho.KhoangCanhBao) + ", xem lại"); Danh(h.OKhoang, Muc.CanKiem); }
                    }

                    // cỡ trong nhóm không chồng nhau (lệnh lấy dòng ĐẦU khớp — chồng là dòng sau bị lờ lặng lẽ). Cỡ hở = cỡ đó KHÔNG có giá (khung /
                    // ê ke: lệnh dùng dòng mặc định + Cần kiểm) → VÀNG (anh chạy thật 23/11: bảng chỉ còn 0–1000, ống 1400 không đặt gì)
                    var ds = khoang.OrderBy(k => k.Item2).ThenBy(k => k.Item1).ToList();
                    if (ds.Count > 0 && ds[0].Item2 > 0) canhBao.Add(tenNhom + " ≤ " + So(ds[0].Item2) + ": chưa có giá");
                    for (int j = 1; j < ds.Count; j++)
                    {
                        var truoc = ds[j - 1];
                        var nay = ds[j];
                        if (nay.Item2 < truoc.Item3 - 1e-6)
                        {
                            loi.Add((motNhom ? "Dòng " : tenNhom + " · dòng ") + (Math.Min(truoc.Item1, nay.Item1) + 1) + " và " + (Math.Max(truoc.Item1, nay.Item1) + 1)
                                    + ": cỡ chồng nhau");
                            Danh(dong[nay.Item1].OTu, Muc.KhongLam);
                            Danh(dong[truoc.Item1].ODen, Muc.KhongLam);
                        }
                        else if (nay.Item2 > truoc.Item3 + 1e-6) canhBao.Add(tenNhom + " " + So(truoc.Item3) + "–" + So(nay.Item2) + ": chưa có giá");
                    }
                    if (ds.Count > 0)
                    {
                        var cuoi = ds.Max(k => k.Item3);
                        if (cuoi < VoHan - 1e-6) canhBao.Add(tenNhom + " > " + So(cuoi) + ": chưa có giá");
                    }
                    // nhóm giá ngang lệnh đặt lần này phải có dòng (vùng ống nước: hệ chip bật + Nhiều ống) — trống thì cả loại đó không có giá.
                    // Khung trên sàn / Ê ke tường: xoá hết = không đặt (lệnh nêu ống đứng chưa có), không chặn
                    if (dong.Count == 0 && hien.Count > 0 && !LaTuyChon(n.Loai)) loi.Add("Chưa có dòng " + tenNhom);
                }

                // thông số (ty, mối, 2 lớp, dốc…) chỉ của giá NGANG — phần Đứng ẩn thẻ, không kiểm (giá trị sai giữ bản gốc khi chạy — Tao)
                foreach (var t in _dung ? Enumerable.Empty<ThongSo>() : kv.Ts)
                {
                    if (!BangKieuNoiSua.DocSo(t.O.Text.Trim(), out var v)) { loiTs.Add(t.Nhan + ": nhập số"); Danh(t.O, Muc.KhongLam); }
                    else if ((t.Ngat ? v <= t.Min : v < t.Min) || v > t.Max)
                    {
                        loiTs.Add(t.Nhan + " phải " + (double.IsInfinity(t.Max) ? (t.Ngat ? "> " : "≥ ") + So(t.Min)
                                                       : t.Ngat ? "> " + So(t.Min) + " và ≤ " + So(t.Max) : "từ " + So(t.Min) + " đến " + So(t.Max)));
                        Danh(t.O, Muc.KhongLam);
                    }
                }

                foreach (var h in hien)
                {
                    To(h.OTu, to); To(h.ODen, to); To(h.OKhoang, to); To(h.Ty, to);
                    ToGia(h, to.TryGetValue(h.ChonGia, out var mg) ? mg : (Muc?)null);
                }
                foreach (var t in kv.Ts) To(t.O, to);

                kv.SoCanSua = loi.Count + loiTs.Count;
                kv.SoCanXem = canhBao.Count;
                HienDong(kv.DongLoi, kv.ChuLoi, loi);
                HienDong(kv.DongCanhBao, kv.ChuCanhBao, canhBao);
                if (!string.IsNullOrEmpty(kv.Ghi)) luuY.Add(kv.Ghi);
                HienDong(kv.DongLuuY, kv.ChuLuuY, luuY);
                HienDong(kv.DongLoiTs, kv.ChuLoiTs, loiTs);

                bool san = kv.SoCanSua == 0;
                _camXuc.Text = !san ? "Bảng còn " + kv.SoCanSua + " chỗ cần sửa"
                             : kv.SoCanXem > 0 ? "Sẵn sàng — " + kv.SoCanXem + " chỗ cần xem"
                             : "Bảng ổn — sẵn sàng đặt giá";
                _camXuc.Foreground = !san ? _m.TheoMuc(Muc.KhongLam).chu : kv.SoCanXem > 0 ? _m.TheoMuc(Muc.CanKiem).chu : _m.CauVongNgang;
                _nutTuDong.Visibility = _dung ? Visibility.Collapsed : Visibility.Visible;
                _nutTuDong.IsEnabled = !_dung && loi.Count == 0;
                _nutTuDong.ToolTip = loi.Count > 0 ? "Sửa bảng chọn giá trước khi đặt."
                    : "Đặt theo phạm vi đang chọn. Giữ các giá trị hợp lệ, bổ sung thông số thiếu hoặc sai từ cấu hình đã lưu và mặc định XMEP.";
                _nutChay.IsEnabled = san;
                _nutXemTruoc.IsEnabled = san;
                _nutXemTruoc.Visibility = _dung ? Visibility.Visible : Visibility.Collapsed;
                _nutChay.ToolTip = san ? "Đặt giá theo bảng. Một lần chạy = một bước Undo. (Enter)" : "Sửa " + kv.SoCanSua + " chỗ đỏ trong bảng trước";
                VeThe();
                CapNhatNap(kv);
            }

            /// <summary>Gộp vài câu ngắn; dài quá thì cắt — ô đã tô màu chỉ chỗ sai, dòng báo chỉ cần đủ để biết.</summary>
            static void HienDong(DockPanel dong, TextBlock chu, List<string> ds)
            {
                const int ToiDa = 6;
                chu.Text = string.Join(" · ", ds.Take(ToiDa)) + (ds.Count > ToiDa ? " · … (+" + (ds.Count - ToiDa) + ")" : "");
                dong.Visibility = ds.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            }

            void To(Control c, Dictionary<Control, Muc> to)
            {
                if (!to.TryGetValue(c, out var muc))
                {
                    c.ClearValue(Control.BackgroundProperty);
                    c.ClearValue(Control.BorderBrushProperty);
                    c.ClearValue(Control.ForegroundProperty);
                    return;
                }
                var (nen, chu, vach) = _m.TheoMuc(muc);
                c.Background = nen;
                c.BorderBrush = vach;
                c.Foreground = chu;
            }

            /// <summary>Ô giá = ô chọn (khung) + ô gõ (nền phủ lên chữ của ô chọn): tô cả hai cùng màu; đang gõ thì khung sáng màu nhấn như ô thường.</summary>
            void ToGia(Hang h, Muc? muc)
            {
                if (muc == null)
                {
                    h.ChonGia.ClearValue(Control.BackgroundProperty);
                    h.ChonGia.ClearValue(Control.BorderBrushProperty);
                    h.OGia.Background = _m.OMoNhap;
                    h.OGia.ClearValue(Control.ForegroundProperty);
                    if (h.OGia.IsKeyboardFocused) h.ChonGia.BorderBrush = _m.NhanMau;
                    return;
                }
                var (nen, chu, vach) = _m.TheoMuc(muc.Value);
                h.ChonGia.Background = nen;
                h.ChonGia.BorderBrush = vach;
                h.OGia.Background = nen;
                h.OGia.Foreground = chu;
            }

            // ================= chạy =================

            /// <summary>Dòng ẩn theo chip mà chữ không hợp lệ (gõ dở rồi tắt hệ — anh không thấy để sửa) → trả lại nguyên dòng gốc khi chạy.</summary>
            static bool DongHopLe(Hang h)
            {
                double tu = 0, den = VoHan;
                var sTu = h.OTu.Text.Trim();
                if (sTu.Length > 0 && (!BangKieuNoiSua.DocSo(sTu, out tu) || tu < 0)) return false;
                var sDen = h.ODen.Text.Trim();
                if (sDen.Length > 0 && (!BangKieuNoiSua.DocSo(sDen, out den) || den <= 0)) return false;
                if (den <= tu || h.OGia.Text.Trim().Length == 0) return false;
                return BangKieuNoiSua.DocSo(h.OKhoang.Text.Trim(), out var kh) && kh >= KhoangMin - 1e-6;
            }

            /// <summary>Bảng vùng → bản sao mới: dòng đang hiện theo ô; dòng loại lạ nguyên gốc; dòng hệ tắt theo ô nếu hợp lệ (không thì nguyên gốc).</summary>
            BangGiaDo Tao(KhuVung kv)
            {
                var b = Sao(kv.Goc);
                b.Dong = kv.DsHang.Select(h =>
                {
                    if (h.La || (!LoaiDangHien(kv, h.Loai) && !DongHopLe(h))) return SaoDong(h.Goc);
                    var d = SaoDong(h.Goc);
                    d.Loai = h.Loai;
                    d.TuMm = Math.Max(0, DocHoac(h.OTu, 0));
                    d.DenMm = DenCua(h);
                    d.Gia = h.OGia.Text.Trim();
                    d.KhoangMaxMm = DocHoac(h.OKhoang, d.KhoangMaxMm);
                    d.DkTyMm = TyCua(h);
                    return d;
                }).ToList();
                foreach (var t in kv.Ts) t.Ghi(b, ThongSoHopLe(t) ? DocHoac(t.O, t.Doc(kv.Goc)) : t.Doc(kv.Goc));
                return b;
            }

            /// <summary>Ô thông số đọc được và trong khoảng cho phép (phần Đứng không kiểm thông số — ô sai thì giữ số gốc khi ghi bảng).</summary>
            static bool ThongSoHopLe(ThongSo t)
                => BangKieuNoiSua.DocSo(t.O.Text.Trim(), out var v) && !(t.Ngat ? v <= t.Min : v < t.Min) && v <= t.Max;

            internal static BangGiaDo ChuanBiTuDong(VungGiaDo ma, BangGiaDo saved, IDictionary<string,string> input)
            {
                var md = DatGiaDo.MacDinhCua(ma);
                var data = Sao(saved ?? md);
                var kv = new KhuVung { Ho=HoSo.Cua(ma) };
                ThemThongSo(kv);
                foreach(var t in kv.Ts)
                {
                    bool Valid(double x) => !double.IsNaN(x) && !double.IsInfinity(x) && (t.Ngat ? x>t.Min : x>=t.Min) && x<=t.Max;
                    var val=t.Doc(data);
                    if(input!=null && input.TryGetValue(t.Nhan,out var raw) && BangKieuNoiSua.DocSo(raw,out var parsed) && Valid(parsed))val=parsed;
                    if(!Valid(val))val=t.Doc(md);
                    if(!Valid(val))throw new InvalidOperationException(t.Nhan);
                    t.Ghi(data,val);
                }
                return data;
            }
            void DatTuDong()
            {
                if (_dung || !_nutTuDong.IsEnabled) return;
                var kv = _cur;
                var plan=ChuanBiTuDong(kv.Ho.Ma,kv.Goc,kv.Ts.ToDictionary(t=>t.Nhan,t=>t.O.Text));
                foreach(var t in kv.Ts)if(!ThongSoHopLe(t))t.O.Text=So(t.Doc(plan));
                Chay();
            }
            void Chay(bool xemTruoc = false)
            {
                var kv = _cur;
                foreach (var h in Hien(kv)) { ChuanHoa(h.OTu, false); ChuanHoa(h.ODen, true); ChuanHoa(h.OKhoang, false); }
                if (!_dung) foreach (var t in kv.Ts) ChuanHoa(t.O, false);
                KiemLai();
                if (kv.SoCanSua > 0)
                {
                    // Enter khi bảng còn lỗi: nháy dòng báo thay vì im lặng
                    foreach (var d in new[] { kv.DongLoi, kv.DongLoiTs })
                        if (d.Visibility == Visibility.Visible)
                            d.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.2, 1, TimeSpan.FromMilliseconds(240)) { RepeatBehavior = new RepeatBehavior(3) });
                    return;
                }
                KetQua = new TuyChonGiaDo
                {
                    CaView = _caView.IsChecked == true,
                    Phan = _dung ? PhanGiaDo.Dung : PhanGiaDo.Ngang,
                    Vung = kv.Ho.Ma,
                    NhomOng = kv.Ho.Ma == VungGiaDo.OngNuoc ? ChipBat : new List<LoaiGiaDo>(),
                    Bang = Tao(kv),
                    XemTruoc = xemTruoc,
                };
                Close();
            }

            /// <summary>
            /// Lưới an toàn cho sự kiện giao diện: lỗi lọt ra dispatcher WPF trong Revit làm sập cả Revit → ghi nhật ký + hiện ở dòng trạng thái.
            /// Không nuốt OutOfMemory (máy hết bộ nhớ thì để Revit xử lý).
            /// </summary>
            void AnToan(Action viec)
            {
                try { viec(); }
                catch (Exception ex) when (!(ex is OutOfMemoryException))
                {
                    NhatKy.Loi("Hộp thoại đặt giá đỡ", ex);
                    _camXuc.Text = "Lỗi: " + ex.Message;
                    _camXuc.Foreground = _m.TheoMuc(Muc.KhongLam).chu;
                }
            }

            // ================= mẫu hiện =================

            /// <summary>Ô gõ giá: không khung riêng (khung là của ô chọn bên dưới), nền bo trái khớp góc bo của ô chọn.</summary>
            static ControlTemplate TaoMauOGia()
                => (ControlTemplate)XamlReader.Parse(
                    "<ControlTemplate TargetType='TextBox' xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>"
                  + "<Border Background='{TemplateBinding Background}' CornerRadius='6,0,0,6'>"
                  + "<ScrollViewer x:Name='PART_ContentHost' Margin='{TemplateBinding Padding}' VerticalAlignment='Center' Focusable='False'"
                  + " HorizontalScrollBarVisibility='Hidden' VerticalScrollBarVisibility='Hidden'/>"
                  + "</Border></ControlTemplate>");

            /// <summary>Chip nhóm hệ: viên bo tròn, nền / viền / chữ đặt theo trạng thái (VeChip); có tiêu điểm phím thì viền dày hơn.</summary>
            static ControlTemplate TaoMauChip()
                => (ControlTemplate)XamlReader.Parse(
                    "<ControlTemplate TargetType='ToggleButton' xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>"
                  + "<Border x:Name='b' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='1.5' CornerRadius='15'"
                  + " Padding='{TemplateBinding Padding}' SnapsToDevicePixels='True'>"
                  + "<ContentPresenter VerticalAlignment='Center' RecognizesAccessKey='False'/></Border>"
                  + "<ControlTemplate.Triggers><Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='b' Property='BorderThickness' Value='2.2'/></Trigger>"
                  + "</ControlTemplate.Triggers></ControlTemplate>");

            // ================= móc cho bộ thử =================

            internal int SoCanSua => _cur.SoCanSua;
            internal int SoDong => Hien(_cur).Count;
            internal bool ChayDuoc => _nutChay.IsEnabled;
            internal string CamXuc => _camXuc.Text;
            internal int SoCanXem => _cur.SoCanXem;
            internal string VanDeChu => string.Join(" | ", new[] { _cur.ChuLoi.Text, _cur.ChuLoiTs.Text, _cur.ChuCanhBao.Text, _cur.ChuLuuY.Text }.Where(s => s.Length > 0));
            internal TextBox OTu(int i) => Hien(_cur)[i].OTu;
            internal TextBox ODen(int i) => Hien(_cur)[i].ODen;
            internal TextBox OGia(int i) => Hien(_cur)[i].OGia;
            internal TextBox OKhoang(int i) => Hien(_cur)[i].OKhoang;
            internal ComboBox OTy(int i) => Hien(_cur)[i].Ty;
            /// <summary>Số ô chọn (ComboBox) của dòng đang hiện thứ i — chỉ còn ô Giá + ô Ty (anh 23/11 bỏ ô Loại), không cột Vật liệu.</summary>
            internal int SoOChon(int i) => Hien(_cur)[i].O.Sum(o => DemOChon(o.Key));
            static int DemOChon(object e)
                => e is ComboBox ? 1 : e is Panel p ? p.Children.Cast<object>().Sum(DemOChon) : e is Decorator d ? DemOChon(d.Child) : 0;
            /// <summary>Các mục trong ô Ty của dòng đang hiện thứ i.</summary>
            internal List<string> CacTyTrongO(int i) => (Hien(_cur)[i].Ty.ItemsSource as IEnumerable<string>)?.ToList() ?? new List<string>();
            internal TextBox OThongSo(string nhan) => _cur.Ts.First(t => t.Nhan == nhan).O;
            internal void ChonTuChonThu() => _tuChon.IsChecked = true;
            /// <summary>Bấm "Thêm dòng" của nhóm CUỐI đang hiện (như bảng một loại cũ: thêm sau dòng cuối).</summary>
            internal void ThemDongThu() => ThemDong(_cur, NhomHienCua(_cur).LastOrDefault());
            /// <summary>Bấm "Thêm dòng" của nhóm loại <paramref name="l"/>.</summary>
            internal void ThemDongThu(LoaiGiaDo l) => ThemDong(_cur, _cur.DsNhom.First(n => n.Loai == l));
            internal void XoaDongThu(int i) => XoaDong(_cur, Hien(_cur)[i]);
            /// <summary>Nút xoá của dòng đang hiện thứ i đang hiện (dòng cuối của nhóm giá ngang thì ẩn).</summary>
            internal bool CoNutXoa(int i) => Hien(_cur)[i].Xoa.Visibility == Visibility.Visible;
            /// <summary>Loại các nhóm đang hiện (thứ tự trên màn).</summary>
            internal List<LoaiGiaDo> NhomHien => NhomHienCua(_cur).Select(n => n.Loai).ToList();
            /// <summary>Tên các nhóm đang HIỆN TIÊU ĐỀ (một nhóm thì không tiêu đề).</summary>
            internal List<string> TieuDeNhomHien => NhomHienCua(_cur).Where(n => n.Dau.Visibility == Visibility.Visible).Select(n => NhomHe.Ten(n.Loai)).ToList();
            /// <summary>Nút "Thêm dòng" trên tiêu đề bảng đang hiện (chỉ khi một nhóm).</summary>
            internal bool CoNutThemChung => _cur.NutThemChung.Visibility == Visibility.Visible;
            /// <summary>Chữ phụ cạnh "Bảng chọn giá" (một nhóm → mô tả nhóm đó).</summary>
            internal string ChuPhuBang => _cur.ChuPhuBang.Text;
            internal void MacDinhThu() => MacDinhBang(_cur);
            internal void ChayThu() => Chay();

            // nhiều vùng + chip
            internal int SoThe => _nhieuVung ? _dsVung.Count : 0;
            internal VungGiaDo VungDangChon => _cur.Ho.Ma;
            internal void ChonVungThu(VungGiaDo v) => ChonVung(v);
            internal void DatChipThu(LoaiGiaDo nhom, bool bat) => DoiChip(nhom, bat, ngay: true);
            /// <summary>Bấm chip như anh (dựng lưới sau khung vẽ) — bộ thử đo thời gian phản hồi.</summary>
            internal void BamChipThu(LoaiGiaDo nhom, bool bat) => DoiChip(nhom, bat);
            internal void ChonPhanThu(bool dung) => (dung ? _dungNut : _ngang).IsChecked = true;
            internal bool PhanDung => _dung;
            internal bool HienThongSo => _cur.TheTs?.Visibility == Visibility.Visible;
            /// <summary>Thẻ Thông số vùng đang chọn có ảnh minh hoạ (nạp được từ DLL).</summary>
            internal bool CoMinhHoa => _cur.AnhMinhHoa != null;
            internal Rect VungManHinh => ViTriCuaSo.VungLamViec(this, IntPtr.Zero);
            internal ToggleButton NutChipThu(LoaiGiaDo nhom) => _nutChip[nhom];
            internal bool HienChip => _hangChip.Visibility == Visibility.Visible;
            /// <summary>Loại các dòng đang hiện của vùng đang chọn (thứ tự lưới).</summary>
            internal List<LoaiGiaDo> LoaiDongHien => Hien(_cur).Select(h => h.Loai).ToList();
            /// <summary>Số dòng của bảng vùng đang chọn kể cả dòng ẩn (hệ tắt, loại lạ).</summary>
            internal int SoDongTong => _cur.DsHang.Count;
            internal string ChuNap => _ghiNap.Visibility == Visibility.Visible ? _chuNap.Text : "";
            internal string TieuDePhu => _phu.Text;
            internal List<string> NhanThongSo => _cur.Ts.Select(t => t.Nhan).ToList();
            /// <summary>Mọi thẻ vùng bấm được trên toàn thẻ (kể cả phần nằm trong dải kéo cửa sổ 44 px): bật hit-test trong WindowChrome + có nền.</summary>
            internal bool BaTheBamDuocCaThe
                => _nhieuVung && _dsVung.All(kv => WindowChrome.GetIsHitTestVisibleInChrome(kv.The) && kv.The.Background != null);
            /// <summary>Nút Chạy nằm trọn trong cửa sổ (thân dài hơn màn thì thân cuộn, chân vẫn thấy).</summary>
            internal bool NutChayThayDuoc
            {
                get
                {
                    UpdateLayout();
                    var day = _nutChay.TranslatePoint(new Point(0, _nutChay.ActualHeight), this);
                    return _nutChay.IsVisible && day.Y <= ActualHeight + 0.5;
                }
            }
            /// <summary>Thân đang phải cuộn (dài hơn chỗ của cửa sổ trên màn này).</summary>
            internal bool ThanCuon => _cuonThan.ScrollableHeight > 0.5;
            /// <summary>3 phần cửa sổ (đầu, thân đầy đủ kể cả phần đang cuộn khuất, chân) — bộ thử ghép ảnh cả hộp thoại.</summary>
            internal FrameworkElement PhanDau => _dau;
            internal FrameworkElement PhanThan => _than;
            internal FrameworkElement PhanChan => _chan;
        }
    }
}
