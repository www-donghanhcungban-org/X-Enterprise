using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;

namespace XMEP.BoLenh {
 public static class DuctBridge {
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
