using System.Text.Json.Nodes;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;

namespace Xmcp;

/// <summary>Lỗi có mã HTTP, trả cho người gọi nguyên văn (không lộ stack).</summary>
public sealed class ApiException(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}

/// <summary>Các truy vấn CHỈ ĐỌC. Mọi hàm chạy trên luồng chính (qua MainThread). Hình dạng kết quả khớp bridge hiện có.</summary>
public static class Queries
{
    public const int MaxLimit = 2000;

    public static readonly (string Name, string Description)[] Catalog =
    [
        ("drawing_info", "Tên file, phiên bản DWG, đơn vị, phạm vi bản vẽ"),
        ("layers", "Danh sách layer (tắt/đóng băng/khoá, màu, linetype)"),
        ("blocks", "Tên các block đã định nghĩa"),
        ("text", "TEXT/MTEXT trong không gian mô hình kèm layer và vị trí"),
        ("stats", "Tổng số phần tử, theo loại và theo layer (không gian mô hình)"),
    ];

    public static JsonNode Run(string query, JsonObject? args, string? documentId)
    {
        if (!Catalog.Any(c => c.Name == query))
        {
            return new JsonObject
            {
                ["error"] = $"Query không xác định: \"{query}\". Hợp lệ: {string.Join(", ", Catalog.Select(c => c.Name))}.",
            };
        }

        var doc = FindDocument(documentId);
        var limit = Math.Clamp(ReadInt(args, "limit", MaxLimit), 1, MaxLimit);
        var offset = Math.Max(ReadInt(args, "offset", 0), 0);
        var db = doc.Database;
        using var tr = db.TransactionManager.StartOpenCloseTransaction();
        return query switch
        {
            "drawing_info" => DrawingInfo(db),
            "layers" => Page(query, Layers(db, tr), limit, offset),
            "blocks" => Page(query, Blocks(db, tr), limit, offset),
            "text" => Page(query, Texts(db, tr), limit, offset),
            _ => Stats(db, tr),
        };
    }

    internal static Document FindDocument(string? documentId)
    {
        var docs = Application.DocumentManager;
        if (!string.IsNullOrWhiteSpace(documentId))
        {
            foreach (Document d in docs)
            {
                if (string.Equals(d.Name, documentId, StringComparison.OrdinalIgnoreCase))
                {
                    return d;
                }
            }

            throw new ApiException(404, "Không có tài liệu nào mang tên đó đang mở");
        }

        return docs.MdiActiveDocument ?? throw new ApiException(409, "Không có tài liệu nào đang mở trong AutoCAD");
    }

    private static int ReadInt(JsonObject? args, string key, int fallback) =>
        args is not null && args[key] is JsonValue v && v.TryGetValue<int>(out var n) ? n : fallback;

    private static JsonObject Page(string name, IEnumerable<JsonNode> rows, int limit, int offset)
    {
        // Lấy limit+1 dòng để biết còn nữa không mà không đếm hết.
        var window = rows.Skip(offset).Take(limit + 1).ToList();
        var more = window.Count > limit;
        var page = new JsonArray();
        foreach (var row in window.Take(limit))
        {
            page.Add(row);
        }

        return new JsonObject
        {
            ["count"] = page.Count,
            ["limit"] = limit,
            ["offset"] = offset,
            ["hasMore"] = more,
            ["nextOffset"] = more ? offset + limit : null,
            [name] = page,
        };
    }

    private static JsonObject DrawingInfo(Database db) => new()
    {
        ["filename"] = db.Filename,
        ["dwgVersion"] = db.LastSavedAsVersion.ToString(),
        ["unitsValue"] = (int)db.Insunits,
        ["unitsName"] = db.Insunits.ToString(),
        ["extentsMin"] = Point(db.Extmin),
        ["extentsMax"] = Point(db.Extmax),
    };

    private static JsonObject Point(Autodesk.AutoCAD.Geometry.Point3d p) =>
        new() { ["x"] = p.X, ["y"] = p.Y, ["z"] = p.Z };

    private static IEnumerable<JsonNode> Layers(Database db, Transaction tr)
    {
        var table = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
        foreach (ObjectId id in table)
        {
            var layer = (LayerTableRecord)tr.GetObject(id, OpenMode.ForRead);
            var linetype = tr.GetObject(layer.LinetypeObjectId, OpenMode.ForRead) as LinetypeTableRecord;
            yield return new JsonObject
            {
                ["name"] = layer.Name,
                ["isOff"] = layer.IsOff,
                ["isFrozen"] = layer.IsFrozen,
                ["isLocked"] = layer.IsLocked,
                ["isPlottable"] = layer.IsPlottable,
                ["colorIndex"] = (int)layer.Color.ColorIndex,
                ["linetype"] = linetype?.Name,
                ["lineweight"] = layer.LineWeight.ToString(),
                ["description"] = layer.Description,
            };
        }
    }

    private static IEnumerable<JsonNode> Blocks(Database db, Transaction tr)
    {
        var table = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
        foreach (ObjectId id in table)
        {
            var block = (BlockTableRecord)tr.GetObject(id, OpenMode.ForRead);
            if (block.IsLayout || block.IsAnonymous)
            {
                continue;
            }

            yield return new JsonObject { ["name"] = block.Name, ["isFromExternalReference"] = block.IsFromExternalReference };
        }
    }

    private static IEnumerable<ObjectId> ModelSpace(Database db, Transaction tr)
    {
        var blocks = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
        var model = (BlockTableRecord)tr.GetObject(blocks[BlockTableRecord.ModelSpace], OpenMode.ForRead);
        foreach (ObjectId id in model)
        {
            yield return id;
        }
    }

    private static IEnumerable<JsonNode> Texts(Database db, Transaction tr)
    {
        foreach (var id in ModelSpace(db, tr))
        {
            if (id.ObjectClass.DxfName is not ("TEXT" or "MTEXT"))
            {
                continue;
            }

            var entity = (Entity)tr.GetObject(id, OpenMode.ForRead);
            var (type, text, height, at) = entity switch
            {
                DBText t => ("DBText", t.TextString, t.Height, t.Position),
                MText m => ("MText", m.Text, m.TextHeight, m.Location),
                _ => ("?", "", 0.0, default(Autodesk.AutoCAD.Geometry.Point3d)),
            };
            yield return new JsonObject
            {
                ["handle"] = id.Handle.ToString(),
                ["type"] = type,
                ["layer"] = entity.Layer,
                ["text"] = text,
                ["x"] = at.X,
                ["y"] = at.Y,
                ["z"] = at.Z,
                ["height"] = height,
            };
        }
    }

    private static JsonObject Stats(Database db, Transaction tr)
    {
        var byType = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var byLayer = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var total = 0;
        foreach (var id in ModelSpace(db, tr))
        {
            var name = id.ObjectClass.Name;
            name = name.StartsWith("AcDb", StringComparison.Ordinal) ? name[4..] : name;
            name = name == "Text" ? "DBText" : name; // cùng tên với bridge hiện có
            byType[name] = byType.GetValueOrDefault(name) + 1;
            var layer = ((Entity)tr.GetObject(id, OpenMode.ForRead)).Layer;
            byLayer[layer] = byLayer.GetValueOrDefault(layer) + 1;
            total++;
        }

        static JsonArray Rank(SortedDictionary<string, int> counts, string key)
        {
            var array = new JsonArray();
            foreach (var (name, count) in counts.OrderByDescending(p => p.Value).ThenBy(p => p.Key, StringComparer.Ordinal))
            {
                array.Add(new JsonObject { [key] = name, ["count"] = count });
            }

            return array;
        }

        return new JsonObject
        {
            ["totalEntities"] = total,
            ["byType"] = Rank(byType, "type"),
            ["byLayer"] = Rank(byLayer, "layer"),
        };
    }
}
