using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace XMEP {
 [DataContract]
 internal sealed class BridgeRequest {
  [DataMember(IsRequired=true)] public string query { get; set; }
  [DataMember(IsRequired=true)] public Options @params { get; set; }
  [DataMember] public string documentId { get; set; }
  [DataContract] internal sealed class Options {
   [DataMember(IsRequired=true)] public int limit { get; set; }
  }
  internal bool Valid() {
   if (@params == null || @params.limit < 1 || @params.limit > 500) return false;
   if (query == "status") return documentId == null;
   return (query == "selection" || query == "routes" || query == "open_ducts" || query == "supports") &&
    Guid.TryParseExact(documentId, "N", out _);
  }
 }

 [DataContract]
 internal sealed class BridgeResult {
  [DataMember] public string version;
  [DataMember(EmitDefaultValue=false)] public string undoCheck;
  [DataMember] public string documentId;
  [DataMember] public string title;
  [DataMember] public string view;
  [DataMember] public bool truncated;
  [DataMember] public List<Row> items = new List<Row>();
  [DataContract] internal sealed class Row {
   [DataMember] public long id;
   [DataMember] public string category;
   [DataMember] public string name;
   [DataMember] public double? lengthMm;
   [DataMember(EmitDefaultValue=false)] public bool rectangularHorizontal;
  }
 }

 internal static class BridgeRead {
  static readonly ActiveSession<Document> Session = new ActiveSession<Document>();
  internal static string Resolve(Document doc) => Session.Resolve(doc, d => d.IsValidObject);
  internal static BridgeResult Run(UIApplication app, BridgeRequest request) {
   var result = new BridgeResult { version = typeof(BridgeRead).Assembly.GetName().Version.ToString() };
   var ui = app.ActiveUIDocument;
   result.documentId = Resolve(ui?.Document);
   if (ui == null) return request.query == "status" ? result : null;
   var doc = ui.Document;
   if (request.query != "status" && request.documentId != result.documentId) return null;
   result.title = doc.Title;
   result.view = ui.ActiveView?.Name;
   if (request.query == "status") {
    result.undoCheck = Rehearsal.Status(doc);
    return result;
   }
   using (var collector = new FilteredElementCollector(doc)) {
    IEnumerable<Element> elements;
    if (request.query == "selection")
     elements = ui.Selection.GetElementIds().Select(id => doc.GetElement(id)).Where(e => e != null);
    else if (request.query == "routes")
     elements = collector.OfClass(typeof(MEPCurve)).WhereElementIsNotElementType();
    else if (request.query == "open_ducts")
     elements = collector.OfClass(typeof(Autodesk.Revit.DB.Mechanical.Duct))
      .Where(e => BoLenh.DuctBridge.OpenEnds(e).Any());
    else
     elements = collector.OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>()
      .Where(f => f.Symbol.FamilyName.StartsWith("XMEP_GD_", StringComparison.OrdinalIgnoreCase));
    foreach (var e in elements) {
     if (result.items.Count >= request.@params.limit) { result.truncated = true; break; }
     var curve = (e.Location as LocationCurve)?.Curve;
     result.items.Add(new BridgeResult.Row {
      id = e.Id.Value, category = e.Category?.Name,
      rectangularHorizontal = e is Autodesk.Revit.DB.Mechanical.Duct d && BoLenh.DuctBridge.Rectangular(d),
      name = e is FamilyInstance f ? f.Symbol.FamilyName : e.Name,
      lengthMm = curve == null ? (double?)null : Math.Round(curve.Length * 304.8, 2)
     });
    }
   }
   return result;
  }
 }
}
