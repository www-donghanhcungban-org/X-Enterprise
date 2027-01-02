#nullable disable
using System;

namespace XMEP.Core.Luat
{
    /// <summary>Đối chiếu tim hai đoạn ống thẳng theo mm. Không dùng API Revit.</summary>
    public static class TimOngTrung
    {
        /// <summary>Sai số vuông góc tim, bằng mức bắt điểm khi dựng từ CAD.</summary>
        public const double SaiSoMm = 2;
        /// <summary>Chồng ngắn hơn mức này là hai đoạn nối đuôi nhau.</summary>
        public const double ChongToiThieuMm = 10;

        /// <summary>
        /// Chiều dài chồng dọc tim (mm), 0 nếu hai tim không trùng. Điểm là (x, y, z) mm.
        /// Đoạn nằm ngang hoặc dốc so trên mặt bằng, chênh cao độ ở hai đầu đoạn chồng ≤ <paramref name="lechCaoMm"/>. Hai đoạn đứng so dọc Z.
        /// </summary>
        public static double Chong((double X, double Y, double Z) a0, (double X, double Y, double Z) a1,
            (double X, double Y, double Z) b0, (double X, double Y, double Z) b1, double lechCaoMm = SaiSoMm)
        {
            double dx = a1.X - a0.X, dy = a1.Y - a0.Y, la = Math.Sqrt(dx * dx + dy * dy);
            double lb = Math.Sqrt((b1.X - b0.X) * (b1.X - b0.X) + (b1.Y - b0.Y) * (b1.Y - b0.Y));
            double lo, hi;
            if (la <= SaiSoMm || lb <= SaiSoMm)
            {
                if (la > SaiSoMm || lb > SaiSoMm || Xa(a0, b0) > SaiSoMm || Xa(a0, b1) > SaiSoMm) return 0;
                lo = Math.Max(Math.Min(a0.Z, a1.Z), Math.Min(b0.Z, b1.Z));
                hi = Math.Min(Math.Max(a0.Z, a1.Z), Math.Max(b0.Z, b1.Z));
                return hi - lo > ChongToiThieuMm ? hi - lo : 0;
            }
            double ux = dx / la, uy = dy / la;
            double Lech((double X, double Y, double Z) p) => Math.Abs((p.X - a0.X) * uy - (p.Y - a0.Y) * ux);
            double Doc((double X, double Y, double Z) p) => (p.X - a0.X) * ux + (p.Y - a0.Y) * uy;
            if (Lech(b0) > SaiSoMm || Lech(b1) > SaiSoMm) return 0;
            double t0 = Doc(b0), t1 = Doc(b1);
            lo = Math.Max(0, Math.Min(t0, t1));
            hi = Math.Min(la, Math.Max(t0, t1));
            if (hi - lo <= ChongToiThieuMm) return 0;
            double LechCao(double t) => Math.Abs(a0.Z + (a1.Z - a0.Z) * t / la - b0.Z - (b1.Z - b0.Z) * (t - t0) / (t1 - t0));
            return LechCao(lo) <= lechCaoMm && LechCao(hi) <= lechCaoMm ? hi - lo : 0;
        }

        static double Xa((double X, double Y, double Z) p, (double X, double Y, double Z) q)
            => Math.Sqrt((p.X - q.X) * (p.X - q.X) + (p.Y - q.Y) * (p.Y - q.Y));

        static double Dai((double X, double Y, double Z) p, (double X, double Y, double Z) q)
        {
            double ngang = Xa(p, q);
            return ngang > SaiSoMm ? ngang : Math.Abs(p.Z - q.Z);
        }

        /// <summary>
        /// Ống đã dựng còn nằm trên tim a0–a1. Cho phép thu đầu vì phụ kiện, không cho dời ngang, đổi cao độ hay trượt dọc quá nửa ống.
        /// </summary>
        public static bool ConTrenTim((double X, double Y, double Z) a0, (double X, double Y, double Z) a1,
            (double X, double Y, double Z) b0, (double X, double Y, double Z) b1)
            => Chong(a0, a1, b0, b1) >= Math.Min(Dai(a0, a1), Dai(b0, b1)) / 2;
    }
}
