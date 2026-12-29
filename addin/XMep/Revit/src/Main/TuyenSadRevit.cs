using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;

namespace XMEP.Revit.Lenh
{
    internal static class TuyenSadRevit
    {
        internal static bool LaThietBi(Element e) =>
            e is FamilyInstance && e.Category?.Id == new ElementId(BuiltInCategory.OST_MechanicalEquipment);

        internal static bool LaMieng(Element e) =>
            e is FamilyInstance && e.Category?.Id == new ElementId(BuiltInCategory.OST_DuctTerminal);

        internal static IEnumerable<Connector> Cong(Element e)
        {
            var quanLy = (e as Duct)?.ConnectorManager ??
                         (e as FamilyInstance)?.MEPModel?.ConnectorManager;
            return quanLy == null ? Enumerable.Empty<Connector>() : quanLy.Connectors.Cast<Connector>()
                .Where(c => c.Domain == Domain.DomainHvac &&
                            (c.ConnectorType == ConnectorType.End || c.ConnectorType == ConnectorType.Curve));
        }

        internal static bool LaCongCapThietBi(Connector c) =>
            c.Owner is FamilyInstance && LaThietBi(c.Owner) && c.ConnectorType == ConnectorType.End &&
            c.DuctSystemType == DuctSystemType.SupplyAir && c.Direction == FlowDirectionType.Out;

        internal static bool LaCongMieng(Connector c) =>
            LaMieng(c.Owner) && c.ConnectorType == ConnectorType.End &&
            c.DuctSystemType == DuctSystemType.SupplyAir && c.Direction != FlowDirectionType.Out;

        internal static bool LaOngChinh(Duct e) =>
            e != null && e.DuctType.Shape == ConnectorProfileType.Rectangular &&
            e.Location is LocationCurve location && location.Curve is Line line && line.IsBound &&
            Math.Abs(line.Direction.Z) < 1e-8;

        internal static (ElementId Chu, int So) Khoa(Connector c) => (c.Owner.Id, c.Id);

        internal static bool NoiVatLy(Connector c) => LienKet(c).Any();

        static IEnumerable<Connector> LienKet(Connector c) => c.IsConnected ?
            c.AllRefs.Cast<Connector>().Where(r => r.Owner.Id != c.Owner.Id &&
                r.Domain == Domain.DomainHvac &&
                (r.ConnectorType == ConnectorType.End || r.ConnectorType == ConnectorType.Curve) &&
                c.IsConnectedTo(r)) : Enumerable.Empty<Connector>();

        static bool ThongNoiBo(Element e)
        {
            if (e is Duct) return true;
            if (!(e is FamilyInstance f) || f.Category?.Id != new ElementId(BuiltInCategory.OST_DuctFitting) ||
                !(f.MEPModel is MechanicalFitting m)) return false;
            switch (m.PartType)
            {
                case PartType.Elbow:
                case PartType.Transition:
                case PartType.Union:
                case PartType.TapAdjustable:
                case PartType.TapPerpendicular:
                case PartType.SpudAdjustable:
                case PartType.SpudPerpendicular:
                    return Cong(e).Count() == 2;
                case PartType.Tee:
                case PartType.Wye:
                    return Cong(e).Count() == 3;
                case PartType.Cross:
                    return Cong(e).Count() == 4;
                default:
                    return false;
            }
        }

        internal sealed class VetNoi
        {
            public bool ToiCongCap { get; set; }
            public bool QuaOngChinh { get; set; }
            public int SoCongCapKhac { get; set; }
            public int SoPhanTu { get; set; }
            public bool HopLe => ToiCongCap && QuaOngChinh && SoCongCapKhac == 0;
        }

        internal static VetNoi Truy(IEnumerable<Connector> batDau, Connector cap, ISet<ElementId> ongChinh)
        {
            var capDung = Khoa(cap);
            var conLai = new Queue<(Connector Cong, bool QuaChinh)>();
            foreach (var c in batDau) conLai.Enqueue((c, ongChinh.Contains(c.Owner.Id)));
            var daDen = new HashSet<((ElementId Chu, int Cong) Cong, bool QuaChinh)>();
            var chuDaDen = new HashSet<ElementId>();
            var capKhac = new HashSet<(ElementId, int)>();
            var kq = new VetNoi();
            while (conLai.Count != 0)
            {
                var (c, quaChinh) = conLai.Dequeue();
                var key = Khoa(c);
                if (!daDen.Add((key, quaChinh))) continue;
                chuDaDen.Add(c.Owner.Id);
                if (LaThietBi(c.Owner))
                {
                    if (key == capDung)
                    {
                        kq.ToiCongCap = true;
                        kq.QuaOngChinh |= quaChinh;
                    }
                    else if (LaCongCapThietBi(c)) capKhac.Add(key);
                    continue;
                }
                var next = LienKet(c);
                if (ThongNoiBo(c.Owner)) next = next.Concat(Cong(c.Owner).Where(cc => cc.Id != c.Id));
                foreach (var p in next)
                    conLai.Enqueue((p, quaChinh || ongChinh.Contains(p.Owner.Id)));
            }
            kq.SoPhanTu = chuDaDen.Count;
            kq.SoCongCapKhac = capKhac.Count;
            return kq;
        }
    }
}
