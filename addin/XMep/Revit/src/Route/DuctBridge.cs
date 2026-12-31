using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;

namespace XMEP.BoLenh {
 public static class DuctBridge {
  public static bool CanTest(Duct source) =>
   (source.Location as LocationCurve)?.Curve is Line line && Math.Abs(line.Direction.Z) < 1e-8 &&
   Model.Ends(source).Any(c => c.Shape == ConnectorProfileType.Round);

  public static bool Rectangular(Duct source) =>
   (source.Location as LocationCurve)?.Curve is Line line && Math.Abs(line.Direction.Z) < 1e-8 &&
   source.ReferenceLevel != null && Model.Ends(source).Any(c => c.Shape == ConnectorProfileType.Rectangular);

  public static Duct TestRun(Duct source, bool rectangular = false) {
   var axis = (Line)((LocationCurve)source.Location).Curve;
   var start = axis.GetEndPoint(0) + XYZ.BasisZ.CrossProduct(axis.Direction) * Model.Feet(1500);
   if (rectangular) start += XYZ.BasisZ * Model.Feet(20000);
   var end = start + axis.Direction * Model.Feet(7162.8);
   Duct created = null;
   Model.Change(source.Document, "X-MEP · Ống tạm", () => {
    created = (Duct)Model.CreateRun(source.Document, Model.Ends(source).First(), SystemGroup.Duct,
     start, end, source.GetTypeId());
    if (rectangular) {
     created.get_Parameter(BuiltInParameter.RBS_CURVE_WIDTH_PARAM).Set(Model.Feet(406.4));
     created.get_Parameter(BuiltInParameter.RBS_CURVE_HEIGHT_PARAM).Set(Model.Feet(254));
    }
   });
   return created;
  }

  public static IEnumerable<Connector> OpenEnds(Element duct) {
   if (!(duct is Duct) || duct.Pinned || duct.GroupId != ElementId.InvalidElementId)
    return Enumerable.Empty<Connector>();
   return Model.Ends(duct).Where(c => Model.ValidGroup(c, SystemGroup.Duct) && !c.IsConnected);
  }

  public static void Extend(Duct duct, int expected) {
   var doc = duct.Document;
   Model.Change(doc, "X-MEP · Kéo tuyến 300 mm", () => {
    if (expected < 1 || expected > 2 || OpenEnds(duct).Count() != expected ||
        Model.Bloom(doc, new[]{duct}, SystemGroup.Duct, 300) != expected ||
        OpenEnds(duct).Any()) throw new InvalidOperationException("Đầu nối thay đổi.");
   });
  }
 }
}
