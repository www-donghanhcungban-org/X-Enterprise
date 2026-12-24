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
public static partial class Queries
{
    public const int MaxLimit = 2000;

    public static readonly (string Name, string Description)[] Catalog =
    [
        ("nested_block_audit", "Block lồng MEP và proxy chưa xác minh. Bỏ qua Xref"),
        ("drawing_info", "Tên file, phiên bản DWG, đơn vị, phạm vi bản vẽ"),
        ("layers", "Danh sách layer (tắt/đóng băng/khoá, màu, linetype)"),
        ("blocks", "Tên các block đã định nghĩa"),
        ("text", "TEXT/MTEXT trong không gian mô hình kèm layer và vị trí"),
        ("stats", "Tổng số phần tử, theo loại và theo layer (không gian mô hình)"),
        ("block_quantity", "Đếm block trong không gian mô hình, mảng MINSERT tính hàng × cột, theo tên (và theo giá trị thuộc tính groupByAttribute); lọc nameContains; excludeAnonymous=true bỏ block ẩn danh (*U…); dùng để bóc khối lượng"),
        ("xref_audit", "Mọi xref đã gắn: tên, đường dẫn đã lưu, trạng thái nạp (Resolved, FileNotFound, Unloaded…)"),
        ("layer_standard_check", "Kiểm tên layer theo mảng regex patterns (khớp ít nhất một là hợp lệ; mặc định chuẩn AIA); trả layer sai chuẩn"),
        ("block_attributes", "Từng tham chiếu block (handle, tên, layer, vị trí) kèm thuộc tính; lọc nameContains; phân trang"),
        ("entity_geometry", "Phần tử kèm hình học (điểm đầu/cuối, đỉnh, vị trí, góc, DIM, chữ, khung bao, tham số block động): theo handles (tối đa 500), hoặc duyệt không gian mô hình lọc layer, type (Line, Polyline, BlockReference, RotatedDimension…); phân trang"),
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
        if (query == "nested_block_audit")
            return Page("violations", FlatBlocks.Inspect(db, tr), limit, offset);
        if ((query is "block_quantity" or "block_attributes") && FlatBlocks.Blocked(db,tr))
            throw new ApiException(409, "E-FLAT-BLOCK: nested_block_audit");
        return query switch
        {
            "drawing_info" => DrawingInfo(db, doc.Name),
            "layers" => LayerPage(db, tr, limit, offset),
            "blocks" => Page(query, Blocks(db, tr), limit, offset),
            "text" => Page(query, Texts(db, tr), limit, offset),
            "xref_audit" => Page(query, Xrefs(db, tr), limit, offset),
            "layer_standard_check" => LayerStandardCheck(db, tr, args, limit, offset),
            "block_quantity" => BlockQuantity(db, tr, args, limit, offset),
            "block_attributes" => BlockAttributes(db, tr, args, limit, offset),
            "entity_geometry" => EntityGeometry(db, tr, args, limit, offset),
            _ => Stats(db, tr),
        };
    }

    internal static Document FindDocument(string? documentId)
    {
        // Bản trong accoremgd: chạy được cả ở AutoCAD lẫn accoreconsole (bài thử).
        var docs = Autodesk.AutoCAD.ApplicationServices.Core.Application.DocumentManager;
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

    private static JsonObject DrawingInfo(Database db, string documentId) => new()
    {
        ["documentId"] = documentId,
        ["filename"] = db.Filename,
        ["dwgVersion"] = db.LastSavedAsVersion.ToString(),
        ["unitsValue"] = (int)db.Insunits,
        ["unitsName"] = db.Insunits.ToString(),
        ["extentsMin"] = Point(db.Extmin),
        ["extentsMax"] = Point(db.Extmax),
    };

    private static JsonObject Point(Autodesk.AutoCAD.Geometry.Point3d p) =>
        new() { ["x"] = p.X, ["y"] = p.Y, ["z"] = p.Z };

    private static JsonObject LayerPage(Database db, Transaction tr, int limit, int offset)
    {
        var table = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
        var page = Page("layers", Layers(db, tr), limit, offset);
        // Count in the transaction that supplied the page, including the last page.
        page["total"] = table.Cast<ObjectId>().Count();
        return page;
    }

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

    /// <summary>Mọi xref đã gắn: tên, đường dẫn đã lưu, trạng thái nạp. Không dò đường dẫn trên đĩa/mạng (không chạm UNC).</summary>
    private static IEnumerable<JsonNode> Xrefs(Database db, Transaction tr)
    {
        var table = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
        foreach (ObjectId id in table)
        {
            var block = (BlockTableRecord)tr.GetObject(id, OpenMode.ForRead);
            if (!block.IsFromExternalReference)
            {
                continue;
            }

            yield return new JsonObject
            {
                ["name"] = block.Name,
                ["path"] = block.PathName,
                ["status"] = block.XrefStatus.ToString(),
                ["isOverlay"] = block.IsFromOverlayReference,
            };
        }
    }

    /// <summary>Kiểm tên layer theo regex (<c>patterns</c>, mặc định chuẩn AIA); trả layer sai chuẩn, phân trang.</summary>
    private static JsonObject LayerStandardCheck(Database db, Transaction tr, JsonObject? args, int limit, int offset)
    {
        List<string>? patterns = null;
        if (args is not null && args.TryGetPropertyValue("patterns", out var node) && node is not null)
        {
            if (node is not JsonArray array || array.Any(p => p is not JsonValue v || !v.TryGetValue<string>(out _)))
            {
                return new JsonObject { ["error"] = "E-ARGS: patterns phải là mảng chuỗi (regex)" };
            }

            patterns = array.Select(p => p!.GetValue<string>()).ToList();
        }

        var table = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
        var names = new List<string>();
        foreach (ObjectId id in table)
        {
            names.Add(((LayerTableRecord)tr.GetObject(id, OpenMode.ForRead)).Name);
        }

        if (Pure.CheckLayerNames(names, patterns, out var invalid, out var unverified) is { } error)
        {
            return new JsonObject { ["error"] = error };
        }

        var page = Page("invalidLayers", invalid.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).Select(n => (JsonNode)JsonValue.Create(n)!), limit, offset);
        page["totalLayers"] = names.Count;
        page["invalidCount"] = invalid.Count;
        page["unverifiedCount"] = unverified.Count;
        page["usedDefaultPattern"] = patterns is not { Count: > 0 };
        return page;
    }

    private const int MaxAttributesPerBlock = 50;

    private static string? ReadStr(JsonObject? args, string key) =>
        args is not null && args[key] is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s.Trim() : null;

    /// <summary>Tên block của một tham chiếu; block động thì lấy tên định nghĩa gốc, không phải tên ẩn danh *U123.</summary>
    private static string BlockNameOf(BlockReference reference, Transaction tr) =>
        reference.IsDynamicBlock
            ? ((BlockTableRecord)tr.GetObject(reference.DynamicBlockTableRecord, OpenMode.ForRead)).Name
            : reference.Name;

    private static string? AttributeValue(BlockReference reference, Transaction tr, string tag)
    {
        foreach (ObjectId id in reference.AttributeCollection)
        {
            if (tr.GetObject(id, OpenMode.ForRead) is AttributeReference att
                && string.Equals(att.Tag, tag, StringComparison.OrdinalIgnoreCase))
            {
                return att.TextString;
            }
        }

        return null;
    }

    /// <summary>
    /// Đếm block trong không gian mô hình theo (tên block, giá trị thuộc tính groupByAttribute nếu có).
    /// Lọc <c>nameContains</c> (không phân biệt hoa thường). Xếp theo tên rồi giá trị để phân trang ổn định.
    /// </summary>
    private static JsonObject BlockQuantity(Database db, Transaction tr, JsonObject? args, int limit, int offset)
    {
        var contains = ReadStr(args, "nameContains");
        var groupBy = ReadStr(args, "groupByAttribute");
        var skipAnonymous = args is not null && args["excludeAnonymous"] is JsonValue ea && ea.TryGetValue<bool>(out var flag) && flag;
        var counts = new Dictionary<(string Name, string Group), int>();
        var total = 0;
        var arrays = 0;
        foreach (var id in ModelSpace(db, tr))
        {
            if (tr.GetObject(id, OpenMode.ForRead) is not BlockReference reference)
            {
                continue;
            }

            var name = BlockNameOf(reference, tr);
            if ((contains is not null && name.IndexOf(contains, StringComparison.OrdinalIgnoreCase) < 0)
                || (skipAnonymous && name.StartsWith('*')))
            {
                continue;
            }

            var group = groupBy is null ? "" : AttributeValue(reference, tr, groupBy) ?? "";
            var key = (name, group);
            // Mảng MINSERT là một phần tử nhưng vẽ hàng × cột block; bóc khối lượng cần số block thật.
            var copies = 1;
            if (reference is MInsertBlock array)
            {
                copies = Math.Max(1, (int)array.Rows) * Math.Max(1, (int)array.Columns);
                arrays++;
            }

            counts[key] = counts.GetValueOrDefault(key) + copies;
            total += copies;
        }

        var rows = counts
            .OrderBy(k => k.Key.Name, StringComparer.OrdinalIgnoreCase).ThenBy(k => k.Key.Group, StringComparer.OrdinalIgnoreCase)
            .ThenBy(k => k.Key.Name, StringComparer.Ordinal).ThenBy(k => k.Key.Group, StringComparer.Ordinal)
            .Select(k => (JsonNode)new JsonObject { ["block"] = k.Key.Name, ["group"] = k.Key.Group, ["count"] = k.Value });
        var result = Page("groups", rows, limit, offset);
        result["totalBlocks"] = total;
        result["totalGroups"] = counts.Count;
        // Luôn có, kể cả 0: thiếu trường này nghĩa là add-in cũ, đếm mỗi mảng là một.
        result["minsertArrays"] = arrays;
        return result;
    }

    /// <summary>Từng tham chiếu block (handle, tên, layer, vị trí) kèm thuộc tính; lọc theo tên, tối đa 50 thuộc tính mỗi block.</summary>
    private static JsonObject BlockAttributes(Database db, Transaction tr, JsonObject? args, int limit, int offset)
    {
        var contains = ReadStr(args, "nameContains");
        IEnumerable<JsonNode> Rows()
        {
            foreach (var id in ModelSpace(db, tr))
            {
                if (tr.GetObject(id, OpenMode.ForRead) is not BlockReference reference)
                {
                    continue;
                }

                var name = BlockNameOf(reference, tr);
                if (contains is not null && name.IndexOf(contains, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                var attributes = new JsonObject();
                foreach (ObjectId attId in reference.AttributeCollection)
                {
                    if (attributes.Count >= MaxAttributesPerBlock)
                    {
                        break;
                    }

                    if (tr.GetObject(attId, OpenMode.ForRead) is AttributeReference att)
                    {
                        attributes[att.Tag] = att.TextString; // tag trùng thì lấy cái sau, không ném lỗi
                    }
                }

                yield return new JsonObject
                {
                    ["handle"] = reference.Handle.ToString(),
                    ["block"] = name,
                    ["isXref"] = FlatBlocks.External((BlockTableRecord)tr.GetObject(reference.BlockTableRecord,OpenMode.ForRead)),
                    ["layer"] = reference.Layer,
                    ["position"] = Point(reference.Position),
                    ["attributes"] = attributes,
                };
            }
        }

        return Page("blocks", Rows(), limit, offset);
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
            var name = TypeName(id);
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
