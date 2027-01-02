#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

namespace XMEP.DimTuyen
{
    /// <summary>Đối chiếu Dim đã có với chuỗi mốc mới trên cùng đường kích thước. Không dùng API Revit.</summary>
    public static class PhuDoan
    {
        /// <summary>Vị trí mốc đầu khi Dim cũ trùng một đoạn liên tục của chuỗi mới, -1 khi có mốc lạ hoặc bỏ cách mốc.</summary>
        public static int ViTri(IReadOnlyList<string> chuoi, IReadOnlyList<string> cu)
        {
            if (cu.Count < 2 || cu.Count > chuoi.Count) return -1;
            var thuTu = cu.Select(k => IndexOf(chuoi, k)).OrderBy(i => i).ToArray();
            return thuTu[0] >= 0 && thuTu.SequenceEqual(Enumerable.Range(thuTu[0], cu.Count)) ? thuTu[0] : -1;
        }

        /// <summary>Hai khoảng trên cùng đường chồng nhau dài hơn sai số (chung một mốc không tính là chồng).</summary>
        public static bool Chong(double a0, double a1, double b0, double b1, double saiSo)
            => Math.Min(Math.Max(a0, a1), Math.Max(b0, b1)) - Math.Max(Math.Min(a0, a1), Math.Min(b0, b1)) > saiSo;

        /// <summary>Các đoạn chưa có Dim: mốc đầu và số khoảng đo liên tiếp.</summary>
        public static IEnumerable<(int Dau, int SoKhoang)> Trong(IReadOnlyList<bool> daCo)
        {
            for (int i = 0; i < daCo.Count;)
            {
                if (daCo[i]) { i++; continue; }
                int dau = i;
                while (i < daCo.Count && !daCo[i]) i++;
                yield return (dau, i - dau);
            }
        }

        static int IndexOf(IReadOnlyList<string> ds, string s)
        {
            for (int i = 0; i < ds.Count; i++) if (ds[i] == s) return i;
            return -1;
        }
    }
}
