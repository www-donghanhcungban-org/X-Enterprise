using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;

namespace Xmcp;

/// <summary>
/// Lệnh GHI có kiểm soát. Luật (khớp hợp đồng của hub, K-07): mặc định dryRun (chỉ tính, không ghi, cấp previewToken);
/// ghi thật cần previewToken còn hạn 10 phút, dùng MỘT lần, khớp lệnh + cấu hình + tài liệu của lần xem trước.
/// Token bị tiêu thụ trước khi ghi nên không bao giờ chạy hai lần. Mọi hàm chạy trên luồng chính (qua MainThread).
/// </summary>
public static class Writes
{
    private const int MaxChanges = 5000;
    private const int DefaultChanges = 1000;
    private const int MaxIdsReturned = 200;
    private static readonly TimeSpan TokenLife = TimeSpan.FromMinutes(10);
    private static readonly ConcurrentDictionary<string, Preview> Previews = new();

    private sealed record Preview(string Fingerprint, DateTime Expires);

    public static readonly (string Name, string Description, JsonObject Schema)[] Catalog =
    [
        (
            "layer_create",
            "Tạo layer mới (không đổi layer đã có)",
            Schema(("name", "string"), ("colorIndex", "integer")) ),
        (
            "text_replace",
            "Thay chuỗi trong TEXT/MTEXT của không gian mô hình (bỏ qua layer bị khoá)",
            Schema(("find", "string"), ("replace", "string"), ("maxChanges", "integer"))),
    ];

    private static JsonObject Schema(params (string Name, string Type)[] fields)
    {
        var props = new JsonObject();
        foreach (var (name, type) in fields)
        {
            props[name] = new JsonObject { ["type"] = type };
        }

        return new JsonObject { ["type"] = "object", ["properties"] = props };
    }

    public static JsonNode Run(JsonObject input)
    {
        var command = input["command"] is JsonValue c && c.TryGetValue<string>(out var s) ? s : null;
        if (command is null || !Catalog.Any(x => x.Name == command))
        {
            throw new ApiException(400, $"Lệnh ghi không xác định. Hợp lệ: {string.Join(", ", Catalog.Select(x => x.Name))}");
        }

        var config = input["config"] as JsonObject ?? new JsonObject();
        var dryRun = !(config["dryRun"] is JsonValue d && d.TryGetValue<bool>(out var flag) && !flag);
        string? documentId = input["documentId"] is JsonValue di && di.TryGetValue<string>(out var id) ? id : null;
        var doc = Queries.FindDocument(documentId);
        var fingerprint = Fingerprint(command, config, doc.Name);

        if (dryRun)
        {
            var plan = Execute(command, config, doc, commit: false);
            if (plan["success"]?.GetValue<bool>() != true)
            {
                return plan; // kế hoạch lỗi thì không cấp token
            }

            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
            PurgeExpired();
            Previews[token] = new Preview(fingerprint, DateTime.UtcNow + TokenLife);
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

        return Execute(command, config, doc, commit: true);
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

    private static string Fingerprint(string command, JsonObject config, string document)
    {
        var copy = (JsonObject)Canonical(config)!;
        copy.Remove("dryRun");
        var raw = Encoding.UTF8.GetBytes(command + "\n" + document + "\n" + copy.ToJsonString());
        return Convert.ToHexString(SHA256.HashData(raw));
    }

    /// <summary>Sắp khoá để cùng nội dung luôn cho cùng chuỗi, bất kể thứ tự client gửi.</summary>
    private static JsonNode? Canonical(JsonNode? node) => node switch
    {
        JsonObject o => new JsonObject(o.OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => new KeyValuePair<string, JsonNode?>(p.Key, Canonical(p.Value)))),
        JsonArray a => new JsonArray(a.Select(Canonical).ToArray()),
        null => null,
        _ => node.DeepClone(),
    };

    private static JsonObject Failure(string error) => new()
    {
        ["success"] = false,
        ["partialSuccess"] = false,
        ["errors"] = new JsonArray(error),
    };

    private static JsonObject Execute(string command, JsonObject config, Document doc, bool commit)
    {
        using (commit ? doc.LockDocument() : null)
        using (var tr = commit ? doc.Database.TransactionManager.StartTransaction()
                               : doc.Database.TransactionManager.StartOpenCloseTransaction())
        {
            var result = command == "layer_create"
                ? LayerCreate(config, doc.Database, tr, commit)
                : TextReplace(config, doc.Database, tr, commit);
            if (commit && result["success"]?.GetValue<bool>() == true)
            {
                tr.Commit(); // lỗi thì Dispose huỷ cả giao dịch: không ghi dở
            }

            result["documentId"] = doc.Name;
            result["dryRun"] = !commit;
            return result;
        }
    }

    private static JsonObject Done(string summary, int affected, IEnumerable<string> ids) => new()
    {
        ["success"] = true,
        ["partialSuccess"] = false,
        ["summary"] = summary,
        ["affectedCount"] = affected,
        ["changedIds"] = new JsonArray(ids.Take(MaxIdsReturned).Select(i => (JsonNode)JsonValue.Create(i)!).ToArray()),
        ["errors"] = new JsonArray(),
    };

    private static JsonObject LayerCreate(JsonObject config, Database db, Transaction tr, bool commit)
    {
        var name = config["name"] is JsonValue n && n.TryGetValue<string>(out var nm) ? nm.Trim() : "";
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

        var color = config["colorIndex"] is JsonValue cv && cv.TryGetValue<int>(out var ci) ? ci : 7;
        if (color is < 1 or > 255)
        {
            return Failure("E-LAYER-COLOR: colorIndex phải từ 1 đến 255");
        }

        var table = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
        if (table.Has(name))
        {
            return Failure($"E-LAYER-EXISTS: layer \"{name}\" đã có; lệnh này không sửa layer đã có");
        }

        if (!commit)
        {
            return Done($"Sẽ tạo layer \"{name}\" (màu {color})", 1, []);
        }

        table.UpgradeOpen();
        var record = new LayerTableRecord { Name = name, Color = Color.FromColorIndex(ColorMethod.ByAci, (short)color) };
        table.Add(record);
        tr.AddNewlyCreatedDBObject(record, true);
        return Done($"Đã tạo layer \"{name}\" (màu {color})", 1, [record.Handle.ToString()]);
    }

    private static JsonObject TextReplace(JsonObject config, Database db, Transaction tr, bool commit)
    {
        var find = config["find"] is JsonValue f && f.TryGetValue<string>(out var fs) ? fs : "";
        var replace = config["replace"] is JsonValue r && r.TryGetValue<string>(out var rs) ? rs : null;
        if (find.Length is 0 or > 200 || replace is null || replace.Length > 1000)
        {
            return Failure("E-TEXT-ARGS: find 1–200 ký tự, replace tối đa 1000 ký tự (có thể rỗng)");
        }

        var cap = config["maxChanges"] is JsonValue m && m.TryGetValue<int>(out var mc) ? mc : DefaultChanges;
        if (cap is < 1 or > MaxChanges)
        {
            return Failure($"E-TEXT-ARGS: maxChanges phải từ 1 đến {MaxChanges}");
        }

        var locked = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var table = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
        var space = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
        var hits = new List<(ObjectId Id, string Handle)>();
        var skippedLocked = 0;
        foreach (ObjectId id in space)
        {
            var dxf = id.ObjectClass.DxfName;
            if (dxf is not ("TEXT" or "MTEXT"))
            {
                continue;
            }

            var entity = (Entity)tr.GetObject(id, OpenMode.ForRead);
            var current = entity is MText mt ? mt.Contents : ((DBText)entity).TextString;
            if (!current.Contains(find, StringComparison.Ordinal))
            {
                continue;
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

            hits.Add((id, entity.Handle.ToString()));
            if (hits.Count > cap)
            {
                return Failure($"E-TEXT-TOO-MANY: nhiều hơn {cap} phần tử khớp; thu hẹp find hoặc tăng maxChanges (tối đa {MaxChanges}). Chưa đổi gì");
            }
        }

        var note = skippedLocked > 0 ? $", bỏ qua {skippedLocked} phần tử ở layer khoá" : "";
        if (!commit)
        {
            return Done($"Sẽ sửa {hits.Count} phần tử{note}", hits.Count, hits.Select(h => h.Handle));
        }

        foreach (var (id, _) in hits)
        {
            var entity = (Entity)tr.GetObject(id, OpenMode.ForWrite);
            if (entity is MText mt)
            {
                mt.Contents = mt.Contents.Replace(find, replace, StringComparison.Ordinal);
            }
            else
            {
                var text = (DBText)entity;
                text.TextString = text.TextString.Replace(find, replace, StringComparison.Ordinal);
            }
        }

        return Done($"Đã sửa {hits.Count} phần tử{note}", hits.Count, hits.Select(h => h.Handle));
    }
}
