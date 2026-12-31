using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;
using XMEP.Revit.Lenh;

namespace XMEP {
 internal static class Rehearsal {
  static HashSet<long> Supports(Document doc) {
   using (var all = new FilteredElementCollector(doc))
    return new HashSet<long>(all.OfClass(typeof(FamilyInstance)).OfCategory(BuiltInCategory.OST_DuctAccessory)
     .Cast<FamilyInstance>().Where(f => f.Symbol.FamilyName.StartsWith("XMEP_GD_", StringComparison.OrdinalIgnoreCase))
     .Select(f => f.Id.Value));
  }

  static int Ducts(Document doc) {
   using (var all = new FilteredElementCollector(doc))
    return all.OfClass(typeof(Duct)).GetElementCount();
  }

  static Document target;
  static string expected, outcome;
  static HashSet<long> original, originalDucts;
  static ElementId testFloor;
  static HashSet<long> DuctIds(Document doc) {
   using (var all = new FilteredElementCollector(doc))
    return new HashSet<long>(all.OfClass(typeof(Duct)).ToElementIds().Select(i => i.Value));
  }
  static bool Matches(Document doc) => target != null && target.IsValidObject && target.Equals(doc);
  internal static bool Pending(Document doc) => Matches(doc) && expected != null;
  internal static string Status(Document doc) => Matches(doc) ? outcome : null;
  internal static void Observe(DocumentChangedEventArgs args) {
   if (expected == null || !Matches(args.GetDocument())) return;
   target = args.GetDocument();
   var name = expected;
   expected = null;
   outcome = $"Chưa xác nhận Undo đúng nhóm thử ({args.Operation}).";
   try {
    if (args.Operation == UndoOperation.TransactionUndone && args.GetTransactionNames().Contains(name)
        && DuctIds(target).SetEquals(originalDucts) && Supports(target).SetEquals(original)
        && (testFloor == null || target.GetElement(testFloor) == null))
     outcome = "TransactionUndone đúng nhóm, tập ID ống và giá trở về ban đầu." +
      (testFloor == null ? "" : " Đã gỡ sàn tạm.");
   } catch (Exception) { outcome = "Không đọc được kết quả Undo."; }
  }

  static string Shift(UIApplication app, Duct duct, HashSet<long> routes, long[] added, HashSet<long> once) {
   var doc = duct.Document;
   var axis = (Line)((LocationCurve)duct.Location).Curve;
   var offset = XYZ.BasisZ.CrossProduct(axis.Direction).Normalize() * (300 / 304.8);
   var starts = routes.ToDictionary(k => k, k =>
    ((LocationCurve)doc.GetElement(new ElementId(k)).Location).Curve.GetEndPoint(0));
   var points = added.ToDictionary(k => k, k =>
    ((LocationPoint)doc.GetElement(new ElementId(k)).Location).Point);
   var ids = routes.Select(k => new ElementId(k)).ToList();
   var originalSize = duct.Diameter;
   var newSize = originalSize + 50.8 / 304.8;
   void Check(double size, XYZ shift) {
    if (!Supports(doc).SetEquals(once) || BoLenh.DuctBridge.OpenEnds(duct).Any())
     throw new InvalidOperationException();
    foreach (var id in ids)
     if (Math.Abs(((Duct)doc.GetElement(id)).Diameter - size) > 1e-6) throw new InvalidOperationException();
    foreach (var pair in points) {
     var support = doc.GetElement(new ElementId(pair.Key));
     if (!DatGiaDo.SupportsDuct(support, duct) ||
         Math.Abs(support.LookupParameter("Duong_kinh").AsDouble() - size) > 1e-6 ||
         ((LocationPoint)support.Location).Point.DistanceTo(pair.Value + shift) > 1e-6)
      throw new InvalidOperationException();
    }
   }
   Check(originalSize, XYZ.Zero);
   using (var updater = new SupportUpdater(app.ActiveAddInId, duct, points)) {
    using (var tx = new Transaction(doc, "X-MEP · Đổi đường kính ống")) {
     tx.Start();
     foreach (var id in ids) {
      var size = doc.GetElement(id).get_Parameter(BuiltInParameter.RBS_CURVE_DIAMETER_PARAM);
      if (Math.Abs(size.AsDouble() - newSize) > 1e-6 && !size.Set(newSize)) throw new InvalidOperationException();
     }
     if (tx.Commit() != TransactionStatus.Committed) throw new InvalidOperationException();
    }
    Check(newSize, XYZ.Zero);
    int resized = updater.Calls;
    if (resized == 0) throw new InvalidOperationException();
    using (var tx = new Transaction(doc, "X-MEP · Dời riêng tuyến")) {
     tx.Start();
     ElementTransformUtils.MoveElements(doc, ids, offset);
     if (tx.Commit() != TransactionStatus.Committed) throw new InvalidOperationException();
    }
    if (updater.Calls <= resized) throw new InvalidOperationException();
    Check(newSize, offset);
   }
   DatGiaDo.TryHorizontal(app, duct);
   Check(newSize, offset);
   foreach (var pair in starts) {
    var curve = ((LocationCurve)doc.GetElement(new ElementId(pair.Key)).Location).Curve;
    if (curve.GetEndPoint(0).DistanceTo(pair.Value + offset) > 1e-6) throw new InvalidOperationException();
   }
   return $" IUpdater: Ø{originalSize * 304.8:0.##} → Ø{newSize * 304.8:0.##} mm, " +
    $"{added.Length} đai tự đổi đường kính và theo tuyến 300 mm. Đặt lại giữ nguyên ID và XMEP_Ong.";
  }

  internal static WriteResult Run(UIApplication app, Duct template, WriteResult result, bool undo, bool rect) {
   Floor slab = null;
   ElementId slabId = null;
   var doc = template.Document;
   var before = Supports(doc);
   int total = Ducts(doc);
   var step = "dựng ống tạm";
   ElementId id = null;
   var prior = undo ? DuctIds(doc) : null;
   var name = "X-MEP · Thử tuyến " + Guid.NewGuid().ToString("N").Substring(0, 8);
   bool committed = false;
   using (var group = new TransactionGroup(doc, name)) {
    if (group.Start() != TransactionStatus.Started)
     throw new InvalidOperationException("Không mở được nhóm thử.");
    try {
     var duct = BoLenh.DuctBridge.TestRun(template, rect);
     id = duct.Id;
     step = "kéo tuyến";
     BoLenh.DuctBridge.Extend(duct, 2);
     if (Ducts(doc) != total + 3) throw new InvalidOperationException();
     if (rect) {
      step = "tạo sàn neo";
      slab = RodCheck.CreateFloor(duct);
      slabId = slab.Id;
     }
     step = "đặt giá";
     DatGiaDo.TryHorizontal(app, duct);
     var once = Supports(doc);
     var added = once.Except(before).ToArray();
     bool linked = added.All(key => DatGiaDo.SupportsDuct(doc.GetElement(new ElementId(key)), duct));
     step = "kiểm tra đặt lặp";
     DatGiaDo.TryHorizontal(app, duct);
     var twice = Supports(doc);
     result.success = added.Length > 0 && linked && once.IsSupersetOf(before) && twice.SetEquals(once);
     result.summary = $"Tạo ống tạm và nối 2 đầu. Giá mới lần 1: {added.Length}, " +
      $"tổng tăng sau lần 2: {twice.Count - before.Count}, XMEP_Ong khớp: {linked}, " +
      $"giữ nguyên tập giá: {twice.SetEquals(once)}.";
     if (undo && result.success) {
      step = "dời tuyến và cập nhật giá";
      var routes = DuctIds(doc);
      routes.ExceptWith(prior);
      if (routes.Count != 3) throw new InvalidOperationException();
      if (rect) {
       step = "đo ty và đổi cao độ";
       result.summary += RodCheck.Run(app, duct, routes, added, slab, () => Supports(doc).SetEquals(once));
      } else result.summary += Shift(app, duct, routes, added, once);
      step = "gộp giao dịch";
      var cmd = RevitCommandId.LookupPostableCommandId(PostableCommand.Undo);
      if (group.Assimilate() != TransactionStatus.Committed) throw new InvalidOperationException();
      committed = true;
      result.affectedCount = added.Length + (rect ? 4 : 3);
      testFloor = slabId;
      target = doc;
      original = before;
      originalDucts = prior;
      outcome = "Đã ghi, chưa gửi được Undo. Không lưu.";
      step = "gửi Undo sau khi đã ghi, không lưu";
      if (!app.CanPostCommand(cmd)) throw new InvalidOperationException();
      app.PostCommand(cmd);
      expected = name;
      outcome = "Đang chờ Undo.";
      result.summary += " Đã gửi Undo, cần xác nhận qua xmep:status.";
     }
    } catch (Exception ex) {
     result.success = false;
     result.summary = $"Lỗi khi {step} ({ex.GetType().Name}).";
    } finally {
     if (group.GetStatus() == TransactionStatus.Started && group.RollBack() != TransactionStatus.RolledBack)
      throw new InvalidOperationException("Chưa xác nhận hoàn tác.");
    }
   }
   if (committed) return result;
   if ((id != null && doc.GetElement(id) != null) || (slabId != null && doc.GetElement(slabId) != null)
       || Ducts(doc) != total || !Supports(doc).SetEquals(before))
    throw new InvalidOperationException("Cần kiểm tra lại mô hình.");
   result.summary += " Đã rollback, số ống và tập giá trở về ban đầu.";
   return result;
  }
 }
}
