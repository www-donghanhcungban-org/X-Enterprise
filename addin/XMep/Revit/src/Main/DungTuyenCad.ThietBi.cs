using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using XMEP.Revit.Khung;

namespace XMEP.Revit.Lenh
{
    internal static partial class DungTuyenCad
    {
        static void DatThietBi(Document doc, Level tang, List<(MEPCurve E, XYZ A, XYZ B)> created,
            IReadOnlyList<XYZ> marks, FamilySymbol mau, string ten, bool mang, KetQua kq)
        {
            if (created.Count == 0) return;
            var domain = mang ? Domain.DomainCableTrayConduit : Domain.DomainPiping;
            foreach (var mark in marks)
            {
                string viTri = FormattableString.Invariant($"{ten} X={mark.X*Ft:0.#}, Y={mark.Y*Ft:0.#}");
                if (mau == null) { kq.CanKiem.Add($"{viTri} · chưa chọn family."); continue; }
                using (var sub = new SubTransaction(doc))
                {
                    sub.Start();
                    try
                    {
                        if (mau.Family.FamilyPlacementType != FamilyPlacementType.OneLevelBased)
                            throw new InvalidOperationException("Family phải là loại đặt theo tầng, không cần host.");
                        if (!mau.IsActive) { mau.Activate(); doc.Regenerate(); }
                        var pos = new XYZ(mark.X,mark.Y,created[0].A.Z);
                        var f = doc.Create.NewFamilyInstance(pos,mau,tang,StructuralType.NonStructural);
                        doc.Regenerate();
                        Connector[] Ports() => CongThietBi(f,domain).OrderBy(x=>x.Id).ToArray();
                        var ports = Ports();
                        if (ports.Length < 1 || ports.Length > 2 || (ten == "Van" && ports.Length != 2))
                            throw new InvalidOperationException("Số đầu nối của family không phù hợp với thiết bị.");

                        var available = created.SelectMany(x => x.E.ConnectorManager.Connectors.Cast<Connector>())
                            .Where(x => x.ConnectorType == ConnectorType.End && x.Domain == domain && !x.IsConnected).ToArray();
                        Connector[] ketNoi;
                        if (ports.Length == 1)
                        {
                            ketNoi = available.Where(x => Gan(MatBang(x.Origin),mark,60)).ToArray();
                            if (ketNoi.Length != 1) throw new InvalidOperationException("Cần đúng một đầu tuyến tại ký hiệu thiết bị.");
                        }
                        else
                        {
                            var pairs = (from a in available from b in available
                                where Compat.Id(a.Owner.Id) < Compat.Id(b.Owner.Id) &&
                                    HaiDauCuaVan(a,b,mark,ports[0].Origin.DistanceTo(ports[1].Origin))
                                select new[]{a,b}).ToArray();
                            if (pairs.Length != 1) throw new InvalidOperationException("Cần đúng một khe lắp khớp khoảng cách hai connector.");
                            ketNoi = pairs[0];
                            if (!HopCo(ports[0],ketNoi[0]) && HopCo(ports[0],ketNoi[1]))
                                Array.Reverse(ketNoi);
                        }
                        var tu = ports[0].CoordinateSystem.BasisZ;
                        var den = -ketNoi[0].CoordinateSystem.BasisZ;
                        if (Math.Abs(tu.Z-den.Z) > 0.001 || Math.Abs(tu.Z) > 0.001)
                            throw new InvalidOperationException("Connector cần cùng mặt phẳng với tuyến CAD.");
                        double goc = Math.Atan2(tu.CrossProduct(den).Z,tu.DotProduct(den));
                        if (Math.Abs(goc) > 0.00001)
                        {
                            ElementTransformUtils.RotateElement(doc,f.Id,Line.CreateBound(pos,pos+XYZ.BasisZ),goc);
                            doc.Regenerate();
                            ports = Ports();
                        }
                        ElementTransformUtils.MoveElement(doc,f.Id,ketNoi[0].Origin-ports[0].Origin);
                        doc.Regenerate();
                        ports = Ports();
                        var viTriGoc = ketNoi.Select(x=>x.Origin).ToArray();
                        var idOng = ketNoi.Select(x=>x.Owner.Id).ToArray();
                        for (int i=0;i<ports.Length;i++)
                        {
                            if (!Gan(ports[i].Origin,viTriGoc[i]) || !HopCo(ports[i],ketNoi[i]) ||
                                ports[i].CoordinateSystem.BasisZ.DotProduct(ketNoi[i].CoordinateSystem.BasisZ) > -0.9999)
                                throw new InvalidOperationException("Vị trí, hướng hoặc cỡ connector của family không khớp tuyến.");
                            ketNoi[i].ConnectTo(ports[i]);
                        }
                        doc.Regenerate();
                        ports = Ports();
                        for (int i=0;i<ports.Length;i++)
                            if (!Gan(ports[i].Origin,viTriGoc[i]) || !ports[i].IsConnected ||
                                !ports[i].AllRefs.Cast<Connector>().Any(x=>x.Owner.Id==idOng[i] && Gan(x.Origin,viTriGoc[i])))
                                throw new InvalidOperationException("Revit chưa tạo đúng kết nối vật lý tại vị trí CAD.");
                        if (sub.Commit()!=TransactionStatus.Committed) throw new InvalidOperationException("Revit không chấp nhận thiết bị.");
                        kq.ThietBi.Add(f);
                    }
                    catch(Exception ex) when (!(ex is OutOfMemoryException))
                    {
                        if (sub.GetStatus()==TransactionStatus.Started) sub.RollBack();
                        kq.CanKiem.Add($"{viTri} · {ex.Message}");
                    }
                }
            }
        }

        static IEnumerable<Connector> CongThietBi(FamilyInstance f, Domain domain) =>
            f.MEPModel?.ConnectorManager?.Connectors.Cast<Connector>().Where(x=>x.ConnectorType==ConnectorType.End && x.Domain==domain)
                ?? Enumerable.Empty<Connector>();

        static bool HaiDauCuaVan(Connector a, Connector b, XYZ mark, double width)
        {
            var delta=b.Origin-a.Origin;
            double dist=delta.GetLength();
            if (dist <= 1/Ft || Math.Abs(dist-width) > 0.2/Ft || !Gan(MatBang((a.Origin+b.Origin)/2),mark,60))
                return false;
            var u=delta/dist;
            return a.CoordinateSystem.BasisZ.DotProduct(u)>0.9999 && b.CoordinateSystem.BasisZ.DotProduct(u)<-0.9999;
        }

        static bool HopCo(Connector a, Connector b) =>
            a.Shape==b.Shape && (a.Shape==ConnectorProfileType.Round ? Math.Abs(a.Radius-b.Radius)<=0.05/Ft :
                a.Shape==ConnectorProfileType.Rectangular && Math.Abs(a.Width-b.Width)<=0.1/Ft && Math.Abs(a.Height-b.Height)<=0.1/Ft);
    }
}
