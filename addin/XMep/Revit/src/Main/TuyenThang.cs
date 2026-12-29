using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using XMEP.Core.Luat;

namespace XMEP.Revit.Khung
{
    /// <summary>
    /// TUYẾN THẲNG ống nước / máng cáp cho giá đỡ "các hệ" (THIET_KE 3.2) — KHÔNG đụng bộ dò tuyến ống gió của Chia đốt (DoiKieuOng.TuyenCua).
    /// Từ một đoạn đi 2 phía qua đầu nối End: mối nối thẳng (union / coupling / mặt bích / tấm nối máng) và tê / chữ thập (đi THẲNG phía chính
    /// khi đoạn sau cùng cỡ — nhánh sprinkler tê mỗi ~3 m) thì đi tiếp; van (Pipe Accessories), co, côn, tê đổi cỡ, nắp, thiết bị, đầu hở, đoạn
    /// đã thuộc tuyến khác thì dừng (phân loại phụ kiện: Core <see cref="LuatGiaDoHe.KieuQuaPhuKien"/>). Không loang mạng: chỉ đi thẳng 2 phía.
    /// Đoạn kế phải cùng KHOÁ (lớp, nhóm, cỡ, bảo ôn — người gọi tính), song song (≤ 0,5°), trục qua điểm nối (≤ 5 mm).
    /// Vùng cấm dọc trục (mm từ <see cref="Dau"/>): tâm mối ± né; thân tê ± né; đầu nối nhánh trên thân (tap, đầu phun nối thẳng ống) ± (cỡ nhánh / 2 + né).
    /// </summary>
    internal sealed class TuyenThang
    {
        const double MM = 1 / 304.8;
        static readonly double CosSongSong = Math.Cos(0.5 * Math.PI / 180);

        /// <summary>Các đoạn theo thứ tự từ đầu 0 → đầu 1.</summary>
        public readonly List<MEPCurve> Ong = new List<MEPCurve>();
        /// <summary>Đầu tuyến (mặt đầu nối ngoài cùng phía 0) và hướng trục 3D đơn vị (theo dốc thật).</summary>
        public XYZ Dau { get; private set; }
        public XYZ Truc { get; private set; }
        public double DaiMm { get; private set; }
        public readonly List<VungCam> Cam = new List<VungCam>();
        /// <summary>Đoạn từng ống trên trục (mm từ Dau, tăng dần).</summary>
        public readonly List<Tuple<double, double, MEPCurve>> Doan = new List<Tuple<double, double, MEPCurve>>();
        public int SoMoi, SoTe, SoTap;

        // chỗ cấm ghi lúc đi (chưa biết đầu / hướng tuyến) → đổi ra toạ độ trục khi chốt
        readonly List<XYZ> _moi = new List<XYZ>();
        readonly List<Element> _than = new List<Element>();

        /// <summary>
        /// Tuyến chứa <paramref name="o"/>. Đánh dấu mọi đoạn đã đi vào <paramref name="daXet"/> (đoạn đã có trong đó = thuộc tuyến khác → dừng).
        /// <paramref name="khoa"/>: khoá cùng tuyến của một đoạn (null = không đi vào). null nếu <paramref name="o"/> không thẳng / không đủ 2 đầu nối.
        /// </summary>
        public static TuyenThang Do(MEPCurve o, HashSet<long> daXet, Func<MEPCurve, string> khoa, double neMoiMm)
        {
            if (!(o.Location is LocationCurve lc) || !(lc.Curve is Line)) return null;
            var dau = DauNoi(o).ToList();
            if (dau.Count != 2) return null;
            string kh = khoa(o);
            var t = new TuyenThang();
            t.Ong.Add(o);
            daXet.Add(Compat.Id(o.Id));
            var ngoai = new Connector[2];
            for (int phia = 0; phia < 2; phia++)
            {
                var cur = o;
                var k = dau[phia];
                while (true)
                {
                    var r = Doi(k);
                    if (r == null) break;   // đầu hở
                    MEPCurve tiep;
                    Connector vao;
                    XYZ moi = null;
                    Element than = null;
                    if (r.Owner is MEPCurve m2)
                    {
                        // 2 đoạn nối thẳng không qua phụ kiện: coi chỗ nối là mối
                        tiep = m2;
                        vao = r;
                        moi = (k.Origin + r.Origin) / 2;
                    }
                    else if (r.Owner is FamilyInstance fi)
                    {
                        var kieu = KieuQuaCua(fi);
                        if (kieu == KieuQua.Dung) break;
                        var kia = DoiDien(fi, r);
                        if (kia == null) break;   // tê không có phía thẳng
                        var r2 = Doi(kia);
                        if (!(r2?.Owner is MEPCurve m3)) break;
                        tiep = m3;
                        vao = r2;
                        if (kieu == KieuQua.DiXuyen) moi = (r.Origin + kia.Origin) / 2;
                        else than = fi;
                    }
                    else break;
                    long idTiep = Compat.Id(tiep.Id);
                    if (daXet.Contains(idTiep) || t.Ong.Any(x => x.Id.Equals(tiep.Id))) break;
                    if (!string.Equals(khoa(tiep), kh, StringComparison.Ordinal) || !ThangHang(cur, tiep, (k.Origin + vao.Origin) / 2)) break;
                    var dau2 = DauNoi(tiep).ToList();
                    if (dau2.Count != 2) break;
                    if (phia == 0) t.Ong.Insert(0, tiep);
                    else t.Ong.Add(tiep);
                    daXet.Add(idTiep);
                    if (moi != null) { t._moi.Add(moi); t.SoMoi++; }
                    if (than != null) { t._than.Add(than); t.SoTe++; }
                    k = XaNhat(dau2, vao.Origin);
                    cur = tiep;
                }
                ngoai[phia] = k;
            }
            t.Chot(ngoai[0].Origin, ngoai[1].Origin, neMoiMm);
            return t.DaiMm > 1 ? t : null;
        }

        /// <summary>Tuyến MỘT đoạn (bộ dò lỗi giữa chừng → đặt theo từng đoạn): trục theo đường định vị, vùng cấm tap trên thân.</summary>
        public static TuyenThang MotDoan(MEPCurve o, double neMoiMm)
        {
            if (!(o.Location is LocationCurve lc) || !(lc.Curve is Line ln)) return null;
            var t = new TuyenThang();
            t.Ong.Add(o);
            t.Chot(ln.GetEndPoint(0), ln.GetEndPoint(1), neMoiMm);
            return t.DaiMm > 1 ? t : null;
        }

        void Chot(XYZ p0, XYZ p1, double neMoiMm)
        {
            double dai = p0.DistanceTo(p1);
            Dau = p0;
            DaiMm = dai / MM;
            Truc = dai > 1e-9 ? (p1 - p0) / dai : XYZ.BasisX;
            foreach (var m in _moi)
            {
                double s = S(m);
                Cam.Add(new VungCam(s - neMoiMm, s + neMoiMm));
            }
            foreach (var e in _than)
            {
                var kd = KhoangDoc(e);
                if (kd != null) Cam.Add(LuatGiaDoHe.VungThan(kd.Item1, kd.Item2, neMoiMm));
            }
            foreach (var o in Ong)
            {
                var dd = DauNoi(o).ToList();
                double a, b;
                if (dd.Count == 2) { a = S(dd[0].Origin); b = S(dd[1].Origin); }
                else if (o.Location is LocationCurve olc) { a = S(olc.Curve.GetEndPoint(0)); b = S(olc.Curve.GetEndPoint(1)); }
                else continue;
                Doan.Add(Tuple.Create(Math.Min(a, b), Math.Max(a, b), o));
                // đầu nối nhánh gắn trên thân (tap / spud, đầu phun nối thẳng ống) = đầu nối kiểu Curve
                foreach (Connector k in o.ConnectorManager.Connectors)
                {
                    if (k.ConnectorType != ConnectorType.Curve || !k.IsConnected) continue;
                    double co = 0;
                    foreach (Connector r in k.AllRefs)
                    {
                        if (r.Owner == null || r.Owner.Id.Equals(o.Id) || r.Owner is InsulationLiningBase) continue;
                        co = Math.Max(co, CoDau(r));
                    }
                    Cam.Add(LuatGiaDoHe.VungTap(S(k.Origin), co / MM, neMoiMm));
                    SoTap++;
                }
            }
            Doan.Sort((x, y) => x.Item1.CompareTo(y.Item1));
        }

        double S(XYZ p) => (p - Dau).DotProduct(Truc) / MM;

        /// <summary>Khoảng (mm từ Dau) thân phần tử chiếm dọc trục — theo hộp bao; null nếu không có hình.</summary>
        Tuple<double, double> KhoangDoc(Element e)
        {
            var bb = e.get_BoundingBox(null);
            if (bb == null) return null;
            double lo = double.MaxValue, hi = double.MinValue;
            foreach (var x in new[] { bb.Min.X, bb.Max.X })
                foreach (var y in new[] { bb.Min.Y, bb.Max.Y })
                    foreach (var z in new[] { bb.Min.Z, bb.Max.Z })
                    {
                        double s = S(new XYZ(x, y, z));
                        lo = Math.Min(lo, s);
                        hi = Math.Max(hi, s);
                    }
            return Tuple.Create(lo, hi);
        }

        /// <summary>Cỡ (feet) của đầu nối nhánh: tròn = đường kính, chữ nhật = cạnh lớn; 0 = không đọc được.</summary>
        internal static double CoDau(Connector r)
        {
            try
            {
                if (r.Shape == ConnectorProfileType.Round) return 2 * r.Radius;
                if (r.Shape == ConnectorProfileType.Rectangular || r.Shape == ConnectorProfileType.Oval) return Math.Max(r.Width, r.Height);
                return 0;
            }
            catch (Autodesk.Revit.Exceptions.InvalidOperationException)
            {
                return 0;   // đầu nối không có kích thước theo hình (Revit ném khi hỏi Radius / Width sai hình) — vùng cấm lấy cỡ mặc định
            }
        }

        /// <summary>Phụ kiện gặp trên đường đi: phụ kiện ống / máng (theo PartType) đi xuyên / đi thẳng qua tê; van, thiết bị, phụ kiện lạ dừng.</summary>
        static KieuQua KieuQuaCua(FamilyInstance fi)
        {
            long c = fi.Category == null ? 0 : Compat.Id(fi.Category.Id);
            bool laPhuKien = c == (long)BuiltInCategory.OST_PipeFitting || c == (long)BuiltInCategory.OST_CableTrayFitting || c == (long)BuiltInCategory.OST_ConduitFitting;
            bool laVan = c == (long)BuiltInCategory.OST_PipeAccessory;
            PartType? loai = (fi.MEPModel as MechanicalFitting)?.PartType;
            if (loai == null)
            {
                var p = fi.Symbol?.Family?.get_Parameter(BuiltInParameter.FAMILY_CONTENT_PART_TYPE);
                if (p != null && p.HasValue) loai = (PartType)p.AsInteger();
            }
            return LuatGiaDoHe.KieuQuaPhuKien(loai?.ToString(), laPhuKien, laVan);
        }

        /// <summary>Đầu nối End của <paramref name="fi"/> ĐỐI DIỆN đầu <paramref name="vao"/>: hướng ngược (≥ 0,999), thẳng hàng (≤ 5 mm).</summary>
        static Connector DoiDien(FamilyInstance fi, Connector vao)
        {
            var cm = fi.MEPModel?.ConnectorManager;
            if (cm == null) return null;
            XYZ z = vao.CoordinateSystem.BasisZ;
            foreach (Connector c in cm.Connectors)
            {
                if (c.ConnectorType != ConnectorType.End || c.Id == vao.Id) continue;
                if (c.CoordinateSystem.BasisZ.DotProduct(z) > -0.999) continue;
                var v = c.Origin - vao.Origin;
                if ((v - z.Multiply(v.DotProduct(z))).GetLength() > 5 * MM) continue;
                return c;
            }
            return null;
        }

        static IEnumerable<Connector> DauNoi(Element e)
        {
            var cm = (e as MEPCurve)?.ConnectorManager ?? (e as FamilyInstance)?.MEPModel?.ConnectorManager;
            if (cm == null) yield break;
            foreach (Connector k in cm.Connectors) if (k.ConnectorType == ConnectorType.End) yield return k;
        }

        /// <summary>Đầu nối vật lý của phần tử KHÁC đang nối với <paramref name="c"/> (bỏ đầu nối logic, bảo ôn / lớp lót cũng nằm trong AllRefs).</summary>
        static Connector Doi(Connector c)
        {
            if (c == null || (c.ConnectorType & ConnectorType.Physical) == 0 || !c.IsConnected) return null;
            foreach (Connector r in c.AllRefs)
                if (r.Owner != null && !r.Owner.Id.Equals(c.Owner.Id) && r.ConnectorType != ConnectorType.Logical && !(r.Owner is InsulationLiningBase)) return r;
            return null;
        }

        static Connector XaNhat(List<Connector> ds, XYZ tu) => ds[0].Origin.DistanceTo(tu) >= ds[1].Origin.DistanceTo(tu) ? ds[0] : ds[1];

        static double CachDuong(Line l, XYZ p)
        {
            var v = p - l.GetEndPoint(0);
            return (v - l.Direction.Multiply(v.DotProduct(l.Direction))).GetLength();
        }

        /// <summary>2 đoạn cùng tuyến tại điểm nối <paramref name="diem"/>: song song (≤ 0,5°), CẢ HAI trục qua điểm nối (≤ 5 mm).</summary>
        static bool ThangHang(MEPCurve a, MEPCurve b, XYZ diem)
        {
            if (!(a.Location is LocationCurve la) || !(la.Curve is Line l1) || !(b.Location is LocationCurve lb) || !(lb.Curve is Line l2)) return false;
            if (Math.Abs(l1.Direction.DotProduct(l2.Direction)) < CosSongSong) return false;
            return CachDuong(l1, diem) <= 5 * MM && CachDuong(l2, diem) <= 5 * MM;
        }
    }
}
