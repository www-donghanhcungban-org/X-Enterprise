#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

namespace XEnterprise.Mep.AutoCAD.Core
{
    /// <summary>Kiểm block con trước khi chép định nghĩa block từ file khác. Không dùng API AutoCAD.</summary>
    public static class BlockCon
    {
        /// <summary>Đứng đầu dòng mô tả có phần không đọc hết được (hatch, block động…).</summary>
        public const string KhongRo = "?";

        /// <summary>
        /// So mô tả hai định nghĩa block: true = giống hệt, false = chắc chắn khác, null = phần đọc được giống nhau nhưng còn phần không đọc hết.
        /// </summary>
        public static bool? Giong(IReadOnlyList<string> a, IReadOnlyList<string> b)
        {
            string Bo(string s) => s.StartsWith(KhongRo, StringComparison.Ordinal) ? s.Substring(KhongRo.Length) : s;
            if (!a.Select(Bo).SequenceEqual(b.Select(Bo), StringComparer.Ordinal)) return false;
            return a.Concat(b).Any(s => s.StartsWith(KhongRo, StringComparison.Ordinal)) ? (bool?)null : true;
        }

        /// <summary>
        /// Tên block con đã có trong bản vẽ. Chép kiểu Ignore giữ định nghĩa của bản vẽ, nên block nhập vào mang hình khác file thư viện khi hai định nghĩa khác nhau.
        /// Block ẩn danh (*U, *D…) được AutoCAD đặt số mới nên không tính.
        /// </summary>
        public static List<string> TrungTen(IEnumerable<string> blockCon, Func<string, bool> daCo)
            => blockCon.Where(n => !n.StartsWith("*", StringComparison.Ordinal) && daCo(n))
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
