using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.UI;
using XMEP.Revit.Lenh;

namespace XMEP {
 internal static class RodCheck {
  const double Mm = 1.0 / 304.8;
  static Line Axis(Duct d) => (Line)((LocationCurve)d.Location).Curve;
  static void Near(double value, double expected) {
   if (!(Math.Abs(value - expected) < 0.01 * Mm)) throw new InvalidOperationException();
  }

  internal static Floor CreateFloor(Duct duct) {
   var doc = duct.Document;
   var axis = Axis(duct);
   var a = axis.GetEndPoint(0) - axis.Direction;
   var b = axis.GetEndPoint(1) + axis.Direction;
   var n = XYZ.BasisZ.CrossProduct(axis.Direction) * (1000 * Mm);
   var corners = new[] { a - n, b - n, b + n, a + n };
   var loop = new CurveLoop();
   for (int i = 0; i < 4; i++) loop.Append(Line.CreateBound(corners[i], corners[(i+1)%4]));
   using (var tx = new Transaction(doc, "X-MEP · Sàn neo thử")) {
    tx.Start();
    var type = Floor.GetDefaultFloorType(doc, false);
    var slab = Floor.Create(doc, new[] { loop }, type, duct.ReferenceLevel.Id);
    doc.Regenerate();
    var z = a.Z - duct.Height / 2 + 1205 * Mm;
    ElementTransformUtils.MoveElement(doc, slab.Id, XYZ.BasisZ * (z - slab.get_BoundingBox(null).Min.Z));
    if (tx.Commit() != TransactionStatus.Committed) throw new InvalidOperationException();
    Near(slab.get_BoundingBox(null).Min.Z, z);
    return slab;
   }
  }

  // Project both actual rod stations onto the bounded underside of the test floor.
  internal static double Length(Floor slab, FamilyInstance support, XYZ bottom, XYZ direction) {
   var half = support.LookupParameter("Chieu_dai_thanh").AsDouble() / 2 -
              support.LookupParameter("Ty_cach_dau").AsDouble();
   if (!(half > 0)) throw new InvalidOperationException();
   var normal = XYZ.BasisZ.CrossProduct(direction) * half;
   var faces = HostObjectUtils.GetBottomFaces(slab).Select(r => slab.GetGeometryObjectFromReference(r))
    .OfType<PlanarFace>().Where(f => f.FaceNormal.Z < -0.999999).ToArray();
   double Gap(XYZ p) => faces.Select(f => f.Project(p)).Where(hit => hit != null && hit.XYZPoint.Z > p.Z)
    .Select(hit => hit.XYZPoint.Z - p.Z).Min();
   return DatGiaDo.RodFeet(Math.Min(Gap(bottom + normal), Gap(bottom - normal)));
  }

  internal static string Run(UIApplication app, Duct duct, HashSet<long> routes, long[] added,
                             Floor slab, Func<bool> sameIds) {
   var doc = duct.Document;
   var ids = routes.Select(k => new ElementId(k)).ToList();
   var starts = ids.ToDictionary(id => id, id => Axis((Duct)doc.GetElement(id)).GetEndPoint(0));
   var points = added.ToDictionary(k => k, k =>
    ((LocationPoint)doc.GetElement(new ElementId(k)).Location).Point);
   double initialBottom = Axis(duct).GetEndPoint(0).Z - duct.Height / 2;
   void Check(int rise) {
    if (!sameIds() || BoLenh.DuctBridge.OpenEnds(duct).Any()) throw new InvalidOperationException();
    foreach (var id in ids) {
     var d = (Duct)doc.GetElement(id);
     Near(d.Width, 406.4 * Mm);
     Near(d.Height, 254 * Mm);
     Near(Axis(d).GetEndPoint(0).DistanceTo(starts[id] + XYZ.BasisZ * (rise * Mm)), 0);
    }
    foreach (var pair in points) {
     var fi = (FamilyInstance)doc.GetElement(new ElementId(pair.Key));
     if (!DatGiaDo.SupportsDuct(fi, duct)) throw new InvalidOperationException();
     var p = ((LocationPoint)fi.Location).Point;
     Near(p.Z, initialBottom + rise * Mm);
     Near(p.DistanceTo(pair.Value + XYZ.BasisZ * (rise * Mm)), 0);
     var rod = fi.LookupParameter("Chieu_dai_ty").AsDouble();
     Near(rod, (1200 - rise) * Mm);
     Near(rod, Length(slab, fi, p, Axis(duct).Direction));
    }
   }
   Check(0);
   using (var updater = new SupportUpdater(app.ActiveAddInId, duct, points, slab)) {
    int rise = 0;
    foreach (int step in new[] { 200, -100 }) {
     int calls = updater.Calls;
     using (var tx = new Transaction(doc, "X-MEP · Đổi cao độ ống")) {
      tx.Start();
      ElementTransformUtils.MoveElements(doc, ids, XYZ.BasisZ * (step * Mm));
      if (tx.Commit() != TransactionStatus.Committed) throw new InvalidOperationException();
     }
     if (updater.Calls <= calls) throw new InvalidOperationException();
     rise += step;
     Check(rise);
    }
   }
   DatGiaDo.TryHorizontal(app, duct);
   Check(100);
   return $" Ống 406,4 × 254 mm, {added.Length} giá. Nâng 200 rồi hạ 100 mm, " +
    "ty đo hai phía tới sàn, làm tròn xuống 1200 → 1000 → 1100 mm. Giữ ID và liên kết.";
  }
 }
}
