using System;
using System.Collections.Generic;
using System.Linq;
using XMEP.Core.HinhHoc;

namespace XMEP.Core.KhoiLuong
{
    /// <summary>
    /// Luật số của bốc KL ống gió (quy-dinh.md của anh + file KL tổng đã chốt; KHÔNG theo V1). Mọi số mm.
    /// </summary>
    public static class LuatKL
    {
        /// <summary>Kiểu lệch đúng chữ bảng 'ĐK BỐC KL'!I26:I34.</summary>
        public const string DongTam = "Đồng Tâm", BangDinh = "Bằng Đỉnh", BangDay = "Bằng Đáy", BangPhai = "Bằng Cạnh Phải", BangTrai = "Bằng Cạnh Trái";

        /// <summary>Lệch mép dưới mức này coi là trùng (quy-dinh: lệch &lt; 5 mm).</summary>
        public const double TrungMm = 5;

        /// <summary>Zét khi độ lệch E &lt; mức này; E ≥ mức → 2 cút 45 + ống bù (chốt 23/10).</summary>
        public const double ZetToiDaMm = 500;

        /// <summary>Cút 90 có cạnh trong mặt uốn D ≥ mức này → 2 dòng cút 45 cùng R.</summary>
        public const double Cut90TachMm = 1600;

        /// <summary>
        /// Làm tròn J (quy-dinh C.4): về mm nguyên (999,5 → 1000), rồi về chục: lẻ &lt; 5 xuống, &gt; 5 lên; lẻ ĐÚNG 5 xuống (965 → 960, 1005 → 1000)
        /// trừ khi lên chạm một dài đốt chuẩn <paramref name="mocChuan"/> (1105 → 1110).
        /// </summary>
        public static double LamTronJ(double mm, IEnumerable<double> mocChuan = null)
        {
            if (double.IsNaN(mm) || mm <= 0) return 0;
            double x = Math.Round(mm, MidpointRounding.AwayFromZero);
            double du = x % 10, duoi = x - du;
            if (du < 5) return duoi;
            if (du > 5) return duoi + 10;
            return mocChuan != null && mocChuan.Any(m => Math.Abs(m - (duoi + 10)) < 0.5) ? duoi + 10 : duoi;
        }

        /// <summary>J của đốt ống: dài trong (L max, L max + 10] → L max (lệnh Chia dồn dư ≤ 10 vào đốt cuối); còn lại <see cref="LamTronJ"/>.</summary>
        public static double JDot(double mm, double? lMax, IEnumerable<double> mocChuan = null)
        {
            if (lMax != null && lMax > 0 && mm > lMax.Value - 0.5 && mm <= lMax.Value + 10 + 1e-6) return lMax.Value;
            return LamTronJ(mm, mocChuan);
        }

        /// <summary>Ống bù (đoạn nghiêng giữa 2 cút 45): làm tròn XUỐNG chục.</summary>
        public static double XuongChuc(double mm) => mm <= 0 ? 0 : Math.Floor(Math.Round(mm, 3) / 10) * 10;

        /// <summary>Ống bù nghiêng của cặp cút 45 lệch E, bán kính tâm R: s = (E − 2R(1 − cos45)) / sin45.</summary>
        public static double OngBu45(double eMm, double rTamMm)
        {
            double c = Math.Cos(Math.PI / 4), s = Math.Sin(Math.PI / 4);
            return (eMm - 2 * rTamMm * (1 - c)) / s;
        }

        /// <summary>Góc uốn (độ) giữa hướng dòng vào và hướng dòng ra.</summary>
        public static double GocUon(Diem3 dongVao, Diem3 dongRa)
        {
            double c = Math.Max(-1.0, Math.Min(1.0, dongVao.DonVi().Dot(dongRa.DonVi())));
            return Math.Acos(c) * 180 / Math.PI;
        }

        /// <summary>
        /// Bán kính TÂM cút từ 2 đầu nối: gốc O1 / O2, hướng RA khỏi cút h1 / h2. Trục 2 đầu cắt nhau tại P: tiếp tuyến t = |P − O|, R tâm = t / tan(θ/2).
        /// Trục không cắt / song song → 0.
        /// </summary>
        public static double BanKinhTam(Diem3 o1, Diem3 h1, Diem3 o2, Diem3 h2)
        {
            if (!TiepTuyenCut(o1, h1, o2, h2, out double t1, out double t2, out double goc)) return 0;
            return ((t1 + t2) / 2) / Math.Tan(goc / 2);
        }

        // Khoảng cách theo hai trục đầu nối tới giao điểm của tim cút, góc tính bằng radian.
        internal static bool TiepTuyenCut(Diem3 o1, Diem3 h1, Diem3 o2, Diem3 h2,
            out double t1, out double t2, out double goc)
        {
            Diem3 a = h1.DonVi(), b = h2.DonVi(), w0 = o1 - o2;
            double ab = a.Dot(b), d = a.Dot(w0), e = b.Dot(w0), mau = 1 - ab * ab;
            goc = GocUon(-a, b) * Math.PI / 180;
            t1 = t2 = 0;
            if (Math.Abs(mau) < 1e-9 || goc < 1e-3) return false;
            t1 = Math.Abs((ab * e - d) / mau);
            t2 = Math.Abs((e - ab * d) / mau);
            return true;
        }
        /// <summary>
        /// Khung nhìn tại đầu nối theo chiều đi <paramref name="dong"/>: "lên" = trục Z chiếu vuông góc chiều đi (ống ngang); ống ĐỨNG: "lên" = hướng
        /// cạnh cao của đầu nối (vuông góc cạnh rộng) — đầu nối không có hướng cạnh thì trục Y.
        /// </summary>
        public static void Khung(Diem3 dong, Diem3 trucRong, out Diem3 len, out Diem3 phai)
        {
            var f = dong.DonVi();
            if (Math.Abs(f.Z) < 0.9) len = Diem3.TrucZ.VuongGoc(f).DonVi();
            else
            {
                var w = trucRong.VuongGoc(f).DonVi();
                len = w.Dai > 0.5 ? f.Cross(w).DonVi() : new Diem3(0, 1, 0).VuongGoc(f).DonVi();
            }
            phai = f.Cross(len).DonVi();
        }

        /// <summary>Cỡ đầu nối theo khung (ngang theo "phải", cao theo "lên"): cạnh rộng nằm đứng → đổi.</summary>
        public static void CoTheoKhung(CongKL c, Diem3 len, out double ngang, out double cao)
        {
            if (c.Hinh == HinhCong.Tron) { ngang = cao = c.DuongKinhMm; return; }
            bool rongDung = Math.Abs(c.TrucRong.DonVi().Dot(len)) > 0.7;
            ngang = rongDung ? c.CaoMm : c.RongMm;
            cao = rongDung ? c.RongMm : c.CaoMm;
        }

        /// <summary>
        /// KIỂU LỆCH côn chữ nhật (luật anh 16/11, quy-dinh mục côn): so mép 2 đầu theo khung chiều đi — mép trùng (&lt; 5 mm) là "bằng".
        /// W giữ (rộng không đổi) → chỉ xét phương đứng (Bằng Đáy / Bằng Đỉnh / Đồng Tâm); H giữ → chỉ xét mặt bằng (Bằng Cạnh Phải / Trái / Đồng Tâm);
        /// đổi CẢ hai: cả 2 phương bằng → "Bằng Cạnh X, Bằng Đáy/Đỉnh"; CHỈ 1 phương bằng → T = chính phương đó (KHÔNG ghi Đồng Tâm); không phương nào →
        /// Đồng Tâm. <paramref name="lechTimKhac"/>: tâm lệch theo phương KHÔNG đổi cỡ (côn kiêm lệch tim — anh xem).
        /// </summary>
        public static string KieuLech(Diem3 tam1, double ngang1, double cao1, Diem3 tam2, double ngang2, double cao2, Diem3 len, Diem3 phai,
            out bool lechTimKhac) => KieuLech(tam1, ngang1, cao1, tam2, ngang2, cao2, len, phai, out lechTimKhac, out _);

        /// <summary>Lệch tâm tối đa coi là ĐỒNG TÂM (quy-dinh D++: "chênh ≈ dH/2, lệch tag ≤ 5–10 thì Đồng Tâm").</summary>
        public const double LechDongTamMm = 10;

        /// <param name="lechTam">
        /// Côn LỆCH TÂM (soát 23/11): phương CÓ đổi cỡ mà không bằng mép nào và tâm lệch &gt; <see cref="LechDongTamMm"/> — không phải Đồng Tâm,
        /// không phải Bằng: quy-dinh "trường hợp khác: côn + Z" → độ lệch tâm lớn nhất (mm) để Cần kiểm; 0 = không.
        /// </param>
        public static string KieuLech(Diem3 tam1, double ngang1, double cao1, Diem3 tam2, double ngang2, double cao2, Diem3 len, Diem3 phai,
            out bool lechTimKhac, out double lechTam)
        {
            double u1 = tam1.Dot(len), u2 = tam2.Dot(len), r1 = tam1.Dot(phai), r2 = tam2.Dot(phai);
            bool dinh = Math.Abs((u1 + cao1 / 2) - (u2 + cao2 / 2)) < TrungMm, day = Math.Abs((u1 - cao1 / 2) - (u2 - cao2 / 2)) < TrungMm;
            bool phaiB = Math.Abs((r1 + ngang1 / 2) - (r2 + ngang2 / 2)) < TrungMm, traiB = Math.Abs((r1 - ngang1 / 2) - (r2 - ngang2 / 2)) < TrungMm;
            bool doiNgang = Math.Abs(ngang1 - ngang2) >= TrungMm, doiCao = Math.Abs(cao1 - cao2) >= TrungMm;
            string dung = day ? BangDay : dinh ? BangDinh : null;
            string bang = phaiB ? BangPhai : traiB ? BangTrai : null;
            // phương đổi cỡ, không bằng mép: lệch tâm vượt ngưỡng → không phải Đồng Tâm
            double lechDung = doiCao && dung == null && Math.Abs(u1 - u2) > LechDongTamMm ? Math.Abs(u1 - u2) : 0;
            double lechNgang = doiNgang && bang == null && Math.Abs(r1 - r2) > LechDongTamMm ? Math.Abs(r1 - r2) : 0;
            lechTam = Math.Max(lechDung, lechNgang);
            lechTimKhac = false;
            if (!doiNgang && doiCao)
            {
                lechTimKhac = Math.Abs(r1 - r2) >= TrungMm;
                return dung ?? DongTam;
            }
            if (doiNgang && !doiCao)
            {
                lechTimKhac = Math.Abs(u1 - u2) >= TrungMm;
                return bang ?? DongTam;
            }
            if (!doiNgang)
            {
                lechTimKhac = Math.Abs(r1 - r2) >= TrungMm || Math.Abs(u1 - u2) >= TrungMm;
                return DongTam;
            }
            if (bang != null && dung != null) return bang + ", " + dung;
            return bang ?? dung ?? DongTam;
        }

        /// <summary>
        /// Chiều dài cổ tap / cổ tê → J của G1 (quy-dinh: tap chuẩn ~158 → L150; tap vát vẽ ~100–110 → L150; nhiều chỗ L200 theo đầu nối Revit):
        /// &lt; 135 → 150 (ghi chú số vẽ); 135–170 → 150; 185–215 → 200; khác → làm tròn chục + Cần kiểm.
        /// </summary>
        public static double JTap(double coMm, out string ghiChu, out string canKiem)
        {
            ghiChu = null;
            canKiem = null;
            double x = Math.Round(coMm);
            if (x < 135) { ghiChu = "cổ tap vẽ " + x + " mm — ghi L150"; return 150; }
            if (x <= 170) return 150;
            if (x >= 185 && x <= 215) return 200;
            canKiem = "Cổ tap " + x + " mm (không phải 150 / 200) — anh xem";
            return LamTronJ(coMm);
        }
    }
}
