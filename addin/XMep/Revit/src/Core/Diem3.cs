using System;
using System.Globalization;

namespace XMEP.Core.HinhHoc
{
    /// <summary>Điểm / vector 3D (mm hoặc vector đơn vị) cho luật thuần — không phụ thuộc Revit (Revit đổi XYZ feet → Diem3 mm ở ranh giới).</summary>
    public readonly struct Diem3 : IEquatable<Diem3>
    {
        public readonly double X, Y, Z;

        public Diem3(double x, double y, double z) { X = x; Y = y; Z = z; }

        public static readonly Diem3 O = new Diem3(0, 0, 0);
        public static readonly Diem3 TrucZ = new Diem3(0, 0, 1);

        public static Diem3 operator +(Diem3 a, Diem3 b) => new Diem3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Diem3 operator -(Diem3 a, Diem3 b) => new Diem3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Diem3 operator -(Diem3 a) => new Diem3(-a.X, -a.Y, -a.Z);
        public static Diem3 operator *(Diem3 a, double k) => new Diem3(a.X * k, a.Y * k, a.Z * k);
        public static Diem3 operator *(double k, Diem3 a) => new Diem3(a.X * k, a.Y * k, a.Z * k);
        public static Diem3 operator /(Diem3 a, double k) => new Diem3(a.X / k, a.Y / k, a.Z / k);

        public double Dot(Diem3 b) => X * b.X + Y * b.Y + Z * b.Z;
        public Diem3 Cross(Diem3 b) => new Diem3(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);
        public double Dai => Math.Sqrt(X * X + Y * Y + Z * Z);
        public double DaiMatBang => Math.Sqrt(X * X + Y * Y);

        /// <summary>Vector đơn vị; vector 0 trả 0.</summary>
        public Diem3 DonVi()
        {
            double d = Dai;
            return d < 1e-12 ? O : this / d;
        }

        public double Cach(Diem3 b) => (this - b).Dai;

        /// <summary>Phần vuông góc với <paramref name="u"/> (u đơn vị).</summary>
        public Diem3 VuongGoc(Diem3 u) => this - u * Dot(u);

        public bool Equals(Diem3 o) => X.Equals(o.X) && Y.Equals(o.Y) && Z.Equals(o.Z);
        public override bool Equals(object obj) => obj is Diem3 d && Equals(d);
        public override int GetHashCode() => unchecked((X.GetHashCode() * 397 ^ Y.GetHashCode()) * 397 ^ Z.GetHashCode());
        public override string ToString() => string.Format(CultureInfo.InvariantCulture, "({0:0.#}, {1:0.#}, {2:0.#})", X, Y, Z);
    }
}
