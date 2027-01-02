#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace XEnterprise.Mep.AutoCAD.Core
{
    /// <summary>Đỉnh của đường trong hệ WCS. Z của polyline là cao độ thật của đỉnh.</summary>
    public readonly struct Dinh
    {
        public Dinh(double x, double y, double z) { X = x; Y = y; Z = z; }
        public double X { get; }
        public double Y { get; }
        public double Z { get; }
    }

    /// <summary>So Line/LWPolyline cho lệnh kiểm trùng. Không dùng API AutoCAD nên kiểm được bằng bài thử.</summary>
    public static class TrungDuong
    {
        const double SaiSoBulge = 1e-4;

        /// <summary>
        /// Chuỗi so sánh của XData gắn trên đường. Bỏ handle (1005) vì mỗi bản gắn nhãn riêng. Hai đường trùng hình mà chuỗi khác nhau
        /// (hệ, DN, độ dốc, đoạn hở) là hai đối tượng khác nhau.
        /// </summary>
        public static string DuLieu(IEnumerable<KeyValuePair<int, object>> xdata)
        {
            var sb = new StringBuilder();
            foreach (var kv in xdata)
            {
                if (kv.Key == 1005) continue;
                sb.Append(kv.Key).Append('=')
                    .Append(kv.Value is double d ? d.ToString("G9", CultureInfo.InvariantCulture) : Convert.ToString(kv.Value, CultureInfo.InvariantCulture))
                    .Append('\u0001');
            }
            return sb.ToString();
        }

        static bool Gan(Dinh a, Dinh b, double tol) => Dai(a, b) <= tol && Math.Abs(a.Z - b.Z) <= tol;

        /// <summary>Cùng đỉnh (trong dung sai, cả cao độ) theo thứ tự xuôi hoặc ngược; đường kín so cả điểm bắt đầu khác.</summary>
        public static bool Trung(Dinh[] av, double[] ab, bool aKin, Dinh[] bv, double[] bb, bool bKin, double tol)
        {
            int n = av.Length;
            if (n != bv.Length || aKin != bKin) return false;
            if (!aKin)
            {
                bool f = true;
                for (int i = 0; i < n && f; i++)
                    if (!Gan(av[i], bv[i], tol) || (i < n - 1 && Math.Abs(ab[i] - bb[i]) > SaiSoBulge)) f = false;
                if (f) return true;
                for (int i = 0; i < n; i++)
                    if (!Gan(av[i], bv[n - 1 - i], tol) || (i < n - 1 && Math.Abs(ab[i] + bb[n - 2 - i]) > SaiSoBulge)) return false;
                return true;
            }
            for (int k = 0; k < n; k++)
            {
                if (!Gan(av[0], bv[k], tol)) continue;
                bool f = true;
                for (int i = 0; i < n && f; i++)
                {
                    int j = (k + i) % n;
                    if (!Gan(av[i], bv[j], tol) || Math.Abs(ab[i] - bb[j]) > SaiSoBulge) f = false;
                }
                if (f) return true;
                f = true;
                for (int i = 0; i < n && f; i++)
                {
                    int j = (k - i + n) % n, jb = (k - i - 1 + 2 * n) % n;
                    if (!Gan(av[i], bv[j], tol) || Math.Abs(ab[i] + bb[jb]) > SaiSoBulge) f = false;
                }
                if (f) return true;
            }
            return false;
        }

        /// <summary>
        /// Hai Line thẳng hàng trên mặt bằng chồng nhau dài hơn dung sai và cùng cao độ trên cả đoạn chồng.
        /// <paramref name="tu"/>, <paramref name="den"/> tính từ <paramref name="a0"/> dọc theo mặt bằng của Line thứ nhất.
        /// </summary>
        public static bool ChongDoan(Dinh a0, Dinh a1, Dinh b0, Dinh b1, double tol, out double tu, out double den)
        {
            tu = den = 0;
            double la = Dai(a0, a1), lb = Dai(b0, b1);
            if (la <= tol || lb <= tol) return false;
            double ux = (a1.X - a0.X) / la, uy = (a1.Y - a0.Y) / la, vx = (b1.X - b0.X) / lb, vy = (b1.Y - b0.Y) / lb;
            // 4 đầu mút đều nằm trên đường thẳng kia trong dung sai
            if (Lech(b0, a0, ux, uy) > tol || Lech(b1, a0, ux, uy) > tol || Lech(a0, b0, vx, vy) > tol || Lech(a1, b0, vx, vy) > tol) return false;
            double t0 = (b0.X - a0.X) * ux + (b0.Y - a0.Y) * uy, t1 = (b1.X - a0.X) * ux + (b1.Y - a0.Y) * uy;
            tu = Math.Max(0, Math.Min(t0, t1));
            den = Math.Min(la, Math.Max(t0, t1));
            if (den - tu <= tol) return false;
            double A(double t) => a0.Z + (a1.Z - a0.Z) * t / la;
            double B(double t) => b0.Z + (b1.Z - b0.Z) * (t - t0) / (t1 - t0);
            return Math.Abs(A(tu) - B(tu)) <= tol && Math.Abs(A(den) - B(den)) <= tol;
        }

        static double Dai(Dinh p, Dinh q) => Math.Sqrt((q.X - p.X) * (q.X - p.X) + (q.Y - p.Y) * (q.Y - p.Y));

        static double Lech(Dinh p, Dinh goc, double ux, double uy) => Math.Abs((p.X - goc.X) * uy - (p.Y - goc.Y) * ux);
    }
}
