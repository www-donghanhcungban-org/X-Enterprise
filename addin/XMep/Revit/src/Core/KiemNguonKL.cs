using System;
using System.Collections.Generic;

namespace XMEP.Core.KhoiLuong
{
    /// <summary>Đối soát nguồn Revit của từng dòng trước khi đưa lên bảng khối lượng.</summary>
    public static class KiemNguonKL
    {
        public static void KiemTra(ISet<long> nguonHopLe, IEnumerable<IReadOnlyList<long>> cacDong)
        {
            int dong = 0;
            foreach (var ids in cacDong)
            {
                dong++;
                if (ids == null || ids.Count == 0)
                    throw new InvalidOperationException($"Dòng KL {dong} thiếu ID nguồn Revit.");
                foreach (long id in ids)
                    if (!nguonHopLe.Contains(id))
                        throw new InvalidOperationException($"Dòng KL {dong} có phần tử Revit {id} ngoài phạm vi bốc.");
            }
        }
    }
}
