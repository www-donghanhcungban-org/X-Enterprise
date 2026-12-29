using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace XMEP.Core.KhoiLuong
{
    /// <summary>Một hàng ghi ra sheet KL: dòng tiêu đề mục (<see cref="Dong"/> = null, chữ <see cref="TieuDe"/>) hoặc một dòng KL.</summary>
    public sealed class HangXuatKL
    {
        public MucKL Muc { get; set; }
        public DongKL Dong { get; set; }
        public string TieuDe { get; set; }
        public bool LaTieuDe => Dong == null;
    }

    /// <summary>
    /// CHIA BẢN XUẤT RA NHIỀU SHEET khi một sheet có quá nhiều NHÓM GỘP: bảng gộp W:AN của sheet tuyến chỉ được TỔNG DỰ ÁN cộng trong A5:BZ400
    /// (396 nhóm, ô N31 "Tổng Số Lượng" / "Tổng Diện tích") — quá thì K4 báo ✖ dù số đúng (soát 23/11, file KL tổng của anh).
    /// Khoá nhóm như AO4 của sheet: mã | D..L (P, Q suy từ đó); thêm R, T để đếm DƯ (chia sớm hơn một chút là vô hại, thiếu thì hỏng tổng).
    /// Giữ nguyên thứ tự mục; một mục tự nó quá giới hạn thì cắt giữa mục, phần sau có tiêu đề "… (tiếp)".
    /// </summary>
    public static class ChiaSheetKL
    {
        /// <summary>Số nhóm gộp tối đa một sheet (hàng 5..400 của bảng gộp).</summary>
        public const int ToiDaNhom = 396;

        public static string KhoaNhom(DongKL d)
        {
            string S(double? x) => x.HasValue ? x.Value.ToString("R", CultureInfo.InvariantCulture) : "";
            return (d.Ma ?? "") + "|" + S(d.D) + "|" + S(d.E) + "|" + S(d.F) + "|" + S(d.G) + "|" + S(d.H) + "|" + S(d.I) + "|" + S(d.J) + "|" + S(d.K) + "|" + S(d.L)
                   + "|" + (d.R ?? "") + "|" + (d.T ?? "");
        }

        static bool CanTachDuongDi(DongKL truoc, DongKL sau)
        {
            if (truoc == null || truoc.DuongDi == 0 || sau.DuongDi == 0 || truoc.DuongDi == sau.DuongDi)
                return false;
            // Cùng điều kiện so cỡ dòng trước của mẫu Excel. Chỉ chèn tiêu đề khi hai đường đi riêng sẽ bị so nhầm.
            if (!(sau.Ma == "T" || sau.Ma == "C" || sau.Ma == "G" || sau.Ma == "Z") ||
                !(truoc.Ma == "T" || truoc.Ma == "C" || truoc.Ma == "G" || truoc.Ma == "G1" || truoc.Ma == "Z"))
                return false;
            bool doiCo = truoc.Ma == "G" || truoc.Ma == "G1" || (truoc.Ma == "C" && truoc.F.HasValue);
            double? w = doiCo ? truoc.F : truoc.D;
            double? h = doiCo ? truoc.G : truoc.E;
            return sau.D.HasValue && w.HasValue &&
                !((sau.D == w && sau.E == h) || (sau.D == h && sau.E == w));
        }

        public static List<List<HangXuatKL>> Chia(IList<MucKL> muc, int toiDaNhom = ToiDaNhom)
        {
            if (toiDaNhom < 1) throw new ArgumentOutOfRangeException(nameof(toiDaNhom));
            var kq = new List<List<HangXuatKL>>();
            var sheet = new List<HangXuatKL>();
            var nhom = new HashSet<string>(StringComparer.Ordinal);
            void ThemDong(MucKL m, DongKL d)
            {
                if (CanTachDuongDi(sheet.LastOrDefault()?.Dong, d))
                    sheet.Add(new HangXuatKL { Muc = m, TieuDe = m.Ten + " · Nhánh tiếp theo" });
                sheet.Add(new HangXuatKL { Muc = m, Dong = d });
            }
            foreach (var m in muc ?? new List<MucKL>())
            {
                var khoaMuc = new HashSet<string>(m.Dong.Select(KhoaNhom), StringComparer.Ordinal);
                // cả mục vừa sheet đang ghi → ghi nguyên mục
                if (nhom.Count + khoaMuc.Count(k => !nhom.Contains(k)) <= toiDaNhom)
                {
                    sheet.Add(new HangXuatKL { Muc = m, TieuDe = m.Ten });
                    foreach (var d in m.Dong) ThemDong(m, d);
                    nhom.UnionWith(khoaMuc);
                    continue;
                }
                // không vừa: mục sang sheet mới (nếu sheet đang có dữ liệu); mục tự nó quá giới hạn thì cắt dòng
                if (sheet.Count > 0) { kq.Add(sheet); sheet = new List<HangXuatKL>(); nhom.Clear(); }
                sheet.Add(new HangXuatKL { Muc = m, TieuDe = m.Ten });
                foreach (var d in m.Dong)
                {
                    var k = KhoaNhom(d);
                    if (!nhom.Contains(k) && nhom.Count >= toiDaNhom)
                    {
                        kq.Add(sheet);
                        sheet = new List<HangXuatKL>();
                        nhom.Clear();
                        sheet.Add(new HangXuatKL { Muc = m, TieuDe = m.Ten + " (tiếp)" });
                    }
                    nhom.Add(k);
                    ThemDong(m, d);
                }
            }
            if (sheet.Count > 0) kq.Add(sheet);
            return kq;
        }
    }
}
