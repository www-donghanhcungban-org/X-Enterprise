using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using XMEP.Core.KhoiLuong;
using XMEP.Revit.Khung;

namespace XMEP.Revit.Lenh
{
    /// <summary>Kết quả một lần xuất Excel KL.</summary>
    internal sealed class KetQuaXuatKL
    {
        public string Tep;
        internal string ExcelExe;
        /// <summary>Các sheet KL đã ghi (nhiều sheet khi một sheet vượt 396 nhóm gộp).</summary>
        public readonly List<string> Sheets = new List<string>();
        public string Sheet => string.Join(", ", Sheets);
        public int SoDong;
        /// <summary>Ô K4 của TỔNG DỰ ÁN sau khi tính ("✔ TẤT CẢ KHỚP 100%" / "✖ CÓ n SHEET CẦN XEM").</summary>
        public string KiemTong;
        /// <summary>Chỗ đọc lại KHÔNG khớp (diễn giải / STT / ô công thức lỗi / luật tô vỡ / cột chưa ẩn / K4 ✖) — rỗng = khớp hết.</summary>
        public readonly List<string> Lech = new List<string>();
        /// <summary>Thông báo thêm cho anh (chia sheet, tệp cũ vào Thùng rác…).</summary>
        public readonly List<string> GhiChu = new List<string>();
        public bool Dat => Lech.Count == 0;
    }

    /// <summary>
    /// XUẤT KL ra Excel ĐÚNG KHUÔN file KL tổng của anh (Excel ẩn qua COM, late-bound):
    /// - CHÉP tệp mẫu sang TỆP TẠM cùng thư mục (không bao giờ ghi vào tệp mẫu / tệp đang mở); xong và đọc lại xong mới đổi sang tên đích — tệp
    ///   đích cũ vào THÙNG RÁC (không xoá vĩnh viễn; ổ không có Thùng rác → giữ tệp cũ, bản mới lưu tên "(2)"); lỗi giữa chừng thì tệp đích cũ còn
    ///   nguyên.
    /// - Sheet khuôn = sheet tuyến SẠCH: A1 "KHU VỰC DỮ LIỆU GỐC", T3 "Kiểu lệch (macro ghi)", C5 công thức LET, MỌI luật tô một vùng, không #REF;
    ///   ưu tiên sheet ẩn sẵn cột B / O / R (sheet chuẩn), rồi sheet ngắn nhất. Soát 23/11: chọn theo "ít luật tô nhất" đã lấy nhầm sheet BOX
    ///   (luật tô vụn nhiều vùng, cột B/O/R hiện) → bản xuất hỏng luật tô, modXuat ra thừa 3 cột.
    /// - Chèn dòng TRÊN dòng xám (luật tô / vùng tràn tự giãn) → ghi theo mảng CHỈ các cột nhập B, D–L, N, R, T, U (A, C, M, O–Q, S là công thức
    ///   tràn) → tiêu đề mục: C = Formula2 LET thay tên, A:S vàng chữ đỏ đậm → dòng cần kiểm tô hồng 13551615, lý do ở U; riêng G / C có F,G / C1
    ///   (công thức S ghép U vào GHI CHÚ IN RA) lý do để ở Note của ô U.
    /// - Quá 396 nhóm gộp một sheet (TỔNG DỰ ÁN chỉ cộng bảng gộp tới hàng 400) → chia nhiều sheet theo mục (<see cref="ChiaSheetKL"/>).
    /// - Tính lại, chạy GonDongTongHop + DanDongSheet → ĐỌC LẠI cột C / A, ô neo, luật tô, cột ẩn, ô K4 tổng.
    /// </summary>
    internal static class XuatExcelKL
    {
        const int XlDown = -4121, XlTuTren = 0, TinhTay = -4135, TinhTuDong = -4105, MauHong = 13551615, MauVang = 65535, ChuDo = 255, Xam = 8421504;

        static readonly Regex RxA1 = new Regex(@"^\s*KHU\s+V.C\s+D.\s*LI.U\s+G.C", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>Bộ thử: hạ giới hạn nhóm gộp mỗi sheet để thử đường chia nhiều sheet trên mô hình thật.</summary>
        internal static int? ToiDaNhomThu { get; set; }

        /// <summary>Công thức tiêu đề mục (cột C) — chép nguyên bản file tổng, thay tên (dấu " → "").</summary>
        internal static string CongThucTieuDe(string ten)
            => "=LET(ten,\"" + (ten ?? "").Replace("\"", "\"\"") + "\",tc,MATCH(\"Tổng cộng\",$B:$B,0),r0,ROW(),bb,INDEX($B:$B,r0+1):INDEX($B:$B,MAX(r0+1,tc-1)),m,IFERROR(XMATCH(TRUE,bb=\"\"),ROWS(bb)+1)-1,au_,IF(m<1,ten,LET(ra,r0+1,rb,r0+m,xB,INDEX($B:$B,ra):INDEX($B:$B,rb),xD,INDEX($D:$D,ra):INDEX($D:$D,rb),xE,INDEX($E:$E,ra):INDEX($E:$E,rb),xF,INDEX($F:$F,ra):INDEX($F:$F,rb),xG,INDEX($G:$G,ra):INDEX($G:$G,rb),xH,INDEX($H:$H,ra):INDEX($H:$H,rb),xI,INDEX($I:$I,ra):INDEX($I:$I,rb),xJ,INDEX($J:$J,ra):INDEX($J:$J,rb),xK,INDEX($K:$K,ra):INDEX($K:$K,rb),xL,INDEX($L:$L,ra):INDEX($L:$L,rb),xS,IFS(xB=\"\",\"Dữ liệu không đúng\",xB=\"T\",(\"Ống thẳng \"&xD&\"x\"&xE&\"/L\"&xJ),xB=\"B\",(\"Ống thẳng \"&xD&\"x\"&xE&\"/L\"&xJ&\" bịt đầu \"),xB=\"G\",(\"Côn thu \"&xD&\"x\"&xE&\"/\"&xF&\"x\"&xG&\"/L\"&xJ),xB=\"G1\",(\"Chân rẽ \"&xD&\"x\"&xE&\"/\"&xF&\"x\"&xG&\"/L\"&xJ),xB=\"G2\",(\"Côn vuông tròn \"&xD&\"x\"&xE&\"/D\"&xK&\" L\"&xJ),xB=\"G3\",(\"Chân rẽ tròn \"&xD&\"x\"&xE&\"/D\"&xK&\" L\"&xJ),xB=\"C\",(\"Cút \"&xL&\" độ \"&xD&\"x\"&xE&IF(((xF=\"\")*(xG=\"\")),\"\",\"/\"&xF&\"x\"&xG)&\"/R\"&xK),xB=\"C1\",(\"Co vuông \"&xL&\" độ \"&xD&\"x\"&xE&\"/\"&xF&\"x\"&xG&\"/R\"&xH&\"x\"&xI),xB=\"Z\",(\"Zét \"&xD&\"x\"&xE&\"/L\"&xJ&\"/E\"&xL),xB=\"B1\",(\"Hộp cửa gió \"&xD&\"x\"&xE&\"/L\"&xJ&\"/D\"&xK),xB=\"CB\",(\"Chạc ba \"&xD&\"x\"&xE&\"/\"&xF&\"x\"&xG&\"/\"&xH&\"x\"&xI&\"/L\"&xJ),xB=\"B2\",(\"Hộp đầu máy \"&xD&\"x\"&xE&\"/\"&xF&\"x\"&xG&\"/L\"&xJ&\" trổ \"&xL&\"D\"&xK&\" đỉnh\"),xB=\"D\",(\"Ống gió tròn D\"&xK&\", L\"&xJ),xB=\"D1\",(\"Cút tròn \"&xL&\" độ, D\"&xD&\" R\"&xK),xB=\"D2\",(\"Côn tròn D\"&xK&\"/D\"&xL&\", L\"&xJ),xB=\"D3\",(\"Tee tròn KT D\"&xK&\"/D\"&xL&\"/D\"&xL&\", L\"&xJ),xB=\"D4\",(\"Zet tròn D\"&xK&\"/L\"&xJ&\"/H\"&xL),TRUE,\"Dữ liệu không đúng\"),sq,SEQUENCE(m+1),IF(sq=1,ten,INDEX(xS,IF(sq=1,1,sq-1))))),tay_,INDEX($BC:$BC,r0):INDEX($BC:$BC,r0+ROWS(au_)-1),IF(tay_<>\"\",tay_,au_))";

        /// <summary>
        /// Tên sheet hợp lệ: ≤ 31 ký tự, bỏ : \ / ? * [ ] và dấu nháy ' (TỔNG DỰ ÁN ghép "'"&amp;tên&amp;"'!" cho INDIRECT không nhân đôi nháy → đọc
        /// sheet ra 0), không "History".
        /// </summary>
        internal static string TenSheet(string ten)
        {
            var s = Regex.Replace(ten ?? "KL", @"[:\\/\?\*\[\]']", " ");
            s = Regex.Replace(s, @"\s{2,}", " ").Trim().Normalize(System.Text.NormalizationForm.FormC);
            if (s.Length == 0 || string.Equals(s, "History", StringComparison.OrdinalIgnoreCase)) s = "KL";
            return s.Length > 31 ? s.Substring(0, 31).Trim() : s;
        }

        /// <summary>Mã mà công thức S (GHI CHÚ in ra / chép sang lệnh sản xuất) GHÉP cả U: G, và C / C1 có F hoặc G.</summary>
        internal static bool SLayU(DongKL d) => d.Ma == "G" || (d.Ma == "C" || d.Ma == "C1") && (d.F.HasValue || d.G.HasValue);

        internal static string GhiChuDong(DongKL d)
        {
            if (d.Ma != "G2" || string.IsNullOrEmpty(d.U)) return d.U;
            return string.Join("; ", d.U.Split(';').Select(x => x.Trim())
                .Select(x => x == "chiều tròn → vuông" ? "chiều vuông → tròn" : x));
        }

        /// <summary>U ghi ra Excel: ghi chú + lý do Cần kiểm (trừ mã mà S ghép U — lý do sang Note của ô U).</summary>
        internal static string CotU(DongKL d, string ghiChuTay = null)
        {
            var noiDung = string.Join(" | ", new[] { GhiChuDong(d), ghiChuTay }.Where(x => !string.IsNullOrWhiteSpace(x)));
            if (d.CanKiem == null || SLayU(d)) return noiDung;
            return string.IsNullOrEmpty(noiDung) ? "CẦN KIỂM: " + d.CanKiem : noiDung + " | CẦN KIỂM: " + d.CanKiem;
        }

        internal static readonly (string Cot, string Nhan, bool AnMacDinh)[] CotHienThi =
        {
            ("A", "STT", false), ("B", "Mã", true), ("C", "Diễn giải", false),
            ("D", "W", false), ("E", "H", false), ("F", "W′", false), ("G", "H′", false),
            ("H", "W″", false), ("I", "H″", false), ("J", "L", false), ("K", "R/Ø", false),
            ("L", "E / góc", false), ("M", "Đơn vị", false), ("N", "Số lượng", false),
            ("O", "Diện tích (m²)", false), ("P", "Độ dày tôn", false), ("Q", "Kiểu mối ghép", false),
            ("R", "Lớp bọc / Phụ kiện", false), ("S", "Ghi chú", false), ("T", "Kiểu lệch", true),
            ("U", "Ghi chú tay / Cần kiểm", true), ("V", "Tim lệch", true),
        };

        internal static HashSet<string> DocCotAn(string giaTri)
            => new HashSet<string>(giaTri == null
                ? CotHienThi.Where(c => c.AnMacDinh).Select(c => c.Cot)
                : giaTri.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);

        public static KetQuaXuatKL Xuat(IList<MucKL> muc, string tepMau, string tepRa, string tenSheet, Action<int, string> bao, string cotExcelAn = null, bool themSheet = false, IReadOnlyList<DongVatTuKL> vatTu = null, IReadOnlyDictionary<DongKL,string> ghiChuTay = null, IReadOnlyDictionary<DongKL,string> moiGhepTay = null)
        {
            if (!File.Exists(tepMau)) throw new FileNotFoundException("Không thấy tệp mẫu", tepMau);
            if (Type.GetTypeFromProgID("Excel.Application") == null) throw new InvalidOperationException("Máy chưa cài Microsoft Excel.");
            var thuMuc = Path.GetDirectoryName(Path.GetFullPath(tepRa)) ?? throw new IOException("Đường dẫn xuất không hợp lệ: " + tepRa);
            var tam = Path.Combine(thuMuc, "~XMEP_" + Guid.NewGuid().ToString("N").Substring(0, 8) + Path.GetExtension(tepRa));
            if (themSheet && (!string.Equals(Path.GetFullPath(tepMau), Path.GetFullPath(tepRa), StringComparison.OrdinalIgnoreCase)
                || !string.Equals(Path.GetExtension(tepRa), ".xlsm", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("Chọn file .xlsm có sẵn để thêm sheet.");
            bao?.Invoke(5, "Chép tệp mẫu…");
            byte[] bamGoc = null;
            // đọc CHUNG (tệp KL tổng có thể đang mở trong Excel của anh — chỉ đọc bản đã lưu, không khoá, không ghi)
            using (var vao = new FileStream(tepMau, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var ra = new FileStream(tam, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                if (themSheet)
                {
                    using (var sha = SHA256.Create()) bamGoc = sha.ComputeHash(vao);
                    vao.Position = 0;
                }
                vao.CopyTo(ra);
            }
            File.SetAttributes(tam, FileAttributes.Normal);
            var kq = new KetQuaXuatKL { Tep = tepRa };
            bool xong = false;
            try
            {
                GhiVaoTep(muc, tam, tenSheet, bao, kq, cotExcelAn, themSheet, vatTu, ghiChuTay, moiGhepTay);
                bao?.Invoke(96, themSheet ? "Đang sao lưu và cập nhật workbook…" : "Đang chốt tệp Excel…");
                if (themSheet)
                {
                    if (!kq.Dat)
                        throw new InvalidOperationException("Kiểm tra sheet mới chưa khớp. " + string.Join(" | ", kq.Lech.Take(3)));
                    ThemSheetVaoTep(tam, tepRa, bamGoc, kq);
                }
                else ThayTep(tam, tepRa, kq);
                xong = true;
            }
            finally
            {
                if (!xong) XoaTam(tam);
            }

            return kq;
        }

        /// <summary>
        /// Đổi tệp tạm <paramref name="tam"/> sang tên đích <paramref name="tepRa"/>: đích cũ vào Thùng rác. Ổ KHÔNG có Thùng rác (UNC, ổ mạng,
        /// USB…) hoặc đích cũ đang mở / bị khoá → giữ nguyên tệp cũ, bản mới lưu tên "(2)" (soát 23/11 #21: ổ mạng thì Shell xoá VĨNH VIỄN — cờ
        /// FOF_NOCONFIRMATION tự bấm Yes — mà vẫn báo "đã chuyển vào Thùng rác"). Không thêm FOF_WANTNUKEWARNING: lệnh xuất chạy luồng nền
        /// (hwnd 0) — hộp hỏi xoá vĩnh viễn dễ nằm sau Revit làm lệnh treo.
        /// </summary>
        internal static void ThayTep(string tam, string tepRa, KetQuaXuatKL kq)
        {
            if (File.Exists(tepRa))
            {
                bool coRac = CoThungRac(tepRa);
                if (coRac && VaoThungRac(tepRa)) kq.GhiChu.Add("tệp cũ cùng tên đã chuyển vào Thùng rác");
                else
                {
                    var khac = TenKhongTrung(tepRa);
                    File.Move(tam, khac);
                    kq.Tep = khac;
                    kq.GhiChu.Add((coRac ? "tệp cũ đang mở / bị khoá" : "ổ mạng / USB không có Thùng rác — giữ nguyên tệp cũ") + " — bản mới lưu thành " + Path.GetFileName(khac));
                    return;
                }
            }
            File.Move(tam, tepRa);
            kq.Tep = tepRa;
        }

        /// <summary>
        /// Tệp nằm trên ổ CHẮC có Thùng rác (ổ cố định cục bộ). Đường UNC (\\máy\…, \\localhost\C$, \\?\…), ổ mạng ánh xạ, USB rời, CD… → false:
        /// SHFileOperation sẽ xoá vĩnh viễn thay vì đưa vào Thùng rác.
        /// </summary>
        internal static bool CoThungRac(string tep)
        {
            try
            {
                var day = Path.GetFullPath(tep);
                if (day.StartsWith(@"\\", StringComparison.Ordinal)) return false;
                var goc = Path.GetPathRoot(day);
                return !string.IsNullOrEmpty(goc) && new DriveInfo(goc).DriveType == DriveType.Fixed;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is IOException || ex is NotSupportedException || ex is UnauthorizedAccessException
                                       || ex is System.Security.SecurityException)
            {
                return false;
            }
        }

        static void ThemSheetVaoTep(string tam, string dich, byte[] bamGoc, KetQuaXuatKL kq)
        {
            var thuSaoLuu = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(dich)), "SAO_LUU");
            Directory.CreateDirectory(thuSaoLuu);
            string ten = Path.GetFileNameWithoutExtension(dich);
            var banCu = Path.Combine(thuSaoLuu, ten + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmssfff", CultureInfo.InvariantCulture) + ".xlsm");
            // Giữ tay đọc có quyền chia sẻ xóa đến lúc đổi tệp, để chặn ghi đồng thời.
            using (var vao = new FileStream(dich, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            using (var sha = SHA256.Create())
            {
                if (!sha.ComputeHash(vao).SequenceEqual(bamGoc))
                    throw new IOException("File Excel đã thay đổi trong lúc xuất. Xuất lại để giữ bản mới nhất.");
                File.Replace(tam, dich, banCu, true);
            }
            kq.GhiChu.Add("đã sao lưu file trước khi thêm sheet trong SAO_LUU");
        }

        internal static KetQuaXuatKL XuatBangDangXem(string tep, string sheet, string[] tieuDe, double[] rong,
            IReadOnlyList<(object[] GiaTri, int MauDong)> dong)
        {
            var kq = new KetQuaXuatKL { SoDong = dong.Count(r => !ExcelKLOngMang.LaDauMuc(r.MauDong) && r.MauDong != 3 && r.MauDong != ExcelKLOngMang.MauDongTong) };
            kq.Sheets.Add(sheet);
            var tam = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(tep)), "~XMEP_" + Guid.NewGuid().ToString("N") + ".xlsx");
            try
            {
                ExcelKLOngMang.GhiBangDangXem(tam, sheet, tieuDe, rong, dong);
                using (var zip = new System.IO.Compression.ZipArchive(File.OpenRead(tam), System.IO.Compression.ZipArchiveMode.Read))
                {
                    var entry = zip.GetEntry("xl/worksheets/sheet1.xml") ?? throw new IOException("Tệp xuất thiếu bảng KL.");
                    using (var stream = entry.Open())
                    {
                        var xml = System.Xml.Linq.XDocument.Load(stream);
                        var ns = xml.Root.Name.Namespace;
                        var rows = xml.Root.Element(ns + "sheetData").Elements(ns + "row").ToList();
                        var headers = rows[1].Elements(ns + "c").Select(c => c.Value);
                        if (rows.Count != dong.Count + 2 || !headers.SequenceEqual(tieuDe))
                            throw new IOException("Bảng Excel đọc lại không khớp số dòng hoặc thứ tự cột.");
                    }
                }
                kq.Tep = File.Exists(tep) ? TenKhongTrung(tep) : tep;
                File.Move(tam, kq.Tep);
                return kq;
            }
            finally { XoaTam(tam); }
        }

        internal static void MoTepDaXuat(KetQuaXuatKL kq)
        {
            if (!File.Exists(kq.ExcelExe))
            {
                Process.Start(new ProcessStartInfo(Path.GetFullPath(kq.Tep)) { UseShellExecute = true });
                return;
            }
            // Dùng đúng Excel vừa ghi tệp và mở một tiến trình riêng với đường dẫn đích.
            var start = new ProcessStartInfo(kq.ExcelExe, "/x \"" + Path.GetFullPath(kq.Tep) + "\"")
            {
                UseShellExecute = false,
            };
            using (var excel = Process.Start(start)) { }
        }

        static void GhiVaoTep(IList<MucKL> muc, string tep, string tenSheet, Action<int, string> bao, KetQuaXuatKL kq, string cotExcelAn, bool themSheet, IReadOnlyList<DongVatTuKL> vatTu, IReadOnlyDictionary<DongKL,string> ghiChuTay, IReadOnlyDictionary<DongKL,string> moiGhepTay)
        {
            var rac = new List<object>();
            object app = null, wb = null;
            int pid = 0;
            try
            {
                bao?.Invoke(12, "Mở Excel ẩn…");
                app = Activator.CreateInstance(Type.GetTypeFromProgID("Excel.Application"));
                rac.Add(app);
                pid = PidExcel(app);
                Dat(app, "Visible", false);
                Dat(app, "DisplayAlerts", false);
                Dat(app, "ScreenUpdating", false);
                Dat(app, "EnableEvents", false);
                Dat(app, "AutomationSecurity", 1);
                var wbs = Lay(app, "Workbooks", rac);
                wb = Goi(wbs, "Open", rac, tep, 0, false);
                Dat(app, "Calculation", TinhTay);
                string tenWb = (string)Get(wb, "Name");

                // ---- sheet khuôn SẠCH + sheet giữ ----
                bao?.Invoke(24, "Chọn sheet khuôn…");
                var sheets = Lay(wb, "Worksheets", rac);
                int n = Convert.ToInt32(Get(sheets, "Count"), CultureInfo.InvariantCulture);
                object tong = null;
                var tatCa = new List<object>();
                var tenGiu = new List<string>();   // tên sheet TỔNG DỰ ÁN / ĐK BỐC KL — lấy TRƯỚC khi xoá sheet (tham chiếu sheet đã xoá báo "Object required")
                var ungVien = new List<(object ws, int tc, bool anBOR, string ten)>();
                for (int i = 1; i <= n; i++)
                {
                    var ws = Lay(sheets, "Item", rac, i);
                    tatCa.Add(ws);
                    string code = Convert.ToString(Get(ws, "CodeName"), CultureInfo.InvariantCulture);
                    if (code == "Sheet1") tong = ws;
                    if (themSheet || code == "Sheet1" || code == "Sheet3") tenGiu.Add(Convert.ToString(Get(ws, "Name"), CultureInfo.InvariantCulture));
                    if (!LaSheetKL(ws, rac, out int tc) || !CoDongChanTrong(ws, tc, rac)) continue;
                    ungVien.Add((ws, tc, AnBOR(ws, rac), Convert.ToString(Get(ws, "Name"), CultureInfo.InvariantCulture)));
                }
                if (tong == null) throw new InvalidOperationException("Tệp mẫu không có sheet TỔNG DỰ ÁN (CodeName Sheet1).");
                var theoUuTien = ungVien.OrderByDescending(u => u.anBOR).ThenBy(u => u.tc).ToArray();
                if (theoUuTien.Length == 0)
                    throw new InvalidOperationException("Tệp mẫu thiếu sheet tuyến đúng khuôn, công thức tiêu đề hoặc dòng xám trước Tổng cộng.");
                int iKhuon = Array.FindIndex(theoUuTien, u => LoiLuatTo(u.ws, rac, u.tc) == null);
                var goc = theoUuTien[iKhuon >= 0 ? iKhuon : 0];
                var khuon = goc.ws;
                if (themSheet)
                {
                    // Chỉ sửa bản sao của sheet tuyến. Các sheet hiện có giữ nguyên.
                    Goi(khuon, "Copy", null, Missing.Value, tatCa[tatCa.Count - 1]);
                    khuon = Lay(app, "ActiveSheet", rac);
                }
                if (iKhuon < 0)
                {
                    bao?.Invoke(31, "Dọn quy tắc tô lỗi trên bản xuất…");
                    var daDon = LoiLuatTo(khuon, rac, goc.tc, donLoi: true);
                    if (LoiLuatTo(khuon, rac, goc.tc) != null)
                        throw new InvalidOperationException("Không dọn được quy tắc tô lỗi của sheet " + goc.ten + ".");
                    kq.GhiChu.Add("đã dọn quy tắc tô lỗi trên bản xuất (" + daDon + ")");
                }

                bao?.Invoke(38, "Dọn bản xuất…");
                if (!themSheet)
                {
                    foreach (var ws in tatCa)
                    {
                        string code = Convert.ToString(Get(ws, "CodeName"), CultureInfo.InvariantCulture);
                        if (ws == khuon || code == "Sheet1" || code == "Sheet3") continue;
                        Dat(ws, "Visible", -1);
                        Goi(ws, "Delete", null);
                    }
                }
                Dat(khuon, "Visible", -1);

                // ---- dọn dữ liệu cũ của khuôn ----
                int tcCu = TimTongCong(khuon, rac);
                if (!CoDongChanTrong(khuon, tcCu, rac))
                    throw new InvalidOperationException("Mẫu thiếu dòng trống ngay trước Tổng cộng.");
                var chan = Lay(khuon, "Range", rac, "A" + (tcCu - 1) + ":V" + (tcCu - 1));
                Dat(Lay(chan, "Interior", rac), "Color", Xam);
                // luật tô ÁP VÀO TỪNG Ô của khuôn (hàng tiêu đề 5 + hàng dữ liệu 6) — đọc lại so từng ô bản xuất với mẫu này
                var mau5 = LuatTaiHang(khuon, 5, rac);
                var mau6 = LuatTaiHang(khuon, 6, rac);
                // GIỮ hàng 5, 6, 7 — xoá 8..tc−2 rồi chèn tại hàng 7 (thử trên bản chép 23/11, đếm luật từng ô): luật tô "lệch size" neo hàng 6 nhìn
                // hàng TRÊN và DƯỚI ($B5 / $B7) — xoá hàng 6 hoặc 7 là Excel neo lại vào hàng đã xoá → #REF trên DÒNG DỮ LIỆU; cách này mọi dòng dữ
                // liệu giữ đủ luật như khuôn, #REF chỉ còn ở dòng trống trước dòng xám (hàng 7 cũ) + dòng xám — không có dữ liệu.
                // Mọi dòng chèn chép định dạng HÀNG 6 của sheet khuôn → chụp nền / chữ của DÒNG TRỐNG (tc−2) TRƯỚC khi xoá, gán lại cho hàng 6–7
                // (soát 23/11 #18: hàng 6 khuôn còn tô hồng / vàng / chữ đỏ của dữ liệu cũ thì mọi dòng xuất ra mang màu đó, dòng Cần kiểm thật lẫn
                // mất). Gán từng thuộc tính Interior / Font — KHÔNG Copy / PasteSpecial (dán định dạng chép cả luật tô → luật vụn).
                var trong = CotAV.Select(cot => DocDinhDang(khuon, cot + (tcCu - 2), rac)).ToArray();
                if (tcCu - 2 >= 8) Goi(Lay(khuon, "Rows", rac, "8:" + (tcCu - 2)), "Delete", null);
                foreach (var dc in new[] { "B5:B7", "D5:L7", "N5:N7", "R5:R7", "T5:V7", "BC5:BH7" })
                    Goi(Lay(khuon, "Range", rac, dc), "ClearContents", null);
                Goi(Lay(khuon, "Range", rac, "A5:BH7"), "ClearComments", null);
                int hangCuoiSach = Math.Min(7, tcCu - 2);   // tc = 8: hàng 7 là dòng xám — không gán đè
                if (hangCuoiSach >= 6)
                {
                    try { Goi(Lay(khuon, "Range", rac, "A6:V" + hangCuoiSach), "ClearHyperlinks", null); }   // gỡ link cũ, giữ định dạng
                    catch (Exception ex) when (ex is COMException || ex is TargetInvocationException) { NhatKy.Loi("Xuất KL: gỡ link hàng 6–7 khuôn", ex); }
                    for (int k = 0; k < CotAV.Length; k++) GanDinhDang(khuon, CotAV[k] + "6:" + CotAV[k] + hangCuoiSach, trong[k], rac);
                }
                if (!themSheet) foreach (var cot in new[] { "B:B", "O:O", "R:R" }) Dat(Lay(khuon, "Range", rac, cot), "EntireColumn.Hidden", true);

                // ---- chia sheet theo số nhóm gộp, nhân bản khuôn sạch ----
                var phan = ChiaSheetKL.Chia(muc, ToiDaNhomThu ?? ChiaSheetKL.ToiDaNhom);
                if (phan.Count == 0) phan.Add(new List<HangXuatKL>());
                var dsWs = new List<object> { khuon };
                var ten0 = TenSheet(tenSheet);
                var daDung = new HashSet<string>(tenGiu, StringComparer.OrdinalIgnoreCase);
                var tenCac = new List<string>();
                for (int k = 0; k < phan.Count; k++)
                {
                    string t = k == 0 ? ten0 : TenSheet(ten0.Substring(0, Math.Min(ten0.Length, 26)) + " (" + (k + 1) + ")");
                    for (int j = 2; daDung.Contains(t); j++) t = TenSheet(ten0.Substring(0, Math.Min(ten0.Length, 24)) + " (" + (k + 1) + "-" + j + ")");
                    daDung.Add(t);
                    tenCac.Add(t);
                }
                Dat(khuon, "Name", tenCac[0]);
                for (int k = 1; k < phan.Count; k++)
                {
                    Goi(khuon, "Copy", null, Missing.Value, dsWs[dsWs.Count - 1]);
                    var moi = Lay(app, "ActiveSheet", rac);
                    Dat(moi, "Name", tenCac[k]);
                    dsWs.Add(moi);
                }
                if (phan.Count > 1)
                    kq.GhiChu.Add("chia " + phan.Count + " sheet (mỗi sheet ≤ " + (ToiDaNhomThu ?? ChiaSheetKL.ToiDaNhom) + " nhóm gộp — TỔNG DỰ ÁN chỉ cộng bảng gộp tới hàng 400)");

                // ---- ghi từng sheet ----
                for (int k = 0; k < phan.Count; k++)
                {
                    bao?.Invoke(48 + 22 * k / phan.Count, "Ghi sheet " + tenCac[k] + " (" + (k + 1) + "/" + phan.Count + ")…");
                    GhiSheet(dsWs[k], phan[k], rac, ghiChuTay);
                    GhiMoiGhepSuaTay(dsWs[k], phan[k], rac, moiGhepTay);
                    if (themSheet && phan[k].Count > 0)
                    {
                        NoiGhiChuVaoCotHienThi(dsWs[k], rac);
                        ChanChuTranCotPhu(dsWs[k], 4 + phan[k].Count, rac);
                    }
                    kq.Sheets.Add(tenCac[k]);
                }
                kq.SoDong = phan.Sum(p => p.Count(h => !h.LaTieuDe));

                // ---- tính lại + macro tổng hợp ----
                bao?.Invoke(72, "Tính lại + tổng hợp…");
                Dat(app, "Calculation", TinhTuDong);
                Goi(app, "CalculateFull", null);
                if (!themSheet && kq.SoDong > 0) ChayMacro(app, tenWb, "GonDongTongHop", null, kq);
                if (kq.SoDong > 0) foreach (var ws in dsWs) ChayMacro(app, tenWb, "DanDongSheet", ws, kq);
                if (!themSheet)
                {
                    Dat(tong, "EnableCalculation", true);
                    Goi(tong, "Calculate", null);
                }

                // ---- đọc lại ----
                bao?.Invoke(84, "Đọc lại để soát…");
                var an = DocCotAn(cotExcelAn);
                for (int k = 0; k < phan.Count; k++)
                {
                    var ws = dsWs[k];
                    if (kq.SoDong > 0) DocLai(ws, tenCac[k], phan[k], rac, kq, mau5, mau6, trong, giuMauCot: themSheet);
                    SoatMoiGhepSuaTay(ws, tenCac[k], phan[k], rac, kq, moiGhepTay);
                    if (themSheet) SoatGhiChuHienThi(ws, tenCac[k], phan[k], rac, kq, ghiChuTay);
                    else ApCotHienThi(ws, an, cotExcelAn != null, rac);
                }
                if (!themSheet)
                {
                    kq.KiemTong = kq.SoDong == 0 ? null : Convert.ToString(Get(Lay(tong, "Range", rac, "K4"), "Text"), CultureInfo.InvariantCulture);
                    if (kq.SoDong > 0 && !(kq.KiemTong ?? "").TrimStart().StartsWith("✔", StringComparison.Ordinal)) kq.Lech.Add("TỔNG DỰ ÁN K4: " + kq.KiemTong);
                }
                if (vatTu?.Count > 0)
                {
                    bao?.Invoke(90, "Ghi bảng thiết bị và ống…");
                    int demSheet = Convert.ToInt32(Get(sheets, "Count"), CultureInfo.InvariantCulture);
                    var bangVatTu = Goi(sheets, "Add", rac, Missing.Value, Lay(sheets, "Item", rac, demSheet));
                    string tenVatTu = "Thiết bị và ống";
                    for (int i = 2; daDung.Contains(tenVatTu); i++) tenVatTu = "Thiết bị và ống (" + i + ")";
                    Dat(bangVatTu, "Name", tenVatTu);
                    GhiVatTu(bangVatTu, vatTu, rac);
                    kq.Sheets.Add(tenVatTu);
                    kq.GhiChu.Add(vatTu.Count + " nhóm thiết bị / ống");
                    Goi(kq.SoDong == 0 ? bangVatTu : dsWs[0], "Activate", null);
                }
                bao?.Invoke(92, "Lưu…");
                Goi(wb, "Save", null);
                try
                {
                    var thuMucExcel = Convert.ToString(Get(app, "Path"), CultureInfo.InvariantCulture);
                    if (!string.IsNullOrWhiteSpace(thuMucExcel)) kq.ExcelExe = Path.Combine(thuMucExcel, "EXCEL.EXE");
                }
                catch (Exception ex) when (ex is COMException || ex is TargetInvocationException)
                {
                    NhatKy.Loi("Bốc KL: lấy đường dẫn Excel", ex);
                }
            }
            finally
            {
                try { if (wb != null) Goi(wb, "Close", null, false); }
                catch (Exception ex) when (ex is COMException || ex is TargetInvocationException) { NhatKy.Loi("Xuất KL: đóng sổ", ex); }
                try { if (app != null) Goi(app, "Quit", null); }
                catch (Exception ex) when (ex is COMException || ex is TargetInvocationException) { NhatKy.Loi("Xuất KL: thoát Excel", ex); }
                for (int i = rac.Count - 1; i >= 0; i--)
                    try { if (rac[i] != null && Marshal.IsComObject(rac[i])) Marshal.FinalReleaseComObject(rac[i]); }
                    catch (ArgumentException ex) { NhatKy.Loi("Xuất KL: nhả COM", ex); }
                GC.Collect();
                GC.WaitForPendingFinalizers();
                DietNeuCon(pid);
            }
        }

        static void GhiVatTu(object ws, IReadOnlyList<DongVatTuKL> vatTu, List<object> rac)
        {
            var values = new object[vatTu.Count + 1, 9];
            var headers = new[] { "Nhóm", "Family", "Kiểu", "Cỡ (mm)", "ĐVT", "Khối lượng", "Số phần tử", "Thiếu chiều dài", "Lớp bọc" };
            for (int j = 0; j < headers.Length; j++) values[0, j] = headers[j];
            for (int i = 0; i < vatTu.Count; i++)
            {
                var d = vatTu[i];
                values[i + 1, 0] = d.Loai; values[i + 1, 1] = d.Ho; values[i + 1, 2] = d.Kieu; values[i + 1, 3] = d.Co;
                values[i + 1, 4] = d.DonVi; values[i + 1, 5] = d.SoLuong; values[i + 1, 6] = d.SoPhanTu; values[i + 1, 7] = d.ThieuChieuDai; values[i + 1, 8] = d.LopBoc;
            }
            Dat(Lay(ws, "Range", rac, "A1:D" + (vatTu.Count + 1)), "NumberFormat", "@");
            Dat(Lay(ws, "Range", rac, "A1:I" + (vatTu.Count + 1)), "Value2", values);
            Dat(Lay(Lay(ws, "Range", rac, "A1:I1"), "Font", rac), "Bold", true);
            Dat(Lay(ws, "Range", rac, "F2:F" + (vatTu.Count + 1)), "NumberFormat", "0.###");
            var widths = new[] { 27, 40, 28, 26, 10, 16, 14, 20, 36 };
            for (int i = 0; i < widths.Length; i++)
                Dat(Lay(ws, "Range", rac, ((char)(65 + i)) + "1"), "EntireColumn.ColumnWidth", widths[i]);
        }

        static void NoiGhiChuVaoCotHienThi(object ws, List<object> rac)
        {
            // S4 là công thức tràn của mẫu. Giữ kết quả gốc và bổ sung nội dung từ cột nhập U.
            var o = Lay(ws, "Range", rac, "S4");
            string goc = Get(o, "Formula2") as string;
            if (string.IsNullOrEmpty(goc) || goc[0] != '=')
                throw new InvalidOperationException("Sheet mẫu thiếu công thức cột Ghi chú tại S4.");
            // Workbook_Open xác nhận công thức khối theo tiền tố này. Dùng ranh giới dữ liệu
            // giống mẫu để macro không phục hồi S4 bằng công thức cũ.
            const string dauCu = "=LET(ghiGoc,";
            const string dau = @"=LET(tc,MATCH(""Tổng cộng"",$B:$B,0),ghiGoc,";
            if (goc.StartsWith(dau, StringComparison.OrdinalIgnoreCase)) return;
            if (goc.StartsWith(dauCu, StringComparison.OrdinalIgnoreCase))
            {
                Dat(o, "Formula2", dau + goc.Substring(dauCu.Length));
                return;
            }
            Dat(o, "Formula2", dau + goc.Substring(1) +
                @",ghiThem,$U$4:INDEX($U:$U,tc-1)&""""," +
                @"IF(ghiThem="""",ghiGoc,IF(ghiGoc="""",ghiThem,IF(ISNUMBER(FIND(ghiThem,ghiGoc)),ghiGoc," +
                @"IF(ISNUMBER(FIND(ghiGoc,ghiThem)),ghiThem,ghiGoc&CHAR(10)&ghiThem)))))");
        }

        static void ChanChuTranCotPhu(object ws, int cuoi, List<object> rac)
        {
            // Mẫu có thể thu T:V còn một khe rất hẹp nhưng vẫn đánh dấu là cột hiện.
            // Giữ kích thước/cấu trúc cột cho macro của mẫu và ngăn Excel vẽ chữ tràn ra W.
            foreach (var cot in new[] { "T", "U", "V" })
            {
                var header = Lay(ws, "Range", rac, cot + "3");
                if (Get(header, "EntireColumn.Hidden") is bool an && !an &&
                    Get(header, "ColumnWidth") is double rong && rong < 3)
                {
                    var data = Lay(ws, "Range", rac, cot + "5:" + cot + cuoi);
                    Dat(data, "NumberFormat", ";;;");
                }
            }
        }

        static void SoatGhiChuHienThi(object ws, string ten, List<HangXuatKL> hang, List<object> rac,
            KetQuaXuatKL kq, IReadOnlyDictionary<DongKL, string> ghiChuTay)
        {
            for (int i = 0; i < hang.Count; i++)
            {
                var d = hang[i].Dong;
                if (d == null) continue;
                string ghi = null;
                ghiChuTay?.TryGetValue(d, out ghi);
                var can = CotU(d, ghi);
                if (string.IsNullOrWhiteSpace(can)) continue;
                string o = "S" + (5 + i);
                var hien = Get(Lay(ws, "Range", rac, o), "Value2") as string;
                if (hien?.Contains(can) != true)
                {
                    kq.Lech.Add(ten + " " + o + ": ghi chú hiển thị khác dữ liệu KL.");
                    return;
                }
            }
        }

        static void ApCotHienThi(object ws, HashSet<string> an, bool tuyChon, List<object> rac)
        {
            // Chỉ đổi cách hiện sau khi chạy macro và soát nguyên khuôn cột.
            if (!tuyChon) return;
            foreach (var c in CotHienThi)
            {
                var cot = Lay(ws, "Range", rac, c.Cot + ":" + c.Cot);
                bool laAn = an.Contains(c.Cot);
                Dat(cot, "EntireColumn.Hidden", laAn);
                if (!laAn && Get(cot, "ColumnWidth") is double rong && rong < 3)
                    Dat(cot, "ColumnWidth", 18);
            }
        }

        /// <summary>Ghi một sheet: chèn dòng trên dòng xám, ghi mảng các cột nhập, tiêu đề mục, tô hồng + lý do cần kiểm.</summary>
        const string DauMoiGhepSuaTay = "XMEP - Kiểu mối ghép sửa tay";
        const string DauCongThucMoiGhep = "=LET(xmepAuto,";

        // Q4 là công thức tràn. Dữ liệu sửa tay đặt trong cột phụ và được Q4 lấy đúng hàng.
        static void GhiMoiGhepSuaTay(object ws, List<HangXuatKL> hang, List<object> rac,
            IReadOnlyDictionary<DongKL, string> moiGhepTay)
        {
            var dau = Lay(ws, "Range", rac, "BT1");
            bool cotCuaXMep = Equals(Get(dau, "Value2"), DauMoiGhepSuaTay);
            if (!cotCuaXMep && (moiGhepTay == null || moiGhepTay.Count == 0)) return;
            var giaTri = new object[hang.Count, 1];
            bool coSua = false;
            if (moiGhepTay?.Count > 0)
                for (int i = 0; i < hang.Count; i++)
                    if (hang[i].Dong != null && moiGhepTay.TryGetValue(hang[i].Dong, out var kieu))
                    {
                        giaTri[i, 0] = kieu;
                        coSua = true;
                    }
            if (!coSua && !cotCuaXMep) return;

            var cuoi = Lay(Lay(ws, "Range", rac, "BT1048576"), "End", rac, -4162); // xlUp
            int hangCuoi = Convert.ToInt32(Get(cuoi, "Row"), CultureInfo.InvariantCulture);
            if (!cotCuaXMep && (hangCuoi > 1 || Get(dau, "Value2") != null || Convert.ToBoolean(Get(dau, "HasFormula"))))
                throw new InvalidOperationException("Cột phụ BT của mẫu đã có dữ liệu. Hãy dùng mẫu có cột BT trống để xuất kiểu mối ghép sửa tay.");
            if (cotCuaXMep && hangCuoi >= 5) Goi(Lay(ws, "Range", rac, "BT5:BT" + hangCuoi), "ClearContents", null);
            if (!coSua) return;

            var neo = Lay(ws, "Range", rac, "Q4");
            var formula = Convert.ToString(Get(neo, "Formula2"), CultureInfo.InvariantCulture);
            if (string.IsNullOrEmpty(formula) || formula[0] != '=')
                throw new InvalidOperationException("Mẫu Excel thiếu công thức kiểu mối ghép ở ô Q4.");
            Dat(dau, "Value2", DauMoiGhepSuaTay);
            var data = Lay(ws, "Range", rac, "BT5:BT" + (4 + hang.Count));
            Dat(data, "NumberFormat", "@");
            Dat(data, "Value2", giaTri);

            if (!formula.StartsWith(DauCongThucMoiGhep, StringComparison.OrdinalIgnoreCase))
                Dat(neo, "Formula2", DauCongThucMoiGhep + formula.Substring(1) +
                    ",xmepManual,$BT$4:INDEX($BT:$BT,3+ROWS(xmepAuto)),IF(xmepManual=\"\",xmepAuto,xmepManual))");
        }

        static void SoatMoiGhepSuaTay(object ws, string ten, List<HangXuatKL> hang, List<object> rac,
            KetQuaXuatKL kq, IReadOnlyDictionary<DongKL, string> moiGhepTay)
        {
            if (moiGhepTay == null || moiGhepTay.Count == 0) return;
            for (int i = 0; i < hang.Count; i++)
            {
                var d = hang[i].Dong;
                if (d == null || !moiGhepTay.TryGetValue(d, out var can)) continue;
                string o = "Q" + (5 + i);
                var co = Convert.ToString(Get(Lay(ws, "Range", rac, o), "Value2"), CultureInfo.InvariantCulture);
                if (!string.Equals(co, can, StringComparison.Ordinal))
                    kq.Lech.Add(ten + " ô " + o + ": kiểu mối ghép đọc lại khác giá trị đã nhập.");
            }
        }

        static void GhiSheet(object ws, List<HangXuatKL> hang, List<object> rac, IReadOnlyDictionary<DongKL,string> ghiChuTay)
        {
            int tong_ = hang.Count;
            if (tong_ == 0) return;
            int cuoi = 4 + tong_;
            // sau khi dọn: hàng 5, 6, 7 (7 = dòng trống trước dòng xám) → chèn tong_−2 hàng tại 7 (chép định dạng hàng 6): dữ liệu 5..4+tong_
            if (tong_ > 2) Goi(Lay(ws, "Rows", rac, "7:" + (4 + tong_)), "Insert", null, XlDown, XlTuTren);
            var b = new object[tong_, 1];
            var dl = new object[tong_, 9];
            var nn = new object[tong_, 1];
            var r = new object[tong_, 1];
            var tu = new object[tong_, 2];
            for (int i = 0; i < tong_; i++)
            {
                var d = hang[i].Dong;
                if (d == null) continue;
                b[i, 0] = d.Ma;
                var so = new[] { d.D, d.E, d.F, d.G, d.H, d.I, d.J, d.K, d.L };
                for (int j = 0; j < 9; j++) dl[i, j] = so[j].HasValue ? (object)so[j].Value : null;
                nn[i, 0] = d.N;
                r[i, 0] = string.IsNullOrEmpty(d.R) ? null : d.R;
                tu[i, 0] = string.IsNullOrEmpty(d.T) ? null : d.T;
                string ghi = null;
                ghiChuTay?.TryGetValue(d, out ghi);
                string u = CotU(d, ghi);
                tu[i, 1] = string.IsNullOrEmpty(u) ? null : u;
            }
            Dat(Lay(ws, "Range", rac, "B5:B" + cuoi), "Value2", b);
            Dat(Lay(ws, "Range", rac, "D5:L" + cuoi), "Value2", dl);
            Dat(Lay(ws, "Range", rac, "N5:N" + cuoi), "Value2", nn);
            Dat(Lay(ws, "Range", rac, "R5:R" + cuoi), "Value2", r);
            if (ghiChuTay?.Count > 0) Dat(Lay(ws, "Range", rac, "U5:U" + cuoi), "NumberFormat", "@");
            Dat(Lay(ws, "Range", rac, "T5:U" + cuoi), "Value2", tu);
            for (int i = 0; i < tong_; i++)
            {
                int h = 5 + i;
                var d = hang[i].Dong;
                if (d == null)
                {
                    Dat(Lay(ws, "Range", rac, "C" + h), "Formula2", CongThucTieuDe(hang[i].TieuDe));
                    if (h > 5)
                    {
                        var a = Lay(ws, "Range", rac, "A" + h + ":S" + h);
                        Dat(Lay(a, "Interior", rac), "Color", MauVang);
                        var f = Lay(a, "Font", rac);
                        Dat(f, "Bold", true);
                        Dat(f, "Color", ChuDo);
                        Dat(Lay(Lay(ws, "Range", rac, "C" + h), "Font", rac), "Size", 12);
                    }
                }
                else if (d.CanKiem != null)
                {
                    Dat(Lay(Lay(ws, "Range", rac, "A" + h + ":S" + h), "Interior", rac), "Color", MauHong);
                    // S ghép U với mã này → lý do không ghi vào U (in ra / sang lệnh sản xuất), để ở Note của ô U
                    if (SLayU(d)) Goi(Lay(ws, "Range", rac, "U" + h), "AddComment", rac, "CẦN KIỂM: " + d.CanKiem);
                }
            }
            Dat(Lay(ws, "Range", rac, "5:" + cuoi), "RowHeight", 25.5);
        }

        /// <summary>Các cột soát luật tô từng ô (cột nhập + cột công thức có luật + bảng gộp).</summary>
        static readonly string[] CotSoatLuat = { "B", "C", "D", "E", "F", "G", "H", "I", "J", "K", "L", "N", "R", "S", "T", "U", "W", "Y", "AN" };

        /// <summary>Số luật tô áp vào từng ô hàng <paramref name="r"/> (theo <see cref="CotSoatLuat"/>) + số luật có #REF trong các luật đó.</summary>
        static (int[] dem, int refLoi) LuatTaiHang(object ws, int r, List<object> rac)
        {
            var dem = new int[CotSoatLuat.Length];
            int refLoi = 0;
            for (int i = 0; i < CotSoatLuat.Length; i++)
            {
                var fcs = Lay(Lay(ws, "Range", rac, CotSoatLuat[i] + r), "FormatConditions", rac);
                int n = Convert.ToInt32(Get(fcs, "Count"), CultureInfo.InvariantCulture);
                dem[i] = n;
                for (int k = 1; k <= n; k++)
                {
                    string f1 = null;
                    try { f1 = Convert.ToString(Get(PhanTu(fcs, k, rac), "Formula1"), CultureInfo.InvariantCulture); }
                    catch (Exception ex) when (ex is COMException || ex is TargetInvocationException) { /* luật không có công thức */ }
                    if (f1 != null && f1.IndexOf("#REF", StringComparison.OrdinalIgnoreCase) >= 0) refLoi++;
                }
            }
            return (dem, refLoi);
        }

        /// <summary>Hàng <paramref name="r"/> có đúng số luật tô từng ô như khuôn và không luật #REF — null = đúng.</summary>
        static string SoLuatHang(object ws, int r, (int[] dem, int refLoi) mau, List<object> rac)
        {
            var x = LuatTaiHang(ws, r, rac);
            var sai = new List<string>();
            for (int i = 0; i < CotSoatLuat.Length; i++)
                if (x.dem[i] != mau.dem[i]) sai.Add(CotSoatLuat[i] + r + " " + x.dem[i] + "/" + mau.dem[i] + " luật");
            if (x.refLoi > 0) sai.Add("hàng " + r + " có " + x.refLoi + " luật #REF");
            return sai.Count == 0 ? null : string.Join(", ", sai.Take(4));
        }

        // ---------------- định dạng dòng trống của khuôn (soát 23/11 #18) ----------------

        const int XlKhongNen = -4142;

        /// <summary>Nền + chữ của một ô (chụp ở dòng trống khuôn để gán lại hàng 6–7 và soát dòng thường khi đọc lại).</summary>
        sealed class DinhDangO
        {
            public int Pattern, Mau, GachChan, MauChu;
            public bool Dam, Nghieng;
            public double Co;
        }

        /// <summary>Cột A..V.</summary>
        static readonly string[] CotAV = Enumerable.Range(0, 22).Select(i => ((char)('A' + i)).ToString()).ToArray();

        static int SoNguyen(object v)
        {
            if (v == null || v is DBNull) return 0;
            try { return Convert.ToInt32(Convert.ToDouble(v, CultureInfo.InvariantCulture)); }
            catch (Exception ex) when (ex is FormatException || ex is InvalidCastException || ex is OverflowException) { return 0; }
        }

        static DinhDangO DocDinhDang(object ws, string diaChi, List<object> rac)
        {
            var o = Lay(ws, "Range", rac, diaChi);
            var it = Lay(o, "Interior", rac);
            var f = Lay(o, "Font", rac);
            var co = Get(f, "Size");
            return new DinhDangO
            {
                Pattern = SoNguyen(Get(it, "Pattern")), Mau = SoNguyen(Get(it, "Color")),
                Dam = Get(f, "Bold") is bool dam && dam, Nghieng = Get(f, "Italic") is bool ng && ng,
                GachChan = SoNguyen(Get(f, "Underline")), MauChu = SoNguyen(Get(f, "Color")),
                Co = co == null || co is DBNull ? 0 : Convert.ToDouble(co, CultureInfo.InvariantCulture),
            };
        }

        /// <summary>Gán nền + chữ <paramref name="d"/> cho vùng (không nền → Pattern xlNone, KHÔNG gán màu trắng: ô không nền đọc Color = trắng).</summary>
        static void GanDinhDang(object ws, string vung, DinhDangO d, List<object> rac)
        {
            var r = Lay(ws, "Range", rac, vung);
            var it = Lay(r, "Interior", rac);
            if (d.Pattern == XlKhongNen) Dat(it, "Pattern", XlKhongNen);
            else
            {
                Dat(it, "Pattern", d.Pattern);
                Dat(it, "Color", d.Mau);
            }
            var f = Lay(r, "Font", rac);
            Dat(f, "Bold", d.Dam);
            Dat(f, "Italic", d.Nghieng);
            if (d.GachChan != 0) Dat(f, "Underline", d.GachChan);
            Dat(f, "Color", d.MauChu);
            if (d.Co > 0) Dat(f, "Size", d.Co);
        }

        /// <summary>
        /// Đọc lại một sheet: cột C (tiêu đề / diễn giải), A (STT đếm lại trong từng khối tiêu đề), ô neo, LUẬT TÔ TỪNG Ô của các dòng dữ liệu (đủ như
        /// khuôn, không #REF), cột B/O/R ẩn, NỀN / CHỮ dòng thường như dòng trống khuôn (+ dòng Cần kiểm hồng, tiêu đề vàng).
        /// </summary>
        static void DocLai(object ws, string ten, List<HangXuatKL> hang, List<object> rac, KetQuaXuatKL kq, (int[] dem, int refLoi) mau5, (int[] dem, int refLoi) mau6,
            DinhDangO[] trong, bool giuMauCot = false)
        {
            int tong_ = hang.Count;
            if (tong_ > 0)
            {
                int cuoi = 4 + tong_;
                var c = Get(Lay(ws, "Range", rac, "C5:C" + cuoi), "Value2") as object[,];
                var stt = Get(Lay(ws, "Range", rac, "A5:A" + cuoi), "Value2") as object[,];
                int sttCan = 0, dem = 0;
                for (int i = 0; i < tong_ && dem < 20; i++)
                {
                    var h = hang[i];
                    string coC = c == null ? null : Convert.ToString(c[c.GetLowerBound(0) + i, c.GetLowerBound(1)], CultureInfo.InvariantCulture);
                    string can = h.LaTieuDe ? h.TieuDe : h.Dong.MoTa;
                    if (!string.Equals(coC, can, StringComparison.Ordinal)) { kq.Lech.Add(ten + " dòng " + (5 + i) + " cột C: \"" + coC + "\" ≠ \"" + can + "\""); dem++; }
                    if (h.LaTieuDe) { sttCan = 0; continue; }
                    sttCan++;
                    if (stt != null)
                    {
                        var a = stt[stt.GetLowerBound(0) + i, stt.GetLowerBound(1)];
                        double so = a is double dd ? dd : double.NaN;
                        if (Math.Abs(so - sttCan) > 0.5) { kq.Lech.Add(ten + " dòng " + (5 + i) + " STT " + Convert.ToString(a, CultureInfo.InvariantCulture) + " ≠ " + sttCan); dem++; }
                    }
                }
            }
            foreach (var o in new[] { "A4", "M4", "O4", "P4", "Q4", "S4", "W4", "AO4", "AP4" })
            {
                string t = Convert.ToString(Get(Lay(ws, "Range", rac, o), "Text"), CultureInfo.InvariantCulture);
                if (t != null && t.StartsWith("#", StringComparison.Ordinal)) kq.Lech.Add(ten + " ô " + o + " báo " + t);
            }
            // luật tô từng ô: hàng 5 như hàng 5 khuôn; dòng dữ liệu đầu / thứ hai / giữa / cuối như hàng 6 khuôn
            var loi5 = SoLuatHang(ws, 5, mau5, rac);
            if (loi5 != null) kq.Lech.Add(ten + ": luật tô " + loi5);
            int cuoiDl = 4 + tong_;
            foreach (int r in new[] { 6, 7, (5 + cuoiDl) / 2, cuoiDl }.Where(r => r >= 6 && r <= cuoiDl).Distinct())
            {
                var loi = SoLuatHang(ws, r, mau6, rac);
                if (loi != null) { kq.Lech.Add(ten + ": luật tô " + loi); break; }
            }
            if (!giuMauCot && !AnBOR(ws, rac)) kq.Lech.Add(ten + ": cột B / O / R chưa ẩn (modXuat sẽ xuất thừa cột)");
            if (trong != null && tong_ > 0) SoatMauDong(ws, ten, hang, rac, kq, trong);
        }

        /// <summary>
        /// Nền / chữ (A, D–S) của dòng thường đầu / giữa / cuối = dòng trống của khuôn; dòng Cần kiểm đầu tiên tô hồng; tiêu đề mục đầu tiên dưới hàng 5
        /// tô vàng (soát 23/11 #18 — trước đây đọc lại không soát màu nên khuôn bẩn vẫn báo khớp 100 %).
        /// </summary>
        static void SoatMauDong(object ws, string ten, List<HangXuatKL> hang, List<object> rac, KetQuaXuatKL kq, DinhDangO[] trong)
        {
            // hàng 5 giữ định dạng hàng tiêu đề của khuôn (sheet luôn mở bằng tiêu đề mục) — chỉ soát từ hàng 6
            var thuong = Enumerable.Range(1, Math.Max(0, hang.Count - 1)).Where(i => hang[i].Dong != null && hang[i].Dong.CanKiem == null).ToList();
            if (thuong.Count > 0)
                foreach (int i in new[] { thuong[0], thuong[thuong.Count / 2], thuong[thuong.Count - 1] }.Distinct())
                {
                    int h = 5 + i;
                    var sai = new List<string>();
                    for (int k = 0; k < CotAV.Length; k++)
                    {
                        string cot = CotAV[k];
                        if (cot == "B" || cot == "C" || string.CompareOrdinal(cot, "S") > 0) continue;   // A, D–S
                        var x = DocDinhDang(ws, cot + h, rac);
                        var m = trong[k];
                        bool nenKhac = x.Pattern != m.Pattern || m.Pattern != XlKhongNen && x.Mau != m.Mau;
                        if (nenKhac || x.Dam != m.Dam || x.MauChu != m.MauChu) sai.Add(cot);
                    }
                    if (sai.Count > 0) { kq.Lech.Add(ten + " dòng " + h + ": nền / chữ khác dòng trống khuôn (cột " + string.Join(",", sai.Take(6)) + ")"); break; }
                }
            int iKiem = hang.FindIndex(x => x.Dong?.CanKiem != null);
            if (iKiem >= 0 && SoNguyen(Get(Lay(Lay(ws, "Range", rac, "A" + (5 + iKiem)), "Interior", rac), "Color")) != MauHong)
                kq.Lech.Add(ten + " dòng " + (5 + iKiem) + ": dòng Cần kiểm không tô hồng");
            int iTieuDe = hang.Count > 1 ? hang.FindIndex(1, x => x.LaTieuDe) : -1;
            if (iTieuDe > 0 && SoNguyen(Get(Lay(Lay(ws, "Range", rac, "A" + (5 + iTieuDe)), "Interior", rac), "Color")) != MauVang)
                kq.Lech.Add(ten + " dòng " + (5 + iTieuDe) + ": tiêu đề mục không tô vàng");
        }

        static void ChayMacro(object app, string tenWb, string ten, object doiSo, KetQuaXuatKL kq)
        {
            string goi = "'" + tenWb.Replace("'", "''") + "'!" + ten;
            try
            {
                if (doiSo == null) Goi(app, "Run", null, goi);
                else Goi(app, "Run", null, goi, doiSo);
            }
            catch (Exception ex) when (ex is COMException || ex is TargetInvocationException)
            {
                kq.Lech.Add("Macro " + ten + " không chạy được: " + (ex.InnerException?.Message ?? ex.Message));
            }
        }

        /// <summary>Sheet tuyến đúng khuôn: A1 "KHU VỰC DỮ LIỆU GỐC…", T3 = "Kiểu lệch (macro ghi)", C5 công thức tiêu đề LET, có "Tổng cộng" ở cột B.</summary>
        static bool LaSheetKL(object ws, List<object> rac, out int tc)
        {
            tc = 0;
            string a1 = Convert.ToString(Get(Lay(ws, "Range", rac, "A1"), "Value2"), CultureInfo.InvariantCulture) ?? "";
            if (!RxA1.IsMatch(a1)) return false;
            string t3 = (Convert.ToString(Get(Lay(ws, "Range", rac, "T3"), "Value2"), CultureInfo.InvariantCulture) ?? "").Trim();
            if (t3 != "Kiểu lệch (macro ghi)") return false;
            string c5 = Convert.ToString(Get(Lay(ws, "Range", rac, "C5"), "Formula2"), CultureInfo.InvariantCulture) ?? "";
            if (!c5.StartsWith("=LET(ten,", StringComparison.Ordinal)) return false;
            tc = TimTongCong(ws, rac);
            return tc > 0;
        }

        static bool CoDongChanTrong(object ws, int tc, List<object> rac)
            => tc >= 8 && new[] { "B", "N" }.All(cot =>
                string.IsNullOrWhiteSpace(Convert.ToString(Get(Lay(ws, "Range", rac, cot + (tc - 1)), "Value2"), CultureInfo.InvariantCulture)));

        static bool AnBOR(object ws, List<object> rac)
            => new[] { "B1", "O1", "R1" }.All(o => Get(Lay(ws, "Range", rac, o), "EntireColumn.Hidden") is bool an && an);

        /// <summary>
        /// Luật tô VỤN (một vùng của luật chạm vùng dữ liệu hàng 5..tc−1 mà không phủ trọn từ hàng ≤ 6 tới ≥ tc−2 — kiểu luật bị cắt mảnh của sheet
        /// BOX) hoặc công thức #REF → mô tả lỗi; sạch → null. Luật nhiều vùng mà MỖI vùng phủ trọn chiều cao (Excel tự gộp 2 luật cùng công thức
        /// cột Y + AN) là bình thường.
        /// </summary>
        static string LoiLuatTo(object ws, List<object> rac, int tc, bool donLoi = false)
        {
            try
            {
                var fcs = Lay(Lay(ws, "Cells", rac), "FormatConditions", rac);
                int n = Convert.ToInt32(Get(fcs, "Count"), CultureInfo.InvariantCulture);
                int vun = 0, refLoi = 0;
                for (int i = n; i >= 1; i--)
                {
                    var fc = PhanTu(fcs, i, rac);
                    bool laVun = false;
                    var areas = Lay(Lay(fc, "AppliesTo", rac), "Areas", rac);
                    int soVung = Convert.ToInt32(Get(areas, "Count"), CultureInfo.InvariantCulture);
                    for (int k = 1; k <= soVung; k++)
                    {
                        var vg = PhanTu(areas, k, rac);
                        int r1 = Convert.ToInt32(Get(vg, "Row"), CultureInfo.InvariantCulture);
                        int r2 = r1 + Convert.ToInt32(Get(Lay(vg, "Rows", rac), "Count"), CultureInfo.InvariantCulture) - 1;
                        if (r2 <= 6 || r1 > tc - 1) continue;          // luật của hàng tiêu đề (≤ 6, vd T5:V5 của sheet chuẩn) / dưới bảng
                        if (r1 > 6 || r2 < tc - 2) { laVun = true; break; }   // chạm vùng dữ liệu mà không phủ trọn → vụn
                    }
                    string f1 = null;
                    try { f1 = Convert.ToString(Get(fc, "Formula1"), CultureInfo.InvariantCulture); }
                    catch (Exception ex) when (ex is COMException || ex is TargetInvocationException) { /* luật không có công thức (thanh dữ liệu…) */ }
                    bool loiRef = f1 != null && f1.IndexOf("#REF", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (laVun) vun++;
                    if (loiRef) refLoi++;
                    if (donLoi && (laVun || loiRef)) Goi(fc, "Delete", null);
                }
                if (vun == 0 && refLoi == 0) return null;
                return (vun > 0 ? vun + " luật vụn nhiều vùng" : "") + (vun > 0 && refLoi > 0 ? ", " : "") + (refLoi > 0 ? refLoi + " luật #REF" : "");
            }
            catch (Exception ex) when (ex is COMException || ex is TargetInvocationException)
            {
                NhatKy.Loi("Xuất KL: soát luật tô", ex);
                return "không đọc được luật tô";
            }
        }

        /// <summary>Hàng "Tổng cộng" ở cột B (đọc mảng giá trị một lần); 0 = không có.</summary>
        static int TimTongCong(object ws, List<object> rac)
        {
            var cot = Lay(ws, "Range", rac, "B1:B6000");
            var v = Get(cot, "Value2") as object[,];
            if (v == null) return 0;
            int r0 = v.GetLowerBound(0), c0 = v.GetLowerBound(1);
            for (int i = r0; i <= v.GetUpperBound(0); i++)
                if (v[i, c0] is string s && s.Trim() == "Tổng cộng") return i - r0 + 1;
            return 0;
        }

        // ---------------- tệp ----------------

        static void XoaTam(string tam)
        {
            try { if (File.Exists(tam)) File.Delete(tam); }   // tệp tạm do chính lệnh tạo
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { NhatKy.Loi("Xuất KL: dọn tệp tạm " + tam, ex); }
        }

        static string TenKhongTrung(string tep)
        {
            var dir = Path.GetDirectoryName(tep) ?? "";
            var ten = Path.GetFileNameWithoutExtension(tep);
            var duoi = Path.GetExtension(tep);
            for (int i = 2; ; i++)
            {
                var t = Path.Combine(dir, ten + " (" + i + ")" + duoi);
                if (!File.Exists(t)) return t;
            }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd;
            public uint wFunc;
            public string pFrom;
            public string pTo;
            public ushort fFlags;
            [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
            public IntPtr hNameMappings;
            public string lpszProgressTitle;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHFileOperation(ref SHFILEOPSTRUCT op);

        /// <summary>
        /// Đưa tệp vào Thùng rác (không xoá vĩnh viễn). false = không đưa được (đang mở / khoá…). Chỉ gọi khi <see cref="CoThungRac"/> — ổ không có
        /// Thùng rác thì Shell xoá vĩnh viễn mà vẫn trả thành công.
        /// </summary>
        internal static bool VaoThungRac(string tep)
        {
            const uint FoDelete = 3;
            const ushort FofAllowUndo = 0x40, FofNoConfirmation = 0x10, FofSilent = 0x4, FofNoErrorUi = 0x400;
            try
            {
                var op = new SHFILEOPSTRUCT { wFunc = FoDelete, pFrom = Path.GetFullPath(tep) + "\0\0", fFlags = FofAllowUndo | FofNoConfirmation | FofSilent | FofNoErrorUi };
                return SHFileOperation(ref op) == 0 && !op.fAnyOperationsAborted && !File.Exists(tep);
            }
            catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException || ex is ArgumentException)
            {
                NhatKy.Loi("Xuất KL: đưa vào Thùng rác", ex);
                return false;
            }
        }

        // ---------------- COM late-bound ----------------

        /// <summary>LCID gọi COM Excel = en-US (1033): máy vi-VN gọi bằng LCID khác ngôn ngữ Excel → "Old format or invalid type library" (0x80028018).</summary>
        static readonly CultureInfo Lcid = new CultureInfo(1033);

        /// <summary>Thuộc tính; tên có dấu chấm (vd "EntireColumn.Hidden") đi qua từng cấp.</summary>
        static object Get(object o, string ten, params object[] a)
        {
            int cham = ten.IndexOf('.');
            if (cham > 0)
            {
                var giua = o.GetType().InvokeMember(ten.Substring(0, cham), BindingFlags.GetProperty, null, o, new object[0], Lcid);
                try { return Get(giua, ten.Substring(cham + 1), a); }
                finally { if (giua != null && Marshal.IsComObject(giua)) Marshal.FinalReleaseComObject(giua); }
            }
            return o.GetType().InvokeMember(ten, BindingFlags.GetProperty, null, o, a, Lcid);
        }

        static object Lay(object o, string ten, List<object> rac, params object[] a)
        {
            var kq = Get(o, ten, a);
            if (kq != null && Marshal.IsComObject(kq)) rac.Add(kq);
            return kq;
        }

        static void Dat(object o, string ten, object giaTri)
        {
            int cham = ten.IndexOf('.');
            if (cham > 0)
            {
                var giua = o.GetType().InvokeMember(ten.Substring(0, cham), BindingFlags.GetProperty, null, o, new object[0], Lcid);
                try { Dat(giua, ten.Substring(cham + 1), giaTri); }
                finally { if (giua != null && Marshal.IsComObject(giua)) Marshal.FinalReleaseComObject(giua); }
                return;
            }
            o.GetType().InvokeMember(ten, BindingFlags.SetProperty, null, o, new[] { giaTri }, Lcid);
        }

        /// <summary>
        /// Phần tử thứ i của bộ sưu tập COM: Item là THUỘC TÍNH ở bộ này (Sheets, Areas) nhưng PHƯƠNG THỨC ở bộ khác (FormatConditions) — gọi sai
        /// kiểu báo DISP_E_MEMBERNOTFOUND (thử thật 23/11) → thử thuộc tính rồi phương thức.
        /// </summary>
        static object PhanTu(object o, int i, List<object> rac)
        {
            try { return Lay(o, "Item", rac, i); }
            catch (Exception ex) when (LaKhongCoThanhVien(ex)) { return Goi(o, "Item", rac, i); }
        }

        static bool LaKhongCoThanhVien(Exception ex)
        {
            var c = ex as COMException ?? ex.InnerException as COMException;
            return c != null && c.ErrorCode == unchecked((int)0x80020003);
        }

        static object Goi(object o, string ten, List<object> rac, params object[] a)
        {
            var kq = o.GetType().InvokeMember(ten, BindingFlags.InvokeMethod, null, o, a ?? new object[0], Lcid);
            if (rac != null && kq != null && Marshal.IsComObject(kq)) rac.Add(kq);
            return kq;
        }

        [DllImport("user32.dll")]
        static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

        static int PidExcel(object app)
        {
            try
            {
                var h = new IntPtr(Convert.ToInt64(Get(app, "Hwnd"), CultureInfo.InvariantCulture));
                GetWindowThreadProcessId(h, out uint pid);
                return (int)pid;
            }
            catch (Exception ex) when (ex is COMException || ex is TargetInvocationException || ex is InvalidCastException)
            {
                NhatKy.Loi("Xuất KL: lấy tiến trình Excel", ex);
                return 0;
            }
        }

        /// <summary>Excel do CHÍNH tool mở mà sau Quit vẫn còn (COM kẹt) → diệt đúng tiến trình đó (không đụng Excel anh đang mở).</summary>
        static void DietNeuCon(int pid)
        {
            if (pid <= 0) return;
            try
            {
                var p = Process.GetProcessById(pid);
                if (!p.ProcessName.Equals("EXCEL", StringComparison.OrdinalIgnoreCase)) return;
                if (!p.WaitForExit(5000)) p.Kill();
            }
            catch (ArgumentException) { /* đã thoát — đúng ý */ }
            catch (InvalidOperationException ex) { NhatKy.Loi("Xuất KL: chờ Excel thoát", ex); }
            catch (System.ComponentModel.Win32Exception ex) { NhatKy.Loi("Xuất KL: dừng Excel", ex); }
        }
    }
}
