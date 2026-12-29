using System;
using System.Collections.Generic;

namespace XMEP.Core.HinhHoc
{
    /// <summary>Kết quả tìm mặt gần nhất trong <see cref="LuoiDoan{T}"/>.</summary>
    public struct KetQuaGanNhat<T>
    {
        public Doan2 Doan;
        public T GiaTri;
        /// <summary>Điểm gần nhất trên đường tim.</summary>
        public Diem2 DiemTrenTim;
        /// <summary>Khoảng cách tới MẶT (= tới tim − đệm, vd tường: tim − dày/2).</summary>
        public double KhoangCachMat;
        /// <summary>Véc-tơ đơn vị từ điểm hỏi tới đường tim (hướng "nhìn" vào tường).</summary>
        public Diem2 Huong;
    }

    /// <summary>
    /// Chỉ mục lưới 2D cho các đoạn có bề dày (tường, dầm theo mặt bằng). Dựng một lần, hỏi nhiều lần:
    /// thay cho việc bắn 16 tia ReferenceIntersector mỗi ống của XMep v1 (~8,5 s) bằng phép tính hình học (mili-giây).
    /// Không an toàn đa luồng (dùng trên luồng Revit).
    /// </summary>
    public sealed class LuoiDoan<T>
    {
        struct PhanTu { public Doan2 Doan; public T GiaTri; public double Dem; public int Dau; }

        readonly double _o;
        readonly Dictionary<long, List<int>> _bang = new Dictionary<long, List<int>>();
        readonly List<PhanTu> _ds = new List<PhanTu>();
        int _lanHoi;

        /// <param name="kichThuocO">Cạnh ô lưới (cùng đơn vị toạ độ). Nên ≈ khoảng tìm thường dùng (vd 2000 mm).</param>
        public LuoiDoan(double kichThuocO)
        {
            if (!(kichThuocO > 0)) throw new ArgumentOutOfRangeException(nameof(kichThuocO), "Ô lưới phải > 0.");
            _o = kichThuocO;
        }

        public int SoDoan => _ds.Count;

        /// <param name="dem">Phần dày hai bên tim (vd nửa bề dày tường); khoảng cách tới mặt = tới tim − dem.</param>
        public void Them(Doan2 doan, T giaTri, double dem = 0)
        {
            if (dem < 0 || double.IsNaN(dem) || double.IsInfinity(dem)) throw new ArgumentOutOfRangeException(nameof(dem));
            int chiSo = _ds.Count;
            _ds.Add(new PhanTu { Doan = doan, GiaTri = giaTri, Dem = dem, Dau = 0 });
            // Lấy mẫu dọc tim với bước ≤ nửa ô; mỗi mẫu phủ các ô trong [x ± nua, y ± nua] với nua = dem + bước/2.
            // Vì sao cộng bước/2: mọi điểm của dải dày (cách tim ≤ dem) cách một mẫu không quá dem + bước/2 (bước đo dọc tim; L∞ ≤ L2),
            // nên MỌI ô dải dày chạm tới đều được ghi. Trước đây chỉ phủ ±dem: đoạn xiên cắt GÓC một ô trên quãng ngắn hơn bước − 2·dem
            // thì ô đó không được ghi → hỏi bán kính nhỏ quanh đó trả "không có tường" dù mặt tường chỉ cách 183 mm (rà soát 21/11).
            var ab = doan.B - doan.A;
            double dai = ab.DoDai;
            int n = Math.Max(1, (int)Math.Ceiling(dai / (_o * 0.5)));
            double nua = dem + dai / n * 0.5;
            var daCo = new HashSet<long>();
            for (int k = 0; k <= n; k++)
            {
                var p = doan.A + ab * ((double)k / n);
                int x0 = O(p.X - nua), x1 = O(p.X + nua), y0 = O(p.Y - nua), y1 = O(p.Y + nua);
                for (int ix = x0; ix <= x1; ix++)
                    for (int iy = y0; iy <= y1; iy++)
                    {
                        var key = Khoa(ix, iy);
                        if (!daCo.Add(key)) continue;
                        if (!_bang.TryGetValue(key, out var ds)) _bang[key] = ds = new List<int>();
                        ds.Add(chiSo);
                    }
            }
        }

        /// <summary>Các đoạn có thể nằm trong bán kính <paramref name="r"/> quanh p (đã bỏ trùng; cần lọc lại bằng khoảng cách).</summary>
        public IEnumerable<KeyValuePair<Doan2, T>> UngVien(Diem2 p, double r)
        {
            foreach (var i in ChiSoUngVien(p, r)) yield return new KeyValuePair<Doan2, T>(_ds[i].Doan, _ds[i].GiaTri);
        }

        /// <summary>
        /// Mặt gần nhất có rMin &lt; khoảng cách ≤ rMax và thoả <paramref name="loc"/> (vd khoảng cao độ chứa điểm).
        /// Trả false khi không có.
        /// </summary>
        public bool TimGanNhat(Diem2 p, double rMin, double rMax, Func<T, bool> loc, out KetQuaGanNhat<T> kq)
        {
            kq = default;
            bool co = false;
            double tot = double.MaxValue;
            foreach (var i in ChiSoUngVien(p, rMax))
            {
                var pt = _ds[i];
                if (loc != null && !loc(pt.GiaTri)) continue;
                var q = pt.Doan.DiemGanNhat(p, out _);
                var kcTim = q.KhoangCach(p);
                var kc = kcTim - pt.Dem;
                if (kc <= rMin || kc > rMax || kc >= tot) continue;
                tot = kc;
                co = true;
                var huong = kcTim > 1e-9 ? (q - p).DonVi() : (pt.Doan.B - pt.Doan.A).VuongGoc().DonVi();
                kq = new KetQuaGanNhat<T> { Doan = pt.Doan, GiaTri = pt.GiaTri, DiemTrenTim = q, KhoangCachMat = kc, Huong = huong };
            }
            return co;
        }

        List<int> ChiSoUngVien(Diem2 p, double r)
        {
            _lanHoi++;
            if (_lanHoi == int.MaxValue) { _lanHoi = 1; for (int k = 0; k < _ds.Count; k++) { var t = _ds[k]; t.Dau = 0; _ds[k] = t; } }
            var kq = new List<int>();
            int x0 = O(p.X - r), x1 = O(p.X + r), y0 = O(p.Y - r), y1 = O(p.Y + r);
            for (int ix = x0; ix <= x1; ix++)
                for (int iy = y0; iy <= y1; iy++)
                {
                    if (!_bang.TryGetValue(Khoa(ix, iy), out var ds)) continue;
                    foreach (var i in ds)
                    {
                        var pt = _ds[i];
                        if (pt.Dau == _lanHoi) continue;
                        pt.Dau = _lanHoi; _ds[i] = pt;
                        kq.Add(i);
                    }
                }
            return kq;
        }

        int O(double v) => (int)Math.Floor(v / _o);

        static long Khoa(int ix, int iy) => ((long)ix << 32) ^ (uint)iy;
    }
}
