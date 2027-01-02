using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.ExtensibleStorage;
using Autodesk.Revit.UI;
using XMEP.Core.Luat;
using XMEP.Revit.Khung;
using Panel = System.Windows.Controls.Panel;
using ComboBox = System.Windows.Controls.ComboBox;
using TextBox = System.Windows.Controls.TextBox;
using UiWindow = System.Windows.Window;

namespace XMEP.Revit.Lenh
{
    [Transaction(TransactionMode.Manual)]
    public sealed class DungOngGioCad : IExternalCommand
    {
        internal static readonly Guid MaPhanTu = new Guid("BBBEB649-A1D3-4D69-9CB6-AEE7269A06DD");
        internal const string Ten = "Dựng hình 3D";
        static readonly double BatDiem = 2 / TuyenOngGioCad.Ft;

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var app = data.Application;
            var ui = app.ActiveUIDocument;
            if (ui == null || ui.Document.IsFamilyDocument) return Result.Cancelled;
            var w = new LuaChon(app, ui);
            w.ShowDialog();
            return w.DaDung ? Result.Succeeded : Result.Cancelled;
        }

        internal sealed class KetQua
        {
            public int BoTrung, MoiNoiDaLam;
            public readonly List<Duct> Ong = new List<Duct>();
            public readonly List<FamilyInstance> ThietBi = new List<FamilyInstance>();
            public readonly Dictionary<string, FamilyInstance> ThietBiVuaDat = new Dictionary<string, FamilyInstance>();
            public readonly HashSet<string> ThietBiDaCo = new HashSet<string>();
            public readonly List<ElementId> PhuKien = new List<ElementId>();
            public readonly List<string> CanKiem = new List<string>();
        }

        sealed class Dau
        {
            public Duct Ong;
            public XYZ P;
            public string Id;
            public string Layer;
            public bool Dung;
            public bool TuNhan;
            public ElementId He;
        }

        internal static KetQua Dung(Document doc, MechanicalSystemType he, DuctType kieu, Level muc, IReadOnlyList<TuyenOngGioCad.Doan> ds)
            => DungKemThietBi(doc, he, kieu, null, muc, ds, Array.Empty<DatThietBiGioCad.ThietBi>());

        internal static KetQua DungKemThietBi(Document doc, MechanicalSystemType he, DuctType kieu, DuctType kieuTron,
            Level muc, IReadOnlyList<TuyenOngGioCad.Doan> ds, IReadOnlyList<DatThietBiGioCad.ThietBi> thietBi)
            => DungNoiOng(doc, he, kieu, kieuTron, muc, ds, thietBi, giuDiemCad: false);

        static KetQua DungNoiOng(Document doc, MechanicalSystemType he, DuctType kieu, DuctType kieuTron,
            Level muc, IReadOnlyList<TuyenOngGioCad.Doan> ds, IReadOnlyList<DatThietBiGioCad.ThietBi> thietBi,
            bool giuDiemCad)
        {
            return DungNoiOngCoBien(doc, he, kieu, kieuTron, muc, ds, thietBi, giuDiemCad, Array.Empty<GanChuOngGioCad.MoiNoiBien>());
        }

        static KetQua DungNoiOngCoBien(Document doc, MechanicalSystemType he, DuctType kieu, DuctType kieuTron,
            Level muc, IReadOnlyList<TuyenOngGioCad.Doan> ds, IReadOnlyList<DatThietBiGioCad.ThietBi> thietBi,
            bool giuDiemCad, IReadOnlyList<GanChuOngGioCad.MoiNoiBien> noiBien, double haMiengMm = 0,
            IReadOnlyList<GanChuOngGioCad.DauNhanhBien> dauNhanh = null)
        {
            var ketQua = new KetQua();
            var ends = new List<Dau>();
            var schema = Schema.Lookup(MaPhanTu);
            if (schema == null)
            {
                var builder = new SchemaBuilder(MaPhanTu);
                builder.SetSchemaName("XMEP_CadDuctGeometry");
                builder.SetReadAccessLevel(AccessLevel.Public);
                builder.SetWriteAccessLevel(AccessLevel.Public);
                builder.AddSimpleField("Geometry", typeof(string));
                schema = builder.Finish();
            }
            var field = schema.GetField("Geometry");
            // một khoá có thể nằm trên nhiều ống: Revit chép cả dấu vết khi người dùng copy ống
            var dauVet = new Dictionary<string, List<Duct>>(StringComparer.Ordinal);
            var ongCu = new List<(Duct Ong, XYZ A, XYZ B, double CaoMm)>();
            var trucCad = new Dictionary<ElementId, XYZ[]>();
            var ongTheoNet = new Dictionary<string, Duct>(StringComparer.Ordinal);

            void GhiDau(Duct ong, TuyenOngGioCad.Doan net, XYZ p, ElementId heId)
            {
                ends.Add(new Dau { Ong = ong, P = p, Id = net.Id, Layer = net.Layer,
                    Dung = net.TimCuoiMm.HasValue, TuNhan = net.HeRevit != null, He = heId });
            }
            foreach (var d in new FilteredElementCollector(doc).OfClass(typeof(Duct)).Cast<Duct>())
            {
                if ((d.Location as LocationCurve)?.Curve is Line truc && truc.IsBound)
                    ongCu.Add((d, truc.GetEndPoint(0), truc.GetEndPoint(1), CaoOngMm(d)));
                var mark = d.GetEntity(schema);
                if (mark.IsValid())
                {
                    var key = mark.Get<string>(field);
                    if (string.IsNullOrEmpty(key)) continue;
                    if (!dauVet.TryGetValue(key, out var cungKhoa)) dauVet.Add(key, cungKhoa = new List<Duct>());
                    cungKhoa.Add(d);
                }
            }
            using (var nhom = new TransactionGroup(doc, "XMEP - Dựng ống gió CAD"))
            {
                nhom.Start();
                using (var tx = new Transaction(doc, "Dựng đoạn ống"))
                {
                    tx.Start();
                    var opts = tx.GetFailureHandlingOptions();
                    opts.SetClearAfterRollback(true);
                    tx.SetFailureHandlingOptions(opts);

                    foreach (var n in ds)
                    {
                        double z = muc.ProjectElevation + n.TimMm / TuyenOngGioCad.Ft;
                        var a = new XYZ(n.A.X, n.A.Y, z);
                        var b = new XYZ(n.B.X, n.B.Y, muc.ProjectElevation + n.CotCuoiMm / TuyenOngGioCad.Ft);
                        var loai = n.KieuRevit ?? (n.Tron ? kieuTron : kieu);
                        var heId = (n.HeRevit ?? he).Id;
                        var key = KhoaHinhHoc(a, b, n, heId, loai.Id);
                        if (dauVet.TryGetValue(key, out var cungKhoa))
                        {
                            var coSan = cungKhoa.FirstOrDefault(x => ConTrenTimCad(x, a, b));
                            if (coSan == null)
                            {
                                ketQua.CanKiem.Add($"{n.Id} · ống Revit {Compat.Id(cungKhoa[0].Id)} dựng từ nét này đã bị dời khỏi tim CAD. Không dựng thêm. Đưa ống về chỗ cũ hoặc xoá rồi dựng lại.");
                                continue;
                            }
                            ketQua.BoTrung++;
                            if (!string.IsNullOrEmpty(n.Id)) ongTheoNet[n.Id] = coSan;
                            // Bản dựng trước có thể còn đầu hở tại đúng tim CAD.
                            // Dùng lại ID cũ để nối, chỉ nhận đầu hở trùng vị trí gốc.
                            if (giuDiemCad && !trucCad.ContainsKey(coSan.Id) && GiuTrucCad(coSan, new[] { a, b }))
                            {
                                trucCad.Add(coSan.Id, new[] { a, b });
                                var dauMo = coSan.ConnectorManager.Connectors.Cast<Connector>()
                                    .Where(c => c.ConnectorType == ConnectorType.End && !c.IsConnected).ToArray();
                                if (dauMo.Any(c => c.Origin.DistanceTo(a) <= BatDiem)) GhiDau(coSan, n, a, heId);
                                if (dauMo.Any(c => c.Origin.DistanceTo(b) <= BatDiem)) GhiDau(coSan, n, b, heId);
                            }
                            continue;
                        }
                        // đổi cỡ trong CAD làm khoá khác đi, ống cũ vẫn còn đó. Cốt đáy / đỉnh giữ nguyên thì tim lệch theo chiều cao, nên coi là trùng khi hai
                        // thân ống còn đâm nhau
                        double caoMm = n.Tron ? n.W : n.H;
                        var trung = ongCu.Where(x => TimOngTrung.Chong(DiemMm(a), DiemMm(b), DiemMm(x.A), DiemMm(x.B),
                            Math.Max(TimOngTrung.SaiSoMm, (caoMm + x.CaoMm) / 2 - TimOngTrung.SaiSoMm)) > 0).Select(x => Compat.Id(x.Ong.Id)).ToArray();
                        if (trung.Length > 0)
                        {
                            ketQua.CanKiem.Add($"{n.Id} · đã có ống Revit {string.Join(", ", trung.Take(3))}{(trung.Length > 3 ? "…" : "")} cùng tim và cao độ, khác cỡ, kiểu hoặc chiều dài. Không dựng thêm. Sửa ống cũ hoặc xoá rồi dựng lại.");
                            continue;
                        }
                        var d = Duct.Create(doc, heId, loai.Id, muc.Id, a, b);
                        dauVet.Add(key, new List<Duct> { d });
                        if (!string.IsNullOrEmpty(n.Id)) ongTheoNet[n.Id] = d;
                        trucCad.Add(d.Id, new[] { a, b });
                        var mark = new Entity(schema);
                        mark.Set<string>(field, key);
                        d.SetEntity(mark);
                        bool DatCo(BuiltInParameter p, double mm) => d.get_Parameter(p)?.Set(mm / TuyenOngGioCad.Ft) == true;
                        if (n.Tron ? !DatCo(BuiltInParameter.RBS_CURVE_DIAMETER_PARAM, n.W) :
                            !(DatCo(BuiltInParameter.RBS_CURVE_WIDTH_PARAM, n.W) && DatCo(BuiltInParameter.RBS_CURVE_HEIGHT_PARAM, n.H)))
                            throw new InvalidOperationException($"Không đặt được kích thước {n.W}×{n.H} ở nét {n.Id}.");
                        ketQua.Ong.Add(d);
                        GhiDau(d, n, a, heId);
                        GhiDau(d, n, b, heId);
                    }

                    doc.Regenerate();
                    XoayTietDienOngDung(doc, ends.Where(x => ketQua.Ong.Contains(x.Ong)).ToList());
                    if (tx.Commit() != TransactionStatus.Committed)
                        throw new InvalidOperationException("Revit đã hoàn tác các đoạn ống.");
                }


                // Chỉ nối đầu mút trùng XYZ và cùng hệ. Tuyến từ luồng cũ tiếp tục dùng cùng layer.
                // Giao nhau giữa thân tuyến hoặc khác tầng giữ nguyên để kiểm.
                var daXet = new HashSet<Dau>();
                foreach (var e in ends)
                {
                    if (!daXet.Add(e)) continue;
                    var gan = ends.Where(x => !daXet.Contains(x) && (e.TuNhan ? x.He == e.He : x.Layer == e.Layer) && x.Ong.Id != e.Ong.Id && x.P.DistanceTo(e.P) <= BatDiem).ToList();
                    double coKheCad = 0;
                    if (gan.Count == 0)
                    {
                        foreach (var m in noiBien)
                        {
                            double GanXY(XYZ x, XYZ y) => new XYZ(x.X - y.X, x.Y - y.Y, 0).GetLength();
                            bool dauA = e.Id == m.A && GanXY(e.P, m.Pa) <= BatDiem;
                            bool dauB = e.Id == m.B && GanXY(e.P, m.Pb) <= BatDiem;
                            if (!dauA && !dauB) continue;
                            var kia = ends.FirstOrDefault(x => !daXet.Contains(x) && x.He == e.He && x.Id == (dauA ? m.B : m.A) &&
                                GanXY(x.P, dauA ? m.Pb : m.Pa) <= BatDiem);
                            if (kia == null) continue;
                            gan.Add(kia);
                            coKheCad = m.Pa.DistanceTo(m.Pb) + BatDiem;
                            break;
                        }
                    }
                    if (gan.Count == 0) continue;
                    foreach (var x in gan) daXet.Add(x);
                    gan.Insert(0, e);
                    if (gan.Count > 3)
                    {
                        ketQua.CanKiem.Add($"{e.Id} · Có hơn 3 đầu tại một điểm.");
                        continue;
                    }
                    using (var moiNoi = new TransactionGroup(doc, "Nối ống gió"))
                    using (var sub = new Transaction(doc, "Đặt phụ kiện ống gió"))
                    {
                        moiNoi.Start();
                        sub.Start();
                        var options = sub.GetFailureHandlingOptions();
                        options.SetClearAfterRollback(true);
                        sub.SetFailureHandlingOptions(options);
                        try
                        {
                            var c = gan.Select(DauNoi).ToArray();
                            if (c.Any(x => x.IsConnected)) throw new InvalidOperationException("Có đầu đã nối.");
                            var trucTruoc = giuDiemCad
                                ? gan.Select(x => LayDiemTruc(x.Ong)).ToArray()
                                : null;
                            FamilyInstance fitting = null;
                            if (c.Length == 3)
                            {
                                var cap = new[] { (A: 0, B: 1, C: 2), (A: 0, B: 2, C: 1), (A: 1, B: 2, C: 0) }
                                    .OrderBy(x => c[x.A].CoordinateSystem.BasisZ.DotProduct(c[x.B].CoordinateSystem.BasisZ)).First();
                                fitting = doc.Create.NewTeeFitting(c[cap.A], c[cap.B], c[cap.C]);
                            }
                            else
                            {
                                var tol = 0.01 / TuyenOngGioCad.Ft;
                                bool cungCo = c[0].Shape == c[1].Shape && (c[0].Shape == ConnectorProfileType.Round
                                    ? Math.Abs(c[0].Radius - c[1].Radius) < tol
                                    : Math.Abs(c[0].Width - c[1].Width) < tol && Math.Abs(c[0].Height - c[1].Height) < tol);
                                bool thang = c[0].CoordinateSystem.BasisZ.DotProduct(c[1].CoordinateSystem.BasisZ) < -0.9999;
                                if (!thang) fitting = doc.Create.NewElbowFitting(c[0], c[1]);
                                else if (!cungCo)
                                {
                                    fitting = doc.Create.NewTransitionFitting(c[0], c[1]);
                                    if (giuDiemCad)
                                    {
                                        doc.Regenerate();
                                        for (int i = 0; i < gan.Count; i++)
                                            ChinhTrucCon(doc, gan[i], trucTruoc[i], trucCad[gan[i].Ong.Id]);
                                    }
                                }
                                else c[0].ConnectTo(c[1]);
                            }
                            if (sub.Commit() != TransactionStatus.Committed) throw new InvalidOperationException("Revit không chấp nhận phụ kiện.");
                            if (giuDiemCad)
                            {

                                for (int i = 0; i < gan.Count; i++)
                                {
                                    var dau = gan[i];
                                    var moi = DauNoi(dau);
                                    bool daNoi = fitting == null
                                        ? CungDauVatLy(moi, DauNoi(gan[1 - i]))
                                        : moi.AllRefs.Cast<Connector>().Any(x => x.Owner.Id == fitting.Id && CungDauVatLy(moi, x));
                                    if (!daNoi || !GiuTrucTaiMoiNoi(dau, trucTruoc[i], fitting != null, coKheCad) ||
                                        !GiuTrucCad(dau.Ong, trucCad[dau.Ong.Id]))
                                        throw new InvalidOperationException("Phụ kiện không giữ được tim CAD hoặc đầu nối vật lý.");
                                }
                            }

                            if (moiNoi.Assimilate() != TransactionStatus.Committed)
                                throw new InvalidOperationException("Revit không lưu được mối nối.");
                            ketQua.MoiNoiDaLam++;
                            if (fitting != null) ketQua.PhuKien.Add(fitting.Id);
                        }
                        catch (Exception ex) when (!(ex is OutOfMemoryException))
                        {
                            if (sub.GetStatus() == TransactionStatus.Started) sub.RollBack();
                            if (moiNoi.GetStatus() == TransactionStatus.Started) moiNoi.RollBack();
                            ketQua.CanKiem.Add(string.Join("/", gan.Select(x => x.Id)) + " · " + ex.Message);
                        }
                    }
                }
                if (giuDiemCad && dauNhanh != null)
                    foreach (var m in dauNhanh)
                        NoiNhanhCad(doc, m, ongTheoNet, trucCad, ketQua);
                if (giuDiemCad && ends.Select(x => x.Ong).Distinct().Any(ong => !GiuTrucCad(ong, trucCad[ong.Id])))
                    throw new InvalidOperationException("Revit làm lệch tim CAD sau khi ghép phụ kiện. Đã hoàn tác lần dựng.");
                if (thietBi.Count > 0)
                    DatThietBiGioCad.Dat(doc, muc, thietBi, ketQua,
                        trucCad.Keys.Select(doc.GetElement).OfType<Duct>().ToArray(), haMiengMm, kieuTron);
                if (nhom.Assimilate() != TransactionStatus.Committed)
                    throw new InvalidOperationException("Revit không lưu được kết quả dựng.");
            }
            return ketQua;
        }

        static void NoiNhanhCad(Document doc, GanChuOngGioCad.DauNhanhBien m,
            Dictionary<string, Duct> ongTheoNet, Dictionary<ElementId, XYZ[]> trucCad, KetQua kq)
        {
            if (!ongTheoNet.TryGetValue(m.Nhanh, out var nhanh) || !ongTheoNet.TryGetValue(m.Chinh, out var chinh) ||
                !trucCad.ContainsKey(nhanh.Id) || !trucCad.ContainsKey(chinh.Id)) return;
            var (a, b) = LayDiemTruc(nhanh);
            var p = new XYZ(m.DauNhanh.X, m.DauNhanh.Y, a.Z);
            var q = new XYZ(m.MatOngChinh.X, m.MatOngChinh.Y, a.Z);
            bool dau = a.DistanceTo(p) < b.DistanceTo(p);
            var xa = dau ? b : a;
            var cong = nhanh.ConnectorManager.Connectors.Cast<Connector>().FirstOrDefault(c =>
                c.ConnectorType == ConnectorType.End && !c.IsConnected && c.Origin.DistanceTo(p) <= BatDiem);
            if (cong == null) return;

            using (var nhom = new TransactionGroup(doc, "Nối nhánh từ biên CAD"))
            using (var tx = new Transaction(doc, "Đặt chân rẽ theo CAD"))
            {
                nhom.Start();
                tx.Start();
                var fail = new BatLoiRevit();
                var opts = tx.GetFailureHandlingOptions();
                opts.SetFailuresPreprocessor(fail);
                opts.SetClearAfterRollback(true);
                tx.SetFailureHandlingOptions(opts);
                try
                {
                    ((LocationCurve)nhanh.Location).Curve = dau ? Line.CreateBound(q, xa) : Line.CreateBound(xa, q);
                    doc.Regenerate();
                    var moi = doc.Create.NewTakeoffFitting(DauNoi(new Dau { Ong = nhanh, P = q }), chinh);
                    if (tx.Commit() != TransactionStatus.Committed)
                        throw new InvalidOperationException(CauRevit.Dau + CauRevit.Ngan(fail.Loi.Select(x => x.NoiDung)));
                    var capNoi = moi.MEPModel.ConnectorManager.Connectors.Cast<Connector>()
                        .Where(c => c.ConnectorType != ConnectorType.Logical && c.IsConnected)
                        .SelectMany(c => c.AllRefs.Cast<Connector>()
                            .Where(refNoi => refNoi.ConnectorType != ConnectorType.Logical && c.IsConnectedTo(refNoi))
                            .Select(refNoi => (Cong: c, ThamChieu: refNoi))).ToArray();
                    bool daNoiNhanh = capNoi.Any(x => x.ThamChieu.Owner.Id == nhanh.Id &&
                        CungDauVatLy(x.Cong, x.ThamChieu));
                    // Cổng mặt bên của ống chính và cổng chân rẽ có thể khác gốc trong Revit.
                    // Kiểm liên kết vật lý theo đúng ID ống và kiểm tim CAD riêng bên dưới.
                    bool daNoiChinh = capNoi.Any(x => x.ThamChieu.Owner.Id == chinh.Id);
                    if (!daNoiNhanh || !daNoiChinh)
                        throw new InvalidOperationException($"Revit chưa nối vật lý với {(daNoiNhanh ? "ống chính" : "ống nhánh")}.");
                    if (!GiuTrucCad(nhanh, trucCad[nhanh.Id]) || !GiuTrucCad(chinh, trucCad[chinh.Id]) ||
                        !KhopDiemCad(nhanh, new[] { xa }))
                        throw new InvalidOperationException("Chân rẽ làm lệch tim CAD hoặc dịch đầu đối diện của ống nhánh.");
                    if (nhom.Assimilate() != TransactionStatus.Committed)
                        throw new InvalidOperationException("Revit không lưu được chân rẽ.");
                    kq.PhuKien.Add(moi.Id);
                    kq.MoiNoiDaLam++;
                }
                catch (Exception ex) when (!(ex is OutOfMemoryException))
                {
                    if (tx.GetStatus() == TransactionStatus.Started) tx.RollBack();
                    if (nhom.GetStatus() == TransactionStatus.Started) nhom.RollBack();
                    kq.CanKiem.Add($"{m.Nhanh}/{m.Chinh} · chân rẽ CAD {m.Vien} · {ex.Message}");
                }
            }
        }
        static (double X, double Y, double Z) DiemMm(XYZ p) => (p.X * TuyenOngGioCad.Ft, p.Y * TuyenOngGioCad.Ft, p.Z * TuyenOngGioCad.Ft);

        static double CaoOngMm(Duct d) => (d.get_Parameter(BuiltInParameter.RBS_CURVE_HEIGHT_PARAM)?.AsDouble() ??
            d.get_Parameter(BuiltInParameter.RBS_CURVE_DIAMETER_PARAM)?.AsDouble() ?? 0) * TuyenOngGioCad.Ft;

        static bool ConTrenTimCad(Duct ong, XYZ a, XYZ b)
        {
            if (!((ong.Location as LocationCurve)?.Curve is Line truc) || !truc.IsBound) return false;
            return TimOngTrung.ConTrenTim(DiemMm(a), DiemMm(b), DiemMm(truc.GetEndPoint(0)), DiemMm(truc.GetEndPoint(1)));
        }

        static (XYZ A, XYZ B) LayDiemTruc(Duct ong)
        {
            var line = ((LocationCurve)ong.Location).Curve;
            return (line.GetEndPoint(0), line.GetEndPoint(1));
        }

        static bool GiuTrucCad(Duct ong, XYZ[] tim)
        {
            var u = (tim[1] - tim[0]).Normalize();
            var (a, b) = LayDiemTruc(ong);
            return (a - tim[0]).CrossProduct(u).GetLength() <= 0.2 / TuyenOngGioCad.Ft &&
                   (b - tim[0]).CrossProduct(u).GetLength() <= 0.2 / TuyenOngGioCad.Ft;
        }

        static void ChinhTrucCon(Document doc, Dau dau, (XYZ A, XYZ B) truoc, XYZ[] tim)
        {
            if (GiuTrucCad(dau.Ong, tim)) return;
            var u = (tim[1] - tim[0]).Normalize();
            var (a, b) = truoc;
            bool ganA = a.DistanceTo(dau.P) <= b.DistanceTo(dau.P);
            var xa = ganA ? b : a;
            var gan = DauNoi(dau).Origin;
            var chieu = tim[0] + u * (gan - tim[0]).DotProduct(u);
            if (chieu.DistanceTo(xa) <= doc.Application.ShortCurveTolerance) return;
            var viTri = (LocationCurve)dau.Ong.Location;
            viTri.Curve = ganA ? Line.CreateBound(chieu, xa) : Line.CreateBound(xa, chieu);
            doc.Regenerate();
        }
        static bool GiuTrucTaiMoiNoi(Dau dau, (XYZ A, XYZ B) truoc, bool coPhuKien, double coKheCad)
        {
            var sau = (dau.Ong.Location as LocationCurve)?.Curve as Line;
            if (sau == null || !sau.IsBound) return false;
            const double saiSo = 0.2 / TuyenOngGioCad.Ft;
            var (a, b) = truoc;
            if (b.DistanceTo(dau.P) < a.DistanceTo(dau.P)) (a, b) = (b, a);
            var c = sau.GetEndPoint(0);
            var d = sau.GetEndPoint(1);
            if (c.DistanceTo(b) < d.DistanceTo(b)) (c, d) = (d, c);
            if (d.DistanceTo(b) > saiSo) return false;
            if (!coPhuKien) return c.DistanceTo(a) <= saiSo;
            var u = (b - a).Normalize();
            // Phụ kiện chiếm chỗ ở đầu nối. Chỉ cho thu đầu ống dọc theo tim gốc.
            var t = (c - a).DotProduct(u);
            return t >= -Math.Max(saiSo, coKheCad) && t < a.DistanceTo(b) && c.DistanceTo(a + t * u) <= saiSo;
        }
        internal static bool KhopDiemCad(MEPCurve ong, IEnumerable<XYZ> diemCad)
        {
            var line = (ong.Location as LocationCurve)?.Curve as Line;
            if (line == null || !line.IsBound) return false;
            var a = line.GetEndPoint(0);
            var b = line.GetEndPoint(1);
            double saiSo = 0.2 / TuyenOngGioCad.Ft;
            return diemCad.All(p => Math.Min(p.DistanceTo(a), p.DistanceTo(b)) <= saiSo);
        }

        static string KhoaHinhHoc(XYZ a, XYZ b, TuyenOngGioCad.Doan n, ElementId he, ElementId kieu)
        {
            string Diem(XYZ p) => FormattableString.Invariant(
                $"{p.X * TuyenOngGioCad.Ft:0.###},{p.Y * TuyenOngGioCad.Ft:0.###},{p.Z * TuyenOngGioCad.Ft:0.###}");
            var p0 = Diem(a);
            var p1 = Diem(b);
            if (string.CompareOrdinal(p0, p1) > 0) (p0, p1) = (p1, p0);
            return FormattableString.Invariant($"{Compat.Id(he)}|{Compat.Id(kieu)}|{p0}|{p1}|{n.W:0.###}|{n.H:0.###}");
        }

        static void XoayTietDienOngDung(Document doc, List<Dau> ends)
        {
            bool daXoay = false;
            foreach (var dung in ends.Where(e => e.Dung).GroupBy(e => e.Ong.Id).Select(g => g.OrderBy(x => x.P.Z).First()))
            {
                var ngang = ends.FirstOrDefault(e => !e.Dung && e.Layer == dung.Layer && e.P.DistanceTo(dung.P) <= BatDiem);
                if (ngang == null) continue;
                var rongDung = DauNoi(dung).CoordinateSystem.BasisX;
                var rongNgang = DauNoi(ngang).CoordinateSystem.BasisX;
                var dot = rongDung.DotProduct(rongNgang);
                if (dot < 0) rongNgang = -rongNgang;
                var goc = Math.Atan2(XYZ.BasisZ.DotProduct(rongDung.CrossProduct(rongNgang)), Math.Abs(dot));
                if (Math.Abs(goc) <= 0.00001) continue;
                ElementTransformUtils.RotateElement(doc, dung.Ong.Id, Line.CreateBound(dung.P, dung.P + XYZ.BasisZ), goc);
                daXoay = true;
            }
            if (daXoay) doc.Regenerate();
        }

        static bool CungDauVatLy(Connector a, Connector b) =>
            a.IsConnectedTo(b) && a.Origin.DistanceTo(b.Origin) <= BatDiem;
        static Connector DauNoi(Dau d) => d.Ong.ConnectorManager.Connectors.Cast<Connector>()
            .Where(c => c.ConnectorType == ConnectorType.End).OrderBy(c => c.Origin.DistanceTo(d.P)).First();


        static DockPanel KhungCad(UiWindow w, UIApplication app, BangMau mau, string phu, FrameworkElement menu)
        {
            new WindowInteropHelper(w) { Owner = app.MainWindowHandle };
            w.ShowInTaskbar = false;
            w.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            var root = new DockPanel { Background = mau.NenThan };
            GiaoDien.KhungMem(w, root);
            var title = GiaoDien.DauCucQuang(w, mau, BieuTuong.AnhLenh(Ten), GiaoDien.KhBang,
                w.Title, false, out _, out var sub, out _, out _, gon: true, menu: menu);
            sub.Text = phu;
            sub.ToolTip = phu;
            DockPanel.SetDock(title, Dock.Top);
            root.Children.Add(title);
            w.Content = root;
            return root;
        }

        static Button Nut(UiWindow w, string title, bool macDinh = false)
        {
            var button = GiaoDien.Nut(w, title, null, macDinh ? "NutRuc" : "NutPhu");
            button.IsDefault = macDinh;
            button.Margin = new Thickness(6, 0, 0, 0);
            return button;
        }


        sealed class LuaChon : UiWindow
        {
            const string OngNuoc = "Cấp thoát nước";
            static readonly string[] CacHe = { MenuHeBocKL.OngGio, OngNuoc, MenuHeBocKL.Pccc, MenuHeBocKL.Mang };
            readonly UIDocument _ui;
            readonly BangMau _mau;
            readonly ComboBox _link, _tang, _heMacDinh, _c, _tdc, _tron, _chonFamilyDong;
            readonly IReadOnlyList<MechanicalSystemType> _cacHe;
            readonly CheckBox _tinLayerCo;
            readonly TextBox _tim, _moc, _haMieng;
            readonly TextBlock _nhan, _bao;
            readonly ListBox _bang;
            readonly Button _duyet, _dung, _chiTietPhanTich, _tabTuyen, _tabThietBi;
            readonly Dictionary<string, XYZ> _viTriCanKiem = new Dictionary<string, XYZ>();
            readonly List<string> _dongMoiNoi = new List<string>();
            List<string> _dongPhanTich;
            bool _hienChiTiet, _xemThietBi;
            readonly List<string> _dongThietBi = new List<string>();
            readonly List<string> _loiThietBi = new List<string>();
            readonly Dictionary<string, DatThietBiGioCad.ThietBi> _thietBiTheoDong = new Dictionary<string, DatThietBiGioCad.ThietBi>();
            readonly Dictionary<string, FamilySymbol> _familyTheoKyHieu = new Dictionary<string, FamilySymbol>();
            readonly FamilySymbol[] _cacFamily;
            readonly DockPanel _ganFamily;
            readonly Button _nutGanFamily;
            List<TuyenOngGioCad.Doan> _sanSang;
            List<GanChuOngGioCad.MoiNoiBien> _noiBien;
            List<GanChuOngGioCad.DauNhanhBien> _dauNhanh;
            List<DatThietBiGioCad.ThietBi> _keHoachThietBi;
            double _haMiengMm;
            int _boQua;
            internal bool DaDung { get; private set; }

            sealed class ChonLink
            {
                public ImportInstance Link { get; set; }
                public string Nhan { get; set; }
                public override string ToString() => Nhan;
            }

            sealed class ChonMuc<T> where T : Element
            {
                public T GiaTri { get; set; }
                public string Nhan { get; set; }
                public override string ToString() => Nhan;
            }

            internal LuaChon(UIApplication app, UIDocument ui)
            {
                _ui = ui;
                Title = Ten;
                Width = 950;
                Height = 670;
                MinWidth = 830;
                MinHeight = 430;
                MaxHeight = SystemParameters.WorkArea.Height;
                _mau = BangMau.TheoRevit();
                GiaoDien.ApDung(this, _mau);
                MenuHeBocKL menu = null;
                var than = new ContentControl { Margin = new Thickness(16) };
                var ong = new DockPanel();
                var heConLai = new Dictionary<string, FrameworkElement>();
                menu = new MenuHeBocKL(this, _mau, MenuHeBocKL.OngGio, he =>
                {
                    menu.DanhDau(he);
                    if (he == MenuHeBocKL.OngGio) { than.Content = ong; return; }
                    if (!heConLai.TryGetValue(he, out var panel))
                    {
                        var nhom = he == OngNuoc ? DungTuyenCad.Nhom.Nuoc :
                            he == MenuHeBocKL.Pccc ? DungTuyenCad.Nhom.Pccc : DungTuyenCad.Nhom.Mang;
                        heConLai[he] = panel = new BangDungTuyenCad(this, ui, _mau, nhom, n => DaDung |= n > 0);
                    }
                    than.Content = panel;
                }, CacHe, "Dựng hệ ");
                var root = KhungCad(this, app, _mau, "", menu);
                root.Children.Add(than);

                var doc = ui.Document;
                var view = ui.ActiveView;
                var preselect = ui.Selection.GetElementIds();
                var links = new FilteredElementCollector(doc).OfClass(typeof(ImportInstance)).Cast<ImportInstance>()
                    .Where(x => x.IsLinked && (!x.ViewSpecific || x.OwnerViewId == view.Id))
                    .Select(x => new ChonLink
                    {
                        Link = x,
                        Nhan = $"{doc.GetElement(x.GetTypeId())?.Name ?? x.Name} · ID {Compat.Id(x.Id)}"
                    }).OrderBy(x => x.Nhan).ToList();


                var options = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(0, 0, 0, 8) };
                void Cot(Panel parent, string label, System.Windows.Controls.Control input)
                {
                    var sp = new StackPanel { Margin = new Thickness(0, 0, 10, 8) };
                    sp.Children.Add(GiaoDien.Chu(label, 12.5, _mau.ChuPhu));
                    input.Margin = new Thickness(0, 4, 0, 0);
                    input.MinHeight = 28;
                    sp.Children.Add(input);
                    parent.Children.Add(sp);
                }
                ComboBox Chon<T>(Panel parent, string label, IEnumerable<T> choices, T macDinh, string trong = null) where T : Element
                {
                    var items = choices.Select(x => new ChonMuc<T> { GiaTri = x, Nhan = x.Name }).ToList();
                    if (trong != null) items.Insert(0, new ChonMuc<T> { Nhan = trong });
                    var box = new ComboBox { ItemsSource = items, SelectedItem = items.FirstOrDefault(x => x.GiaTri?.Id == macDinh?.Id) };
                    Cot(parent, label, box);
                    return box;
                }
                TextBox Nhap(Panel parent, string label, string value = "")
                {
                    var box = new TextBox { Text = value, Style = (Style)FindResource("ONhap") };
                    Cot(parent, label, box);
                    return box;
                }
                _link = new ComboBox { ItemsSource = links };
                Cot(options, "CAD link trong Revit", _link);
                _tang = Chon(options, "Tầng dựng", new FilteredElementCollector(doc).OfClass(typeof(Level))
                    .Cast<Level>().OrderBy(l => l.ProjectElevation), view.GenLevel);
                _tim = Nhap(options, "Cao độ tim chung so với tầng (mm)");
                _tim.ToolTip = "Dùng cho hai đầu của mọi đoạn ống dựng trong lượt này. Nhập 0 nếu tim trùng cốt tầng.";
                _cacHe = new FilteredElementCollector(doc).OfClass(typeof(MechanicalSystemType)).Cast<MechanicalSystemType>()
                    .OrderBy(x => x.Name).ToArray();
                _heMacDinh = Chon(options, "Hệ Revit dự phòng khi layer không có mã", _cacHe, null, "Chưa chọn hệ dự phòng");
                _tinLayerCo = new CheckBox { Content = "Bản CAD này dùng các layer có kích thước làm đường tim",
                    Margin = new Thickness(0, 0, 0, 8) };

                var quyCach = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(0, 8, 0, 0) };
                var types = new FilteredElementCollector(doc).OfClass(typeof(DuctType)).Cast<DuctType>().OrderBy(x => x.Name).ToList();
                var chuNhat = types.Where(x => x.Shape == ConnectorProfileType.Rectangular).ToArray();
                var tron = types.Where(x => x.Shape == ConnectorProfileType.Round).ToArray();
                _moc = Nhap(quyCach, "Cạnh lớn đổi sang TDC (mm)", "500");
                _c = Chon(quyCach, "Loại C · dưới mốc", chuNhat, QuyCachOngGioCad.KieuMacDinh(chuNhat, "C"));
                _tdc = Chon(quyCach, "Loại TDC · từ mốc", chuNhat, QuyCachOngGioCad.KieuMacDinh(chuNhat, "TDC"));
                _tron = Chon(quyCach, "Loại ống tròn", tron, tron.Length == 1 ? tron[0] : null);
                var chiTiet = new Expander
                {
                    Header = "Quy cách ống · mặc định < 500 mm dùng C, từ 500 mm dùng TDC",
                    Foreground = _mau.Chu, Content = quyCach
                };

                var chonThietBi = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(0, 8, 0, 0) };
                _cacFamily = new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>()
                    .OrderBy(x => x.FamilyName).ThenBy(x => x.Name).ToArray();
                _haMieng = Nhap(chonThietBi, "Hạ miệng có cổng đứng dưới tim ống (mm)");
                var phanThietBi = new Expander
                {
                    Header = "Cao độ miệng gió",
                    Foreground = _mau.Chu,
                    Content = chonThietBi
                };
                var tren = new StackPanel();
                tren.Children.Add(options);
                tren.Children.Add(_tinLayerCo);
                tren.Children.Add(chiTiet);
                tren.Children.Add(phanThietBi);
                tren.Children.Add(GiaoDien.Chu("Đọc chữ trên CAD link trong view hiện tại. Chỉ bật nhận layer kích thước khi các nét đó là đường tim.", 12, _mau.ChuPhu));
                DockPanel.SetDock(tren, Dock.Top);
                ong.Children.Add(tren);

                var duoi = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
                var nut = new StackPanel { Orientation = Orientation.Horizontal };
                _duyet = Nut(this, "Phân tích CAD");
                _dung = Nut(this, "Dựng 3D", true);
                _dung.IsEnabled = false;
                nut.Children.Add(_duyet);
                nut.Children.Add(_dung);
                DockPanel.SetDock(nut, Dock.Right);
                duoi.Children.Add(nut);
                _bao = GiaoDien.Chu("", 13, _mau.ChuPhu);
                _bao.VerticalAlignment = VerticalAlignment.Center;
                duoi.Children.Add(_bao);
                DockPanel.SetDock(duoi, Dock.Bottom);
                ong.Children.Add(duoi);
                var kq = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
                _nhan = GiaoDien.Chu("Kết quả phân tích tuyến", 13, _mau.Chu, dam: true);
                _nhan.Margin = new Thickness(8, 5, 8, 5);
                var dauBang = new DockPanel();
                _chiTietPhanTich = Nut(this, "Hiện chi tiết");
                _chiTietPhanTich.Click += (sender, args) =>
                {
                    _hienChiTiet = !_hienChiTiet;
                    _chiTietPhanTich.Content = _hienChiTiet ? "Ẩn chi tiết" : "Hiện chi tiết";
                    HienBang();
                };
                DockPanel.SetDock(_chiTietPhanTich, Dock.Right);
                dauBang.Children.Add(_chiTietPhanTich);
                var chuyen = new StackPanel { Orientation = Orientation.Horizontal };
                _tabTuyen = Nut(this, "Tuyến ống");
                _tabThietBi = Nut(this, "Thiết bị");
                _tabTuyen.Click += (sender, args) => { _xemThietBi = false; HienBang(); };
                _tabThietBi.Click += (sender, args) => { _xemThietBi = true; HienBang(); };
                chuyen.Children.Add(_tabTuyen);
                chuyen.Children.Add(_tabThietBi);
                DockPanel.SetDock(chuyen, Dock.Right);
                dauBang.Children.Add(chuyen);
                dauBang.Children.Add(_nhan);
                DockPanel.SetDock(dauBang, Dock.Top);
                kq.Children.Add(dauBang);
                _bang = new ListBox { Background = _mau.OMoNhap, Foreground = _mau.Chu, BorderBrush = _mau.VienMem, Padding = new Thickness(6) };
                _bang.ToolTip = "Bấm dòng Cần kiểm có vị trí để zoom trên mặt bằng CAD.";
                _bang.SelectionChanged += (sender, args) =>
                {
                    XemViTriCanKiem();
                    HienGanFamily();
                };
                _ganFamily = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
                _nutGanFamily = Nut(this, "Gán cho dòng này");
                _chonFamilyDong = new ComboBox { MinHeight = 28, Margin = new Thickness(0, 0, 8, 0) };
                _chonFamilyDong.SelectionChanged += (sender, args) => _nutGanFamily.IsEnabled = _chonFamilyDong.SelectedItem != null;
                _nutGanFamily.Click += (sender, args) => GanFamilyDong();
                DockPanel.SetDock(_nutGanFamily, Dock.Right);
                _ganFamily.Children.Add(_nutGanFamily);
                _ganFamily.Children.Add(_chonFamilyDong);
                DockPanel.SetDock(_ganFamily, Dock.Bottom);
                kq.Children.Add(_ganFamily);
                kq.Children.Add(_bang);
                ong.Children.Add(kq);

                ToolTipService.SetShowOnDisabled(_dung, true);
                foreach (var box in new[] { _link, _tang, _heMacDinh, _c, _tdc, _tron })
                    box.SelectionChanged += (s, e) => XoaXemTruoc();
                _moc.TextChanged += (s, e) => XoaXemTruoc();
                _tim.TextChanged += (s, e) => XoaXemTruoc();
                _haMieng.TextChanged += (s, e) => XoaXemTruoc();
                _tinLayerCo.Checked += (s, e) => XoaXemTruoc();
                _tinLayerCo.Unchecked += (s, e) => XoaXemTruoc();
                _duyet.Click += (s, e) => XemTruoc();
                _dung.Click += (s, e) => Dung();
                _link.SelectedItem = links.FirstOrDefault(x => preselect.Contains(x.Link.Id)) ?? (links.Count == 1 ? links[0] : null);
                XoaXemTruoc();
                than.Content = ong;
            }

            static T GiaTri<T>(ComboBox box) where T : Element => (box.SelectedItem as ChonMuc<T>)?.GiaTri;

            static bool DocSo(string text, out double n) =>
                double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out n)
                && !double.IsNaN(n) && !double.IsInfinity(n);

            void DatTrangThai(string text)
            {
                _bao.Text = text;
                _dung.ToolTip = text;
            }

            void XoaXemTruoc()
            {
                _sanSang = null;
                _dung.IsEnabled = false;
                _nhan.Text = "Kết quả phân tích tuyến";
                _dongPhanTich = null;
                _keHoachThietBi = null;
                _dongMoiNoi.Clear();
                _dongThietBi.Clear();
                _loiThietBi.Clear();
                _viTriCanKiem.Clear();
                HienBang();
                _duyet.IsEnabled = _link.SelectedItem != null;
                DatTrangThai(_duyet.IsEnabled ? "Bấm Phân tích CAD để kiểm tra tuyến trước khi dựng." :
                    _link.Items.Count == 0 ? "Chưa có CAD link trong mô hình." : "Chọn CAD link trong Revit.");
            }

            void XemTruoc()
            {
                XoaXemTruoc();
                if (!(_link.SelectedItem is ChonLink link)) return;
                if (GiaTri<Level>(_tang) == null)
                { DatTrangThai("Chọn tầng dựng."); return; }
                if (!DocSo(_moc.Text, out var moc) || moc <= 0)
                { DatTrangThai("Mốc đổi C/TDC phải là số dương, đơn vị mm."); return; }
                _haMiengMm = 0;
                if (!string.IsNullOrWhiteSpace(_haMieng.Text) && (!DocSo(_haMieng.Text, out _haMiengMm) || _haMiengMm < 0))
                { DatTrangThai("Nhập độ hạ miệng gió bằng mm, từ 0 trở lên."); return; }
                if (!DocSo(_tim.Text, out var cao))
                { DatTrangThai("Nhập cao độ tim chung so với tầng, đơn vị mm."); return; }

                try
                {
                    var cad = CadCanTuyen.Doc(link.Link);
                    var chu = ChuCadRevit.Doc(link.Link, _ui.ActiveView);
                    var nhan = GanChuOngGioCad.LapMotCaoDo(cad, chu, _tinLayerCo.IsChecked == true);
                    var ds = new List<TuyenOngGioCad.Doan>();
                    var dong = new List<string>();
                    int nhanThieuDuLieu = 0;
                    _boQua = 0;
                    foreach (var group in nhan.DoanOng.GroupBy(n => (n.Net.Layer, n.Co, n.Ma, n.Loi, n.NguonChu, n.CanCu))
                        .OrderBy(g => g.Key.Layer))
                    {
                        var layer = group.Key.Layer;
                        var co = group.Key.Co;
                        var ma = group.Key.Ma;
                        var he = QuyCachOngGioCad.He(ma, _cacHe, GiaTri<MechanicalSystemType>(_heMacDinh));
                        var cap = co.HasValue && !co.Value.Tron ? (Math.Max(co.Value.W, co.Value.H) < moc ? "C" : "TDC") : "Tròn";
                        var kieu = GiaTri<DuctType>(cap == "C" ? _c : cap == "TDC" ? _tdc : _tron);
                        var thieu = new List<string>();
                        if (group.Key.Loi != null) thieu.Add(group.Key.Loi);
                        if (!co.HasValue) thieu.Add("thiếu kích thước trong chữ CAD và tên layer");
                        if (he == null) thieu.Add(ma == null ? "thiếu mã hệ hoặc hệ dự phòng" :
                            ma == "?" ? "layer có nhiều mã hệ" : $"chưa xác định được một hệ Revit cho mã {ma}");
                        if (co.HasValue && kieu == null) thieu.Add("chưa có loại ống " + cap);
                        if (thieu.Count > 0)
                        {
                            _boQua += group.Count();
                            if (group.Key.Loi == null)
                                nhanThieuDuLieu += group.Sum(n => n.CacNhan?.Length ?? 0);
                            var daDoc = group.Key.NguonChu == null ? "" :
                                $" · chữ CAD {group.Key.NguonChu}" + (he == null ? "" : $" → {he.Name}") + $" · {group.Key.CanCu}";
                            dong.Add($"{layer} · {group.Count()} nét cần kiểm · {string.Join(", ", thieu)}{daDoc}");
                            continue;
                        }

                        var duLieu = new CadCanTuyen();
                        duLieu.NetThang.AddRange(group.Select(n => n.Net));
                        var plan = TuyenOngGioCad.LapTuyen(duLieu, p => p, cao, 0, co);
                        int canKiem = 0;
                        foreach (var d in plan)
                        {
                            if (d.LyDo == null && d.DoDai <= _ui.Document.Application.ShortCurveTolerance)
                                d.LyDo = "Đoạn quá ngắn";
                            if (d.LyDo != null) { canKiem++; continue; }
                            d.HeRevit = he;
                            d.KieuRevit = kieu;
                            ds.Add(d);
                        }
                        _boQua += canKiem;
                        var size = co.Value.Tron ? $"Ø{co.Value.W:0.##}" : $"{co.Value.W:0.##}×{co.Value.H:0.##}";
                        dong.Add($"{layer} · {plan.Count - plan.Count(x => x.LyDo != null)} đoạn · {size} · {he.Name} · {cap} · tim {cao:+0.##;-0.##;0} mm"
                            + (group.Key.NguonChu == null ? "" : $" · chữ CAD {group.Key.NguonChu} · {group.Key.CanCu}")
                            + (canKiem > 0 ? $" · {canKiem} nét cần kiểm" : ""));
                    }
                    if (nhan.SoNhan > 0)
                    {
                        dong.Insert(0, $"{nhanThieuDuLieu} nhãn đã ghép tim nhưng thiếu dữ liệu dựng 3D");
                        dong.Insert(0, $"Đọc {nhan.SoNhan} nhãn hệ và kích thước · {nhan.NhanTuCapBien} nhãn có cặp mép xác nhận · {nhan.NhanChuaGan} nhãn chưa ghép được vào tim ống");
                    }
                    foreach (var g in nhan.NhanCanKiem.GroupBy(x => x))
                    {
                        string hang = $"Nhãn cần kiểm · {g.Key}" + (g.Count() > 1 ? $" ({g.Count()} vị trí)" : "");
                        dong.Add(hang);
                        if (nhan.ViTriCanKiem.TryGetValue(g.Key, out var diem)) _viTriCanKiem[hang] = diem;
                    }
                    if (chu.Count == 0)
                        dong.Insert(0, "View hiện tại chưa trả chữ của CAD link. Kiểm tra link và layer ghi chú đang hiển thị.");
                    _boQua += cad.NetChuaHoTro.Count(x => QuyCachOngGioCad.LayerTim(x)
                        || (_tinLayerCo.IsChecked == true && QuyCachOngGioCad.Co(x).HasValue));
                    _sanSang = ds;
                    _noiBien = GanChuOngGioCad.TimMoiNoiBien(cad, ds);
                    _dauNhanh = GanChuOngGioCad.TimDauNhanhTheoBien(cad, ds);
                    _keHoachThietBi = DatThietBiGioCad.LapTuLink(cad, chu, ds);
                    foreach (var tb in _keHoachThietBi)
                        if (_familyTheoKyHieu.TryGetValue(KhoaKyHieu(tb), out var family)) DatThietBiGioCad.GanFamily(tb, family);
                    LapDongThietBi();
                    dong.Insert(Math.Min(2, dong.Count), $"{_keHoachThietBi.Count} ký hiệu thiết bị · {_keHoachThietBi.Count(x => x.Loi == null)} sẵn sàng đặt");
                    dong.Add($"Chi tiết · {_boQua} nét CAD chưa dùng.");
                    _dongPhanTich = dong;
                    HienBang();
                    _nhan.Text = $"{ds.Count} đoạn sẵn sàng · {_noiBien.Count} vị trí có biên phụ kiện · {nhan.NhanChuaGan} nhãn cần kiểm";
                    _dung.IsEnabled = ds.Count > 0;
                    DatTrangThai(_dung.IsEnabled ? (nhan.NhanChuaGan > 0 ? "Bấm dòng Cần kiểm để xem vị trí trên mặt bằng." : "Đã đủ dữ liệu để dựng.")
                         : nhan.DoanOng.Count > 0 ? "Chưa có đoạn đủ dữ liệu. Xem lý do trong bảng."
                        : cad.NetThang.Count == 0 ? "CAD link không trả được nét thẳng trong Revit."
                        : "Chưa nhận ra layer đường tim. Kiểm tra tên layer và tùy chọn layer kích thước.");
                }
                catch (Exception ex) { BaoLoi(ex); }
            }

            void Dung()
            {
                if (_sanSang == null || _sanSang.Count == 0) return;
                _dung.IsEnabled = false;
                try
                {
                    var kq = DungNoiOngCoBien(_ui.Document, null, null, GiaTri<DuctType>(_tron), GiaTri<Level>(_tang), _sanSang,
                        _keHoachThietBi, true, _noiBien, _haMiengMm, _dauNhanh);
                    DaDung |= kq.Ong.Count > 0 || kq.MoiNoiDaLam > 0 || kq.ThietBi.Count > 0;
                    _nhan.Text = $"Đã dựng {kq.Ong.Count} đoạn · {kq.PhuKien.Count} phụ kiện ống · {kq.ThietBi.Count} thiết bị";
                    DatTrangThai($"{kq.BoTrung} đoạn đã dựng · {kq.MoiNoiDaLam} mối nối · {kq.CanKiem.Count} vị trí cần kiểm.");
                    _dongMoiNoi.Clear();
                    _loiThietBi.Clear();
                    LapDongThietBi(kq);
                    foreach (var loi in kq.CanKiem)
                    {
                        var tb = _keHoachThietBi.FirstOrDefault(x => loi.StartsWith(x.Ten + " · " + x.Id + " · ", StringComparison.Ordinal));
                        string hang = (tb == null ? "Mối nối cần kiểm · " : TenThietBi(tb) + " cần kiểm · ") + loi;
                        if (tb != null)
                        {
                            _viTriCanKiem[hang] = tb.ViTri;
                            _thietBiTheoDong[hang] = tb;
                        }
                        if (tb == null) _dongMoiNoi.Add(hang);
                        else _loiThietBi.Add(hang);
                        var doan = _sanSang.Where(d => !string.IsNullOrEmpty(d.Id) &&
                            (loi.StartsWith(d.Id + "/", StringComparison.Ordinal) ||
                             loi.StartsWith(d.Id + " ·", StringComparison.Ordinal)))
                            .OrderByDescending(d => d.Id.Length).FirstOrDefault();
                        if (doan != null)
                        {
                            var lienKe = _sanSang.Where(d => d != doan && !string.IsNullOrEmpty(d.Id) &&
                                loi.StartsWith(doan.Id + "/" + d.Id, StringComparison.Ordinal)).FirstOrDefault();
                            var diem = lienKe == null ? (doan.A + doan.B) / 2 :
                                new[] { doan.A, doan.B }.OrderBy(p => Math.Min(p.DistanceTo(lienKe.A), p.DistanceTo(lienKe.B))).First();
                            _viTriCanKiem[hang] = diem;
                        }
                    }
                    HienBang();
                }
                catch (Exception ex) { BaoLoi(ex); }
            }

            void LapDongThietBi(KetQua kq = null)
            {
                foreach (var cu in _dongThietBi.Concat(_loiThietBi)) _viTriCanKiem.Remove(cu);
                _thietBiTheoDong.Clear();
                _dongThietBi.Clear();
                foreach (var tb in _keHoachThietBi)
                {
                    string hang;
                    if (kq != null && kq.ThietBiVuaDat.TryGetValue(tb.Id, out var dat))
                        hang = $"{TenThietBi(tb)} · {tb.Id} · đã đặt · ID {Compat.Id(dat.Id)}";
                    else if (kq != null && kq.ThietBiDaCo.Contains(tb.Id))
                        hang = $"{TenThietBi(tb)} · {tb.Id} · đã có";
                    else if (tb.Loi == null)
                    {
                        if (kq != null && kq.CanKiem.Any(loi =>
                            loi.StartsWith(tb.Ten + " · " + tb.Id + " · ", StringComparison.Ordinal))) continue;
                        hang = $"{TenThietBi(tb)} · {tb.Id} · {tb.Kieu.FamilyName} · {tb.Kieu.Name} · sẵn sàng đặt";
                    }
                    else hang = $"{TenThietBi(tb)} cần kiểm · {tb.Id} · {tb.Loi}";
                    if (!string.IsNullOrEmpty(tb.Ten)) hang += " · CAD " + tb.Ten;
                    _dongThietBi.Add(hang);
                    _thietBiTheoDong[hang] = tb;
                    _viTriCanKiem[hang] = tb.ViTri;
                }
            }
            string KhoaKyHieu(DatThietBiGioCad.ThietBi tb) => FormattableString.Invariant(
                $"{((_link.SelectedItem as ChonLink)?.Link.UniqueId)}|{GiaTri<Level>(_tang)?.UniqueId}|{tb.Loai}|{tb.Ten}|{tb.ViTri.X:R}|{tb.ViTri.Y:R}");

            void HienGanFamily()
            {
                DatThietBiGioCad.ThietBi tb = null;
                if (_xemThietBi && _bang.SelectedItem is string dong) _thietBiTheoDong.TryGetValue(dong, out tb);
                _ganFamily.Visibility = tb == null ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
                if (tb == null) return;
                var muc = _cacFamily.Where(f => DatThietBiGioCad.FamilyDungNhom(tb, f))
                    .Select(f => new ChonMuc<FamilySymbol> { GiaTri = f, Nhan = f.FamilyName + " · " + f.Name }).ToList();
                muc.Insert(0, new ChonMuc<FamilySymbol> { Nhan = "Chưa gán family" });
                _chonFamilyDong.ItemsSource = muc;
                _chonFamilyDong.SelectedItem = muc.First(x => x.GiaTri?.Id == tb.Kieu?.Id);
            }

            void GanFamilyDong()
            {
                if (!(_bang.SelectedItem is string dong) || !_thietBiTheoDong.TryGetValue(dong, out var tb)) return;
                var family = GiaTri<FamilySymbol>(_chonFamilyDong);
                var key = KhoaKyHieu(tb);
                if (family == null) _familyTheoKyHieu.Remove(key);
                else _familyTheoKyHieu[key] = family;
                DatThietBiGioCad.GanFamily(tb, family);
                _viTriCanKiem.Clear();
                XemTruoc();
                _bang.SelectedItem = _thietBiTheoDong.FirstOrDefault(x => x.Value.Id == tb.Id).Key;
            }
            static string TenThietBi(DatThietBiGioCad.ThietBi tb) =>
                tb.Loai == DatThietBiGioCad.Nhom.Van ? "Van gió" :
                tb.Loai == DatThietBiGioCad.Nhom.Mieng ? "Miệng gió" : "Thiết bị";

            void HienBang()
            {
                _tabTuyen.IsEnabled = _dongPhanTich != null && _xemThietBi;
                _tabThietBi.IsEnabled = _dongPhanTich != null && !_xemThietBi;
                _tabThietBi.Content = _keHoachThietBi?.Count > 0 ? $"Thiết bị ({_keHoachThietBi.Count})" : "Thiết bị";
                _chiTietPhanTich.Visibility = _xemThietBi ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
                _chiTietPhanTich.IsEnabled = _dongPhanTich != null;
                if (_dongPhanTich == null) { _bang.ItemsSource = null; HienGanFamily(); return; }
                if (_xemThietBi)
                {
                    _bang.ItemsSource = _dongThietBi.Count + _loiThietBi.Count == 0 ? new[] { "Chưa nhận diện được ký hiệu thiết bị trong CAD link." } :
                        _loiThietBi.Concat(_dongThietBi).ToArray();
                    HienGanFamily();
                    return;
                }
                var canKiem = _dongPhanTich.Where(d => _viTriCanKiem.ContainsKey(d));
                var tomTat = _dongPhanTich.TakeWhile(d => d.StartsWith("Đọc ", StringComparison.Ordinal) ||
                    d.Contains("nhãn đã ghép tim") || d.Contains("ký hiệu thiết bị")).Take(3);
                _bang.ItemsSource = _hienChiTiet ? _dongMoiNoi.Concat(_dongPhanTich).ToArray() :
                    tomTat.Concat(_dongMoiNoi).Concat(canKiem).ToArray();
                HienGanFamily();
            }

            void XemViTriCanKiem()
            {
                if (!(_bang.SelectedItem is string dong) || !_viTriCanKiem.TryGetValue(dong, out var diem)) return;
                var view = _ui.ActiveView;
                var uiView = _ui.GetOpenUIViews().FirstOrDefault(v => v.ViewId == view.Id);
                if (uiView == null || !(view is ViewPlan)) return;
                try
                {
                    double nua = 1500 / TuyenOngGioCad.Ft;
                    var taiTang = new XYZ(diem.X, diem.Y, view.GenLevel?.ProjectElevation ?? diem.Z);
                    var bien = view.RightDirection * nua + view.UpDirection * nua;
                    var min = taiTang - bien;
                    var max = taiTang + bien;
                    var gocTren = PointToScreen(new System.Windows.Point(0, 0));
                    var gocDuoi = PointToScreen(new System.Windows.Point(ActualWidth, ActualHeight));
                    ChonPhanTu.DoiChoKhongChe(uiView, view, ref min, ref max,
                        new[] { (int)gocTren.X, (int)gocTren.Y, (int)gocDuoi.X, (int)gocDuoi.Y });
                    uiView.ZoomAndCenterRectangle(min, max);
                }
                catch (Exception ex) { BaoLoi(ex); }
            }
            void BaoLoi(Exception ex)
            {
                NhatKy.Loi(Ten, ex);
                DatTrangThai(ex.GetBaseException().Message);
            }
        }

    }
}
