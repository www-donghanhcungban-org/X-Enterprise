using System;
using System.Linq;
using System.Runtime.Serialization;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.UI;

namespace XMEP {
 [DataContract]
 internal sealed class WriteRequest {
  [DataMember(IsRequired=true)] public string command { get; set; }
  [DataMember(IsRequired=true)] public string documentId { get; set; }
  [DataMember] public string previewToken { get; set; }
  [DataMember(IsRequired=true)] public Options config { get; set; }
  [DataContract] internal sealed class Options {
   [DataMember(IsRequired=true)] public long ductId { get; set; }
   [DataMember(IsRequired=true)] public bool dryRun { get; set; }
  }
  internal bool Valid() =>
   (command == "XMEP_ExtendDuct" || command == "XMEP_CheckDuct" || command == "XMEP_CheckUndo") &&
   Guid.TryParseExact(documentId, "N", out _) &&
   config != null && config.ductId > 0 &&
   (config.dryRun ? previewToken == null : Guid.TryParseExact(previewToken, "N", out _));
 }

 [DataContract]
 internal sealed class WriteResult {
  [DataMember] public bool success;
  [DataMember] public string summary;
  [DataMember] public string documentId;
  [DataMember] public int affectedCount;
  [DataMember(EmitDefaultValue=false)] public string previewToken;
 }

 internal sealed class BridgeWrite {
  readonly PreviewSlot slot = new PreviewSlot();
  internal void Invalidate() => slot.Clear();
  static WriteResult Reject(string reason) => new WriteResult { summary = reason };

  internal WriteResult Run(UIApplication app, WriteRequest request) {
   var doc = app.ActiveUIDocument?.Document;
   if (doc == null || request.documentId != BridgeRead.Resolve(doc) ||
       doc.IsFamilyDocument || doc.IsReadOnly || doc.IsModifiable)
    return Reject("Tài liệu đã đổi hoặc không thể ghi.");
   var duct = doc.GetElement(new ElementId(request.config.ductId)) as Duct;
   if (duct == null) return Reject("Không tìm thấy ống gió.");
   if (Rehearsal.Pending(doc)) return Reject("Đang chờ Undo, kiểm tra xmep:status.");
   bool undo = request.command == "XMEP_CheckUndo";
   bool check = request.command == "XMEP_CheckDuct" || undo;
   if (check && (doc.IsWorkshared || doc.IsLinked || !doc.Title.StartsWith("T128-", StringComparison.OrdinalIgnoreCase)
       || !BoLenh.DuctBridge.CanTest(duct)))
    return Reject("Chỉ thử trên ống tròn thẳng ngang ở bản sao T128- cục bộ không worksharing.");
   var count = check ? 2 : BoLenh.DuctBridge.OpenEnds(duct).Count();
   if (count < 1 || count > 2) return Reject("Ống không có đầu trống hợp lệ.");
   var result = new WriteResult {
    documentId = request.documentId, affectedCount = count,
    summary = $"{doc.Title} · ống {duct.Id.Value} ({duct.Name}) · thêm {count} đoạn 300 mm dọc theo các đầu trống."
   };
   if (check) {
    result.affectedCount = 0;
    result.summary = $"{doc.Title} · theo ống {duct.Id.Value}, dựng tạm ống 7162,8 mm lệch ngang 1500 mm, " +
     "nối 2 đầu 300 mm, nạp family giá X-MEP, thử đặt giá ngang hai lần rồi rollback toàn nhóm. Không lưu.";
   }
   if (undo) {
    result.summary = $"{doc.Title} · theo ống {duct.Id.Value}, dựng ống 7162,8 mm lệch 1500 mm, nối hai đầu 300 mm, " +
     "nạp family, đặt giá, tăng đường kính 3 đoạn 50,8 mm, dời riêng tuyến 300 mm, " +
     "kiểm đai tự cập nhật, đặt lại. Gộp giao dịch rồi gửi Undo thật một lần. " +
     "Không thao tác xen giữa. Nếu Undo lỗi có thể còn thay đổi. Không lưu. Kiểm tra xmep:status.";
   }
   if (request.config.dryRun) {
    result.previewToken = slot.Issue(request.documentId, duct.UniqueId, count, DateTime.UtcNow, request.command);
   } else {
    if (!slot.Consume(request.previewToken, request.documentId, duct.UniqueId, count, DateTime.UtcNow, request.command))
     return Reject("Xem trước đã hết hiệu lực. Kiểm tra lại mô hình.");
    if (check) return Rehearsal.Run(app, duct, result, undo);
    try { BoLenh.DuctBridge.Extend(duct, count); }
    catch (InvalidOperationException) { return Reject("Revit từ chối kéo tuyến. Kiểm tra kết nối và loại ống."); }
   }
   result.success = true;
   return result;
  }
 }
}
