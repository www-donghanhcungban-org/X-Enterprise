using System;
using System.Collections.Generic;
using System.Linq;

namespace XMEP.Revit.Lenh
{
    internal static class ThuTuVungQuetKL
    {
        internal static bool Ghi(Dictionary<long, int> thuTu, IEnumerable<long> cu, IEnumerable<long> hienTai, int luot)
        {
            if (cu != null)
                foreach (var id in cu)
                    if (!thuTu.ContainsKey(id)) thuTu.Add(id, 0);

            bool coMoi = false;
            foreach (var id in hienTai)
            {
                if (thuTu.ContainsKey(id)) continue;
                thuTu.Add(id, luot);
                coMoi = true;
            }
            return coMoi;
        }

        internal static int CuaDong(Dictionary<long, int> thuTu, IEnumerable<long> ids)
            => ids.Select(id => thuTu.TryGetValue(id, out int luot) ? luot : 0).DefaultIfEmpty().Max();

        internal static void ChuyenId(Dictionary<long, int> thuTu, IReadOnlyDictionary<long, long> thay)
        {
            foreach (var cap in thay)
            {
                if (!thuTu.TryGetValue(cap.Key, out int luot) || thuTu.ContainsKey(cap.Value)) continue;
                thuTu.Add(cap.Value, luot);
                thuTu.Remove(cap.Key);
            }
        }
    }
}
