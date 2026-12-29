using System;
using System.Collections.Generic;
using System.Linq;

namespace XMEP.Core.HinhHoc
{
    /// <summary>
    /// Đa giác 2D có thể có lỗ (vd đường bao sàn có lỗ mở). Kiểm điểm trong theo luật chẵn–lẻ trên MỌI vòng,
    /// nên điểm nằm trong lỗ được coi là ngoài. Điểm nằm sát cạnh (≤ dung sai) được coi là trong.
    /// </summary>
    public sealed class DaGiac2
    {
        readonly List<Diem2[]> _vong;

        public DaGiac2(IEnumerable<Diem2> vienNgoai, IEnumerable<IEnumerable<Diem2>> lo = null)
        {
            if (vienNgoai == null) throw new ArgumentNullException(nameof(vienNgoai));
            _vong = new List<Diem2[]> { ChuanHoa(vienNgoai) };
            if (lo != null) foreach (var v in lo) _vong.Add(ChuanHoa(v));
            var tat = _vong.SelectMany(v => v).ToList();
            HopBao = new HopBao2(tat.Min(p => p.X), tat.Min(p => p.Y), tat.Max(p => p.X), tat.Max(p => p.Y));
        }

        public HopBao2 HopBao { get; }

        public int SoVong => _vong.Count;

        public bool Chua(Diem2 p, double dungSai = 1e-6)
        {
            if (!HopBao.Chua(p, dungSai)) return false;
            bool trong = false;
            foreach (var v in _vong)
            {
                for (int i = 0, j = v.Length - 1; i < v.Length; j = i++)
                {
                    var a = v[j]; var b = v[i];
                    if (new Doan2(a, b).KhoangCach(p) <= dungSai) return true;   // trên cạnh
                    if ((b.Y > p.Y) != (a.Y > p.Y))
                    {
                        var x = a.X + (p.Y - a.Y) * (b.X - a.X) / (b.Y - a.Y);
                        if (p.X < x) trong = !trong;
                    }
                }
            }
            return trong;
        }

        static Diem2[] ChuanHoa(IEnumerable<Diem2> v)
        {
            var ds = v?.ToList() ?? throw new ArgumentNullException(nameof(v));
            if (ds.Count > 1 && ds[0].KhoangCach(ds[ds.Count - 1]) < 1e-9) ds.RemoveAt(ds.Count - 1);   // vòng khép kín lặp điểm đầu
            if (ds.Count < 3) throw new ArgumentException("Đa giác cần ít nhất 3 đỉnh.", nameof(v));
            return ds.ToArray();
        }
    }
}
