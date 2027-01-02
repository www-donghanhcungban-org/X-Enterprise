#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace XMEP.DoiLevel
{
    /// <summary>Câu kết quả của lệnh Đổi Level. Không dùng API Revit nên kiểm được bằng bài thử.</summary>
    public sealed class KetQuaDoiLevel
    {
        public string Cau { get; private set; }
        /// <summary>Mỗi dòng một ID giữ nguyên kèm lý do. Null khi không có.</summary>
        public string ChiTiet { get; private set; }
        /// <summary>Chỉ đúng khi có đổi và không phần tử nào phải giữ nguyên.</summary>
        public bool TronVen { get; private set; }

        /// <param name="doi">Số phần tử đã đổi.</param>
        /// <param name="dungSan">Số phần tử đã ở tầng đích từ trước.</param>
        /// <param name="giu">ID phần tử giữ nguyên.</param>
        /// <param name="nhatKy">Các dòng nhật ký, dòng "GIỮ id | lý do" cho biết lý do.</param>
        public static KetQuaDoiLevel Lap(int doi, int dungSan, IReadOnlyCollection<long> giu, IEnumerable<string> nhatKy)
        {
            const string dauGiu = "GIỮ ";
            var lyDo = new Dictionary<long, string>();
            foreach (var dong in nhatKy)
            {
                int cach = dong.IndexOf(" | ", StringComparison.Ordinal);
                if (cach < 0 || !dong.StartsWith(dauGiu, StringComparison.Ordinal)) continue;
                // cùng một ID có thể thử nhiều lần, lý do sau cùng là lý do giữ lại
                if (long.TryParse(dong.Substring(dauGiu.Length, cach - dauGiu.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
                    lyDo[id] = dong.Substring(cach + 3);
            }
            var phan = new List<string>();
            if (doi > 0) phan.Add("đổi " + doi);
            if (giu.Count > 0) phan.Add("giữ nguyên " + giu.Count);
            if (dungSan > 0) phan.Add("đã đúng tầng " + dungSan);
            return new KetQuaDoiLevel
            {
                Cau = (doi > 0 ? "Xong" : "Chưa đổi phần tử nào") + (phan.Count > 0 ? " · " + string.Join(", ", phan) : ""),
                ChiTiet = giu.Count == 0 ? null : string.Join("\n", giu.Select(id => id.ToString(CultureInfo.InvariantCulture) + ": " +
                    (lyDo.TryGetValue(id, out var l) ? l : "không giữ được hình học hoặc kết nối khi đổi."))),
                TronVen = doi > 0 && giu.Count == 0
            };
        }
    }
}
