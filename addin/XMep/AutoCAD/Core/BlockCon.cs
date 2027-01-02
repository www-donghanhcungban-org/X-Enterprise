#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

namespace XEnterprise.Mep.AutoCAD.Core
{
    /// <summary>Kiểm block con trước khi chép định nghĩa block từ file khác. Không dùng API AutoCAD.</summary>
    public static class BlockCon
    {
        /// <summary>
        /// Tên block con đã có trong bản vẽ. Chép kiểu Ignore giữ định nghĩa của bản vẽ, nên block nhập vào sẽ mang hình khác file thư viện.
        /// Block ẩn danh (*U, *D…) được AutoCAD đặt số mới nên không tính.
        /// </summary>
        public static List<string> TrungTen(IEnumerable<string> blockCon, Func<string, bool> daCo)
            => blockCon.Where(n => !n.StartsWith("*", StringComparison.Ordinal) && daCo(n))
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
