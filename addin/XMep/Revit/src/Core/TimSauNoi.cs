#nullable disable
using System;

namespace XMEP.Core.Luat
{
    /// <summary>
    /// Ống còn giữ tim CAD sau khi Revit đặt cút, tê, côn hay không. Phụ kiện chiếm chỗ nên Revit thu đầu ống dọc theo tim, đó là đúng;
    /// lệch ngang, kéo dài quá nút hoặc dịch đầu kia là sai. Điểm là (x, y, z) mm. Không dùng API Revit.
    /// </summary>
    public static class TimSauNoi
    {
        public const double SaiSoMm = 0.2;

        /// <param name="nut">Nút CAD, nơi các tim gặp nhau.</param>
        /// <param name="xaTruoc">Đầu kia của ống NGAY TRƯỚC khi nối. Đầu đó có thể đã bị phụ kiện trước thu lại nên không so với điểm CAD.</param>
        public static bool Giu((double X, double Y, double Z) nut, (double X, double Y, double Z) xaTruoc,
            (double X, double Y, double Z) ganSau, (double X, double Y, double Z) xaSau)
        {
            double dai = Cach(nut, xaTruoc);
            if (dai <= SaiSoMm || Cach(xaSau, xaTruoc) > SaiSoMm) return false;
            double ux = (xaTruoc.X - nut.X) / dai, uy = (xaTruoc.Y - nut.Y) / dai, uz = (xaTruoc.Z - nut.Z) / dai;
            double t = (ganSau.X - nut.X) * ux + (ganSau.Y - nut.Y) * uy + (ganSau.Z - nut.Z) * uz;
            return t >= -SaiSoMm && t < dai && Cach(ganSau, (nut.X + ux * t, nut.Y + uy * t, nut.Z + uz * t)) <= SaiSoMm;
        }

        /// <summary>Tim (kéo dài) của ống kia đi qua nút và không cùng phương với ống này: nút là giao của hai tim, phụ kiện giữa chúng là cút hoặc tê tại nút.</summary>
        public static bool GiaoTaiNut((double X, double Y, double Z) nut, (double X, double Y, double Z) a0, (double X, double Y, double Z) a1,
            (double X, double Y, double Z) b0, (double X, double Y, double Z) b1)
        {
            double da = Cach(a0, a1), db = Cach(b0, b1);
            if (da <= SaiSoMm || db <= SaiSoMm) return false;
            (double X, double Y, double Z) a = ((a1.X - a0.X) / da, (a1.Y - a0.Y) / da, (a1.Z - a0.Z) / da),
                b = ((b1.X - b0.X) / db, (b1.Y - b0.Y) / db, (b1.Z - b0.Z) / db);
            return Math.Abs(a.X * b.X + a.Y * b.Y + a.Z * b.Z) < 0.9999 && LechTim(nut, a0, a) <= SaiSoMm && LechTim(nut, b0, b) <= SaiSoMm;
        }

        static double LechTim((double X, double Y, double Z) p, (double X, double Y, double Z) goc, (double X, double Y, double Z) u)
        {
            double t = (p.X - goc.X) * u.X + (p.Y - goc.Y) * u.Y + (p.Z - goc.Z) * u.Z;
            return Cach(p, (goc.X + u.X * t, goc.Y + u.Y * t, goc.Z + u.Z * t));
        }

        static double Cach((double X, double Y, double Z) p, (double X, double Y, double Z) q)
            => Math.Sqrt((p.X - q.X) * (p.X - q.X) + (p.Y - q.Y) * (p.Y - q.Y) + (p.Z - q.Z) * (p.Z - q.Z));
    }
}
