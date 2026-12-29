using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace XMEP.Revit.Khung
{
    /// <summary>
    /// MẶT ĐỨNG của tường / cột (dự án + mọi link đang nạp, cả link lồng) quanh các ống đứng — cho ê ke tường (anh 22/11 "làm ê ke tiếp"): hỏi
    /// "mặt tường / cột gần nhất PHÍA SAU ống tại cao độ z, đủ rộng cho bản mã ê ke". Mỗi mặt phẳng đứng giữ VIỀN thật (cạnh đã chia nhỏ, toạ độ dự
    /// án) → cắt ngang tại z ra các khoảng PHỦ thật theo quy tắc chẵn – lẻ (cửa / lỗ mở / mép tường bị trừ), gộp các mặt CÙNG MẶT PHẲNG (tường nối
    /// nhau làm mặt bị chia) — không theo tam giác (tam giác chia đôi mặt → mỗi tam giác chỉ phủ một phần).
    /// Chỉ đọc hình phần tử có hộp bao chạm các hộp nhỏ quanh chỗ cần ê ke (cả toà nhiều nghìn tường thì chỉ vài chục được đọc). Bỏ tường kính
    /// (curtain), phần tử phá dỡ / phương án phụ (như KhoKetCau). Bỏ mặt cong (cột tròn, tường cong) và tường mesh / DirectShape từ IFC.
    /// Khác <see cref="HinhHocMoHinh"/> (chỉ mục tường cho ống lồng: mặt = đường định vị ± bề dày, cả chiều cao hộp bao — KHÔNG trừ cửa / lỗ, không
    /// có cột): ê ke cần mặt THẬT có bản mã bắt vào, nên đọc hình mặt + viền.
    /// </summary>
    internal sealed class KhoTuong
    {
        const double O = 1.0 / 0.3048;   // ô lưới 1 m (feet)
        const double Tol = 1e-4;

        internal sealed class MatDung
        {
            /// <summary>Điểm trên mặt, pháp tuyến NGOÀI (ngang, đơn vị — từ tường ra phía ống), hướng ngang dọc mặt U = Z × N.</summary>
            public XYZ Goc, N, U;
            public readonly List<XYZ> A = new List<XYZ>(), B = new List<XYZ>();
            public double MinZ = double.MaxValue, MaxZ = double.MinValue, MinX = double.MaxValue, MaxX = double.MinValue, MinY = double.MaxValue, MaxY = double.MinValue;
            /// <summary>Nhóm cùng mặt phẳng (cùng pháp tuyến, cùng khoảng cách gốc) — gộp khoảng phủ khi mặt bị chia.</summary>
            public long Phang;
            public string Nguon;
        }

        readonly List<MatDung> _mat = new List<MatDung>();
        readonly Dictionary<long, List<int>> _o = new Dictionary<long, List<int>>();
        readonly Dictionary<long, List<int>> _theoPhang = new Dictionary<long, List<int>>();
        readonly List<Outline> _hop = new List<Outline>();
        int _ix0, _ix1, _iy0, _iy1;

        public int SoPhanTu { get; private set; }
        public int SoLink { get; private set; }
        public int SoMat => _mat.Count;
        /// <summary>Phần tử / link đọc không được (lý do ngắn) — lệnh ghi Cần kiểm chung.</summary>
        public List<string> CanhBao { get; } = new List<string>();

        static long Khoa(int ix, int iy) => ((long)ix << 32) ^ (uint)iy;

        /// <summary>Mặt phẳng đã gặp: góc pháp tuyến (rad), khoảng cách gốc theo pháp tuyến (feet) — gộp mặt cùng mặt phẳng theo DUNG SAI (không theo số làm tròn).</summary>
        readonly List<Tuple<double, double>> _phang = new List<Tuple<double, double>>();
        readonly Dictionary<int, List<int>> _phangTheoGoc = new Dictionary<int, List<int>>();

        int TimPhang(double goc, double kc)
        {
            const double DungGoc = 0.2 * Math.PI / 180, DungKc = 2 / 304.8;
            // ô 1° theo góc chuẩn [0, 360) — xét ô kề hai bên VÒNG QUA 0 / 360 (soát 22/11: mặt hướng −X ±1e-12 rơi 2 ô −180 / 179 không gặp nhau)
            double deg = goc * 180 / Math.PI;
            if (deg < 0) deg += 360;
            int o = ((int)Math.Floor(deg) % 360 + 360) % 360;
            foreach (var oo in new[] { (o + 359) % 360, o, (o + 1) % 360 })
                if (_phangTheoGoc.TryGetValue(oo, out var ds))
                    foreach (var i in ds)
                    {
                        double dg = Math.Abs(_phang[i].Item1 - goc);
                        dg = Math.Min(dg, 2 * Math.PI - dg);
                        if (dg < DungGoc && Math.Abs(_phang[i].Item2 - kc) < DungKc) return i;
                    }
            _phang.Add(Tuple.Create(goc, kc));
            if (!_phangTheoGoc.TryGetValue(o, out var ds2)) _phangTheoGoc[o] = ds2 = new List<int>();
            ds2.Add(_phang.Count - 1);
            return _phang.Count - 1;
        }

        /// <summary>Hộp nhỏ quanh chỗ cần ê ke theo ô lưới 1 m (số thực — so hộp bao phần tử không qua API): (minX, minY, minZ, maxX, maxY, maxZ).</summary>
        readonly Dictionary<long, List<double[]>> _hopTheoO = new Dictionary<long, List<double[]>>();
        Action _kiemHuy;
        int _demPhanTu;

        /// <summary>Dựng kho cho các hộp <paramref name="hop"/> (toạ độ dự án, feet) — mỗi hộp quanh một chỗ cần ê ke. <paramref name="kiemHuy"/>: Esc.</summary>
        public static KhoTuong Dung(Document doc, IList<Outline> hop, Action kiemHuy = null)
        {
            var kho = new KhoTuong { _kiemHuy = kiemHuy };
            if (hop == null || hop.Count == 0) return kho;
            kho._hop.AddRange(hop);
            foreach (var h in hop)
            {
                var a = new[] { h.MinimumPoint.X, h.MinimumPoint.Y, h.MinimumPoint.Z, h.MaximumPoint.X, h.MaximumPoint.Y, h.MaximumPoint.Z };
                for (int ix = (int)Math.Floor(a[0] / O); ix <= (int)Math.Floor(a[3] / O); ix++)
                    for (int iy = (int)Math.Floor(a[1] / O); iy <= (int)Math.Floor(a[4] / O); iy++)
                    {
                        var k = Khoa(ix, iy);
                        if (!kho._hopTheoO.TryGetValue(k, out var ds)) kho._hopTheoO[k] = ds = new List<double[]>();
                        ds.Add(a);
                    }
            }
            var mn = new XYZ(hop.Min(h => h.MinimumPoint.X), hop.Min(h => h.MinimumPoint.Y), hop.Min(h => h.MinimumPoint.Z));
            var mx = new XYZ(hop.Max(h => h.MaximumPoint.X), hop.Max(h => h.MaximumPoint.Y), hop.Max(h => h.MaximumPoint.Z));
            kho._ix0 = (int)Math.Floor(mn.X / O); kho._ix1 = (int)Math.Floor(mx.X / O);
            kho._iy0 = (int)Math.Floor(mn.Y / O); kho._iy1 = (int)Math.Floor(mx.Y / O);
            kho.DocTaiLieu(doc, Transform.Identity, mn, mx, null);
            kho.DocLink(doc, Transform.Identity, mn, mx, 0);
            return kho;
        }

        void DocLink(Document d, Transform T, XYZ min, XYZ max, int cap)
        {
            using (var col = new FilteredElementCollector(d).OfClass(typeof(RevitLinkInstance)))
                foreach (var e in col)
                {
                    var li = (RevitLinkInstance)e;
                    if (cap == 0 && (d.GetElement(li.GetTypeId()) as RevitLinkType)?.IsNestedLink == true) continue;
                    var ld = li.GetLinkDocument();
                    if (ld == null)
                    {
                        CanhBao.Add("Link \"" + li.Name + "\" chưa nạp — không tìm tường theo link này");
                        continue;
                    }
                    if (cap == 0) SoLink++;
                    var T2 = T.Multiply(li.GetTotalTransform());
                    DocTaiLieu(ld, T2, min, max, li.Name);
                    if (cap < 2) DocLink(ld, T2, min, max, cap + 1);
                }
        }

        static void HopTheo(Transform T, XYZ min, XYZ max, out XYZ mn, out XYZ mx)
        {
            double x0 = double.MaxValue, y0 = double.MaxValue, z0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue, z1 = double.MinValue;
            foreach (var x in new[] { min.X, max.X })
                foreach (var y in new[] { min.Y, max.Y })
                    foreach (var z in new[] { min.Z, max.Z })
                    {
                        var q = T.OfPoint(new XYZ(x, y, z));
                        x0 = Math.Min(x0, q.X); y0 = Math.Min(y0, q.Y); z0 = Math.Min(z0, q.Z);
                        x1 = Math.Max(x1, q.X); y1 = Math.Max(y1, q.Y); z1 = Math.Max(z1, q.Z);
                    }
            mn = new XYZ(x0, y0, z0);
            mx = new XYZ(x1, y1, z1);
        }

        void DocTaiLieu(Document d, Transform T, XYZ min, XYZ max, string tenLink)
        {
            HopTheo(T.Inverse, min, max, out var vMin, out var vMax);
            // tường đọc Coarse (đủ mặt, nhanh); cột đọc Fine (cột thép Coarse chỉ ra nét que — như dầm ở KhoKetCau)
            DocNhom(d, T, vMin, vMax, new[] { BuiltInCategory.OST_Walls }, ViewDetailLevel.Coarse, tenLink);
            DocNhom(d, T, vMin, vMax, new[] { BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_Columns }, ViewDetailLevel.Fine, tenLink);
        }

        void DocNhom(Document d, Transform T, XYZ vMin, XYZ vMax, BuiltInCategory[] loai, ViewDetailLevel muc, string tenLink)
        {
            var opt = new Options { DetailLevel = muc, ComputeReferences = false, IncludeNonVisibleObjects = false };
            using (var col = new FilteredElementCollector(d).WherePasses(new ElementMulticategoryFilter(loai.ToList()))
                       .WherePasses(new BoundingBoxIntersectsFilter(new Outline(vMin, vMax))).WhereElementIsNotElementType())
                foreach (var e in col.ToElements())   // lấy hết danh sách TRƯỚC rồi mới Dispose từng phần tử (soát thật 23/11)
                    using (e)
                    {
                        if (KhoKetCau.BoQua(e)) continue;
                        if (e is Wall w && w.WallType?.Kind == WallKind.Curtain) continue;   // tường kính: không bắt ê ke
                        if (++_demPhanTu % 200 == 0) _kiemHuy?.Invoke();
                        var bb = e.get_BoundingBox(null);
                        if (bb == null) continue;
                        HopTheo(T, bb.Min, bb.Max, out var hMin, out var hMax);
                        if (!ChamHop(hMin, hMax)) continue;
                        string nguon = (e is Wall ? "Tường" : "Cột") + (tenLink == null ? "" : " (" + tenLink + ")");
                        try
                        {
                            using (var g = e.get_Geometry(opt))
                            {
                                if (g == null) continue;
                                SoPhanTu++;
                                DocHinh(g, T, nguon);
                            }
                        }
                        catch (Autodesk.Revit.Exceptions.ApplicationException ex)
                        {
                            if (CanhBao.Count < 20) CanhBao.Add((tenLink == null ? "" : tenLink + ": ") + e.Category?.Name + " " + e.Id + " — " + ex.Message);
                        }
                    }
        }

        /// <summary>Hộp bao phần tử (toạ độ dự án) chạm một hộp ê ke — chỉ xét hộp ở các ô lưới hộp bao phủ (so số thực, không gọi API).</summary>
        bool ChamHop(XYZ mn, XYZ mx)
        {
            for (int ix = (int)Math.Floor(mn.X / O); ix <= (int)Math.Floor(mx.X / O); ix++)
                for (int iy = (int)Math.Floor(mn.Y / O); iy <= (int)Math.Floor(mx.Y / O); iy++)
                {
                    if (!_hopTheoO.TryGetValue(Khoa(ix, iy), out var ds)) continue;
                    foreach (var h in ds)
                        if (mn.X <= h[3] && mx.X >= h[0] && mn.Y <= h[4] && mx.Y >= h[1] && mn.Z <= h[5] && mx.Z >= h[2]) return true;
                }
            return false;
        }

        void DocHinh(GeometryElement g, Transform T, string nguon)
        {
            foreach (var o in g.ToList())
                using (o)
                {
                    if (o is Solid s) { if (s.Faces.Size > 0) DocKhoi(s, T, nguon); }
                    else if (o is GeometryInstance gi)
                        using (var g2 = gi.GetInstanceGeometry()) DocHinh(g2, T, nguon);
                }
        }

        void DocKhoi(Solid s, Transform T, string nguon)
        {
            using (var mat = s.Faces)
                foreach (var f in mat.Cast<Face>().ToList())   // duyệt hết rồi mới Dispose (soát thật 23/11)
                    using (f)
                    {
                        if (!(f is PlanarFace pf)) continue;   // mặt cong (cột tròn, tường cong): không bắt ê ke
                        var n = T.OfVector(pf.FaceNormal);
                        // chỉ mặt ĐỨNG thật (nghiêng 0,06°: lệch khoảng cách ≤ 3 mm trên 3 m) — mặt nghiêng hơn thì khoảng cách theo pháp tuyến ngang sai
                        if (Math.Abs(n.Z) > 1e-3) continue;
                        var nh = new XYZ(n.X, n.Y, 0);
                        if (nh.GetLength() < 1e-9) continue;
                        nh = nh.Normalize();
                        var m = new MatDung { Goc = T.OfPoint(pf.Origin), N = nh, U = new XYZ(-nh.Y, nh.X, 0), Nguon = nguon };
                        using (var vong = pf.EdgeLoops)
                            foreach (EdgeArray loop in vong)
                                foreach (var ed in loop.Cast<Edge>().ToList())
                                    using (ed)
                                    {
                                        var pts = ed.Tessellate();
                                        for (int i = 0; i + 1 < pts.Count; i++)
                                        {
                                            XYZ a = T.OfPoint(pts[i]), b = T.OfPoint(pts[i + 1]);
                                            m.A.Add(a);
                                            m.B.Add(b);
                                            foreach (var q in new[] { a, b })
                                            {
                                                m.MinZ = Math.Min(m.MinZ, q.Z); m.MaxZ = Math.Max(m.MaxZ, q.Z);
                                                m.MinX = Math.Min(m.MinX, q.X); m.MaxX = Math.Max(m.MaxX, q.X);
                                                m.MinY = Math.Min(m.MinY, q.Y); m.MaxY = Math.Max(m.MaxY, q.Y);
                                            }
                                        }
                                    }
                        if (m.A.Count < 3 || m.MaxZ - m.MinZ < 1e-6) continue;
                        Them(m);
                    }
        }

        void Them(MatDung m)
        {
            int ix0 = Math.Max(_ix0, (int)Math.Floor(m.MinX / O)), ix1 = Math.Min(_ix1, (int)Math.Floor(m.MaxX / O));
            int iy0 = Math.Max(_iy0, (int)Math.Floor(m.MinY / O)), iy1 = Math.Min(_iy1, (int)Math.Floor(m.MaxY / O));
            if (ix0 > ix1 || iy0 > iy1) return;
            // nhóm cùng mặt phẳng: pháp tuyến lệch < 0,2°, khoảng cách gốc lệch < 2 mm (tường nối nhau làm mặt bị chia)
            m.Phang = TimPhang(Math.Atan2(m.N.Y, m.N.X), m.Goc.X * m.N.X + m.Goc.Y * m.N.Y);
            int so = _mat.Count;
            _mat.Add(m);
            if (!_theoPhang.TryGetValue(m.Phang, out var cp)) _theoPhang[m.Phang] = cp = new List<int>();
            cp.Add(so);
            for (int ix = ix0; ix <= ix1; ix++)
                for (int iy = iy0; iy <= iy1; iy++)
                {
                    var k = Khoa(ix, iy);
                    if (!_o.TryGetValue(k, out var ds)) _o[k] = ds = new List<int>();
                    ds.Add(so);
                }
        }

        /// <summary>Một mặt phẳng tường / cột phía sau ống: khoảng cách vuông góc tâm → mặt (feet), pháp tuyến ngang từ mặt ra phía ống.</summary>
        internal sealed class MatSau
        {
            public double KcFt;
            public XYZ N;
            public string Nguon;
            internal MatDung Mat;
        }

        /// <summary>
        /// Các mặt phẳng tường / cột PHÍA SAU <paramref name="p"/> (p ở phía pháp tuyến ngoài), cách vuông góc ≤ <paramref name="toiDaFt"/>, có mặt thật
        /// ở cao độ p.Z — mỗi mặt phẳng một lần, gần trước. Phủ đủ bản mã hay chưa: <see cref="Phu"/> (bề rộng tuỳ hướng ê ke — người gọi chọn).
        /// </summary>
        public List<MatSau> CacMat(XYZ p, double toiDaFt)
        {
            var kq = new List<MatSau>();
            int ix0 = Math.Max(_ix0, (int)Math.Floor((p.X - toiDaFt) / O)), ix1 = Math.Min(_ix1, (int)Math.Floor((p.X + toiDaFt) / O));
            int iy0 = Math.Max(_iy0, (int)Math.Floor((p.Y - toiDaFt) / O)), iy1 = Math.Min(_iy1, (int)Math.Floor((p.Y + toiDaFt) / O));
            var daXet = new HashSet<long>();
            for (int ix = ix0; ix <= ix1; ix++)
                for (int iy = iy0; iy <= iy1; iy++)
                {
                    if (!_o.TryGetValue(Khoa(ix, iy), out var ds)) continue;
                    foreach (var i in ds)
                    {
                        var m = _mat[i];
                        // cả mặt phẳng xét MỘT lần (khoảng phủ gộp mọi mặt cùng mặt phẳng)
                        if (!daXet.Add(m.Phang)) continue;
                        double d = (p.X - m.Goc.X) * m.N.X + (p.Y - m.Goc.Y) * m.N.Y;
                        if (d <= Tol || d > toiDaFt) continue;
                        if (!_theoPhang[m.Phang].Any(j => p.Z >= _mat[j].MinZ - Tol && p.Z <= _mat[j].MaxZ + Tol)) continue;
                        kq.Add(new MatSau { KcFt = d, N = m.N, Nguon = m.Nguon, Mat = m });
                    }
                }
            return kq.OrderBy(x => x.KcFt).ToList();
        }

        /// <summary>
        /// Dải [s − <paramref name="nuaFt"/>, s + <paramref name="nuaFt"/>] dọc mặt <paramref name="m"/> (s = hình chiếu của <paramref name="p"/>) tại cao độ
        /// <paramref name="z"/> nằm TRỌN trong phần mặt có thật (gộp mọi mặt cùng mặt phẳng; cửa / lỗ / mép tường bị trừ).
        /// </summary>
        public bool Phu(MatSau m, XYZ p, double z, double nuaFt)
        {
            double s = (p.X - m.Mat.Goc.X) * m.Mat.U.X + (p.Y - m.Mat.Goc.Y) * m.Mat.U.Y;
            return PhuTai(m.Mat, z, s - nuaFt, s + nuaFt);
        }

        /// <summary>Đoạn [s0, s1] dọc mặt phẳng của <paramref name="m"/> nằm trọn trong phần phủ thật tại cao độ z (gộp các mặt cùng mặt phẳng).</summary>
        bool PhuTai(MatDung m, double z, double s0, double s1)
        {
            var khoang = new List<Tuple<double, double>>();
            foreach (var j in _theoPhang[m.Phang])
            {
                var mj = _mat[j];
                if (z < mj.MinZ - Tol || z > mj.MaxZ + Tol) continue;
                var cat = new List<double>();
                for (int k = 0; k < mj.A.Count; k++)
                {
                    XYZ a = mj.A[k], b = mj.B[k];
                    if (!((a.Z <= z && b.Z > z) || (b.Z <= z && a.Z > z))) continue;   // nửa mở: đỉnh chung không đếm 2 lần
                    double t = (z - a.Z) / (b.Z - a.Z);
                    double qx = a.X + (b.X - a.X) * t, qy = a.Y + (b.Y - a.Y) * t;
                    // toạ độ dọc mặt CHUNG của nhóm (theo gốc + hướng của m) để gộp được
                    cat.Add((qx - m.Goc.X) * m.U.X + (qy - m.Goc.Y) * m.U.Y);
                }
                cat.Sort();
                for (int k = 0; k + 1 < cat.Count; k += 2) khoang.Add(Tuple.Create(cat[k], cat[k + 1]));
            }
            if (khoang.Count == 0) return false;
            // gộp khoảng chạm nhau (mặt bị chia ở chỗ tường nối) rồi xem [s0, s1] có nằm trọn trong một khoảng
            khoang.Sort((x, y) => x.Item1.CompareTo(y.Item1));
            double c0 = khoang[0].Item1, c1 = khoang[0].Item2;
            foreach (var kh in khoang.Skip(1).Concat(new[] { Tuple.Create(double.MaxValue, double.MaxValue) }))
            {
                if (kh.Item1 <= c1 + 2 / 304.8) { c1 = Math.Max(c1, kh.Item2); continue; }
                if (s0 >= c0 - Tol && s1 <= c1 + Tol) return true;
                c0 = kh.Item1;
                c1 = kh.Item2;
            }
            return false;
        }
    }
}
