#nullable disable
using System.Collections.Generic;

namespace XEnterprise.Mep.AutoCAD.Core
{
    /// <summary>Một vùng có diện tích trong vùng chọn: hatch hoặc đường kín.</summary>
    public sealed class VungKin<T>
    {
        public T Ma;
        public string Layer;
        public string Loai;
        /// <summary>Null khi AutoCAD không tính được.</summary>
        public double? DienTich;
        /// <summary>Đường bao (kể cả biên đảo) của hatch liên kết; null với đường kín và hatch không liên kết.</summary>
        public IReadOnlyCollection<T> DuongBao;
    }

    /// <summary>Chọn vùng được cộng diện tích. Không dùng API AutoCAD.</summary>
    public static class CongVung
    {
        /// <summary>
        /// Bỏ đường bao của hatch liên kết cùng vùng chọn: diện tích đã nằm trong hatch, có trừ lỗ. Hatch không tính được vẫn giữ đường bao
        /// ngoài phép cộng (cộng biên đảo sẽ sai), nên nơi gọi phải báo <paramref name="soHong"/>.
        /// </summary>
        public static List<VungKin<T>> Loc<T>(IReadOnlyCollection<VungKin<T>> vung, out int soDuongBao, out int soHong)
        {
            soDuongBao = 0;
            soHong = 0;
            var duongBao = new HashSet<T>();
            foreach (var v in vung)
                if (v.DuongBao != null) duongBao.UnionWith(v.DuongBao);
            var res = new List<VungKin<T>>();
            foreach (var v in vung)
            {
                if (duongBao.Contains(v.Ma)) soDuongBao++;
                else if (!v.DienTich.HasValue) soHong++;
                else res.Add(v);
            }
            return res;
        }
    }
}
