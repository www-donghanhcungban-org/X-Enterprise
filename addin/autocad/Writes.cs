using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace Xmcp;

/// <summary>
/// Lệnh GHI có kiểm soát. Luật (khớp hợp đồng của hub, K-07): mặc định dryRun (chỉ tính, không ghi, cấp previewToken);
/// ghi thật cần previewToken còn hạn 10 phút, dùng MỘT lần, khớp lệnh + cấu hình + tài liệu của lần xem trước, VÀ
/// kế hoạch tính lại lúc ghi phải trùng bản tóm lúc xem trước (bản vẽ đổi giữa hai lần thì E-PREVIEW-CHANGED, chưa ghi gì).
/// Token bị tiêu thụ trước khi ghi nên không bao giờ chạy hai lần. Mọi hàm chạy trên luồng chính (qua MainThread).
/// </summary>
public static partial class Writes
{
    private const int MaxChanges = 5000;
    private const int DefaultChanges = 1000;
    private const int MaxIdsReturned = 200;
    private const int MaxMessages = 20;
    private const int MaxPreviews = 256;
    private static readonly TimeSpan TokenLife = TimeSpan.FromMinutes(10);
    private static readonly ConcurrentDictionary<string, Preview> Previews = new();

    private sealed record Preview(string Fingerprint, string Digest, DateTime Expires);

    public static readonly (string Name, string Description, JsonObject Schema)[] Catalog =
    [
        (
            "layer_create",
            "Tạo layer mới (không đổi layer đã có)",
            Schema(("name", "string"), ("colorIndex", "integer"))),
        (
            "text_replace",
            "Thay chuỗi trong TEXT/MTEXT của không gian mô hình; MText chỉ sửa ở đoạn chữ thuần (mã định dạng giữ nguyên); bỏ qua layer khoá",
            Schema(("find", "string"), ("replace", "string"), ("maxChanges", "integer"))),
        (
            "layer_set",
            "Đổi trạng thái layer ĐÃ CÓ (tắt/đóng băng/khoá/màu); không tạo, không xoá, không đụng layer xref",
            Schema(("name", "string"), ("isOff", "boolean"), ("isFrozen", "boolean"), ("isLocked", "boolean"), ("colorIndex", "integer"))),
        (
            "entity_delete",
            "Xoá phần tử theo handle (tối đa 5000) trong không gian mô hình/layout; từ chối nếu handle không thấy, nằm trong định nghĩa block hay ở layer khoá",
            Schema(("handles", "array"))),
        (
            "block_insert",
            "Chèn block từ kho block MEP (tên Hệ-PK-Loại-Cỡ / Hệ-ONG-Cỡ, tra bằng cad_block_catalog) vào không gian mô hình tại x,y; "
            + "nhập định nghĩa từ KHO-BLOCK-MEP.dwg nếu bản vẽ chưa có; đặt trên layer cùng tên block (tạo nếu chưa có); từ chối layer khoá",
            Schema(("name", "string"), ("x", "number"), ("y", "number"), ("rotationDeg", "number"), ("scale", "number"), ("layer", "string"), ("colorIndex", "integer"))),
        (
            "layer_import",
            "Nhập hàng loạt layer (tối đa 500 dòng): tạo layer chưa có, cập nhật layer đã có theo các ô được cho (màu ACI, linetype đã nạp, lineWeight, "
            + "isPlottable, description, isFrozen, isOff, isLocked); ô vắng = giữ nguyên. Dòng trùng tên khác nhau thì từ chối cả lệnh; "
            + "linetype chưa nạp hoặc đóng băng layer hiện hành cũng từ chối; không đụng layer xref",
            Schema(("layers", "objects"))),
        (
            "entity_layer_assign",
            "Chuyển từng phần tử (handle, tối đa 500) sang layer đích: assignments [{handle, layer, colorIndex?}]; tạo layer đích chưa có (createMissingLayers, mặc định true, "
            + "colorIndex chỉ dùng khi tạo). Từ chối cả lệnh nếu handle không thấy, phần tử nằm trong block/xref, layer hiện tại hoặc layer đích khoá/đóng băng, hoặc một handle gán hai layer",
            Schema(("assignments", "objects"), ("createMissingLayers", "boolean"))),
        (
            "layer_translate",
            "Đổi layer của MỌI phần tử (cả trong định nghĩa block thường và thuộc tính block; không xref, không block ẩn danh) từ layer nguồn sang layer đích theo bảng "
            + "map [{source, target, colorIndex?}]; source là tên chính xác hoặc tiền tố kết thúc bằng '*'; tên chính xác thắng tiền tố; tiền tố mơ hồ là lỗi; tạo layer đích chưa có "
            + "(colorIndex chỉ dùng khi tạo); không xoá layer nguồn; từ chối nếu layer nguồn hoặc đích khoá/đóng băng; layer 0 và Defpoints không là nguồn; tối đa 100000 phần tử",
            Schema(("map", "objects"))),
        (
            "attribute_set",
            "Đặt giá trị thuộc tính của tham chiếu block: edits [{handle, tag, value}] (tối đa 500; handle là tham chiếu block ở không gian mô hình/layout, tag không phân biệt hoa thường). "
            + "Thay cho nhập/tăng/đánh số thuộc tính: AI tự tính dãy giá trị (vị trí lấy từ cad_query block_attributes) rồi gửi. Từ chối cả lệnh nếu handle không phải tham chiếu block, "
            + "thiếu hoặc trùng thẻ, layer của block hoặc của thuộc tính khoá, một (handle, tag) hai giá trị",
            Schema(("edits", "objects"))),
        (
            "drawing_purge",
            "Dọn đối tượng không dùng bằng chính API Purge của AutoCAD: bật từng loại layers, blocks, linetypes, textStyles, dimStyles (mặc định không dọn gì; phải bật ít nhất một); "
            + "keepLayerNameContains là mảng chuỗi, layer có tên chứa chuỗi đó được giữ. Không đụng layer 0, Defpoints, layer hiện hành, layer/block xref, block ẩn danh, Continuous/ByLayer/ByBlock/Standard. "
            + "Một lượt: thứ chỉ hết dùng sau khi xoá lượt này cần chạy lại",
            Schema(("layers", "boolean"), ("blocks", "boolean"), ("linetypes", "boolean"), ("textStyles", "boolean"), ("dimStyles", "boolean"), ("keepLayerNameContains", "array"))),
        (
            "entity_move",
            "Dời phần tử: groups [{handles, dx, dy, dz?}], mỗi handle một nhóm, tổng tối đa 5000. Từ chối cả lệnh nếu có handle không thấy, "
            + "nằm trong block hoặc ở layer khoá/đóng băng",
            Schema(("groups", "objects"))),
        (
            "entity_copy",
            "Chép phần tử trong cùng không gian: groups [{handles, dx, dy, dz?}], một handle chép được tới nhiều chỗ, tổng tối đa 5000 bản. "
            + "Trả handle mới theo đúng thứ tự yêu cầu",
            Schema(("groups", "objects"))),
        (
            "block_explode",
            "Phá tham chiếu block (handles, tối đa 100) một cấp, trả handle các mảnh. Mảnh ở layer 0/ByBlock nhận layer, màu, nét của block; "
            + "thuộc tính HIỆN thành TEXT giữ giá trị, thuộc tính ẩn MẤT (xem trước có cảnh báo); bỏ mảnh đang ẩn của block động. Từ chối xref, MINSERT, block đặt không cho phá",
            Schema(("handles", "array"))),
        (
            "block_place",
            "Đặt block ĐÃ CÓ định nghĩa trong bản vẽ (name) vào không gian mô hình tại x, y, z?, rotationDeg?, scale? trên layer đã có; "
            + "thuộc tính lấy giá trị mặc định. Block của kho MEP dùng block_insert",
            Schema(("name", "string"), ("x", "number"), ("y", "number"), ("z", "number"), ("rotationDeg", "number"), ("scale", "number"), ("layer", "string"))),
        (
            "dimension_create",
            "Vẽ DIM thẳng (tối đa 500) vào không gian mô hình: dimensions [{x1, y1, x2, y2, px, py, layer, style?, rotationDeg?, text?}]; (px, py) là điểm đường "
            + "kích thước đi qua; thiếu rotationDeg thì đo dọc theo hai điểm; layer và DimStyle phải có sẵn, thiếu style thì dùng kiểu hiện hành",
            Schema(("dimensions", "objects"))),
        (
            "block_dynamic_set",
            "Đổi tham số block động: edits [{handle, name, value}] (tối đa 500; value là số hoặc chuỗi). Tra tên tham số bằng cad_query entity_geometry. "
            + "Từ chối cả lệnh nếu có block tĩnh, tham số không có/chỉ đọc hoặc giá trị ngoài danh sách cho phép",
            Schema(("edits", "objects"))),
        (
            "block_import",
            "Nhập định nghĩa block (kể cả block động) từ tệp DWG khác: path (đường dẫn ổ đĩa tới .dwg), names (tối đa 50). "
            + "Không ghi đè block đã có, không chèn; sau đó dùng block_place. Từ chối mã kho MEP (dùng block_insert) và khi block con trùng tên block đã có",
            Schema(("path", "string"), ("names", "array"))),
        (
            "entity_create",
            "Vẽ vào không gian mô hình (tối đa 500): entities [{type:line, layer, x1,y1,x2,y2} | {type:polyline, layer, points:[[x,y]…], closed?} "
            + "| {type:text, layer, x,y, text, height, rotationDeg?} | {type:circle, layer, x,y, radius} | {type:arc, layer, x,y, radius, startDeg, endDeg}]; layer phải có sẵn",
            Schema(("entities", "objects"))),
        (
            "entity_transform",
            "Xoay hoặc lật tại chỗ (handles, tối đa 5000): đúng một trong rotate {x, y, angleDeg} hoặc mirror {x1, y1, x2, y2}. Không giữ bản gốc",
            Schema(("handles", "array"), ("rotate", "object"), ("mirror", "object"))),
        (
            "entity_stretch",
            "Kéo giãn như STRETCH: handles, window {x1,y1,x2,y2}, dx, dy. Chỉ điểm nằm trong window mới dời (đầu đoạn thẳng, đỉnh polyline, "
            + "điểm DIM thẳng/nghiêng); block và chữ dời cả khi điểm chèn nằm trong window",
            Schema(("handles", "array"), ("window", "object"), ("dx", "number"), ("dy", "number"))),
        (
            "text_set",
            "Sửa nội dung theo handle: edits [{handle, text}] (tối đa 1000) cho TEXT, MTEXT hoặc chữ ghi đè của DIM (text rỗng = trả DIM về số đo). Chữ cho MTEXT không chứa \\ { }",
            Schema(("edits", "objects"))),
        (
            "entity_offset",
            "Offset đường (line, polyline, cung, tròn): handles, distance (đổi dấu để sang phía kia). Bản mới giữ layer và thuộc tính bản gốc",
            Schema(("handles", "array"), ("distance", "number"))),
        (
            "entity_appearance",
            "Đặt colorIndex (0 ByBlock, 256 ByLayer), linetype đã nạp, linetypeScale cho các handle",
            Schema(("handles", "array"), ("colorIndex", "integer"), ("linetype", "string"), ("linetypeScale", "number"))),
        (
            "hatch_create",
            "Tô hatch theo đường khép kín: boundaries (handles), layer có sẵn, pattern (mặc định SOLID, ANSI31…), scale, angleDeg",
            Schema(("boundaries", "array"), ("layer", "string"), ("pattern", "string"), ("scale", "number"), ("angleDeg", "number"))),
        (
            "block_define",
            "Tạo định nghĩa block THƯỜNG từ phần tử có sẵn: name (chưa có), handles, x, y là điểm gốc. Giữ nguyên bản gốc; đặt bằng block_place. Từ chối tên MEP và phần tử lồng block MEP",
            Schema(("name", "string"), ("handles", "array"), ("x", "number"), ("y", "number"))),
        (
            "drawing_open",
            "Mở tệp .dwg trên ổ đĩa (path, readOnly?) hoặc chuyển sang tab nếu đã mở",
            Schema(("path", "string"), ("readOnly", "boolean"))),
        (
            "drawing_close",
            "Đóng tài liệu đích. Từ chối nếu còn thay đổi chưa lưu: không bao giờ bỏ thay đổi",
            Schema()),
        (
            "drawing_save_copy",
            "Chép bản đang mở ra tệp .dwg MỚI (path); không ghi đè, không đổi tên bản đang mở. Dùng để sao lưu trước khi sửa",
            Schema(("path", "string"))),
        (
            "view_zoom",
            "Đưa khung nhìn về mặt bằng và zoom tới window {x1,y1,x2,y2}",
            Schema(("window", "object"))),
        (
            "plot_pdf",
            "Plot vùng window {x1,y1,x2,y2} (toạ độ mô hình) của Model ra PDF mới (path), theo hướng khung nhìn hiện hành, vừa khổ media A0–A4 (mặc định A3), style .ctb tuỳ chọn. Không ghi đè",
            Schema(("path", "string"), ("window", "object"), ("media", "string"), ("style", "string"))),
        (
            "drawing_save",
            "Lưu bản vẽ về đúng tệp đang mở, giữ định dạng DWG của tệp. Không nhận tham số, không lưu sang tên khác. Không lùi được: sao lưu tệp trước",
            Schema()),
    ];

    private static JsonObject Schema(params (string Name, string Type)[] fields)
    {
        var props = new JsonObject();
        foreach (var (name, type) in fields)
        {
            props[name] = type switch
            {
                "array" => new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" } },
                "objects" => new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "object" } },
                _ => new JsonObject { ["type"] = type },
            };
        }

        return new JsonObject { ["type"] = "object", ["properties"] = props };
    }

    private const string NoDocument = "(Start)";

    public static JsonNode Run(JsonObject input)
    {
        var command = input["command"] is JsonValue c && c.TryGetValue<string>(out var s) ? s : null;
        if (command is null || !Catalog.Any(x => x.Name == command))
        {
            throw new ApiException(400, $"Lệnh ghi không xác định. Hợp lệ: {string.Join(", ", Catalog.Select(x => x.Name))}");
        }

        if (Pure.ParseTarget(input, "config", out var body, out var documentId) is { } invalid)
        {
            throw new ApiException(400, invalid);
        }

        var config = body ?? new JsonObject();
        var dryRun = !(config["dryRun"] is JsonValue d && d.TryGetValue<bool>(out var flag) && !flag);
        // Ở tab Start chưa có tài liệu nào: chỉ drawing_open chạy được, dưới mã tài liệu giả NoDocument.
        var opening = command == "drawing_open"
            && Autodesk.AutoCAD.ApplicationServices.Core.Application.DocumentManager.MdiActiveDocument is null
            && documentId is null or NoDocument;
        var doc = opening ? null : Queries.FindDocument(documentId);
        if (doc is not null && !doc.Editor.IsQuiescent)
        {
            // Idle vẫn nổ khi người dùng đang giữa một lệnh: không xen vào, không tiêu thụ token.
            return Failure("E-BUSY: AutoCAD đang chạy lệnh khác; hoàn tất hoặc huỷ lệnh rồi thử lại");
        }

        return RunOn(command, config, doc, documentId, dryRun, input);
    }

    /// <summary>Phần sau khi đã chắc AutoCAD đang rảnh; tách riêng để bài thử trong accoreconsole gọi được từ một lệnh.</summary>
    internal static JsonNode RunOn(string command, JsonObject config, Document? doc, string? documentId, bool dryRun, JsonObject input)
    {
        var fingerprint = Pure.Fingerprint(command, config, doc?.Name ?? NoDocument);

        if (dryRun)
        {
            PurgeExpired();
            if (Previews.Count >= MaxPreviews)
            {
                return Failure($"E-PREVIEW-CAPACITY: đã có {MaxPreviews} bản xem trước chưa dùng; dùng hoặc chờ hết hạn rồi thử lại");
            }

            var plan = Execute(command, config, doc, commit: false, expectedDigest: null);
            if (plan["success"]?.GetValue<bool>() != true)
            {
                return plan; // kế hoạch lỗi thì không cấp token
            }

            var digest = plan["_digest"]!.GetValue<string>();
            plan.Remove("_digest");
            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
            Previews[token] = new Preview(fingerprint, digest, DateTime.UtcNow + TokenLife);
            plan["previewToken"] = token;
            return plan;
        }

        var presented = input["previewToken"] is JsonValue t && t.TryGetValue<string>(out var tk) ? tk : null;
        if (string.IsNullOrEmpty(presented) || documentId is null)
        {
            return Failure("E-PREVIEW-REQUIRED: Ghi cần previewToken và documentId từ lần xem trước");
        }

        // Tiêu thụ token TRƯỚC khi ghi: kể cả ghi lỗi giữa chừng, token không dùng lại được.
        if (!Previews.TryRemove(presented, out var preview) || preview.Expires < DateTime.UtcNow)
        {
            return Failure("E-PREVIEW-INVALID: previewToken không có, đã dùng hoặc hết hạn (10 phút)");
        }

        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(preview.Fingerprint), Encoding.UTF8.GetBytes(fingerprint)))
        {
            return Failure("E-PREVIEW-MISMATCH: lệnh, cấu hình hoặc tài liệu khác với lần xem trước");
        }

        var result = Execute(command, config, doc, commit: true, expectedDigest: preview.Digest);
        result.Remove("_digest");
        return result;
    }

    private static void PurgeExpired()
    {
        foreach (var (key, value) in Previews)
        {
            if (value.Expires < DateTime.UtcNow)
            {
                Previews.TryRemove(key, out _);
            }
        }
    }

    private static JsonObject Failure(string error) => new()
    {
        ["success"] = false,
        ["partialSuccess"] = false,
        ["errors"] = new JsonArray(error),
    };

    private static JsonObject Execute(string command, JsonObject config, Document? opened, bool commit, string? expectedDigest)
    {
        // opened == null chỉ xảy ra với drawing_open (xem Run); lệnh này không dùng doc.
        var doc = opened!;
        if (command == "drawing_save")
        {
            var saved = DrawingSave(config, doc, commit, expectedDigest);
            saved["documentId"] = doc.Name;
            saved["dryRun"] = !commit;
            return saved;
        }

        if (SessionCommands.Contains(command))
        {
            var name = opened?.Name ?? NoDocument; // đọc trước: sau drawing_close tài liệu không còn
            var done = Session(command, config, doc, commit, expectedDigest);
            done["documentId"] = name;
            done["dryRun"] = !commit;
            return done;
        }

        using (commit ? doc.LockDocument() : null)
        using (var tr = commit ? doc.Database.TransactionManager.StartTransaction()
                               : doc.Database.TransactionManager.StartOpenCloseTransaction())
        {
            var db = doc.Database;
            JsonObject result;
            try
            {
                result = command switch
                {
                    "layer_create" => LayerCreate(config, db, tr, commit, expectedDigest),
                    "layer_set" => LayerSet(config, db, tr, commit, expectedDigest),
                    "entity_delete" => EntityDelete(config, db, tr, commit, expectedDigest),
                    "block_insert" => BlockInsert(config, db, tr, commit, expectedDigest),
                    "layer_import" => LayerImport(config, db, tr, commit, expectedDigest),
                    "entity_layer_assign" => EntityLayerAssign(config, db, tr, commit, expectedDigest),
                    "layer_translate" => LayerTranslate(config, db, tr, commit, expectedDigest),
                    "attribute_set" => AttributeSet(config, db, tr, commit, expectedDigest),
                    "drawing_purge" => DrawingPurge(config, db, tr, commit, expectedDigest),
                    "entity_move" => EntityShift(false, config, db, tr, commit, expectedDigest),
                    "entity_copy" => EntityShift(true, config, db, tr, commit, expectedDigest),
                    "block_explode" => BlockExplode(config, db, tr, commit, expectedDigest),
                    "block_place" => BlockPlace(config, db, tr, commit, expectedDigest),
                    "dimension_create" => DimensionCreate(config, db, tr, commit, expectedDigest),
                    "block_dynamic_set" => BlockDynamicSet(config, db, tr, commit, expectedDigest),
                    "block_import" => BlockImport(config, db, tr, commit, expectedDigest),
                    "entity_create" => EntityCreate(config, db, tr, commit, expectedDigest),
                    "entity_transform" => EntityTransform(config, db, tr, commit, expectedDigest),
                    "entity_stretch" => EntityStretch(config, db, tr, commit, expectedDigest),
                    "text_set" => TextSet(config, db, tr, commit, expectedDigest),
                    "entity_offset" => EntityOffset(config, db, tr, commit, expectedDigest),
                    "entity_appearance" => EntityAppearance(config, db, tr, commit, expectedDigest),
                    "hatch_create" => HatchCreate(config, db, tr, commit, expectedDigest),
                    "block_define" => BlockDefine(config, db, tr, commit, expectedDigest),
                    _ => TextReplace(config, db, tr, commit, expectedDigest),
                };
            }
            catch (Autodesk.AutoCAD.Runtime.Exception ex)
            {
                // AutoCAD từ chối (layer hiện hành, đối tượng đang dùng…): giao dịch tự huỷ khi Dispose.
                result = Failure("E-AUTOCAD: " + ex.ErrorStatus);
            }

            if (commit && result["success"]?.GetValue<bool>() == true)
            {
                tr.Commit(); // lỗi thì Dispose huỷ cả giao dịch: không ghi dở
            }

            result["documentId"] = doc.Name;
            result["dryRun"] = !commit;
            return result;
        }
    }

    private static JsonObject Done(string summary, int affected, IEnumerable<string> ids, string digest, IEnumerable<string>? messages = null)
    {
        var result = new JsonObject
        {
            ["success"] = true,
            ["partialSuccess"] = false,
            ["summary"] = summary,
            ["affectedCount"] = affected,
            ["changedIds"] = new JsonArray(ids.Take(MaxIdsReturned).Select(i => (JsonNode)JsonValue.Create(i)!).ToArray()),
            ["errors"] = new JsonArray(),
            ["_digest"] = digest,
        };
        var notes = (messages ?? []).ToArray();
        if (notes.Length > 0)
        {
            result["messages"] = new JsonArray(notes.Take(MaxMessages).Select(m => (JsonNode)JsonValue.Create(m)!).ToArray());
            // Người duyệt phải biết còn bao nhiêu dòng chưa thấy.
            result["messageCount"] = notes.Length;
        }

        return result;
    }

    /// <summary>Lúc ghi, kế hoạch tính lại phải trùng bản tóm của lần xem trước; khác thì dừng, chưa đổi gì.</summary>
    private static JsonObject? Changed(string digest, string? expected) =>
        expected is not null && !string.Equals(digest, expected, StringComparison.Ordinal)
            ? Failure("E-PREVIEW-CHANGED: bản vẽ đã đổi từ lúc xem trước (tập phần tử/trạng thái khác); xem trước lại. Chưa ghi gì")
            : null;

    private static JsonObject LayerCreate(JsonObject config, Database db, Transaction tr, bool commit, string? expected)
    {
        var error = new[] { Pure.GetString(config, "name", out var rawName), Pure.GetInt(config, "colorIndex", out var colorValue) }
            .FirstOrDefault(e => e is not null);
        if (error is not null)
        {
            return Failure(error);
        }

        var name = rawName?.Trim() ?? "";
        if (name.Length is 0 or > 255)
        {
            return Failure("E-LAYER-NAME: name bắt buộc, tối đa 255 ký tự");
        }

        try
        {
            SymbolUtilityServices.ValidateSymbolName(name, false);
        }
        catch (Autodesk.AutoCAD.Runtime.Exception)
        {
            return Failure("E-LAYER-NAME: tên layer chứa ký tự không hợp lệ");
        }

        var color = colorValue ?? 7;
        if (color is < 1 or > 255)
        {
            return Failure("E-LAYER-COLOR: colorIndex phải từ 1 đến 255");
        }

        var table = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
        if (table.Has(name))
        {
            return Failure($"E-LAYER-EXISTS: layer \"{name}\" đã có; lệnh này không sửa layer đã có");
        }

        var digest = Pure.PlanDigest([$"create:{name.ToUpperInvariant()}:{color}"]);
        if (Changed(digest, expected) is { } changed)
        {
            return changed;
        }

        if (!commit)
        {
            return Done($"Sẽ tạo layer \"{name}\" (màu {color})", 1, [], digest);
        }

        table.UpgradeOpen();
        var record = new LayerTableRecord { Name = name, Color = Color.FromColorIndex(ColorMethod.ByAci, (short)color) };
        table.Add(record);
        tr.AddNewlyCreatedDBObject(record, true);
        return Done($"Đã tạo layer \"{name}\" (màu {color})", 1, [record.Handle.ToString()], digest);
    }

    private const string KhoFileName = "KHO-BLOCK-MEP.dwg";

    /// <summary>Mở KHO-BLOCK-MEP.dwg chỉ đọc và tìm block <paramref name="name"/>. Gọi <c>Dispose</c> trên Db khi xong.</summary>
    private static (Database? Db, ObjectId Id, string? Error) OpenKho(string khoPath, string name)
    {
        var src = new Database(false, true);
        try
        {
            src.ReadDwgFile(khoPath, FileOpenMode.OpenForReadAndAllShare, true, "");
            using var st = src.TransactionManager.StartOpenCloseTransaction();
            var sbt = (BlockTable)st.GetObject(src.BlockTableId, OpenMode.ForRead);
            if (!sbt.Has(name))
            {
                src.Dispose();
                return (null, ObjectId.Null, $"E-BLOCK-NOT-IN-KHO: kho không có block \"{name}\" (tra cad_block_catalog)");
            }

            return (src, sbt[name], null);
        }
        catch (Autodesk.AutoCAD.Runtime.Exception ex)
        {
            src.Dispose();
            return (null, ObjectId.Null, "E-KHO-READ: không đọc được kho block: " + ex.ErrorStatus);
        }
    }

    /// <summary>Định nghĩa block chỉ lấy từ KHO-BLOCK-MEP.dwg do hub chỉ định; đường dẫn lạ (khác tên file, UNC) bị từ chối.</summary>
    private static bool IsKhoFile(string? path) =>
        !string.IsNullOrEmpty(path)
        && Path.IsPathRooted(path)
        && !path.StartsWith(@"\\", StringComparison.Ordinal)
        && string.Equals(Path.GetFileName(path), KhoFileName, StringComparison.OrdinalIgnoreCase)
        && File.Exists(path);

    /// <summary>Bản vẽ giữ định nghĩa cũ thì block chèn vào thiếu thuộc tính mới của kho (R, VITRI…), attribute_set sau đó không ghi được: nhắc trước.</summary>
    private static string? OldDefinitionNote(BlockTableRecord definition, Transaction tr, string? khoPath)
    {
        static IEnumerable<string> Tags(BlockTableRecord block, Transaction t) =>
            block.Cast<ObjectId>().Select(id => t.GetObject(id, OpenMode.ForRead)).OfType<AttributeDefinition>().Select(a => a.Tag);

        if (!IsKhoFile(khoPath))
        {
            return null;
        }

        var (source, id, error) = OpenKho(khoPath!, definition.Name);
        if (source is null)
        {
            return $"dùng định nghĩa có sẵn trong bản vẽ, chưa đối chiếu được với kho ({error})";
        }

        using (source)
        {
            using var st = source.TransactionManager.StartOpenCloseTransaction();
            var missing = Pure.MissingTags(Tags(definition, tr), Tags((BlockTableRecord)st.GetObject(id, OpenMode.ForRead), st));
            return missing.Count == 0 ? null
                : $"định nghĩa có sẵn trong bản vẽ là bản cũ, thiếu thuộc tính {string.Join(", ", missing)} so với kho; attribute_set sẽ không ghi được các thuộc tính này";
        }
    }

    private static string Num(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static JsonObject BlockInsert(JsonObject config, Database db, Transaction tr, bool commit, string? expected)
    {
        var error = new[]
        {
            Pure.GetString(config, "name", out var rawName),
            Pure.GetString(config, "khoPath", out var khoPath),
            Pure.GetString(config, "layer", out var rawLayer),
            Pure.GetDouble(config, "x", out var xv),
            Pure.GetDouble(config, "y", out var yv),
            Pure.GetDouble(config, "rotationDeg", out var rotv),
            Pure.GetDouble(config, "scale", out var scalev),
            Pure.GetInt(config, "colorIndex", out var colorv),
        }.FirstOrDefault(e => e is not null);
        if (error is not null)
        {
            return Failure(error);
        }

        var name = rawName?.Trim();
        if (!Pure.IsKhoBlockName(name))
        {
            return Failure("E-BLOCK-NAME: name là tên block của kho MEP, dạng Hệ-PK-Loại-Cỡ hoặc Hệ-ONG-Cỡ (hệ OG, NN, OD)");
        }

        if (xv is null || yv is null)
        {
            return Failure("E-ARGS: x và y (toạ độ điểm chèn) bắt buộc");
        }

        var (x, y, rotation, scale, color) = (xv.Value, yv.Value, rotv ?? 0.0, scalev ?? 1.0, colorv ?? 7);
        if (Math.Abs(x) > 1e9 || Math.Abs(y) > 1e9)
        {
            return Failure("E-ARGS: x, y vượt giới hạn ±1e9");
        }

        if (rotation is < -360 or > 360)
        {
            return Failure("E-ARGS: rotationDeg phải trong [-360, 360]");
        }

        if (scale is <= 0 or > 1000)
        {
            return Failure("E-ARGS: scale phải trong (0, 1000]");
        }

        if (color is < 1 or > 255)
        {
            return Failure("E-LAYER-COLOR: colorIndex phải từ 1 đến 255");
        }

        var layerName = (rawLayer ?? name!).Trim();
        if (layerName.Length is 0 or > 255)
        {
            return Failure("E-LAYER-NAME: layer tối đa 255 ký tự");
        }

        try
        {
            SymbolUtilityServices.ValidateSymbolName(layerName, false);
        }
        catch (Autodesk.AutoCAD.Runtime.Exception)
        {
            return Failure("E-LAYER-NAME: tên layer chứa ký tự không hợp lệ");
        }

        var layers = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
        var layerNew = !layers.Has(layerName);
        if (!layerNew)
        {
            var existing = (LayerTableRecord)tr.GetObject(layers[layerName], OpenMode.ForRead);
            if (existing.IsLocked || existing.IsFrozen)
            {
                return Failure($"E-LAYER-LOCKED: layer \"{layerName}\" đang khoá hoặc đóng băng; mở khoá rồi thử lại");
            }
        }

        var blocks = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
        if (FlatBlocks.Blocked(db,tr)) return Failure("E-FLAT-BLOCK: nested_block_audit");
        var hasDefinition = blocks.Has(name!);
        Database? source = null;
        var sourceId = ObjectId.Null;
        if (!hasDefinition)
        {
            if (!IsKhoFile(khoPath))
            {
                return Failure($"E-KHO: bản vẽ chưa có block \"{name}\" và hub không cung cấp được {KhoFileName}");
            }

            var (db2, id2, openError) = OpenKho(khoPath!, name!);
            if (openError is not null)
            {
                return Failure(openError);
            }

            (source, sourceId) = (db2, id2);
        }

        using (source)
        {
            if ((source is not null && FlatBlocks.InvalidImport(source, sourceId, layerName)) ||
                (hasDefinition && FlatBlocks.Inspect(db, tr, blocks[name!], layerName).Any()))
                return Failure("E-FLAT-BLOCK: source");
            var digest = Pure.PlanDigest([
                $"block_insert:{name}:{Num(x)}:{Num(y)}:{Num(rotation)}:{Num(scale)}:{layerName.ToUpperInvariant()}"
                + $":{(layerNew ? "layer+" + color : "layer")}:{(hasDefinition ? "def" : "import")}",
            ]);
            if (Changed(digest, expected) is { } changed)
            {
                return changed;
            }

            var notes = new List<string>();
            if (!hasDefinition)
            {
                notes.Add($"nhập định nghĩa block từ {KhoFileName}");
            }
            else if (OldDefinitionNote((BlockTableRecord)tr.GetObject(blocks[name!], OpenMode.ForRead), tr, khoPath) is { } old)
            {
                notes.Add(old);
            }

            if (layerNew)
            {
                notes.Add($"tạo layer \"{layerName}\" (màu {color})");
            }

            var where = $"({Num(x)}, {Num(y)}), xoay {Num(rotation)}°, tỉ lệ {Num(scale)}, layer \"{layerName}\"";
            var tail = notes.Count > 0 ? "; " + string.Join("; ", notes) : "";
            if (!commit)
            {
                return Done($"Sẽ chèn block \"{name}\" tại {where}{tail}", 1, [], digest);
            }

            if (layerNew)
            {
                layers.UpgradeOpen();
                var record = new LayerTableRecord { Name = layerName, Color = Color.FromColorIndex(ColorMethod.ByAci, (short)color) };
                layers.Add(record);
                tr.AddNewlyCreatedDBObject(record, true);
            }

            var definitionId = hasDefinition ? blocks[name!] : ObjectId.Null;
            if (!hasDefinition)
            {
                var map = new IdMapping();
                db.WblockCloneObjects(new ObjectIdCollection { sourceId }, db.BlockTableId, map, DuplicateRecordCloning.Ignore, false);
                definitionId = map[sourceId].Value;
            }

            var modelSpace = (BlockTableRecord)tr.GetObject(blocks[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
            var reference = new BlockReference(new Point3d(x, y, 0), definitionId)
            {
                Layer = layerName,
                Rotation = rotation * Math.PI / 180.0,
                ScaleFactors = new Scale3d(scale),
            };
            modelSpace.AppendEntity(reference);
            tr.AddNewlyCreatedDBObject(reference, true);
            AppendDefaultAttributes((BlockTableRecord)tr.GetObject(definitionId, OpenMode.ForRead), reference, tr);
            if (FlatBlocks.Blocked(db, tr)) return Failure("E-FLAT-BLOCK: nested_block_audit");
            return DoneCreated($"Đã chèn block \"{name}\" tại {where}{tail}", [reference.Handle.ToString()], digest);
        }
    }

    private static JsonObject LayerSet(JsonObject config, Database db, Transaction tr, bool commit, string? expected)
    {
        var error = new[]
        {
            Pure.GetString(config, "name", out var rawName),
            Pure.GetInt(config, "colorIndex", out var color),
            Pure.GetBool(config, "isOff", out var off),
            Pure.GetBool(config, "isFrozen", out var frozen),
            Pure.GetBool(config, "isLocked", out var locked),
        }.FirstOrDefault(e => e is not null);
        if (error is not null)
        {
            return Failure(error);
        }

        var name = rawName?.Trim() ?? "";
        if (name.Length is 0 or > 255)
        {
            return Failure("E-LAYER-NAME: name bắt buộc, tối đa 255 ký tự");
        }

        if (name.Contains('|'))
        {
            return Failure("E-LAYER-XREF: layer của xref không sửa qua lệnh này");
        }

        if (color is < 1 or > 255)
        {
            return Failure("E-LAYER-COLOR: colorIndex phải từ 1 đến 255");
        }

        if (off is null && frozen is null && locked is null && color is null)
        {
            return Failure("E-LAYER-NOOP: cần ít nhất một trong isOff, isFrozen, isLocked, colorIndex");
        }

        var table = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
        if (!table.Has(name))
        {
            return Failure($"E-LAYER-MISSING: không có layer \"{name}\"");
        }

        var id = table[name];
        if (frozen == true && id == db.Clayer)
        {
            return Failure("E-LAYER-CURRENT: không đóng băng layer hiện hành");
        }

        var current = (LayerTableRecord)tr.GetObject(id, OpenMode.ForRead);
        var digest = Pure.PlanDigest(
        [
            $"set:{current.Name.ToUpperInvariant()}:{current.IsOff}:{current.IsFrozen}:{current.IsLocked}:{current.Color.ColorIndex}",
        ]);
        if (Changed(digest, expected) is { } changed)
        {
            return changed;
        }

        var changes = new List<string>();
        if (off is not null) { changes.Add($"isOff={off}"); }
        if (frozen is not null) { changes.Add($"isFrozen={frozen}"); }
        if (locked is not null) { changes.Add($"isLocked={locked}"); }
        if (color is not null) { changes.Add($"colorIndex={color}"); }
        var summary = $"layer \"{name}\": {string.Join(", ", changes)}";
        if (!commit)
        {
            return Done("Sẽ đổi " + summary, 1, [], digest);
        }

        var record = (LayerTableRecord)tr.GetObject(id, OpenMode.ForWrite);
        if (off is not null) { record.IsOff = off.Value; }
        if (frozen is not null) { record.IsFrozen = frozen.Value; }
        if (locked is not null) { record.IsLocked = locked.Value; }
        if (color is not null) { record.Color = Color.FromColorIndex(ColorMethod.ByAci, (short)color.Value); }
        return Done("Đã đổi " + summary, 1, [record.Handle.ToString()], digest);
    }

    private static JsonObject LayerImport(JsonObject config, Database db, Transaction tr, bool commit, string? expected)
    {
        if (Pure.ParseLayerRows(config["layers"], out var rows, out var notes) is { } parseError)
        {
            return Failure(parseError);
        }

        var layers = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
        var linetypes = (LinetypeTable)tr.GetObject(db.LinetypeTableId, OpenMode.ForRead);
        var lines = new List<string>();
        var plan = new List<(Pure.LayerRow Row, LayerTableRecord? Existing, ObjectId Linetype, List<string> Changes)>();
        foreach (var row in rows)
        {
            try
            {
                SymbolUtilityServices.ValidateSymbolName(row.Name, false);
            }
            catch (Autodesk.AutoCAD.Runtime.Exception)
            {
                return Failure($"E-LAYER-NAME: tên layer \"{row.Name}\" chứa ký tự không hợp lệ");
            }

            var linetypeId = ObjectId.Null;
            if (!string.IsNullOrEmpty(row.Linetype))
            {
                if (!linetypes.Has(row.Linetype))
                {
                    // Không tự nạp từ file .lin; thiếu thì từ chối cả lệnh, không im lặng giữ nét cũ rồi báo thành công.
                    return Failure($"E-LINETYPE-MISSING: bản vẽ chưa có linetype \"{row.Linetype}\" (layer \"{row.Name}\")");
                }

                linetypeId = linetypes[row.Linetype];
            }

            if (row.LineWeight is { } w && (w == -3 ? false : w < 0 || !Enum.IsDefined(typeof(LineWeight), (LineWeight)w)))
            {
                return Failure($"E-LINEWEIGHT: lineWeight {w} (layer \"{row.Name}\") không thuộc bảng chuẩn của AutoCAD (0, 5, 9, 13, 15, 18, 20, 25 … 211, hoặc -3 mặc định)");
            }

            LayerTableRecord? existing = layers.Has(row.Name)
                ? (LayerTableRecord)tr.GetObject(layers[row.Name], OpenMode.ForRead)
                : null;
            if (row.Frozen == true && existing is not null && existing.ObjectId == db.Clayer)
            {
                return Failure($"E-LAYER-CURRENT: layer \"{row.Name}\" đang hiện hành, AutoCAD không cho đóng băng");
            }

            var changes = new List<string>();
            if (existing is null)
            {
                changes.Add("tạo mới");
            }
            else
            {
                if (row.ColorIndex is { } c && !(existing.Color.IsByAci && existing.Color.ColorIndex == c)) { changes.Add($"màu {c}"); }
                if (!linetypeId.IsNull && existing.LinetypeObjectId != linetypeId) { changes.Add($"linetype {row.Linetype}"); }
                if (row.LineWeight is { } lw && existing.LineWeight != (LineWeight)lw) { changes.Add($"lineWeight {lw}"); }
                if (row.Plottable is { } p && existing.IsPlottable != p) { changes.Add($"isPlottable {p}"); }
                if (row.Description is { } d && !string.Equals(existing.Description ?? "", d, StringComparison.Ordinal)) { changes.Add("mô tả"); }
                if (row.Frozen is { } f && existing.IsFrozen != f) { changes.Add($"isFrozen {f}"); }
                if (row.Off is { } o && existing.IsOff != o) { changes.Add($"isOff {o}"); }
                if (row.Locked is { } l && existing.IsLocked != l) { changes.Add($"isLocked {l}"); }
            }

            lines.Add(existing is null
                ? $"new:{row.Name.ToUpperInvariant()}"
                : $"upd:{existing.Name.ToUpperInvariant()}:{existing.Color.ColorIndex}:{existing.LinetypeObjectId.Handle}:{(int)existing.LineWeight}"
                  + $":{existing.IsPlottable}:{existing.IsFrozen}:{existing.IsOff}:{existing.IsLocked}:{Pure.Sha256(existing.Description ?? "")}");
            plan.Add((row, existing, linetypeId, changes));
        }

        var digest = Pure.PlanDigest(lines);
        if (Changed(digest, expected) is { } changed)
        {
            return changed;
        }

        var created = plan.Count(x => x.Existing is null);
        var updated = plan.Count(x => x.Existing is not null && x.Changes.Count > 0);
        var same = plan.Count - created - updated;
        var summary = $"{created} layer tạo mới, {updated} cập nhật, {same} giữ nguyên (đã trùng bản vẽ)";
        var messages = plan.Where(x => x.Changes.Count > 0 && x.Existing is not null)
            .Select(x => $"\"{x.Row.Name}\": {string.Join(", ", x.Changes)}").Concat(notes);
        if (!commit)
        {
            return Done("Sẽ nhập layer: " + summary, created + updated, [], digest, messages);
        }

        var ids = new List<string>();
        var visibility = false;
        foreach (var (row, existing, linetypeId, changes) in plan)
        {
            if (existing is not null && changes.Count is 0)
            {
                continue;
            }

            LayerTableRecord record;
            if (existing is null)
            {
                record = new LayerTableRecord { Name = row.Name };
                layers.UpgradeOpen();
                layers.Add(record);
                tr.AddNewlyCreatedDBObject(record, true);
            }
            else
            {
                record = (LayerTableRecord)tr.GetObject(existing.ObjectId, OpenMode.ForWrite);
            }

            if (row.ColorIndex is { } color) { record.Color = Color.FromColorIndex(ColorMethod.ByAci, (short)color); }
            if (!linetypeId.IsNull) { record.LinetypeObjectId = linetypeId; }
            if (row.LineWeight is { } lw) { record.LineWeight = (LineWeight)lw; }
            if (row.Plottable is { } plottable) { record.IsPlottable = plottable; }
            if (row.Description is { } description) { record.Description = description; }
            if (row.Frozen is { } frozen) { record.IsFrozen = frozen; visibility = true; }
            if (row.Off is { } off) { record.IsOff = off; visibility = true; }
            if (row.Locked is { } locked) { record.IsLocked = locked; }
            ids.Add(record.Handle.ToString());
        }

        var note = visibility ? new[] { "Đã đổi đóng băng/tắt layer: nếu màn hình chưa đổi, gõ REGEN" } : [];
        return Done("Đã nhập layer: " + summary, created + updated, ids, digest, messages.Concat(note));
    }

    /// <summary>
    /// Dọn đối tượng KHÔNG dùng bằng chính API <c>Database.Purge</c> của AutoCAD (AutoCAD quyết cái gì xoá được, không tự suy).
    /// Một lượt: thứ chỉ hết dùng sau khi xoá lượt này (phụ thuộc lồng nhau) cần chạy lại.
    /// </summary>
    private static JsonObject DrawingPurge(JsonObject config, Database db, Transaction tr, bool commit, string? expected)
    {
        if (Pure.ParsePurge(config, out var kinds, out var keep) is { } parseError)
        {
            return Failure(parseError);
        }

        var ids = new ObjectIdCollection();
        var info = new Dictionary<ObjectId, (string Kind, string Name)>();
        void Add(string kind, ObjectId id, string name)
        {
            ids.Add(id);
            info[id] = (kind, name);
        }

        static bool Builtin(string name) =>
            name.Equals("Continuous", StringComparison.OrdinalIgnoreCase) || name.Equals("ByLayer", StringComparison.OrdinalIgnoreCase)
            || name.Equals("ByBlock", StringComparison.OrdinalIgnoreCase) || name.Equals("Standard", StringComparison.OrdinalIgnoreCase);

        if (kinds.Contains("layers"))
        {
            foreach (ObjectId id in (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead))
            {
                var layer = (LayerTableRecord)tr.GetObject(id, OpenMode.ForRead);
                if (id != db.Clayer && !Pure.KeepLayer(layer.Name, keep))
                {
                    Add("layers", id, layer.Name);
                }
            }
        }

        if (kinds.Contains("blocks"))
        {
            foreach (ObjectId id in (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead))
            {
                var block = (BlockTableRecord)tr.GetObject(id, OpenMode.ForRead);
                if (!block.IsLayout && !block.IsAnonymous && !block.IsFromExternalReference && !block.IsFromOverlayReference
                    && !block.Name.StartsWith('*'))
                {
                    Add("blocks", id, block.Name);
                }
            }
        }

        if (kinds.Contains("linetypes"))
        {
            foreach (ObjectId id in (LinetypeTable)tr.GetObject(db.LinetypeTableId, OpenMode.ForRead))
            {
                var linetype = (LinetypeTableRecord)tr.GetObject(id, OpenMode.ForRead);
                if (!Builtin(linetype.Name) && !linetype.Name.Contains('|'))
                {
                    Add("linetypes", id, linetype.Name);
                }
            }
        }

        if (kinds.Contains("textStyles"))
        {
            foreach (ObjectId id in (TextStyleTable)tr.GetObject(db.TextStyleTableId, OpenMode.ForRead))
            {
                var style = (TextStyleTableRecord)tr.GetObject(id, OpenMode.ForRead);
                if (!Builtin(style.Name) && !style.Name.Contains('|') && !style.IsShapeFile)
                {
                    Add("textStyles", id, style.Name);
                }
            }
        }

        if (kinds.Contains("dimStyles"))
        {
            foreach (ObjectId id in (DimStyleTable)tr.GetObject(db.DimStyleTableId, OpenMode.ForRead))
            {
                var style = (DimStyleTableRecord)tr.GetObject(id, OpenMode.ForRead);
                if (!Builtin(style.Name) && !style.Name.Contains('|'))
                {
                    Add("dimStyles", id, style.Name);
                }
            }
        }

        db.Purge(ids); // bỏ khỏi bộ sưu tập mọi thứ còn được dùng
        var purgeable = ids.Cast<ObjectId>().Select(id => (Id: id, info[id].Kind, info[id].Name))
            .OrderBy(x => Array.IndexOf(Pure.PurgeKinds, x.Kind)).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.Name, StringComparer.Ordinal).ToList();
        var digest = Pure.PlanDigest(purgeable.Select(x => $"purge:{x.Kind}:{x.Name.ToUpperInvariant()}"));
        if (Changed(digest, expected) is { } changed)
        {
            return changed;
        }

        var perKind = purgeable.GroupBy(x => x.Kind).Select(g =>
            $"{g.Key}: {g.Count()}" + " (" + string.Join(", ", g.Take(15).Select(x => x.Name)) + (g.Count() > 15 ? ", …" : "") + ")");
        var summary = $"{purgeable.Count} đối tượng không dùng";
        var messages = perKind.Concat(purgeable.Count > 0 ? ["Một lượt: thứ chỉ hết dùng sau lượt này cần chạy lại để dọn tiếp"] : []);
        if (!commit)
        {
            return Done("Sẽ dọn " + summary, purgeable.Count, [], digest, messages);
        }

        void EraseUnused()
        {
            foreach (var x in purgeable)
            {
                tr.GetObject(x.Id, OpenMode.ForWrite).Erase();
            }
        }

        if (purgeable.Count != 0 && !Pure.GuardPurge(() => LayoutItems(db, tr), EraseUnused))
        {
            return Failure("E-PURGE-CONTENT: Không xác nhận được bảo toàn phần tử Model/Layout, đã huỷ giao dịch");
        }

        return Done("Đã dọn " + summary, purgeable.Count, [], digest, messages);
    }

    private static IEnumerable<Pure.DrawingItem> LayoutItems(Database db, Transaction tr)
    {
        // Không duyệt định nghĩa block không dùng vì đó chính là đối tượng có thể bị dọn.
        var layouts = (DBDictionary)tr.GetObject(db.LayoutDictionaryId, OpenMode.ForRead);
        foreach (DBDictionaryEntry entry in layouts)
        {
            var layout = (Layout)tr.GetObject(entry.Value, OpenMode.ForRead);
            var space = (BlockTableRecord)tr.GetObject(layout.BlockTableRecordId, OpenMode.ForRead);
            var owner = layout.Handle.Value;
            // Kể cả layout trống cũng phải còn nguyên sau lượt dọn.
            yield return new(owner, space.Handle.Value, space.GetRXClass().Name);
            foreach (ObjectId id in space)
            {
                if (!id.IsErased)
                    yield return new(owner, id.Handle.Value, id.ObjectClass.Name);
            }
        }
    }

    private static string Clip(string text) => text.Length <= 60 ? text : text[..57] + "...";

    private static JsonObject AttributeSet(JsonObject config, Database db, Transaction tr, bool commit, string? expected)
    {
        if (Pure.ParseAttrEdits(config["edits"], out var edits, out var notes) is { } parseError)
        {
            return Failure(parseError);
        }

        var layers = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
        var problems = new List<string>();
        var plan = new List<(Pure.AttrEdit Edit, ObjectId AttributeId, string Old)>();
        var unchanged = 0;
        foreach (var group in edits.GroupBy(e => e.Handle))
        {
            var first = group.First();
            if (!db.TryGetObjectId(new Handle(first.Handle), out var id) || id.IsErased
                || !id.ObjectClass.IsDerivedFrom(Autodesk.AutoCAD.Runtime.RXObject.GetClass(typeof(BlockReference))))
            {
                problems.Add($"{first.HandleText}: không phải tham chiếu block");
                continue;
            }

            var reference = (BlockReference)tr.GetObject(id, OpenMode.ForRead);
            if (reference.OwnerId.ObjectClass.DxfName != "BLOCK_RECORD"
                || !((BlockTableRecord)tr.GetObject(reference.OwnerId, OpenMode.ForRead)).IsLayout)
            {
                problems.Add($"{first.HandleText}: tham chiếu block nằm trong định nghĩa block, không sửa qua lệnh này");
                continue;
            }

            if (((LayerTableRecord)tr.GetObject(layers[reference.Layer], OpenMode.ForRead)).IsLocked)
            {
                problems.Add($"{first.HandleText}: layer \"{reference.Layer}\" đang khoá");
                continue;
            }

            var attributes = new List<AttributeReference>();
            foreach (ObjectId attId in reference.AttributeCollection)
            {
                attributes.Add((AttributeReference)tr.GetObject(attId, OpenMode.ForRead));
            }

            foreach (var edit in group)
            {
                var matches = attributes.Where(a => string.Equals(a.Tag, edit.Tag, StringComparison.OrdinalIgnoreCase)).ToList();
                if (matches.Count == 0)
                {
                    problems.Add($"{edit.HandleText}: không có thuộc tính \"{edit.Tag}\" (có: {string.Join(", ", attributes.Select(a => a.Tag).Take(15))})");
                    continue;
                }

                if (matches.Count > 1)
                {
                    problems.Add($"{edit.HandleText}: thẻ \"{edit.Tag}\" trùng {matches.Count} thuộc tính, không biết sửa cái nào");
                    continue;
                }

                var attribute = matches[0];
                if (((LayerTableRecord)tr.GetObject(layers[attribute.Layer], OpenMode.ForRead)).IsLocked)
                {
                    problems.Add($"{edit.HandleText}/{edit.Tag}: layer \"{attribute.Layer}\" của thuộc tính đang khoá");
                    continue;
                }

                if (string.Equals(attribute.TextString, edit.Value, StringComparison.Ordinal))
                {
                    unchanged++;
                    continue;
                }

                plan.Add((edit, attribute.ObjectId, attribute.TextString));
            }
        }

        if (problems.Count > 0)
        {
            return Failure("E-ATTR-REJECTED: " + string.Join("; ", problems.Take(10))
                + (problems.Count > 10 ? $"; … (+{problems.Count - 10})" : "") + ". Chưa đổi gì");
        }

        var digest = Pure.PlanDigest(plan.OrderBy(p => p.Edit.Handle).ThenBy(p => p.Edit.Tag, StringComparer.OrdinalIgnoreCase)
            .Select(p => $"attr:{p.Edit.HandleText}:{p.Edit.Tag.ToUpperInvariant()}:{Pure.Sha256(p.Old)}"));
        if (Changed(digest, expected) is { } changed)
        {
            return changed;
        }

        var messages = plan.Select(p => $"{p.Edit.HandleText}/{p.Edit.Tag}: \"{Clip(p.Old)}\" → \"{Clip(p.Edit.Value)}\"")
            .Concat(unchanged > 0 ? [$"{unchanged} thuộc tính đã đúng giá trị, giữ nguyên"] : []).Concat(notes);
        var summary = $"{plan.Count} thuộc tính";
        if (!commit)
        {
            return Done("Sẽ sửa " + summary, plan.Count, plan.Select(p => p.Edit.HandleText).Distinct(), digest, messages);
        }

        foreach (var p in plan)
        {
            var attribute = (AttributeReference)tr.GetObject(p.AttributeId, OpenMode.ForWrite);
            attribute.TextString = p.Edit.Value;
            attribute.AdjustAlignment(db);
        }

        return Done("Đã sửa " + summary, plan.Count, plan.Select(p => p.Edit.HandleText).Distinct(), digest, messages);
    }

    private const int MaxTranslateEntities = 100_000;

    private static JsonObject LayerTranslate(JsonObject config, Database db, Transaction tr, bool commit, string? expected)
    {
        if (Pure.ParseLayerMap(config["map"], out var rules) is { } parseError)
        {
            return Failure(parseError);
        }

        var layers = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);

        // 1) Layer nguồn thật có trong bản vẽ → đích. Mơ hồ, nguồn khoá, đích khoá/đóng băng: từ chối cả lệnh.
        var problems = new List<string>();
        var plan = new Dictionary<string, Pure.MapRule>(StringComparer.OrdinalIgnoreCase); // tên layer hiện có → quy tắc
        foreach (ObjectId id in layers)
        {
            var layer = (LayerTableRecord)tr.GetObject(id, OpenMode.ForRead);
            if (Pure.IsSystemLayer(layer.Name) || layer.Name.Contains('|'))
            {
                continue; // layer hệ thống và layer xref không bao giờ là nguồn
            }

            if (Pure.ResolveLayer(layer.Name, rules, out var rule) is { } ambiguity)
            {
                problems.Add(ambiguity);
                continue;
            }

            if (rule is null || string.Equals(layer.Name, rule.Target, StringComparison.OrdinalIgnoreCase))
            {
                continue; // không quy tắc nào, hoặc đã mang tên đích
            }

            if (layer.IsLocked || layer.IsFrozen)
            {
                problems.Add($"layer nguồn \"{layer.Name}\" đang {(layer.IsLocked ? "khoá" : "đóng băng")} (mở ra rồi chạy lại)");
                continue;
            }

            plan[layer.Name] = rule;
        }

        // 2) Layer đích: có sẵn (không khoá/đóng băng) hoặc sẽ tạo; màu chỉ dùng khi tạo.
        var targets = new Dictionary<string, (string Name, bool IsNew, int? Color)>(StringComparer.OrdinalIgnoreCase);
        foreach (var rule in plan.Values.DistinctBy(r => r.Target, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                SymbolUtilityServices.ValidateSymbolName(rule.Target, false);
            }
            catch (Autodesk.AutoCAD.Runtime.Exception)
            {
                problems.Add($"layer đích \"{rule.Target}\": tên chứa ký tự không hợp lệ");
                continue;
            }

            if (layers.Has(rule.Target))
            {
                var existing = (LayerTableRecord)tr.GetObject(layers[rule.Target], OpenMode.ForRead);
                if (existing.IsLocked || existing.IsFrozen)
                {
                    problems.Add($"layer đích \"{existing.Name}\" đang khoá hoặc đóng băng");
                }

                targets[rule.Target] = (existing.Name, false, null);
                continue;
            }

            var colors = plan.Values.Where(r => string.Equals(r.Target, rule.Target, StringComparison.OrdinalIgnoreCase) && r.ColorIndex is not null)
                .Select(r => r.ColorIndex!.Value).Distinct().ToList();
            if (colors.Count > 1)
            {
                problems.Add($"layer đích mới \"{rule.Target}\" có nhiều colorIndex khác nhau ({string.Join(", ", colors)})");
            }

            targets[rule.Target] = (rule.Target, true, colors.Count == 1 ? colors[0] : null);
        }

        if (problems.Count > 0)
        {
            return Failure("E-TRANSLATE-REJECTED: " + string.Join("; ", problems.Take(10))
                + (problems.Count > 10 ? $"; … (+{problems.Count - 10})" : "") + ". Chưa đổi gì");
        }

        // 2b) Đếm và gom phần tử cần đổi: không gian mô hình, layout, định nghĩa block thường (không xref, không ẩn danh) và thuộc tính của tham chiếu block.
        var perSource = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var work = new List<ObjectId>();
        var blocks = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
        void Consider(ObjectId id, Entity entity)
        {
            if (plan.ContainsKey(entity.Layer))
            {
                perSource[entity.Layer] = perSource.GetValueOrDefault(entity.Layer) + 1;
                if (work.Count <= MaxTranslateEntities)
                {
                    work.Add(id);
                }
            }
        }

        foreach (ObjectId blockId in blocks)
        {
            var block = (BlockTableRecord)tr.GetObject(blockId, OpenMode.ForRead);
            if (block.IsFromExternalReference || block.IsFromOverlayReference || (!block.IsLayout && block.IsAnonymous))
            {
                continue;
            }

            foreach (ObjectId entityId in block)
            {
                var entity = (Entity)tr.GetObject(entityId, OpenMode.ForRead);
                Consider(entityId, entity);
                if (entity is BlockReference reference)
                {
                    foreach (ObjectId attId in reference.AttributeCollection)
                    {
                        Consider(attId, (Entity)tr.GetObject(attId, OpenMode.ForRead));
                    }
                }
            }
        }

        if (work.Count > MaxTranslateEntities)
        {
            return Failure($"E-TRANSLATE-TOO-MANY: hơn {MaxTranslateEntities} phần tử cần đổi; chia bảng map thành nhiều lần");
        }

        var newLayers = targets.Values.Where(t => t.IsNew).OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var digest = Pure.PlanDigest(
            newLayers.Select(t => $"newlayer:{t.Name.ToUpperInvariant()}:{t.Color}")
                .Concat(perSource.Select(p => $"tr:{p.Key.ToUpperInvariant()}:{p.Value}>{plan[p.Key].Target.ToUpperInvariant()}")));
        if (Changed(digest, expected) is { } changed)
        {
            return changed;
        }

        var messages = newLayers.Select(t => $"tạo layer \"{t.Name}\"" + (t.Color is { } c ? $" (màu {c})" : ""))
            .Concat(perSource.Select(p => $"\"{p.Key}\" → \"{targets[plan[p.Key].Target].Name}\": {p.Value} phần tử"));
        var summary = $"{work.Count} phần tử từ {perSource.Count} layer nguồn, {newLayers.Count} layer đích tạo mới";
        if (!commit)
        {
            return Done("Sẽ đổi layer của " + summary, work.Count, [], digest, messages);
        }

        if (newLayers.Count > 0)
        {
            layers.UpgradeOpen();
            foreach (var t in newLayers)
            {
                var record = new LayerTableRecord { Name = t.Name };
                if (t.Color is { } color)
                {
                    record.Color = Color.FromColorIndex(ColorMethod.ByAci, (short)color);
                }

                layers.Add(record);
                tr.AddNewlyCreatedDBObject(record, true);
            }
        }

        foreach (var id in work)
        {
            var entity = (Entity)tr.GetObject(id, OpenMode.ForWrite);
            entity.Layer = targets[plan[entity.Layer].Target].Name;
        }

        return Done("Đã đổi layer của " + summary, work.Count, [], digest, messages);
    }

    private static JsonObject EntityLayerAssign(JsonObject config, Database db, Transaction tr, bool commit, string? expected)
    {
        if (Pure.GetBool(config, "createMissingLayers", out var createFlag) is { } argError)
        {
            return Failure(argError);
        }

        if (Pure.ParseAssignments(config["assignments"], out var rows, out var notes) is { } parseError)
        {
            return Failure(parseError);
        }

        var create = createFlag ?? true;
        var layers = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
        var problems = new List<string>();

        // Layer đích: có sẵn thì dùng đúng cách viết của bản vẽ (không khoá/đóng băng), chưa có thì tạo (nếu được phép).
        var targets = new Dictionary<string, (string Name, bool IsNew, int? Color)>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            if (targets.ContainsKey(row.Layer))
            {
                continue;
            }

            try
            {
                SymbolUtilityServices.ValidateSymbolName(row.Layer, false);
            }
            catch (Autodesk.AutoCAD.Runtime.Exception)
            {
                problems.Add($"layer đích \"{row.Layer}\": tên chứa ký tự không hợp lệ");
                continue;
            }

            if (layers.Has(row.Layer))
            {
                var existing = (LayerTableRecord)tr.GetObject(layers[row.Layer], OpenMode.ForRead);
                if (existing.IsLocked || existing.IsFrozen)
                {
                    problems.Add($"layer đích \"{existing.Name}\" đang khoá hoặc đóng băng");
                }

                targets[row.Layer] = (existing.Name, false, null);
            }
            else if (!create)
            {
                problems.Add($"layer đích \"{row.Layer}\" chưa có và createMissingLayers=false");
            }
            else
            {
                targets[row.Layer] = (row.Layer, true, row.ColorIndex);
            }
        }

        var plan = new List<(Pure.Assignment Row, ObjectId Id, string Current, string Target)>();
        var unchanged = 0;
        foreach (var row in rows)
        {
            if (!targets.TryGetValue(row.Layer, out var target))
            {
                continue;
            }

            if (!db.TryGetObjectId(new Handle(row.Handle), out var id) || id.IsErased
                || !id.ObjectClass.IsDerivedFrom(Autodesk.AutoCAD.Runtime.RXObject.GetClass(typeof(Entity))))
            {
                problems.Add($"{row.HandleText}: không có phần tử này");
                continue;
            }

            var entity = (Entity)tr.GetObject(id, OpenMode.ForRead);
            if (entity.OwnerId.ObjectClass.DxfName != "BLOCK_RECORD"
                || !((BlockTableRecord)tr.GetObject(entity.OwnerId, OpenMode.ForRead)).IsLayout)
            {
                problems.Add($"{row.HandleText}: không nằm trực tiếp trong không gian mô hình/layout (trong block, thuộc tính hoặc đỉnh)");
                continue;
            }

            var current = (LayerTableRecord)tr.GetObject(layers[entity.Layer], OpenMode.ForRead);
            if (current.IsLocked || current.IsFrozen)
            {
                problems.Add($"{row.HandleText}: layer hiện tại \"{entity.Layer}\" đang {(current.IsLocked ? "khoá" : "đóng băng")}");
                continue;
            }

            if (string.Equals(entity.Layer, target.Name, StringComparison.OrdinalIgnoreCase))
            {
                unchanged++;
                continue;
            }

            plan.Add((row, id, entity.Layer, target.Name));
        }

        if (problems.Count > 0)
        {
            return Failure("E-ASSIGN-REJECTED: " + string.Join("; ", problems.Take(10))
                + (problems.Count > 10 ? $"; … (+{problems.Count - 10})" : "") + ". Chưa đổi gì");
        }

        var newLayers = targets.Values.Where(t => t.IsNew).OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var digest = Pure.PlanDigest(
            newLayers.Select(t => $"newlayer:{t.Name.ToUpperInvariant()}:{t.Color}")
                .Concat(plan.OrderBy(p => p.Row.Handle).Select(p => $"asg:{p.Row.HandleText}:{p.Current.ToUpperInvariant()}>{p.Target.ToUpperInvariant()}")));
        if (Changed(digest, expected) is { } changed)
        {
            return changed;
        }

        var perTarget = plan.GroupBy(p => p.Target, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase).Select(g => $"→ \"{g.Key}\": {g.Count()} phần tử");
        var messages = newLayers.Select(t => $"tạo layer \"{t.Name}\"" + (t.Color is { } c ? $" (màu {c})" : ""))
            .Concat(unchanged > 0 ? [$"{unchanged} phần tử đã ở đúng layer đích, giữ nguyên"] : [])
            .Concat(perTarget).Concat(notes);
        var summary = $"{plan.Count} phần tử sang layer đích, {newLayers.Count} layer tạo mới";
        if (!commit)
        {
            return Done("Sẽ chuyển " + summary, plan.Count, plan.Select(p => p.Row.HandleText), digest, messages);
        }

        if (newLayers.Count > 0)
        {
            layers.UpgradeOpen();
            foreach (var t in newLayers)
            {
                var record = new LayerTableRecord { Name = t.Name };
                if (t.Color is { } color)
                {
                    record.Color = Color.FromColorIndex(ColorMethod.ByAci, (short)color);
                }

                layers.Add(record);
                tr.AddNewlyCreatedDBObject(record, true);
            }
        }

        foreach (var p in plan)
        {
            ((Entity)tr.GetObject(p.Id, OpenMode.ForWrite)).Layer = p.Target;
        }

        return Done("Đã chuyển " + summary, plan.Count, plan.Select(p => p.Row.HandleText), digest, messages);
    }

    private static JsonObject EntityDelete(JsonObject config, Database db, Transaction tr, bool commit, string? expected)
    {
        if (config["handles"] is not JsonArray array || array.Count is 0 or > Pure.MaxHandles)
        {
            return Failure($"E-DELETE-ARGS: handles là mảng 1–{Pure.MaxHandles} chuỗi hex");
        }

        var table = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
        var found = new Dictionary<long, (ObjectId Id, string Handle, string Kind, string Layer)>();
        var problems = new List<string>();
        foreach (var item in array)
        {
            var text = item is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
            if (!Pure.TryParseHandle(text, out var value, out var canonical))
            {
                problems.Add($"{text}: không phải handle hex 1–16 chữ số");
                continue;
            }

            if (found.ContainsKey(value))
            {
                continue; // trùng handle (khác cách viết) gộp làm một
            }

            if (!db.TryGetObjectId(new Handle(value), out var id) || id.IsErased
                || !id.ObjectClass.IsDerivedFrom(Autodesk.AutoCAD.Runtime.RXObject.GetClass(typeof(Entity))))
            {
                problems.Add($"{canonical}: không có phần tử này");
                continue;
            }

            var entity = (Entity)tr.GetObject(id, OpenMode.ForRead);
            // Chỉ phần tử nằm trực tiếp trong không gian mô hình/layout. Phần tử trong định nghĩa block, ATTRIB, VERTEX… bị từ chối.
            if (entity.OwnerId.ObjectClass.DxfName != "BLOCK_RECORD"
                || !((BlockTableRecord)tr.GetObject(entity.OwnerId, OpenMode.ForRead)).IsLayout)
            {
                problems.Add($"{canonical}: không nằm trực tiếp trong không gian mô hình/layout (trong block, thuộc tính hoặc đỉnh)");
                continue;
            }

            if (((LayerTableRecord)tr.GetObject(table[entity.Layer], OpenMode.ForRead)).IsLocked)
            {
                problems.Add($"{canonical}: layer \"{entity.Layer}\" đang khoá");
                continue;
            }

            found[value] = (id, entity.Handle.ToString(), id.ObjectClass.DxfName, entity.Layer);
        }

        if (problems.Count > 0)
        {
            return Failure("E-DELETE-REJECTED: " + string.Join("; ", problems.Take(10)) + ". Chưa xoá gì");
        }

        var ordered = found.OrderBy(f => f.Key).Select(f => f.Value).ToList();
        var digest = Pure.PlanDigest(ordered.Select(f => $"del:{f.Handle}:{f.Kind}:{f.Layer}"));
        if (Changed(digest, expected) is { } changed)
        {
            return changed;
        }

        var notes = ordered.Select(f => $"{f.Handle}: {f.Kind} @ {f.Layer}").ToList();
        if (!commit)
        {
            return Done($"Sẽ xoá {ordered.Count} phần tử", ordered.Count, ordered.Select(f => f.Handle), digest, notes);
        }

        foreach (var f in ordered)
        {
            tr.GetObject(f.Id, OpenMode.ForWrite).Erase();
        }

        return Done($"Đã xoá {ordered.Count} phần tử", ordered.Count, ordered.Select(f => f.Handle), digest, notes);
    }

    private static JsonObject TextReplace(JsonObject config, Database db, Transaction tr, bool commit, string? expected)
    {
        var error = new[]
        {
            Pure.GetString(config, "find", out var findArg),
            Pure.GetString(config, "replace", out var replaceArg),
            Pure.GetInt(config, "maxChanges", out var capArg),
        }.FirstOrDefault(e => e is not null);
        if (error is not null)
        {
            return Failure(error);
        }

        var find = findArg ?? "";
        var replace = replaceArg;
        if (find.Length is 0 or > 200 || replace is null || replace.Length > 1000)
        {
            return Failure("E-TEXT-ARGS: find 1–200 ký tự, replace tối đa 1000 ký tự (có thể rỗng)");
        }

        var cap = capArg ?? DefaultChanges;
        if (cap is < 1 or > MaxChanges)
        {
            return Failure($"E-TEXT-ARGS: maxChanges phải từ 1 đến {MaxChanges}");
        }

        var replaceFormats = Pure.HasFormatChars(replace); // chèn \ { } vào MText sẽ tạo mã định dạng mới: không cho
        var locked = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var table = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
        var space = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
        var hits = new List<(ObjectId Id, string Handle, string Original)>();
        var skippedLocked = 0;
        var skippedFormat = 0;
        foreach (ObjectId id in space)
        {
            var dxf = id.ObjectClass.DxfName;
            if (dxf is not ("TEXT" or "MTEXT"))
            {
                continue;
            }

            var entity = (Entity)tr.GetObject(id, OpenMode.ForRead);
            string current;
            if (entity is MText mt)
            {
                current = mt.Contents;
                Pure.ReplaceInMText(current, find, replace, out var parts);
                if (parts == 0)
                {
                    continue;
                }

                if (replaceFormats)
                {
                    skippedFormat++;
                    continue;
                }
            }
            else
            {
                current = ((DBText)entity).TextString;
                if (!current.Contains(find, StringComparison.Ordinal))
                {
                    continue;
                }
            }

            if (!locked.TryGetValue(entity.Layer, out var isLocked))
            {
                isLocked = ((LayerTableRecord)tr.GetObject(table[entity.Layer], OpenMode.ForRead)).IsLocked;
                locked[entity.Layer] = isLocked;
            }

            if (isLocked)
            {
                skippedLocked++;
                continue;
            }

            hits.Add((id, entity.Handle.ToString(), current));
            if (hits.Count > cap)
            {
                return Failure($"E-TEXT-TOO-MANY: nhiều hơn {cap} phần tử khớp; thu hẹp find hoặc tăng maxChanges (tối đa {MaxChanges}). Chưa đổi gì");
            }
        }

        var digest = Pure.PlanDigest(
            hits.Select(h => $"txt:{h.Handle}:{Pure.Sha256(h.Original)}").Append($"locked:{skippedLocked}").Append($"fmt:{skippedFormat}"));
        if (Changed(digest, expected) is { } changed)
        {
            return changed;
        }

        var notes = new List<string>();
        if (skippedLocked > 0) { notes.Add($"bỏ qua {skippedLocked} phần tử ở layer khoá"); }
        if (skippedFormat > 0) { notes.Add($"bỏ qua {skippedFormat} MText vì chuỗi thay thế chứa ký tự định dạng (\\ {{ }})"); }
        var note = notes.Count > 0 ? ", " + string.Join(", ", notes) : "";
        if (!commit)
        {
            return Done($"Sẽ sửa {hits.Count} phần tử{note}", hits.Count, hits.Select(h => h.Handle), digest, notes);
        }

        foreach (var (id, _, _) in hits)
        {
            var entity = (Entity)tr.GetObject(id, OpenMode.ForWrite);
            if (entity is MText mt)
            {
                mt.Contents = Pure.ReplaceInMText(mt.Contents, find, replace, out _);
            }
            else
            {
                var text = (DBText)entity;
                text.TextString = text.TextString.Replace(find, replace, StringComparison.Ordinal);
            }
        }

        return Done($"Đã sửa {hits.Count} phần tử{note}", hits.Count, hits.Select(h => h.Handle), digest, notes);
    }
}
