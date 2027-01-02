#nullable disable
using System.Collections.Generic;
using System.Linq;

namespace XMEP.Core.KhoiLuong
{
    /// <summary>Dòng KL ống theo khoá loại khỏi bảng. Dòng nối (đầu nong, măng sông…) không quyết định ống đã bị loại hay chưa.</summary>
    public sealed class DongOngBo<K>
    {
        public K Khoa;
        public IReadOnlyList<long> Ids;
        public bool LaNoi;
    }

    /// <summary>
    /// Giữ lựa chọn "loại khỏi KL" khi cùng một ống đổi cách chia dòng: tích / bỏ tích "Chia ống", đổi chiều dài đoạn, ống đổi chiều dài.
    /// Khoá dòng đổi theo cách chia, nên không chuyển khoá thì ống đã loại quay lại bảng. Không dùng API Revit.
    /// </summary>
    public static class GiuDongBo
    {
        /// <summary>
        /// Chuyển khoá trong <paramref name="daBo"/> từ bảng cũ sang bảng mới. Ống bị loại hết mọi đoạn thì loại hết ở bảng mới, kể cả mối nối của nó.
        /// Ống chỉ bị loại một phần thì giữ khoá cũ (chia lại như trước là loại lại) và được tính cả ống ở bảng mới.
        /// </summary>
        /// <returns>Số ống chỉ bị loại một phần nên đang được tính lại cả ống.</returns>
        public static int Chuyen<K>(IReadOnlyList<DongOngBo<K>> cu, IReadOnlyList<DongOngBo<K>> moi, ISet<K> daBo)
        {
            if (daBo.Count == 0) return 0;
            var moiTheoOng = MotOng(moi);
            var khoaCu = new HashSet<K>(cu.Select(r => r.Khoa));
            var khoaMoi = new HashSet<K>(moi.Select(r => r.Khoa));
            var loaiHet = new HashSet<long>();
            var boThem = new List<K>();
            var boKhoa = new List<K>();
            int motPhan = 0;
            foreach (var ong in MotOng(cu))
            {
                var doan = ong.Value.Where(r => !r.LaNoi).ToList();
                if (doan.Count == 0) doan = ong.Value;
                int soBo = doan.Count(r => daBo.Contains(r.Khoa));
                if (soBo == doan.Count) loaiHet.Add(ong.Key);
                if (!moiTheoOng.TryGetValue(ong.Key, out var dongMoi) ||
                    new HashSet<K>(ong.Value.Select(r => r.Khoa)).SetEquals(dongMoi.Select(r => r.Khoa))) continue;
                if (soBo == doan.Count)
                {
                    boKhoa.AddRange(ong.Value.Select(r => r.Khoa));
                    boThem.AddRange(dongMoi.Select(r => r.Khoa));
                }
                else if (soBo > 0 && !dongMoi.Any(r => daBo.Contains(r.Khoa))) motPhan++;
            }
            // mối nối giữa hai ống chỉ có ở bảng chia: theo hai ống khi cả hai đã bị loại
            bool NoiCuaOngLoai(DongOngBo<K> r) => r.Ids.Count > 1 && r.Ids.All(loaiHet.Contains);
            boKhoa.AddRange(cu.Where(r => NoiCuaOngLoai(r) && !khoaMoi.Contains(r.Khoa)).Select(r => r.Khoa));
            boThem.AddRange(moi.Where(r => NoiCuaOngLoai(r) && !khoaCu.Contains(r.Khoa)).Select(r => r.Khoa));
            daBo.ExceptWith(boKhoa);
            daBo.UnionWith(boThem);
            return motPhan;
        }

        static Dictionary<long, List<DongOngBo<K>>> MotOng<K>(IEnumerable<DongOngBo<K>> dong)
            => dong.Where(r => r.Ids != null && r.Ids.Count == 1).GroupBy(r => r.Ids[0]).ToDictionary(g => g.Key, g => g.ToList());
    }
}
