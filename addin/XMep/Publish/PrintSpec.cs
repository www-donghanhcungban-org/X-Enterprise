using System;

internal static class PrintSpec
{
    internal static readonly string[] Names = { "A3", "A4", "A2", "A1", "A0", "Theo mẫu" };
    internal const string Native = "Theo mẫu";
    internal static (int width, int height) Size(string name)
    {
        switch (name)
        {
            case "A4": return (297,210);
            case "A3": return (420,297);
            case "A2": return (594,420);
            case "A1": return (841,594);
            case "A0": return (1189,841);
            default: throw new InvalidOperationException("Khổ in không hợp lệ.");
        }
    }
    internal static bool Matches(string name, double width, double height)
    {
        var size = Size(name);
        return Math.Abs(Math.Max(width,height)-size.width) <= 1 &&
               Math.Abs(Math.Min(width,height)-size.height) <= 1;
    }
}
