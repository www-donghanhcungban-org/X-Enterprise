using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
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

  internal static WriteResult Run(UIApplication app, Duct template, WriteResult result) {
   var doc = template.Document;
   var before = Supports(doc);
   int total = Ducts(doc);
   var step = "dựng ống tạm";
   ElementId id = null;
   using (var group = new TransactionGroup(doc, "X-MEP · Kiểm thử tuyến và giá đỡ")) {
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
      $"tổng tăng sau lần 2: {twice.Count - before.Count}, HT_Ong khớp: {linked}, " +
      $"giữ nguyên tập giá: {twice.SetEquals(once)}.";
    } catch (Exception ex) {
     result.success = false;
     result.summary = $"Lỗi khi {step} ({ex.GetType().Name}).";
    } finally {
     if (group.RollBack() != TransactionStatus.RolledBack)
      throw new InvalidOperationException("Chưa xác nhận hoàn tác.");
    }
   }
   if ((id != null && doc.GetElement(id) != null) || Ducts(doc) != total || !Supports(doc).SetEquals(before))
    throw new InvalidOperationException("Cần kiểm tra lại mô hình.");
   result.summary += " Đã rollback, số ống và tập giá trở về ban đầu.";
   return result;
  }
 }
}
