using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Plumbing;
using XMEP.Core.Luat;
using XMEP.Revit.Khung;

namespace XMEP.Revit.Lenh
{
    internal static partial class DungTuyenCad
    {
        internal enum Nhom { Nuoc, Pccc, Mang }
        internal enum NoiNhanhPccc { Te, KhoiThuy }
        internal enum NoiDauPhun { BoQua, TrucTiep, OngDung }
        const double Ft = 304.8;
        static readonly Regex DuongKinh = new Regex(@"(?<![A-Z0-9])(?:DN|D|[ØΦ])\s*(?<v>\d+(?:[.,]\d+)?)(?![\d.,A-Z])", RegexOptions.CultureInvariant);
        static readonly Regex TietDien = new Regex(@"(?<![A-Z0-9])W?\s*(?<w>\d+(?:[.,]\d+)?)\s*[X×]\s*H?\s*(?<h>\d+(?:[.,]\d+)?)(?![\d.,])", RegexOptions.CultureInvariant);

        internal sealed class Doan
        {
            public string Id, Layer;
            public XYZ A, B;
            public double W, H;
            public string Loi;
            public string Co => H == 0 ? $"Ø{W:0.##}" : $"{W:0.##}×{H:0.##}";
        }

        internal sealed class PhanTich
        {
            public readonly List<Doan> Doan = new List<Doan>();
            public readonly List<string> CanKiem = new List<string>();
            public readonly List<XYZ> DauPhun = new List<XYZ>();
            public readonly List<XYZ> Van = new List<XYZ>();
            public readonly List<XYZ> ThietBi = new List<XYZ>();
        }

        internal sealed class KetQua
        {
            public readonly List<MEPCurve> Ong = new List<MEPCurve>();
            public readonly List<string> CanKiem = new List<string>();
            public int Trung, PhuKien;
            public int DauPhun;
            public readonly List<FamilyInstance> ThietBi = new List<FamilyInstance>();
        }

        internal static bool HePhuHop(Nhom nhom, PipingSystemType type)
        {
            string loai = type.SystemClassification.ToString();
            return nhom == Nhom.Pccc ? loai.StartsWith("FireProtect", StringComparison.Ordinal) :
                loai == "DomesticColdWater" || loai == "DomesticHotWater" || loai == "Sanitary" || loai == "Vent";
        }

        internal static bool LayerTim(string layer) => QuyCachOngGioCad.LayerTim(layer);

        static double So(string n) => double.Parse(n.Replace(',', '.'), CultureInfo.InvariantCulture);
        static (double W, double H)? DocCo(string text, bool mang)
        {
            string s = QuyCachOngGioCad.Chuan(text);
            var co = (mang ? TietDien : DuongKinh).Matches(s).Cast<Match>()
                .Select(m => mang ? (W: So(m.Groups["w"].Value), H: So(m.Groups["h"].Value)) : (W: So(m.Groups["v"].Value), H: 0d))
                .Distinct().ToArray();
            return co.Length == 1 && co[0].W > 0 && (!mang || co[0].H > 0) &&
                !double.IsInfinity(co[0].W) && !double.IsInfinity(co[0].H) ? co[0] : ((double, double)?)null;
        }

        static XYZ MatBang(XYZ p) => new XYZ(p.X, p.Y, 0);
        static bool Gan(XYZ a, XYZ b, double mm = 0.2) => a.DistanceTo(b) <= mm / Ft;

        static double Khoang(Doan d, XYZ p)
        {
            XYZ u = d.B - d.A;
            double t = (p - d.A).DotProduct(u) / u.DotProduct(u);
            if (t < 0 || t > 1) return double.PositiveInfinity;
            return p.DistanceTo(d.A + u * t) * Ft;
        }

        static bool Chong(Doan a, Doan b)
        {
            XYZ u = (a.B - a.A).Normalize();
            if (Math.Abs((b.A-a.A).CrossProduct(u).Z) > 2/Ft || Math.Abs((b.B-a.A).CrossProduct(u).Z) > 2/Ft)
                return false;
            double t0 = (b.A-a.A).DotProduct(u), t1 = (b.B-a.A).DotProduct(u);
            return Math.Min(a.A.DistanceTo(a.B), Math.Max(t0,t1)) - Math.Max(0, Math.Min(t0,t1)) > 2/Ft;
        }

        internal static PhanTich Lap(CadCanTuyen cad, IReadOnlyList<ChuCadRevit.Nhan> nhan,
            IReadOnlyCollection<string> layers, Nhom nhom, double tolerance)
        {
            bool mang = nhom == Nhom.Mang;
            var kq = new PhanTich();
            var duocChon = new HashSet<string>(layers, StringComparer.OrdinalIgnoreCase);
            var ds = cad.NetThang.Where(n => duocChon.Contains(n.Layer))
                .Select(n => new Doan { Id = n.Id, Layer = n.Layer, A = MatBang(n.A), B = MatBang(n.B) })
                .Where(n => n.A.DistanceTo(n.B) > tolerance).ToList();
            var byDoan = new Dictionary<Doan, List<(double W, double H)>>();
            foreach (var label in nhan)
            {
                var co = DocCo(label.Chu, mang);
                if (!co.HasValue) continue;
                var p = MatBang(label.ViTri);
                var huong = MatBang(label.Huong ?? XYZ.Zero);
                var doiChieuHuong = huong.GetLength() > 0.001 ? huong.Normalize() : null;
                var tam = doiChieuHuong == null ? p : p + doiChieuHuong * Math.Min(1000/Ft, label.Rong / 2);
                var gan = ds.Select(d => (Doan: d, Khoang: Math.Min(Khoang(d, p), Khoang(d, tam))))
                    .Where(x => x.Khoang <= 350 && (doiChieuHuong == null || x.Khoang <= 20 ||
                        Math.Abs(doiChieuHuong.DotProduct((x.Doan.B-x.Doan.A).Normalize())) >= 0.95))
                    .OrderBy(x => x.Khoang).ToArray();
                if (gan.Length == 0) continue;
                if (gan.Skip(1).Any(x => x.Khoang-gan[0].Khoang <= 50 && !Chong(gan[0].Doan, x.Doan)))
                {
                    kq.CanKiem.Add($"{label.Chu} · có nhiều tim CAD gần chữ");
                    continue;
                }
                if (!byDoan.TryGetValue(gan[0].Doan, out var coTheoNhan))
                    byDoan[gan[0].Doan] = coTheoNhan = new List<(double, double)>();
                coTheoNhan.Add(co.Value);
            }

            foreach (var d in ds)
            {
                var co = DocCo(d.Layer, mang);
                byDoan.TryGetValue(d, out var labels);
                var options = (labels ?? Enumerable.Empty<(double W, double H)>())
                    .Concat(co.HasValue ? new[] { co.Value } : Array.Empty<(double, double)>()).Distinct().ToArray();
                if (options.Length != 1) d.Loi = options.Length == 0 ? "thiếu kích thước" : "kích thước mâu thuẫn";
                else (d.W, d.H) = options[0];
            }
            for (int i = 0; i < ds.Count; i++)
            {
                var a = ds[i];
                for (int j = 0; j < i; j++)
                {
                    var b = ds[j];
                    if (!Chong(a,b)) continue;
                    bool giong = (Gan(a.A,b.A) && Gan(a.B,b.B)) || (Gan(a.A,b.B) && Gan(a.B,b.A));
                    if (giong && a.Loi == null && b.Loi == null && a.W == b.W && a.H == b.H)
                        a.Loi = "trùng nét cùng kích thước";
                    else if (a.Loi != "trùng nét cùng kích thước" && b.Loi != "trùng nét cùng kích thước")
                        a.Loi = b.Loi = "có tim CAD chồng nhau";
                }
            }
            foreach (var d in ds)
                if (d.Loi == null) kq.Doan.Add(d);
                else if (d.Loi != "trùng nét cùng kích thước") kq.CanKiem.Add($"{d.Layer} · nét {d.Id} · {d.Loi}");
            foreach (var group in cad.NetChuaHoTro.Where(duocChon.Contains).GroupBy(x => x))
                kq.CanKiem.Add($"{group.Key} · {group.Count()} đường cong hoặc đường bao kín chưa xác định được tim");
            if (nhom == Nhom.Pccc)
                foreach (var label in nhan.Where(n => Regex.IsMatch(QuyCachOngGioCad.Chuan(n.Chu).Trim(),
                    @"^(?:SPK|SPRINKLER|DAU PHUN)(?:\s*[-:]?\s*\d{1,4})?$")))
                {
                    var diem = MatBang(label.ViTri);
                    if (!kq.DauPhun.Any(p => Gan(diem,p))) kq.DauPhun.Add(diem);
                }
            foreach (var label in nhan)
            {
                var chu = QuyCachOngGioCad.Chuan(label.Chu).Trim();
                var dich = !mang && Regex.IsMatch(chu,@"^(?:VAN|VALVE)(?:\s*[-:]?\s*\d{1,4})?$") ? kq.Van :
                    Regex.IsMatch(chu,@"^(?:TB|THIET BI|EQUIPMENT)(?:\s*[-:]?\s*\d{1,4})?$") ? kq.ThietBi : null;
                if (dich == null) continue;
                var diem = MatBang(label.ViTri);
                if (!dich.Any(p => Gan(diem,p))) dich.Add(diem);
            }
            return kq;
        }

        static double Mm(Element e, BuiltInParameter p) => (e.get_Parameter(p)?.AsDouble() ?? 0) * Ft;

        internal static KetQua Dung(Document doc, Level tang, Nhom nhom, ElementId kieu, ElementId he,
            PhanTich plan, double tim, NoiNhanhPccc nhanh, NoiDauPhun cachDauPhun, FamilySymbol loaiDauPhun, double lechDauPhun,
            FamilySymbol loaiVan, FamilySymbol loaiThietBi)
        {
            bool mang = nhom == Nhom.Mang;
            bool pccc = nhom == Nhom.Pccc;
            var kq = new KetQua();
            var ds = pccc && nhanh == NoiNhanhPccc.Te ? TachOngChinh(plan.Doan) : plan.Doan;
            double z = tang.ProjectElevation + tim / Ft;
            var pNgang = mang ? BuiltInParameter.RBS_CABLETRAY_WIDTH_PARAM : BuiltInParameter.RBS_PIPE_DIAMETER_PARAM;
            var pCao = BuiltInParameter.RBS_CABLETRAY_HEIGHT_PARAM;
            var cu = new FilteredElementCollector(doc).OfClass(mang ? typeof(CableTray) : typeof(Pipe)).Cast<MEPCurve>()
                .Select(x => (E: x, L: (x.Location as LocationCurve)?.Curve as Line))
                .Where(x => x.L != null && x.L.IsBound && Math.Abs(x.L.GetEndPoint(0).Z-z) <= 0.2/Ft &&
                    Math.Abs(x.L.GetEndPoint(1).Z-z) <= 0.2/Ft)
                .Select(x => (x.E, A: MatBang(x.L.GetEndPoint(0)), B: MatBang(x.L.GetEndPoint(1)))).ToArray();
            var created = new List<(MEPCurve E, XYZ A, XYZ B)>();
            using (var tx = new Transaction(doc, "X-MEP · Dựng tuyến từ CAD"))
            {
                tx.Start();
                var bat = new BatLoiRevit();
                bat.Gan(tx);
                foreach (var d in ds)
                {
                    var trung = cu.Where(x => Chong(d, new Doan { A = x.A, B = x.B })).ToArray();
                    if (trung.Length > 0)
                    {
                        if (trung.Length == 1 &&
                            trung[0].E.GetTypeId() == kieu && Math.Abs(Mm(trung[0].E,pNgang)-d.W) <= 0.1 &&
                            (mang ? Math.Abs(Mm(trung[0].E,pCao)-d.H) <= 0.1 :
                                trung[0].E.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM)?.AsElementId() == he) &&
                            (((Gan(d.A, trung[0].A) && Gan(d.B, trung[0].B)) ||
                              (Gan(d.A, trung[0].B) && Gan(d.B, trung[0].A))) ||
                                KhopNhanhDaNoi(trung[0].E,d,z)))
                            kq.Trung++;
                        else kq.CanKiem.Add($"{d.Id} · trùng một phần với tuyến Revit ở cao độ nhập");
                        continue;
                    }
                    using (var sub = new SubTransaction(doc))
                    {
                        sub.Start();
                        try
                        {
                            var a = new XYZ(d.A.X, d.A.Y, z);
                            var b = new XYZ(d.B.X, d.B.Y, z);
                            MEPCurve e = mang ? (MEPCurve)CableTray.Create(doc, kieu, a, b, tang.Id) :
                                Pipe.Create(doc, he, kieu, tang.Id, a, b);
                            if (e.get_Parameter(pNgang)?.Set(d.W/Ft) != true ||
                                (mang && e.get_Parameter(pCao)?.Set(d.H/Ft) != true))
                                throw new InvalidOperationException($"Loại Revit không nhận kích thước {d.Co} mm.");
                            doc.Regenerate();
                            if (Math.Abs(Mm(e,pNgang)-d.W) > 0.1 || (mang && Math.Abs(Mm(e,pCao)-d.H) > 0.1) ||
                                !DungOngGioCad.KhopDiemCad(e,new[]{a,b}))
                                throw new InvalidOperationException($"Revit đã đổi kích thước {d.Co} hoặc vị trí tim.");
                            if (sub.Commit() != TransactionStatus.Committed) throw new InvalidOperationException("Revit không chấp nhận đoạn.");
                            kq.Ong.Add(e);
                            created.Add((e,a,b));
                        }
                        catch (Exception ex) when (!(ex is OutOfMemoryException))
                        {
                            if (sub.GetStatus() == TransactionStatus.Started) sub.RollBack();
                            kq.CanKiem.Add($"{d.Id} · {ex.Message}");
                        }
                    }
                }
                Noi(doc, created, kq, pccc, nhanh == NoiNhanhPccc.KhoiThuy);
                if (pccc && cachDauPhun != NoiDauPhun.BoQua)
                    DatDauPhun(doc, tang, kieu, he, plan.DauPhun, created, kq, cachDauPhun, loaiDauPhun, lechDauPhun);
                DatThietBi(doc,tang,created,plan.Van,loaiVan,"Van",false,kq);
                DatThietBi(doc,tang,created,plan.ThietBi,loaiThietBi,"Thiết bị",mang,kq);
                if (tx.Commit() != TransactionStatus.Committed)
                    throw new InvalidOperationException("Đã hoàn tác cả lượt dựng. " + bat.MoTaLoi());
                kq.CanKiem.AddRange(BatLoiRevit.DongCanhBao(new[] { bat }));
            }
            return kq;
        }

        static List<Doan> TachOngChinh(IReadOnlyList<Doan> ds)
        {
            var kq = new List<Doan>();
            foreach (var d in ds)
            {
                var huong = (d.B-d.A).Normalize();
                var tap = ds.Where(n => n != d && Math.Abs((n.B-n.A).Normalize().DotProduct(huong)) < 0.99)
                    .SelectMany(n => new[] { n.A,n.B }).Where(p => NamTrongTim(p,d.A,d.B))
                    .OrderBy(p => (p-d.A).DotProduct(huong));
                var dau = d.A;
                int so = 0;
                foreach (var cuoi in tap.Concat(new[]{d.B}))
                {
                    if (Gan(dau,cuoi,2)) continue;
                    kq.Add(new Doan { Id = d.Id + "." + (++so), Layer = d.Layer, A = dau, B = cuoi, W = d.W, H = d.H });
                    dau = cuoi;
                }
            }
            return kq;
        }

        static bool NamTrongTim(XYZ p, XYZ a, XYZ b)
        {
            var u = (b-a).Normalize();
            double t = (p-a).DotProduct(u);
            return t > 2/Ft && t < a.DistanceTo(b)-2/Ft && Gan(p,a+u*t);
        }

        static Connector Dau(MEPCurve e, XYZ p) => e.ConnectorManager.Connectors.Cast<Connector>()
            .Single(v => v.ConnectorType == ConnectorType.End && Gan(v.Origin,p));

        static void Noi(Document doc, List<(MEPCurve E, XYZ A, XYZ B)> created, KetQua kq, bool pccc, bool khoiThuy)
        {
            var ends = created.SelectMany(d => new[] { (d.E, P: d.A, Q: d.B), (d.E, P: d.B, Q: d.A) }).ToList();
            while (ends.Count > 0)
            {
                var a = ends[0];
                ends.RemoveAt(0);
                var gan = ends.Where(x => x.E.Id != a.E.Id && Gan(x.P,a.P)).ToList();
                foreach (var x in gan) ends.Remove(x);
                if (gan.Count == 0)
                {
                    if (pccc && khoiThuy) NoiKhoiThuy(doc, a.E, a.P, created, kq);
                    continue;
                }
                gan.Insert(0,a);
                using (var sub = new SubTransaction(doc))
                {
                    sub.Start();
                    try
                    {
                        var c = gan.Select(x => x.E.ConnectorManager.Connectors.Cast<Connector>()
                            .Single(v => v.ConnectorType == ConnectorType.End && Gan(v.Origin,x.P))).ToArray();
                        var xa = c.Select(DauKia).ToArray();
                        FamilyInstance fitting = null;
                        if (c.Length == 2)
                        {
                            double dot = c[0].CoordinateSystem.BasisZ.DotProduct(c[1].CoordinateSystem.BasisZ);
                            bool equal = c[0].Shape == c[1].Shape && (c[0].Shape == ConnectorProfileType.Round ?
                                Math.Abs(c[0].Radius-c[1].Radius) < 0.1/Ft :
                                Math.Abs(c[0].Width-c[1].Width) < 0.1/Ft && Math.Abs(c[0].Height-c[1].Height) < 0.1/Ft);
                            if (dot > -0.9999) fitting = doc.Create.NewElbowFitting(c[0],c[1]);
                            else if (!equal) fitting = doc.Create.NewTransitionFitting(c[0],c[1]);
                            else c[0].ConnectTo(c[1]);
                        }
                        else if (c.Length == 3)
                        {
                            if (pccc && khoiThuy) throw new InvalidOperationException("Khởi thủy cần ống chính liên tục. Nút có ba đầu rời cần chọn Tê.");
                            var cap = new[] { (I:0,J:1,K:2), (I:0,J:2,K:1), (I:1,J:2,K:0) }
                                .OrderBy(p => c[p.I].CoordinateSystem.BasisZ.DotProduct(c[p.J].CoordinateSystem.BasisZ)).First();
                            fitting = doc.Create.NewTeeFitting(c[cap.I],c[cap.J],c[cap.K]);
                        }
                        else throw new InvalidOperationException("Nhiều hơn ba đầu cùng vị trí.");
                        doc.Regenerate();
                        if (gan.Where((x,i) => !KhopSauKhiNoi(x.E,x.P,xa[i],fitting)).Any())
                            throw new InvalidOperationException("Phụ kiện làm đổi điểm đầu hoặc cuối theo CAD.");
                        if (sub.Commit() != TransactionStatus.Committed) throw new InvalidOperationException("Revit không chấp nhận mối nối.");
                        if (fitting != null) kq.PhuKien++;
                    }
                    catch (Exception ex) when (!(ex is OutOfMemoryException))
                    {
                        if (sub.GetStatus() == TransactionStatus.Started) sub.RollBack();
                        kq.CanKiem.Add(string.Join("/",gan.Select(x => Compat.Id(x.E.Id))) + " · " + ex.Message);
                    }
                }
            }
        }

        /// <summary>Vị trí đầu còn lại của ống lúc này. Nút trước có thể đã thu đầu đó, nên không lấy điểm CAD.</summary>
        static XYZ DauKia(Connector dau) => ((MEPCurve)dau.Owner).ConnectorManager.Connectors.Cast<Connector>()
            .Single(v => v.ConnectorType == ConnectorType.End && v.Id != dau.Id).Origin;

        static (double X, double Y, double Z) DiemMm(XYZ p) => (p.X*Ft, p.Y*Ft, p.Z*Ft);

        /// <summary>Phụ kiện chiếm chỗ nên đầu ống được thu dọc theo tim CAD. Tim lệch, đầu kia dịch hoặc đầu ống chưa nối vào phụ kiện thì không đạt.</summary>
        /// <param name="xaTruoc">Đầu kia của ống ngay trước khi nối (<see cref="DauKia"/>).</param>
        /// <param name="banKinhChinh">Khởi thủy: bán kính ống chính. Nút nằm trên tim ống chính, ngoài thân phụ kiện tối đa một bán kính.</param>
        static bool KhopSauKhiNoi(MEPCurve e, XYZ nut, XYZ xaTruoc, FamilyInstance fitting, double? banKinhChinh = null)
        {
            if (DungOngGioCad.KhopDiemCad(e,new[]{nut,xaTruoc})) return true;
            if (fitting == null || (banKinhChinh.HasValue && !NamTrongPhuKien(fitting,nut,banKinhChinh.Value))) return false;
            var ports = e.ConnectorManager.Connectors.Cast<Connector>().Where(x=>x.ConnectorType==ConnectorType.End)
                .OrderBy(x=>x.Origin.DistanceTo(xaTruoc)).ToArray();
            return ports.Length == 2 && TimSauNoi.Giu(DiemMm(nut),DiemMm(xaTruoc),DiemMm(ports[1].Origin),DiemMm(ports[0].Origin)) &&
                ports[1].IsConnected && ports[1].AllRefs.Cast<Connector>().Any(y=>y.Owner.Id==fitting.Id);
        }

        static bool NamTrongPhuKien(FamilyInstance fitting, XYZ nut, double buBanKinh)
        {
            var box = fitting?.get_BoundingBox(null);
            if (box == null) return false;
            var p = box.Transform.Inverse.OfPoint(nut);
            double tol = 2/Ft + buBanKinh;
            return p.X >= box.Min.X-tol && p.X <= box.Max.X+tol && p.Y >= box.Min.Y-tol && p.Y <= box.Max.Y+tol &&
                p.Z >= box.Min.Z-tol && p.Z <= box.Max.Z+tol;
        }

        static bool KhopNhanhDaNoi(MEPCurve ong, Doan cad, double z)
        {
            var a = new XYZ(cad.A.X,cad.A.Y,z);
            var b = new XYZ(cad.B.X,cad.B.Y,z);
            var u = (b-a).Normalize();
            var ports = ong.ConnectorManager.Connectors.Cast<Connector>().Where(x=>x.ConnectorType==ConnectorType.End)
                .OrderBy(x=>(x.Origin-a).DotProduct(u)).ToArray();
            if (ports.Length!=2 || ports.Any(x=>(x.Origin-a).CrossProduct(u).GetLength()>0.2/Ft)) return false;
            double t0=(ports[0].Origin-a).DotProduct(u), t1=(ports[1].Origin-a).DotProduct(u);
            double length=a.DistanceTo(b);
            if (t0 < -0.2/Ft || t1 > length+0.2/Ft || t1-t0 < length/2) return false;
            return KhopDauDaNoi(ports[0],a) && KhopDauDaNoi(ports[1],b);
        }

        static bool KhopDauDaNoi(Connector port, XYZ nut)
        {
            if (Gan(port.Origin,nut)) return true;
            if (!port.IsConnected) return false;
            foreach (Connector sibling in port.AllRefs)
            {
                var fitting = sibling.Owner as FamilyInstance;
                if (sibling.ConnectorType != ConnectorType.End || fitting?.Category == null ||
                    (Compat.Id(fitting.Category.Id)!=(long)BuiltInCategory.OST_PipeFitting &&
                     Compat.Id(fitting.Category.Id)!=(long)BuiltInCategory.OST_CableTrayFitting) || !port.IsConnectedTo(sibling))
                    continue;
                var lienKet = fitting.MEPModel?.ConnectorManager?.Connectors.Cast<Connector>()
                    .Where(x=>x.Id!=sibling.Id && x.IsConnected).SelectMany(x=>x.AllRefs.Cast<Connector>())
                    .Where(x=>x.Owner.Id!=port.Owner.Id && x.Owner is MEPCurve).ToArray();
                if (lienKet==null || lienKet.Length==0) continue;
                if (NamTrongPhuKien(fitting,nut,0)) return true;
                // Cút đặt chéo 45° với trục dự án có nút nằm ngoài hộp bao. Nút vẫn đúng khi là giao của hai tim ống.
                var timNay=(port.Owner.Location as LocationCurve)?.Curve as Line;
                if (timNay!=null && timNay.IsBound && lienKet.Select(x=>(x.Owner.Location as LocationCurve)?.Curve).OfType<Line>()
                    .Any(x=>x.IsBound && TimSauNoi.GiaoTaiNut(DiemMm(nut),DiemMm(timNay.GetEndPoint(0)),DiemMm(timNay.GetEndPoint(1)),
                        DiemMm(x.GetEndPoint(0)),DiemMm(x.GetEndPoint(1))))) return true;
                // Mặt đai khởi thủy nằm ngoài tim ống chính. Chỉ bù bán kính khi tim CAD
                // nằm trên tim của chính ống kia đã nối vật lý với phụ kiện.
                foreach (var link in lienKet)
                {
                    var line=(link.Owner.Location as LocationCurve)?.Curve as Line;
                    if (line==null || !line.IsBound || !NamTrongTim(nut,line.GetEndPoint(0),line.GetEndPoint(1))) continue;
                    double radius=(link.Owner.get_Parameter(BuiltInParameter.RBS_PIPE_OUTER_DIAMETER)?.AsDouble() ?? 0)/2;
                    if (radius>0 && NamTrongPhuKien(fitting,nut,radius)) return true;
                }
            }
            return false;
        }

        static void NoiKhoiThuy(Document doc, MEPCurve nhanh, XYZ p,
            List<(MEPCurve E, XYZ A, XYZ B)> created, KetQua kq)
        {
            var chinh = created.Where(x => x.E.Id != nhanh.Id && NamTrongTim(p,x.A,x.B)).ToArray();
            if (chinh.Length == 0) return;
            using (var sub = new SubTransaction(doc))
            {
                sub.Start();
                try
                {
                    if (chinh.Length != 1) throw new InvalidOperationException("Có nhiều ống chính cùng vị trí.");
                    var port = Dau(nhanh,p);
                    var xa = DauKia(port);
                    var fitting = doc.Create.NewTakeoffFitting(port,chinh[0].E);
                    doc.Regenerate();
                    if (fitting == null || !DungOngGioCad.KhopDiemCad(chinh[0].E,new[]{chinh[0].A,chinh[0].B}))
                        throw new InvalidOperationException("Khởi thủy làm đổi tim hoặc đầu mút ống chính.");
                    var refs = fitting.MEPModel?.ConnectorManager?.Connectors.Cast<Connector>()
                        .Where(x=>x.IsConnected).SelectMany(x=>x.AllRefs.Cast<Connector>()).Select(x=>x.Owner.Id).ToArray();
                    if (refs == null || !refs.Contains(nhanh.Id) || !refs.Contains(chinh[0].E.Id))
                        throw new InvalidOperationException("Khởi thủy chưa nối vật lý với cả hai ống.");
                    double banKinh = (chinh[0].E.get_Parameter(BuiltInParameter.RBS_PIPE_OUTER_DIAMETER)?.AsDouble() ?? 0)/2;
                    if (!KhopSauKhiNoi(nhanh,p,xa,fitting,banKinh))
                        throw new InvalidOperationException("Khởi thủy làm lệch trục nhánh hoặc dịch đầu nhánh ngoài vùng nối.");
                    if (sub.Commit() != TransactionStatus.Committed) throw new InvalidOperationException("Revit không chấp nhận khởi thủy.");
                    kq.PhuKien++;
                }
                catch (Exception ex) when (!(ex is OutOfMemoryException))
                {
                    if (sub.GetStatus() == TransactionStatus.Started) sub.RollBack();
                    kq.CanKiem.Add($"{Compat.Id(nhanh.Id)} · khởi thủy · {ex.Message}");
                }
            }
        }

        static void DatDauPhun(Document doc, Level tang, ElementId kieu, ElementId he, IEnumerable<XYZ> marks,
            List<(MEPCurve E, XYZ A, XYZ B)> created, KetQua kq, NoiDauPhun cach, FamilySymbol mau, double lech)
        {
            var ends = created.SelectMany(x => new[]{(x.E,P:x.A,Q:x.B),(x.E,P:x.B,Q:x.A)}).ToArray();
            foreach (var mark in marks)
            {
                var candidates = ends.Where(e => Gan(MatBang(e.P),mark,50)).ToArray();
                string where = FormattableString.Invariant($"Đầu phun X={mark.X*Ft:0.#}, Y={mark.Y*Ft:0.#}");
                if (created.Count == 0) return;
                if (candidates.Length != 1)
                {
                    kq.CanKiem.Add($"{where} · cần đúng một đầu ống nhánh gần ký hiệu.");
                    continue;
                }
                var end = candidates[0];
                var target = cach == NoiDauPhun.OngDung ? end.P + XYZ.BasisZ * (lech/Ft) : end.P;
                using (var sub = new SubTransaction(doc))
                {
                    sub.Start();
                    try
                    {
                        if (mau.Family.FamilyPlacementType != FamilyPlacementType.OneLevelBased)
                            throw new InvalidOperationException("Family đầu phun cần là loại đặt theo tầng, không cần host.");
                        var port = Dau(end.E,end.P);
                        if (port.IsConnected) throw new InvalidOperationException("Đầu ống nhánh đã có kết nối.");
                        var dauConLai = DauKia(port);
                        if (!mau.IsActive) { mau.Activate(); doc.Regenerate(); }
                        var head = doc.Create.NewFamilyInstance(target,mau,tang,Autodesk.Revit.DB.Structure.StructuralType.NonStructural);
                        doc.Regenerate();
                        Connector Head() => head.MEPModel?.ConnectorManager?.Connectors.Cast<Connector>()
                            .SingleOrDefault(p => p.ConnectorType == ConnectorType.End && p.Domain == Domain.DomainPiping);
                        var input = Head() ?? throw new InvalidOperationException("Family cần đúng một đầu nối ống.");
                        ElementTransformUtils.MoveElement(doc,head.Id,target-input.Origin);
                        doc.Regenerate();
                        input = Head();
                        if (input.Shape != ConnectorProfileType.Round)
                            throw new InvalidOperationException("Connector đầu phun cần là dạng tròn.");
                        Connector mate = port;
                        FamilyInstance elbow = null;
                        Pipe riser = null;
                        if (cach == NoiDauPhun.OngDung)
                        {
                            var canHuong = lech > 0 ? -XYZ.BasisZ : XYZ.BasisZ;
                            if (input.CoordinateSystem.BasisZ.DotProduct(canHuong) < 0.9999)
                                throw new InvalidOperationException("Hướng connector đầu phun không khớp chiều lên hoặc xuống của ống đứng.");
                            riser = Pipe.Create(doc,he,kieu,tang.Id,end.P,target);
                            if (riser.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM)?.Set(input.Radius*2) != true)
                                throw new InvalidOperationException("Không đặt được đường kính của ống đứng.");
                            doc.Regenerate();
                            elbow = doc.Create.NewElbowFitting(port,Dau(riser,end.P));
                            doc.Regenerate();
                            mate = Dau(riser,target);
                        }
                        else
                        {
                            var huong = input.CoordinateSystem.BasisZ;
                            var canHuong = -mate.CoordinateSystem.BasisZ;
                            if (Math.Abs(huong.Z) < 0.001 && Math.Abs(canHuong.Z) < 0.001)
                            {
                                double angle = Math.Atan2(huong.CrossProduct(canHuong).Z,huong.DotProduct(canHuong));
                                if (Math.Abs(angle) > 0.00001)
                                {
                                    ElementTransformUtils.RotateElement(doc,head.Id,Line.CreateBound(target,target+XYZ.BasisZ),angle);
                                    doc.Regenerate();
                                    input = Head();
                                }
                            }
                        }
                        if (!Gan(input.Origin,mate.Origin) || input.Shape != ConnectorProfileType.Round ||
                            mate.Shape != ConnectorProfileType.Round || Math.Abs(input.Radius-mate.Radius) > 0.05/Ft ||
                            input.CoordinateSystem.BasisZ.DotProduct(mate.CoordinateSystem.BasisZ) > -0.9999)
                            throw new InvalidOperationException("Hướng hoặc cỡ connector của đầu phun chưa khớp kiểu nối đã chọn.");
                        mate.ConnectTo(input);
                        doc.Regenerate();
                        input = Head();
                        if (!input.IsConnected) throw new InvalidOperationException("Đầu phun chưa nối vật lý với ống.");
                        if (!Gan(input.Origin,target) || !KhopSauKhiNoi(end.E,end.P,dauConLai,elbow))
                            throw new InvalidOperationException("Kết nối làm dịch vị trí CAD của đầu phun hoặc ống nhánh.");
                        if (sub.Commit() != TransactionStatus.Committed)
                            throw new InvalidOperationException("Revit không chấp nhận đầu phun ở vị trí này.");
                        kq.DauPhun++;
                        if (riser != null) kq.Ong.Add(riser);
                        if (elbow != null) kq.PhuKien++;
                    }
                    catch (Exception ex) when (!(ex is OutOfMemoryException))
                    {
                        if (sub.GetStatus() == TransactionStatus.Started) sub.RollBack();
                        kq.CanKiem.Add($"{where} · {ex.Message}");
                    }
                }
            }
        }
    }
}
