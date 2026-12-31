using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using XMEP.Revit.Lenh;

namespace XMEP {
 // Document-local registration for one isolated run. No edits outside its new supports.
 internal sealed class SupportUpdater : IUpdater, IDisposable {
  readonly Floor slab;
  readonly UpdaterId id;
  readonly Document doc;
  readonly ElementId source;
  readonly string uniqueId;
  readonly XYZ origin, direction;
  readonly Dictionary<long, XYZ> points;
  internal int Calls { get; private set; }

  internal SupportUpdater(AddInId owner, Duct duct, Dictionary<long, XYZ> initial, Floor floor = null) {
   slab = floor;
   id = new UpdaterId(owner, new Guid("2a68065e-572e-45cf-a333-a1fe74d29fc8"));
   doc = duct.Document;
   source = duct.Id;
   uniqueId = duct.UniqueId;
   var axis = (Line)((LocationCurve)duct.Location).Curve;
   origin = axis.GetEndPoint(0);
   direction = axis.Direction;
   points = initial;
   UpdaterRegistry.RegisterUpdater(this, doc, true);
   try {
    UpdaterRegistry.AddTrigger(id, doc, new[] { source }, Element.GetChangeTypeAny());
   } catch { Dispose(); throw; }
  }

  public void Execute(UpdaterData data) {
   if (!doc.Equals(data.GetDocument()) || !data.GetModifiedElementIds().Contains(source)) return;
   var duct = doc.GetElement(source) as Duct;
   if (duct == null || duct.UniqueId != uniqueId ||
       !(slab == null ? BoLenh.DuctBridge.CanTest(duct) : BoLenh.DuctBridge.Rectangular(duct))) return;
   var axis = (Line)((LocationCurve)duct.Location).Curve;
   if (!axis.Direction.IsAlmostEqualTo(direction)) return;
   var offset = axis.GetEndPoint(0) - origin;
   if ((slab == null && Math.Abs(offset.Z) > 1e-6) || Math.Abs(offset.DotProduct(direction)) > 1e-6) return;
   foreach (var pair in points) {
    var support = doc.GetElement(new ElementId(pair.Key)) as FamilyInstance;
    if (support == null || support.Pinned || support.GroupId != ElementId.InvalidElementId ||
        !DatGiaDo.SupportsDuct(support, duct) || !(support.Location is LocationPoint location)) continue;
    var size = support.LookupParameter(slab == null ? "Duong_kinh" : "Chieu_dai_ty");
    if (size == null || size.IsReadOnly || size.StorageType != StorageType.Double) continue;
    var value = slab == null ? duct.Diameter :
     RodCheck.Length(slab, support, pair.Value + offset, direction);
    if (Math.Abs(size.AsDouble() - value) > 1e-6) size.Set(value);
    var delta = pair.Value + offset - location.Point;
    if (delta.GetLength() > 1e-6) ElementTransformUtils.MoveElement(doc, support.Id, delta);
   }
   Calls++;
  }

  public void Dispose() => UpdaterRegistry.UnregisterUpdater(id, doc);
  public UpdaterId GetUpdaterId() => id;
  public string GetUpdaterName() => "X-MEP · Giá ống gió thử nghiệm";
  public string GetAdditionalInformation() => "Theo đường kính và vị trí tuyến ngang T-128.";
  public ChangePriority GetChangePriority() => ChangePriority.FreeStandingComponents;
 }
}
