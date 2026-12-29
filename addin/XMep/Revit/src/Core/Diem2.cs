using System;
using System.Globalization;

namespace XMEP.Core.HinhHoc
{
    /// <summary>Điểm / véc-tơ 2D (mặt bằng), đơn vị tuỳ người gọi (Core dùng mm).</summary>
    public readonly struct Diem2 : IEquatable<Diem2>
    {
        public readonly double X;
        public readonly double Y;

        public Diem2(double x, double y) { X = x; Y = y; }

        public static Diem2 operator +(Diem2 a, Diem2 b) => new Diem2(a.X + b.X, a.Y + b.Y);
        public static Diem2 operator -(Diem2 a, Diem2 b) => new Diem2(a.X - b.X, a.Y - b.Y);
        public static Diem2 operator *(Diem2 a, double k) => new Diem2(a.X * k, a.Y * k);
        public static Diem2 operator -(Diem2 a) => new Diem2(-a.X, -a.Y);

        public double Dot(Diem2 b) => X * b.X + Y * b.Y;

        /// <summary>Tích có hướng (thành phần Z của a × b).</summary>
        public double Cross(Diem2 b) => X * b.Y - Y * b.X;

        public double DoDai => Math.Sqrt(X * X + Y * Y);

        /// <summary>Véc-tơ đơn vị; véc-tơ gần 0 trả về (0; 0).</summary>
        public Diem2 DonVi()
        {
            var l = DoDai;
            return l < 1e-12 ? new Diem2(0, 0) : new Diem2(X / l, Y / l);
        }

        /// <summary>Véc-tơ vuông góc (xoay +90°).</summary>
        public Diem2 VuongGoc() => new Diem2(-Y, X);

        public double KhoangCach(Diem2 b) => (this - b).DoDai;

        public bool Equals(Diem2 o) => X.Equals(o.X) && Y.Equals(o.Y);
        public override bool Equals(object obj) => obj is Diem2 d && Equals(d);
        public override int GetHashCode() => unchecked((X.GetHashCode() * 397) ^ Y.GetHashCode());
        public override string ToString() => "(" + X.ToString("0.###", CultureInfo.InvariantCulture) + "; " + Y.ToString("0.###", CultureInfo.InvariantCulture) + ")";
    }

    /// <summary>Đoạn thẳng 2D.</summary>
    public readonly struct Doan2
    {
        public readonly Diem2 A;
        public readonly Diem2 B;

        public Doan2(Diem2 a, Diem2 b) { A = a; B = b; }

        public double DoDai => (B - A).DoDai;

        /// <summary>Điểm trên đoạn gần <paramref name="p"/> nhất; <paramref name="t"/> ∈ [0, 1] là vị trí dọc đoạn.</summary>
        public Diem2 DiemGanNhat(Diem2 p, out double t)
        {
            var ab = B - A;
            var l2 = ab.Dot(ab);
            if (l2 < 1e-18) { t = 0; return A; }   // đoạn suy biến thành điểm
            t = (p - A).Dot(ab) / l2;
            if (t < 0) t = 0; else if (t > 1) t = 1;
            return A + ab * t;
        }

        public double KhoangCach(Diem2 p) => DiemGanNhat(p, out _).KhoangCach(p);

        public HopBao2 HopBao => HopBao2.Tu(A, B);
    }

    /// <summary>Hộp bao trục song song 2D.</summary>
    public readonly struct HopBao2
    {
        public readonly double MinX, MinY, MaxX, MaxY;

        public HopBao2(double minX, double minY, double maxX, double maxY)
        {
            MinX = Math.Min(minX, maxX); MaxX = Math.Max(minX, maxX);
            MinY = Math.Min(minY, maxY); MaxY = Math.Max(minY, maxY);
        }

        public static HopBao2 Tu(Diem2 a, Diem2 b) => new HopBao2(a.X, a.Y, b.X, b.Y);

        public HopBao2 MoRong(double d) => new HopBao2(MinX - d, MinY - d, MaxX + d, MaxY + d);

        public bool Chua(Diem2 p, double dungSai = 0)
            => p.X >= MinX - dungSai && p.X <= MaxX + dungSai && p.Y >= MinY - dungSai && p.Y <= MaxY + dungSai;

        public bool Giao(HopBao2 o) => MinX <= o.MaxX && o.MinX <= MaxX && MinY <= o.MaxY && o.MinY <= MaxY;
    }
}
