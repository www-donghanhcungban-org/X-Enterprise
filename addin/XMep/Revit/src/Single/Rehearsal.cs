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
        && DuctIds(target).SetEquals(originalDucts) && Supports(target).SetEquals(original))
     outcome = "TransactionUndone đúng nhóm, tập ID ống và giá trở về ban đầu.";
   } catch (Exception) { outcome = "Không đọc được kết quả Undo."; }
  }

  static void Shift(UIApplication app, Duct duct, HashSet<long> routes, long[] added, HashSet<long> once) {
   var doc = duct.Document;
   var axis = (Line)((LocationCurve)duct.Location).Curve;
   var offset = XYZ.BasisZ.CrossProduct(axis.Direction).Normalize() * (300 / 304.8);
   var starts = routes.ToDictionary(k => k, k =>
    ((LocationCurve)doc.GetElement(new ElementId(k)).Location).Curve.GetEndPoint(0));
   var points = added.ToDictionary(k => k, k =>
    ((LocationPoint)doc.GetElement(new ElementId(k)).Location).Point);
   using (var tx = new Transaction(doc, "X-MEP · Dời tuyến cùng giá liên kết")) {
    tx.Start();
    ElementTransformUtils.MoveElements(doc, routes.Select(k => new ElementId(k)).ToList(), offset);
    doc.Regenerate();
    foreach (var pair in points) {
     var support = doc.GetElement(new ElementId(pair.Key));
     if (!DatGiaDo.SupportsDuct(support, duct)) throw new InvalidOperationException();
     var delta = pair.Value + offset - ((LocationPoint)support.Location).Point;
     if (!delta.IsZeroLength()) ElementTransformUtils.MoveElement(doc, support.Id, delta);
    }
    if (tx.Commit() != TransactionStatus.Committed) throw new InvalidOperationException();
   }
   DatGiaDo.TryHorizontal(app, duct);
   if (!Supports(doc).SetEquals(once) || BoLenh.DuctBridge.OpenEnds(duct).Any())
    throw new InvalidOperationException();
   foreach (var pair in starts) {
    var curve = ((LocationCurve)doc.GetElement(new ElementId(pair.Key)).Location).Curve;
    if (curve.GetEndPoint(0).DistanceTo(pair.Value + offset) > 1e-6) throw new InvalidOperationException();
   }
   foreach (var pair in points) {
    var support = doc.GetElement(new ElementId(pair.Key));
    if (!DatGiaDo.SupportsDuct(support, duct) ||
        ((LocationPoint)support.Location).Point.DistanceTo(pair.Value + offset) > 1e-6)
     throw new InvalidOperationException();
   }
  }

  internal static WriteResult Run(UIApplication app, Duct template, WriteResult result, bool undo) {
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
     var duct = BoLenh.DuctBridge.TestRun(template);
     id = duct.Id;
     step = "kéo tuyến";
     BoLenh.DuctBridge.Extend(duct, 2);
     if (Ducts(doc) != total + 3) throw new InvalidOperationException();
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
      Shift(app, duct, routes, added, once);
      result.summary += " Dời 3 đoạn và toàn bộ giá 300 mm, đặt lại giữ nguyên ID và XMEP_Ong.";
      step = "gộp giao dịch";
      var cmd = RevitCommandId.LookupPostableCommandId(PostableCommand.Undo);
      if (group.Assimilate() != TransactionStatus.Committed) throw new InvalidOperationException();
      committed = true;
      result.affectedCount = added.Length + 3;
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
   if ((id != null && doc.GetElement(id) != null) || Ducts(doc) != total || !Supports(doc).SetEquals(before))
    throw new InvalidOperationException("Cần kiểm tra lại mô hình.");
   result.summary += " Đã rollback, số ống và tập giá trở về ban đầu.";
   return result;
  }
 }
}
