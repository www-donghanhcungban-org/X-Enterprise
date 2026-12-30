using System.Globalization;

namespace XMEP.BoLenh
{
    internal sealed class TrapSettings
    {
        internal static readonly TrapSettings Default = new TrapSettings(150, 150);
        internal double Inlet { get; }
        internal double Bridge { get; }

        private TrapSettings(double inlet, double bridge)
        {
            Inlet = inlet;
            Bridge = bridge;
        }

        // Condense chỉnh riêng đường kính, độ dốc và cao độ theo từng ống chờ.
        internal double[] Sizes() => new[] { 27, Inlet, 200, Bridge, 200, 1 };

        internal static bool TryRead(string inlet, string bridge, out TrapSettings result)
        {
            result = Default;
            if (!Millimetres(inlet, out var a) || !Millimetres(bridge, out var c)) return false;
            result = new TrapSettings(a, c);
            return true;
        }

        private static bool Millimetres(string text, out double value) =>
            double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out value) && value >= 4 && value <= 10000;
    }
}
