#nullable disable
using System;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace XEnterprise.Mep.AutoCAD.Core
{
    /// <summary>
    /// Bộ tìm chuỗi của XE_THAYCHU. Mã AutoCAD (%%c, %%d, %%p, %%u, %%nnn, \U+XXXX…) là một khối: chỗ khớp cắt ngang mã thì bỏ qua,
    /// tìm "c" không biến %%c thành mã khác. Ø ° ± khớp cả ký tự lẫn mã, nhất quán với XE_XUATTEXT và XE_CONGSO. Không dùng API AutoCAD.
    /// </summary>
    public sealed class TimThay
    {
        const RegexOptions Chung = RegexOptions.CultureInvariant;
        static readonly Regex Ma = new Regex(@"\G(?:%%(?:\d{3}|[cdpuok%])|\\U\+[0-9a-f]{4})", Chung | RegexOptions.IgnoreCase);

        readonly Regex _rx;

        public TimThay(string tim, bool phanBietHoa)
        {
            var sb = new StringBuilder("\\G(?:");
            for (int i = 0; i < tim.Length;)
            {
                int dai = DaiKhoi(tim, i);
                var khoi = tim.Substring(i, dai);
                sb.Append(MauKyHieu(khoi) ?? (dai > 1 ? "(?i:" + Regex.Escape(khoi) + ")" : khoi == "%" ? "(?:%%%|%)" : Regex.Escape(khoi)));
                i += dai;
            }
            _rx = new Regex(sb.Append(')').ToString(), Chung | (phanBietHoa ? RegexOptions.None : RegexOptions.IgnoreCase));
        }

        /// <summary>Độ dài khối tại vị trí <paramref name="i"/>: cả mã AutoCAD, hoặc 1 ký tự.</summary>
        static int DaiKhoi(string s, int i)
        {
            if (s[i] != '%' && s[i] != '\\') return 1;
            var m = Ma.Match(s, i);
            return m.Success ? m.Length : 1;
        }

        /// <summary>Ø ° ± viết bằng ký tự hoặc mã: khớp mọi cách viết. Khối khác trả null.</summary>
        static string MauKyHieu(string khoi)
        {
            switch (khoi.ToLower(CultureInfo.InvariantCulture))
            {
                case "ø":
                case "∅":
                case "⌀":
                case "%%c":
                case "%%216":
                    return @"(?:[Øø∅⌀]|(?i:%%c|%%216|\\U\+(?:00D8|00F8|2205|2300)))";
                case "°":
                case "%%d":
                case "%%176":
                    return @"(?:°|(?i:%%d|%%176|\\U\+00B0))";
                case "±":
                case "%%p":
                case "%%177":
                    return @"(?:±|(?i:%%p|%%177|\\U\+00B1))";
            }
            return null;
        }

        public string Thay(string s, string moi, out int so)
        {
            so = 0;
            if (string.IsNullOrEmpty(s)) return s ?? "";
            var sb = new StringBuilder(s.Length + 16);
            for (int i = 0; i < s.Length;)
            {
                var m = _rx.Match(s, i);
                if (m.Success && m.Length > 0 && TronKhoi(s, i, i + m.Length))
                {
                    sb.Append(moi);
                    so++;
                    i += m.Length;
                    continue;
                }
                int dai = DaiKhoi(s, i);
                sb.Append(s, i, dai);
                i += dai;
            }
            return sb.ToString();
        }

        /// <summary>Chỗ khớp kết thúc đúng ranh giới khối, không cắt ngang một mã.</summary>
        static bool TronKhoi(string s, int dau, int cuoi)
        {
            while (dau < cuoi) dau += DaiKhoi(s, dau);
            return dau == cuoi;
        }

        public int Dem(string s)
        {
            int so;
            Thay(s, "", out so);
            return so;
        }
    }
}
