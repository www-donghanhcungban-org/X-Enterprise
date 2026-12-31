using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace XMEP.Core.Luat
{
    public enum HinhOng { ChuNhat, Tron, Oval }

    /// <summary>Kết luận cho một ống gió.</summary>
    public enum KetLuanKieu
    {
        /// <summary>Đổi sang Duct Type đích.</summary>
        Doi,
        /// <summary>Đã đúng Duct Type của bảng — giữ nguyên.</summary>
        DaDung,
        /// <summary>Không phải ống chữ nhật (ống tròn / oval không theo bảng này).</summary>
        KhongPhaiChuNhat,
        /// <summary>Kích thước đọc được không hợp lệ.</summary>
        KichThuocLoi,
        /// <summary>Cạnh lớn rơi vào khoảng bảng không có dòng nào.</summary>
        KhongCoDong,
        /// <summary>Dòng bảng chưa chọn Duct Type.</summary>
        ChuaChonType,
        /// <summary>Bảng ghi tên Duct Type mà dự án đang mở không có.</summary>
        DuAnKhongCoType,
    }

    public sealed class QuyetDinhKieu
    {
        public KetLuanKieu KetLuan;
        public DongKieuOng Dong;
        public double CanhLonMm;
        /// <summary>Tên Duct Type đích (khi Doi / DaDung).</summary>
        public string TypeDich;
        /// <summary>Lý do / mô tả cho người dùng (luôn có).</summary>
        public string LyDo;
    }

    /// <summary>
    /// Luật "Đổi kiểu ống gió" — thuần, không Revit. Khác v1: MỌI trường hợp giữ nguyên đều có lý do riêng
    /// (v1 gộp hết thành "giữ nguyên N", trong đó có ống không khớp bảng và bảng ghi Duct Type dự án không có).
    /// </summary>
    public static class DoiKieuOngLuat
    {
        /// <param name="coTypeChuNhat">Dự án có Duct Type chữ nhật tên này không.</param>
        public static QuyetDinhKieu QuyetDinh(HinhOng hinh, double rongMm, double caoMm, string typeHienTai,
            BangKieuOng bang, Func<string, bool> coTypeChuNhat)
        {
            if (bang == null) throw new ArgumentNullException(nameof(bang));
            if (coTypeChuNhat == null) throw new ArgumentNullException(nameof(coTypeChuNhat));
            var q = new QuyetDinhKieu();
            if (hinh != HinhOng.ChuNhat)
            {
                q.KetLuan = KetLuanKieu.KhongPhaiChuNhat;
                q.LyDo = "Ống " + (hinh == HinhOng.Tron ? "tròn" : "oval") + " — chỉ đổi ống chữ nhật";
                return q;
            }
            if (!(rongMm > 0) || !(caoMm > 0) || double.IsInfinity(rongMm) || double.IsInfinity(caoMm))
            {
                q.KetLuan = KetLuanKieu.KichThuocLoi;
                q.LyDo = "Không đọc được kích thước ống (W = " + So(rongMm) + ", H = " + So(caoMm) + ").";
                return q;
            }
            q.CanhLonMm = Math.Max(rongMm, caoMm);
            var dong = bang.DongCho(q.CanhLonMm);
            q.Dong = dong;
            if (dong == null)
            {
                q.KetLuan = KetLuanKieu.KhongCoDong;
                q.LyDo = LyDoKhongCoDong(bang, q.CanhLonMm);
                return q;
            }
            if (string.IsNullOrWhiteSpace(dong.DuctType))
            {
                q.KetLuan = KetLuanKieu.ChuaChonType;
                q.LyDo = "Kiểu " + dong.Kieu + " (" + dong.MoTaKhoang() + ") chưa chọn Duct Type";
                return q;
            }
            q.TypeDich = dong.DuctType;
            if (!coTypeChuNhat(dong.DuctType))
            {
                q.KetLuan = KetLuanKieu.DuAnKhongCoType;
                q.LyDo = "Dự án không có Duct Type \"" + dong.DuctType + "\" (kiểu " + dong.Kieu + ")";
                return q;
            }
            if (string.Equals(typeHienTai, dong.DuctType, StringComparison.Ordinal))
            {
                q.KetLuan = KetLuanKieu.DaDung;
                q.LyDo = "Đã đúng kiểu " + dong.Kieu + " (" + dong.DuctType + ").";
                return q;
            }
            q.KetLuan = KetLuanKieu.Doi;
            q.LyDo = "Đổi sang kiểu " + dong.Kieu + " (" + dong.DuctType + ").";
            return q;
        }

        /// <summary>
        /// Lý do khi vùng chọn sẵn KHÔNG có ống gió chữ nhật nào (đặc tả ca C27): khung không mở lại bước quét chọn, lệnh dừng và nói rõ
        /// vùng chọn có gì (v1 bỏ vùng chọn rồi mở quét chọn, không nói vì sao). <paramref name="loaiTungPhanTu"/> = tên loại của TỪNG
        /// phần tử đang chọn (vd "Ống gió tròn", "Duct Fittings"); đếm gộp theo loại, nhiều trước.
        /// </summary>
        public static string LyDoVungChonKhongCoOngChuNhat(IEnumerable<string> loaiTungPhanTu)
        {
            var ds = (loaiTungPhanTu ?? Enumerable.Empty<string>()).Select(t => string.IsNullOrWhiteSpace(t) ? "không rõ loại" : t.Trim()).ToList();
            if (ds.Count == 0) return "Chưa chọn ống gió chữ nhật nào";
            var dem = ds.GroupBy(t => t, StringComparer.Ordinal)
                        .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
                        .Select(g => g.Count() + " " + g.Key);
            return "Vùng chọn có " + ds.Count + " phần tử nhưng không có ống gió chữ nhật (" + string.Join(", ", dem)
                   + ") — chọn ống gió chữ nhật rồi chạy lại";
        }

        /// <summary>Vì sao không dòng nào khớp: bảng rỗng / nhỏ hơn mốc đầu / vượt dòng cuối / rơi vào khoảng hở (v1 gộp hết, anh không biết sửa gì).</summary>
        static string LyDoKhongCoDong(BangKieuOng bang, double canhLon)
        {
            var c = "Cạnh lớn " + So(canhLon) + " mm";
            var ds = bang.Dong.Where(d => d.Den <= 0 || d.Den > d.Tu).ToList();
            if (ds.Count == 0) return c + ": bảng chưa có dòng nào";
            var b = canhLon + BangKieuOng.DungSaiMm;
            double tuNhoNhat = ds.Min(d => d.Tu);
            if (b < tuNhoNhat) return c + " nhỏ hơn mốc đầu (" + So(tuNhoNhat) + " mm) — không có dòng nào";
            if (ds.All(d => d.Den > 0))
            {
                double denLonNhat = ds.Max(d => d.Den);
                if (b >= denLonNhat) return c + " vượt dòng cuối (" + So(denLonNhat) + " mm) — không có dòng nào";
            }
            return c + " rơi vào khoảng hở của bảng — không có dòng nào";
        }

        // ---------- gợi ý kiểu theo tên Duct Type / family mặt bích (giữ luật nhận tên của v1) ----------
        // "không phải chữ" theo Unicode (\P{L}): chữ Việt có dấu (Ệ, à, ă, Ù…) là CHỮ — "Ống gió hút Vệ sinh", "Gió Vào", "Văn phòng" không phải
        // kiểu V (soát 23/11 #25: lớp [^A-Za-z] coi "ệ" là ngăn cách → đoán V, tự điền dòng V ≥ 2500 bằng type hút vệ sinh)
        static readonly Regex RxC = new Regex(@"(^|\P{L})C[ _]?(?i:Flanged)", RegexOptions.CultureInvariant);
        static readonly Regex RxV = new Regex(@"(^|\P{L})V([ _]?(?i:Flanged)|5|\P{L}|$)", RegexOptions.CultureInvariant);

        /// <summary>Đoán kiểu C / TDC / V từ tên Duct Type hay family mặt bích; null = không đoán được.</summary>
        public static string GoiYKieuTheoTen(string ten)
        {
            if (string.IsNullOrWhiteSpace(ten)) return null;
            if (Co(ten, "TDC")) return "TDC";
            if (Co(ten, "ROD")) return null;   // ống tròn (round)
            if (RxC.IsMatch(ten)) return "C";
            if (RxV.IsMatch(ten) || Co(ten, "(V Flanged)") || ten == "XMEP_V" || ten == "HT_V") return "V";
            return null;
        }

        /// <summary>
        /// Các Duct Type (chữ nhật) của dự án có tên gợi ý đúng <paramref name="kieu"/> — bỏ trùng, sắp Ordinal (thứ tự cố định).
        /// Kiểu không thuộc C / TDC / V → rỗng (không để tên "không đoán được" thành ứng viên của kiểu lạ).
        /// </summary>
        public static List<string> UngVienTheoKieu(string kieu, IEnumerable<string> tenTypeChuNhatCuaDuAn)
        {
            if (Array.IndexOf(BangKieuOng.CacKieu, kieu) < 0) return new List<string>();
            return (tenTypeChuNhatCuaDuAn ?? Enumerable.Empty<string>())
                   .Where(t => !string.IsNullOrWhiteSpace(t) && GoiYKieuTheoTen(t) == kieu)
                   .Distinct(StringComparer.Ordinal).OrderBy(t => t, StringComparer.Ordinal).ToList();
        }

        /// <summary>
        /// Câu gợi ý type cho lý do của lệnh (dòng bảng chưa chọn type / ghi type dự án không có): 1 ứng viên → nêu tên;
        /// từ 2 ứng viên → LIỆT KÊ HẾT để anh chọn (v1 lấy type đứng đầu theo ABC, vd "Radius Elbows / Taps_TDC" thay "Tap_TDC Flanged").
        /// </summary>
        public static string CauGoiYType(string kieu, IEnumerable<string> tenTypeChuNhatCuaDuAn)
        {
            var uv = UngVienTheoKieu(kieu, tenTypeChuNhatCuaDuAn);
            if (uv.Count == 0) return "Cũng không có type nào kiểu " + kieu;
            if (uv.Count == 1) return "Gợi ý: \"" + uv[0] + "\".";
            return "Có " + uv.Count + " type kiểu " + kieu + ": " + DanhSach(uv) + " — chọn trong bảng";
        }

        /// <summary>
        /// Điền Duct Type còn trống / không có trong dự án CHỈ KHI có ĐÚNG 1 type tên gợi ý đúng kiểu. Từ 2 ứng viên trở lên: KHÔNG điền
        /// (dòng giữ nguyên giá trị cũ) và ghi chú liệt kê các ứng viên để anh chọn — đặc tả doi_kieu_ong.md:168, 00_soat_cho_thieu.md:49.
        /// Trả về ghi chú từng dòng (đã điền / nhiều ứng viên chưa điền) để cửa sổ hiện.
        /// </summary>
        public static List<string> GoiYChoDongTrong(BangKieuOng bang, IEnumerable<string> tenTypeChuNhatCuaDuAn)
        {
            var ds = (tenTypeChuNhatCuaDuAn ?? Enumerable.Empty<string>()).Where(t => t != null).Distinct(StringComparer.Ordinal).ToList();
            var coSan = new HashSet<string>(ds, StringComparer.Ordinal);
            var ghi = new List<string>();
            foreach (var d in bang.Dong)
            {
                if (!string.IsNullOrWhiteSpace(d.DuctType) && coSan.Contains(d.DuctType)) continue;
                var uv = UngVienTheoKieu(d.Kieu, ds);
                if (uv.Count == 0) continue;
                var dau = "Kiểu " + d.Kieu + " (" + d.MoTaKhoang() + "): " + (string.IsNullOrWhiteSpace(d.DuctType) ? "chưa chọn" : "\"" + d.DuctType + "\" không có trong dự án");
                if (uv.Count == 1)
                {
                    ghi.Add(dau + " → tạm dùng \"" + uv[0] + "\" (đoán theo tên).");
                    d.DuctType = uv[0];
                }
                else
                    ghi.Add(dau + " → KHÔNG tự điền: dự án có " + uv.Count + " type tên gợi ý kiểu " + d.Kieu + " (" + DanhSach(uv) + ") — chọn một trong cột Duct Type.");
            }
            return ghi;
        }

        static string DanhSach(IEnumerable<string> ten) => string.Join(", ", ten.Select(t => "\"" + t + "\""));

        /// <summary>
        /// Đọc bảng kiểu ống của XMep v1 (BangKieuOng.xml: DuctKindTable/Rows/DuctKindRow From, To, Kind, DuctType, Joint, DaiDot;
        /// RoundDaiDot, RoundJoint). Trả null nếu không phải định dạng đó.
        /// </summary>
        public static BangKieuOng NhapTuV1(string xml)
        {
            if (string.IsNullOrWhiteSpace(xml)) return null;
            XDocument x;
            try { x = XDocument.Parse(xml); }
            catch (System.Xml.XmlException) { return null; }
            var goc = x.Root;
            if (goc == null || goc.Name.LocalName != "DuctKindTable") return null;
            var b = new BangKieuOng();
            var rows = goc.Elements().FirstOrDefault(e => e.Name.LocalName == "Rows");
            if (rows != null)
                foreach (var r in rows.Elements().Where(e => e.Name.LocalName == "DuctKindRow"))
                    b.Dong.Add(new DongKieuOng
                    {
                        Tu = SoCon(r, "From"),
                        Den = SoCon(r, "To"),
                        Kieu = ChuoiCon(r, "Kind") ?? "TDC",
                        DuctType = ChuoiCon(r, "DuctType") ?? "",
                        MoiNoi = ChuoiCon(r, "Joint") ?? "",
                        DaiDot = SoCon(r, "DaiDot"),
                    });
            b.DaiDotOngTron = SoCon(goc, "RoundDaiDot");
            b.MoiNoiOngTron = ChuoiCon(goc, "RoundJoint") ?? "";
            b.ChuanHoa();
            return b;
        }

        static string ChuoiCon(XElement e, string ten) => e.Elements().FirstOrDefault(c => c.Name.LocalName == ten)?.Value;

        static double SoCon(XElement e, string ten)
        {
            var s = ChuoiCon(e, ten);
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;
        }

        static bool Co(string s, string w) => s.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0;

        static string So(double v) => double.IsNaN(v) ? "?" : v.ToString("0.#", CultureInfo.InvariantCulture);
    }
}
