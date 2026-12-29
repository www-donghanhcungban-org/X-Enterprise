using System;

namespace XMEP.Core
{
    /// <summary>Đổi đơn vị + làm tròn. Revit lưu chiều dài bằng feet; mọi luật trong Core dùng mm.</summary>
    public static class DonVi
    {
        public const double MmMoiFt = 304.8;

        public static double MmSangFt(double mm) => mm / MmMoiFt;

        public static double FtSangMm(double ft) => ft * MmMoiFt;

        /// <summary>Làm tròn tới bội số gần nhất của <paramref name="buoc"/> (vd 5 mm); đúng nửa thì làm tròn ra xa 0.</summary>
        public static double LamTron(double giaTri, double buoc)
        {
            if (!(buoc > 0)) throw new ArgumentOutOfRangeException(nameof(buoc), "Bước làm tròn phải > 0.");
            return Math.Round(giaTri / buoc, MidpointRounding.AwayFromZero) * buoc;
        }

        /// <summary>Hai giá trị bằng nhau trong dung sai.</summary>
        public static bool Gan(double a, double b, double dungSai) => Math.Abs(a - b) <= dungSai;
    }
}
