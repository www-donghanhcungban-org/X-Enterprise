#nullable disable
using System;
using System.Globalization;

namespace XEnterprise.Mep.AutoCAD.Core
{
    /// <summary>
    /// Dấu "đang tạo menu" của từng phiên AutoCAD (tệp menu.dangtao.&lt;pid&gt;). Dấu còn lại mà phiên ghi nó đã chết nghĩa là lần tạo đó bị dừng ngang.
    /// Phiên khác còn sống đang tạo menu thì không tính. Không dùng API AutoCAD.
    /// </summary>
    public static class DauTaoMenu
    {
        public const string TienTo = "menu.dangtao";

        public static string TenTep(int pid) => TienTo + "." + pid.ToString(CultureInfo.InvariantCulture);

        public static string NoiDung(int pid, DateTime batDauUtc)
            => pid.ToString(CultureInfo.InvariantCulture) + "|" + batDauUtc.Ticks.ToString(CultureInfo.InvariantCulture);

        /// <param name="batDauUtc">Giờ khởi động của tiến trình đang sống có pid đó; null = không còn sống.</param>
        public static bool BiDungNgang(string noiDung, Func<int, DateTime?> batDauUtc)
        {
            var p = (noiDung ?? "").Trim().Split('|');
            int pid;
            long luc;
            // dấu bản cũ chỉ ghi giờ, không biết của phiên nào: giữ cách hiểu cũ
            if (p.Length != 2 || !int.TryParse(p[0], NumberStyles.None, CultureInfo.InvariantCulture, out pid)
                || !long.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out luc)) return true;
            var song = batDauUtc(pid);
            return song == null || song.Value.Ticks != luc; // pid đã cấp lại cho tiến trình khác
        }
    }
}
