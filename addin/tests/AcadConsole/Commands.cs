using System.Text.Json.Nodes;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;

[assembly: CommandClass(typeof(Xmcp.Tests.Commands))]

namespace Xmcp.Tests;

/// <summary>
/// XMCPTHU: dựng dữ liệu mẫu trong bản vẽ đang mở rồi kiểm từng lệnh vẽ. XMCPTHUBLOCK: phá các block có thật (handle trong
/// XMCP_THU_HANDLES, cách nhau dấu phẩy; trống thì lấy mỗi block động một cái). XMCPTHUKHO: đọc kho block ở XMCP_THU_KHO, so với
/// danh-muc.json cạnh nó và kiểm thuộc tính ẩn. Kết quả ghi ra tệp XMCP_THU_OUT. Không lưu bản vẽ.
/// </summary>
public sealed class Commands
{
    private readonly List<string> _log = [];
    private int _failed;
    private Document _doc = null!;

    [CommandMethod("XMCPTHU")]
    public void Synthetic() => Guarded(SyntheticCases);

    [CommandMethod("XMCPTHUBLOCK")]
    public void RealBlocks() => Guarded(RealBlockCases);

    [CommandMethod("XMCPTHUKHO")]
    public void BlockLibrary() => Guarded(BlockLibraryCases);

    private void Guarded(Action body)
    {
        _doc = Autodesk.AutoCAD.ApplicationServices.Core.Application.DocumentManager.MdiActiveDocument;
        try
        {
            body();
        }
        catch (System.Exception ex)
        {
            _failed++;
            _log.Add("LỖI " + ex);
        }

        _log.Add(_failed == 0 ? "KẾT QUẢ: ĐẠT" : $"KẾT QUẢ: {_failed} LỖI");
        File.WriteAllLines(Environment.GetEnvironmentVariable("XMCP_THU_OUT")!, _log);
    }

    private void Check(string name, bool ok, object? detail = null)
    {
        _failed += ok ? 0 : 1;
        _log.Add($"{(ok ? "đạt" : "HỎNG")}  {name}{(ok && detail is null ? "" : $": {detail}")}");
    }

    private JsonObject Call(string command, string config, string? token)
    {
        var input = new JsonObject { ["previewToken"] = token };
        return (JsonObject)Writes.RunOn(command, Pure.ParseObject(config)!, _doc, token is null ? null : _doc.Name, token is null, input);
    }

    private static string Error(JsonObject r) => string.Join("; ", ((JsonArray)r["errors"]!).Select(e => e!.GetValue<string>()));

    private static List<string> Created(JsonObject r) => ((JsonArray)r["createdIds"]!).Select(e => e!.GetValue<string>()).ToList();

    private JsonObject Write(string command, string config)
    {
        var preview = Call(command, config, null);
        if (preview["previewToken"] is null)
        {
            throw new InvalidOperationException($"{command} xem trước lỗi: {Error(preview)}");
        }

        var done = Call(command, config, preview["previewToken"]!.GetValue<string>());
        return done["success"]!.GetValue<bool>() ? done : throw new InvalidOperationException($"{command} ghi lỗi: {Error(done)}");
    }

    private T Read<T>(Func<Transaction, T> body)
    {
        using var tr = _doc.Database.TransactionManager.StartOpenCloseTransaction();
        return body(tr);
    }

    private Entity Open(Transaction tr, string handle) =>
        (Entity)tr.GetObject(_doc.Database.GetObjectId(false, new Handle(Convert.ToInt64(handle, 16)), 0), OpenMode.ForRead);

    private int Count() => Read(tr => ((BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(_doc.Database), OpenMode.ForRead)).Cast<ObjectId>().Count());

    private int Definitions() => Read(tr => ((BlockTable)tr.GetObject(_doc.Database.BlockTableId, OpenMode.ForRead)).Cast<ObjectId>().Count());

    private static bool Near(Point3d a, double x, double y) => a.DistanceTo(new Point3d(x, y, 0)) < 1e-6;

    private string Fixture()
    {
        var db = _doc.Database;
        using var tr = db.TransactionManager.StartTransaction();
        var layers = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForWrite);
        foreach (var (name, color, locked) in new[] { ("XT-ONG", 1, false), ("XT-DIM", 2, false), ("XT-KHOA", 3, true) })
        {
            var layer = new LayerTableRecord { Name = name, Color = Color.FromColorIndex(ColorMethod.ByAci, (short)color), IsLocked = locked };
            layers.Add(layer);
            tr.AddNewlyCreatedDBObject(layer, true);
        }

        var blocks = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForWrite);
        BlockTableRecord Define(string name, params Entity[] parts)
        {
            var record = new BlockTableRecord { Name = name };
            blocks.Add(record);
            tr.AddNewlyCreatedDBObject(record, true);
            foreach (var part in parts)
            {
                record.AppendEntity(part);
                tr.AddNewlyCreatedDBObject(part, true);
            }

            return record;
        }

        static AttributeDefinition Attribute(string tag, string value, double y) =>
            new() { Tag = tag, TextString = value, Position = new Point3d(0, y, 0), Height = 5, Prompt = tag };

        var inner = Define("XT_TRONG", new Circle(Point3d.Origin, Vector3d.ZAxis, 3), Attribute("SO", "?", 4));
        var nested = new BlockReference(new Point3d(50, 0, 0), inner.ObjectId);
        var constant = Attribute("HANG", "const", 20);
        constant.Constant = true;
        var secret = Attribute("AN", "secret", 30);
        secret.Invisible = true;
        // Nằm gọn trong khung bao của phần nhìn thấy: khung bao của block tính cả nét ẩn, còn phá thì bỏ nét này.
        var hidden = new Line(Point3d.Origin, new Point3d(0, 9, 0)) { Visible = false };
        var outer = Define("XT_NGOAI",
            new Line(Point3d.Origin, new Point3d(100, 0, 0)),
            new Line(Point3d.Origin, new Point3d(0, 10, 0)) { Layer = "XT-DIM", ColorIndex = 0 }, // 0 = ByBlock
            nested, Attribute("TEN", "mac dinh", 10), constant, secret, hidden);
        var nestedAttribute = new AttributeReference();
        foreach (ObjectId id in inner)
        {
            if (tr.GetObject(id, OpenMode.ForRead) is AttributeDefinition a)
            {
                nestedAttribute.SetAttributeFromBlock(a, nested.BlockTransform);
            }
        }

        nestedAttribute.TextString = "42";
        nested.AttributeCollection.AppendAttribute(nestedAttribute);
        tr.AddNewlyCreatedDBObject(nestedAttribute, true);

        var space = (BlockTableRecord)tr.GetObject(blocks[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
        var line = new Line(Point3d.Origin, new Point3d(10, 0, 0)) { Layer = "XT-ONG" };
        var lockedLine = new Line(Point3d.Origin, new Point3d(5, 5, 0)) { Layer = "XT-KHOA" };
        foreach (var e in new[] { line, lockedLine })
        {
            space.AppendEntity(e);
            tr.AddNewlyCreatedDBObject(e, true);
        }

        tr.Commit();
        return line.Handle + "," + lockedLine.Handle;
    }

    private void SyntheticCases()
    {
        var (line, locked) = Fixture().Split(',') is [var a, var b] ? (a, b) : throw new InvalidOperationException();

        // Chép: đúng thứ tự, đúng chỗ, bản gốc giữ nguyên.
        var before = Count();
        var copied = Created(Write("entity_copy", $$"""{"groups":[{"handles":["{{line}}"],"dx":100,"dy":0},{"handles":["{{line}}"],"dx":0,"dy":200}]}"""));
        Check("chép tạo 2 bản", copied.Count == 2 && Count() == before + 2, Count() - before);
        Check("chép đúng chỗ và thứ tự", Read(tr => Near(((Line)Open(tr, copied[0])).StartPoint, 100, 0) && Near(((Line)Open(tr, copied[1])).StartPoint, 0, 200)));
        Check("bản gốc không đổi, bản chép cùng layer", Read(tr => Near(((Line)Open(tr, line)).StartPoint, 0, 0) && Open(tr, copied[0]).Layer == "XT-ONG"));

        // Dời, và bản xem trước cũ mất hiệu lực khi phần tử đã đổi chỗ.
        var move = $$"""{"groups":[{"handles":["{{copied[0]}}"],"dx":0,"dy":-7}]}""";
        var stale = Call("entity_move", move, null)["previewToken"]!.GetValue<string>();
        Write("entity_move", move);
        Check("dời đúng chỗ", Read(tr => Near(((Line)Open(tr, copied[0])).StartPoint, 100, -7)));
        var refused = Call("entity_move", move, stale);
        Check("xem trước cũ bị từ chối", Error(refused).StartsWith("E-PREVIEW-CHANGED", StringComparison.Ordinal), Error(refused));
        Check("bị từ chối thì không dời", Read(tr => Near(((Line)Open(tr, copied[0])).StartPoint, 100, -7)));
        var lockedMove = Call("entity_move", $$"""{"groups":[{"handles":["{{line}}","{{locked}}"],"dx":1,"dy":0}]}""", null);
        Check("layer khoá: từ chối cả lệnh", Error(lockedMove).Contains("khoá") && lockedMove["previewToken"] is null, Error(lockedMove));

        // Đường dựng không có khung bao: dấu vị trí của nó vẫn phải đổi khi dời, kẻo gửi lại là dời hai lần.
        string guide;
        using (var tr = _doc.Database.TransactionManager.StartTransaction())
        {
            var space = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(_doc.Database), OpenMode.ForWrite);
            var xline = new Xline { BasePoint = Point3d.Origin, UnitDir = Vector3d.YAxis, Layer = "XT-ONG" };
            space.AppendEntity(xline);
            tr.AddNewlyCreatedDBObject(xline, true);
            guide = xline.Handle.ToString();
            tr.Commit();
        }

        var push = $$"""{"groups":[{"handles":["{{guide}}"],"dx":100,"dy":0}]}""";
        var old = Call("entity_move", push, null)["previewToken"]!.GetValue<string>();
        Write("entity_move", push);
        var again = Call("entity_move", push, old);
        Check("đường dựng: xem trước cũ bị từ chối", Error(again).StartsWith("E-PREVIEW-CHANGED", StringComparison.Ordinal), Error(again));
        Check("đường dựng chỉ dời một lần", Read(tr => Near(((Xline)Open(tr, guide)).BasePoint, 100, 0)));

        // Line dài 0 không lấy mẫu được theo tham số: dấu vị trí vẫn phải đổi khi dời.
        string dot;
        using (var tr = _doc.Database.TransactionManager.StartTransaction())
        {
            var space = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(_doc.Database), OpenMode.ForWrite);
            var zero = new Line(new Point3d(40, 40, 0), new Point3d(40, 40, 0)) { Layer = "XT-ONG" };
            space.AppendEntity(zero);
            tr.AddNewlyCreatedDBObject(zero, true);
            dot = zero.Handle.ToString();
            tr.Commit();
        }

        var nudge = $$"""{"groups":[{"handles":["{{dot}}"],"dx":100,"dy":0}]}""";
        var first = Call("entity_move", nudge, null)["previewToken"]!.GetValue<string>();
        Write("entity_move", nudge);
        var twice = Call("entity_move", nudge, first);
        Check("Line dài 0: xem trước cũ bị từ chối", Error(twice).StartsWith("E-PREVIEW-CHANGED", StringComparison.Ordinal), Error(twice));
        Check("Line dài 0 chỉ dời một lần", Read(tr => Near(((Line)Open(tr, dot)).StartPoint, 140, 40)));

        // Đặt block có thuộc tính.
        var placed = Created(Write("block_place", """{"name":"XT_NGOAI","x":1000,"y":500,"rotationDeg":90,"scale":2,"layer":"XT-ONG"}"""))[0];
        Check("đặt block đúng layer, đủ thuộc tính", Read(tr => Open(tr, placed) is BlockReference r && r.Layer == "XT-ONG" && r.AttributeCollection.Count == 2));
        Write("attribute_set", $$"""{"edits":[{"handle":"{{placed}}","tag":"TEN","value":"QUAT 01"}]}""");

        // Phá block: xem trước không sinh định nghĩa mới, hình không đổi, giữ giá trị thuộc tính.
        var definitions = Definitions();
        var extents = Read(tr => Open(tr, placed).GeometricExtents);
        var preview = Call("block_explode", $$"""{"handles":["{{placed}}"]}""", null);
        Check("xem trước phá block không đổi bảng block", Definitions() == definitions);
        static string FirstNote(JsonObject r) => r["messages"] is JsonArray { Count: > 0 } m ? m[0]!.GetValue<string>() : "";
        Check("xem trước báo trước thuộc tính ẩn sẽ mất", FirstNote(preview).StartsWith("SẼ MẤT 1 thuộc tính ẩn", StringComparison.Ordinal) && FirstNote(preview).Contains("AN=\"secret\""), FirstNote(preview));
        var exploded = Write("block_explode", $$"""{"handles":["{{placed}}"]}""");
        Check("kết quả phá cũng báo thuộc tính ẩn đã mất", FirstNote(exploded).StartsWith("ĐÃ MẤT 1 thuộc tính ẩn", StringComparison.Ordinal), FirstNote(exploded));
        var pieces = Created(exploded);
        Check("số mảnh đúng như xem trước (5)", pieces.Count == 5 && preview["summary"]!.GetValue<string>().Contains("khoảng 5 mảnh"), $"{pieces.Count}; {preview["summary"]}");
        Read(tr =>
        {
            var parts = pieces.Select(h => Open(tr, h)).ToList();
            var lines = parts.OfType<Line>().ToList();
            var texts = parts.OfType<DBText>().Select(t => t.TextString).Order().ToList();
            Check("mảnh ở layer 0 nhận layer của block", lines.Count == 2 && lines.Any(l => l.Layer == "XT-ONG" && Math.Abs(l.Length - 200) < 1e-6));
            Check("mảnh ByBlock khác layer giữ màu đỏ của XT-ONG", lines.Any(l => l.Layer == "XT-DIM" && l.ColorIndex == 1));
            Check("thuộc tính thành chữ, bỏ thuộc tính ẩn", texts.SequenceEqual(["QUAT 01", "const"], StringComparer.Ordinal) || texts.SequenceEqual(["const", "QUAT 01"]), string.Join("|", texts));
            var nested = parts.OfType<BlockReference>().Single();
            var values = nested.AttributeCollection.Cast<ObjectId>().Select(i => ((AttributeReference)tr.GetObject(i, OpenMode.ForRead)).TextString).ToList();
            Check("block con giữ thuộc tính", values.SequenceEqual(["42"]), string.Join("|", values));
            var union = parts[0].GeometricExtents;
            parts.ForEach(p => union.AddExtents(p.GeometricExtents));
            Check("khung bao không đổi", union.MinPoint.DistanceTo(extents.MinPoint) < 1 && union.MaxPoint.DistanceTo(extents.MaxPoint) < 1, $"{extents} → {union}");
            return 0;
        });
        Check("block gốc đã xoá", !_doc.Database.TryGetObjectId(new Handle(Convert.ToInt64(placed, 16)), out var gone) || gone.IsErased);
        var notBlock = Call("block_explode", $$"""{"handles":["{{line}}"]}""", null);
        Check("phá thứ không phải block bị từ chối", Error(notBlock).StartsWith("E-EXPLODE-REJECTED", StringComparison.Ordinal));

        // DIM.
        var style = Read(tr => ((DimStyleTableRecord)tr.GetObject(_doc.Database.Dimstyle, OpenMode.ForRead)).Name);
        var dims = Created(Write("dimension_create", $$"""
            {"dimensions":[{"x1":0,"y1":0,"x2":1110,"y2":0,"px":0,"py":300,"layer":"XT-DIM"},
                           {"x1":0,"y1":0,"x2":0,"y2":-1180,"px":300,"py":0,"layer":"XT-DIM","style":"{{style}}"}]}
            """));
        Read(tr =>
        {
            var d = dims.Select(h => (RotatedDimension)Open(tr, h)).ToList();
            Check("DIM đo đúng", Math.Abs(d[0].Measurement - 1110) < 1e-6 && Math.Abs(d[1].Measurement - 1180) < 1e-6, $"{d[0].Measurement}, {d[1].Measurement}");
            Check("DIM đúng layer, đúng kiểu, có hình", d.All(x => x.Layer == "XT-DIM" && x.DimensionStyleName == style && !x.DimBlockId.IsNull));
            return 0;
        });
        Check("DIM thiếu kiểu bị từ chối", Error(Call("dimension_create", """{"dimensions":[{"x1":0,"y1":0,"x2":9,"y2":0,"px":0,"py":3,"layer":"XT-DIM","style":"KHONG-CO"}]}""", null)).StartsWith("E-DIMSTYLE", StringComparison.Ordinal));

        // Đọc hình học.
        var geometry = (JsonObject)Queries.Run("entity_geometry", Pure.ParseObject($$"""{"handles":["{{dims[0]}}","{{line}}","FFFFFFF"]}"""), null);
        var rows = (JsonArray)geometry["entities"]!;
        Check("đọc hình học theo handle", rows.Count == 2 && rows[0]!["measurement"]!.GetValue<double>() == 1110 && rows[1]!["length"]!.GetValue<double>() == 10, rows.ToJsonString());
        Check("handle không có được báo", ((JsonArray)geometry["missing"]!).Count == 1);
        var filtered = (JsonObject)Queries.Run("entity_geometry", Pure.ParseObject("""{"layer":"xt-dim","type":"rotateddimension","limit":1}"""), null);
        Check("lọc layer, loại và phân trang", filtered["count"]!.GetValue<int>() == 1 && filtered["hasMore"]!.GetValue<bool>());

        StaleShapeCases();
        KhoInsertCases();
        EditCases();

        // Xoá nhiều hơn trần cũ 500.
        var groups = string.Join(",", Enumerable.Range(1, 700).Select(i => $$"""{"handles":["{{line}}"],"dx":0,"dy":{{i * 10}}}"""));
        var many = Created(Write("entity_copy", $$"""{"groups":[{{groups}}]}"""));
        var total = Count();
        Write("entity_delete", $$"""{"handles":["{{string.Join("\",\"", many)}}"]}""");
        Check("xoá 700 phần tử một lần", many.Count == 700 && Count() == total - 700, total - Count());
    }

    /// <summary>Đổi chiều, dời đỉnh bên trong, đổi độ cong: khung bao y nguyên nhưng kết quả offset khác, nên xem trước cũ phải hết hiệu lực.</summary>
    private void StaleShapeCases()
    {
        void Edit(string handle, Action<Curve> body)
        {
            using var tr = _doc.Database.TransactionManager.StartTransaction();
            var curve = (Curve)Open(tr, handle);
            curve.UpgradeOpen();
            body(curve);
            tr.Commit();
        }

        var made = Created(Write("entity_create", """
            {"entities":[{"type":"polyline","layer":"XT-ONG","points":[[14000,0],[14400,0],[14400,400],[14000,400],[14000,200],[14200,200]]},
                         {"type":"arc","layer":"XT-ONG","x":15000,"y":0,"radius":100,"startDeg":0,"endDeg":180}]}
            """));
        var edits = new (string Name, string Handle, Action<Curve> Body)[]
        {
            ("đổi chiều", made[0], c => c.ReverseCurve()),
            ("dời đỉnh bên trong", made[0], c => ((Polyline)c).SetPointAt(0, new Point2d(14210, 210))),
            ("đổi độ cong", made[0], c => ((Polyline)c).SetBulgeAt(0, 0.1)),
        };
        foreach (var (name, handle, body) in edits)
        {
            var box = Read(tr => Open(tr, handle).GeometricExtents);
            var config = $$"""{"handles":["{{handle}}"],"distance":5}""";
            var token = Call("entity_offset", config, null)["previewToken"]!.GetValue<string>();
            Edit(handle, body);
            var refused = Call("entity_offset", config, token);
            Check($"{name}: khung bao y nguyên mà xem trước cũ vẫn bị từ chối",
                Error(refused).StartsWith("E-PREVIEW-CHANGED", StringComparison.Ordinal) && Read(tr => Open(tr, handle).GeometricExtents).IsEqualTo(box, new Tolerance(1e-9, 1e-6)),
                refused["summary"]?.ToString() + Error(refused));
        }

        Write("entity_offset", $$"""{"handles":["{{made[1]}}"],"distance":5}""");
    }

    /// <summary>block_insert với kho thật: trả createdIds để ghi thuộc tính tiếp; bản vẽ có định nghĩa cũ thiếu R thì xem trước phải nhắc.</summary>
    private void KhoInsertCases()
    {
        var kho = Environment.GetEnvironmentVariable("XMCP_THU_KHO")!.Replace('\\', '/');
        string Config(string name) => $$"""{"name":"{{name}}","x":16000,"y":0,"khoPath":"{{kho}}"}""";
        static string Summary(JsonObject r) => r["summary"]?.GetValue<string>() ?? Error(r);
        var done = Write("block_insert", Config("OG-PK-CO90-W400"));
        var handle = done["createdIds"] is JsonArray { Count: 1 } ids ? ids[0]!.GetValue<string>() : null;
        Check("block_insert trả createdIds", handle is not null, Summary(done));
        if (handle is not null)
        {
            Write("attribute_set", $$"""{"edits":[{"handle":"{{handle}}","tag":"R","value":"150"}]}""");
        }

        Check("định nghĩa đủ thuộc tính: không nhắc", !Summary(Call("block_insert", Config("OG-PK-CO90-W400"), null)).Contains("thiếu thuộc tính"));
        using (var tr = _doc.Database.TransactionManager.StartTransaction())
        {
            var blocks = (BlockTable)tr.GetObject(_doc.Database.BlockTableId, OpenMode.ForWrite);
            var old = new BlockTableRecord { Name = "OG-PK-CO90-W700" };
            blocks.Add(old);
            tr.AddNewlyCreatedDBObject(old, true);
            var circle = new Circle(Point3d.Origin, Vector3d.ZAxis, 50);
            old.AppendEntity(circle);
            tr.AddNewlyCreatedDBObject(circle, true);
            tr.Commit();
        }

        var warned = Summary(Call("block_insert", Config("OG-PK-CO90-W700"), null));
        Check("định nghĩa cũ thiếu R: xem trước nhắc", warned.Contains("thiếu thuộc tính R"), warned);
    }

    private void EditCases()
    {
        // Vẽ, kéo giãn, xoay, lật.
        var made = Created(Write("entity_create", """
            {"entities":[{"type":"line","layer":"XT-ONG","x1":5000,"y1":0,"x2":6000,"y2":0},
                         {"type":"polyline","layer":"XT-ONG","points":[[5000,100],[6000,100],[6000,300]]},
                         {"type":"text","layer":"XT-DIM","x":5000,"y":500,"text":"12","height":100}]}
            """));
        Check("vẽ đủ 3 phần tử", made.Count == 3);
        var dim = Created(Write("dimension_create", """{"dimensions":[{"x1":5000,"y1":0,"x2":6000,"y2":0,"px":5000,"py":-200,"layer":"XT-DIM"}]}"""))[0];
        var all = string.Join("\",\"", made.Append(dim));
        Write("entity_stretch", $$"""{"handles":["{{all}}"],"window":{"x1":5900,"y1":-500,"x2":6100,"y2":400},"dx":110,"dy":0}""");
        Read(tr =>
        {
            var line = (Line)Open(tr, made[0]);
            Check("kéo đầu đoạn thẳng", Near(line.StartPoint, 5000, 0) && Near(line.EndPoint, 6110, 0), line.EndPoint);
            var polyline = (Polyline)Open(tr, made[1]);
            Check("kéo đỉnh polyline", Near(polyline.GetPoint3dAt(0), 5000, 100) && Near(polyline.GetPoint3dAt(2), 6110, 300));
            var measured = ((RotatedDimension)Open(tr, dim)).Measurement;
            Check("DIM đo lại sau khi kéo", Math.Abs(measured - 1110) < 1e-6, measured);
            return 0;
        });
        Write("entity_transform", $$"""{"handles":["{{made[0]}}"],"rotate":{"x":5000,"y":0,"angleDeg":90} }""");
        Check("xoay 90°", Read(tr => Near(((Line)Open(tr, made[0])).EndPoint, 5000, 1110)));
        Write("entity_transform", $$"""{"handles":["{{made[0]}}"],"mirror":{"x1":0,"y1":0,"x2":1,"y2":0} }""");
        Check("lật qua trục X", Read(tr => Near(((Line)Open(tr, made[0])).EndPoint, 5000, -1110)));

        var flat = Created(Write("block_place", """{"name":"XT_NGOAI","x":0,"y":2000,"layer":"XT-ONG"}"""))[0];
        var refused = Call("block_dynamic_set", $$"""{"edits":[{"handle":"{{flat}}","name":"R","value":1}]}""", null);
        Check("block tĩnh: từ chối đổi tham số", Error(refused).StartsWith("E-DYNAMIC-REJECTED", StringComparison.Ordinal), Error(refused));

        // Đợt hai: tròn, cung, offset, hatch, chữ, thuộc tính nét, tạo block, chép tệp, plot.
        var round = Created(Write("entity_create", """
            {"entities":[{"type":"circle","layer":"XT-ONG","x":8000,"y":0,"radius":100},
                         {"type":"arc","layer":"XT-ONG","x":8000,"y":500,"radius":100,"startDeg":0,"endDeg":90},
                         {"type":"text","layer":"XT-DIM","x":8000,"y":900,"text":"cu","height":50}]}
            """));
        var ring = Created(Write("entity_offset", $$"""{"handles":["{{round[0]}}"],"distance":25}"""))[0];
        Check("offset đường tròn", Read(tr => Math.Abs(((Circle)Open(tr, ring)).Radius - 125) < 1e-6));
        Write("text_set", $$"""{"edits":[{"handle":"{{round[2]}}","text":"moi"},{"handle":"{{dim}}","text":"770"}]}""");
        Check("sửa chữ và ghi đè DIM", Read(tr => ((DBText)Open(tr, round[2])).TextString == "moi" && ((Dimension)Open(tr, dim)).DimensionText == "770"));
        Write("entity_appearance", $$"""{"handles":["{{ring}}"],"colorIndex":3,"linetypeScale":2}""");
        Check("đặt màu và tỉ lệ nét", Read(tr => Open(tr, ring) is { ColorIndex: 3, LinetypeScale: 2 }));
        var filled = Created(Write("hatch_create", $$"""{"boundaries":["{{round[0]}}"],"layer":"XT-ONG"}"""))[0];
        var area = Read(tr => Open(tr, filled) is Hatch { NumberOfLoops: 1 } h ? h.GeometricExtents : default);
        Check("hatch theo đường tròn", Near(area.MinPoint, 7900, -100) && Near(area.MaxPoint, 8100, 100), area);
        Write("block_define", $$"""{"name":"XT_MOI","handles":["{{round[0]}}","{{round[1]}}"],"x":8000,"y":0}""");
        var copy = Created(Write("block_place", """{"name":"XT_MOI","x":9000,"y":0,"layer":"XT-ONG"}"""))[0];
        var size = Read(tr => Open(tr, copy).GeometricExtents);
        Check("block mới đúng gốc", Near(size.MinPoint, 8900, -100) && Near(size.MaxPoint, 9100, 600), size);

        var folder = Path.Combine(Path.GetTempPath(), "xmcp-thu-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var dwg = Path.Combine(folder, "chep.dwg").Replace('\\', '/');
        Write("drawing_save_copy", $$"""{"path":"{{dwg}}"}""");
        Check("chép ra tệp mới", File.Exists(dwg) && new FileInfo(dwg).Length > 1000);
        Check("không ghi đè bản chép", Error(Call("drawing_save_copy", $$"""{"path":"{{dwg}}"}""", null)).StartsWith("E-COPY-PATH", StringComparison.Ordinal));
        var pdf = Path.Combine(folder, "in.pdf").Replace('\\', '/');
        Write("plot_pdf", $$"""{"path":"{{pdf}}","window":{"x1":7800,"y1":-200,"x2":9200,"y2":1000},"style":"monochrome.ctb"}""");
        Check("plot ra PDF", File.Exists(pdf) && new FileInfo(pdf).Length > 500);
        TwistedPlot(folder);
        FlatAndNestedCases(dwg, round[2]);
        Directory.Delete(folder, true);

        // Block động thật: chỉ chạy khi máy có tệp chứa block "OG-CO-DONG" (tham số R, W); tệp không nằm trong repo.
        var fixture = Environment.GetEnvironmentVariable("XMCP_THU_DONG");
        if (string.IsNullOrEmpty(fixture))
        {
            _log.Add("bỏ qua  block động thật: chưa đặt XMCP_THU_DONG");
            return;
        }

        var path = fixture.Replace('\\', '/');
        Write("block_import", $$"""{"path":"{{path}}","names":["OG-CO-DONG"]}""");
        var again = Call("block_import", $$"""{"path":"{{path}}","names":["OG-CO-DONG"]}""", null);
        Check("nhập lần hai: không ghi đè", Error(again).StartsWith("E-IMPORT-NOOP", StringComparison.Ordinal), Error(again));
        var elbow = Created(Write("block_place", """{"name":"OG-CO-DONG","x":10000,"y":0,"layer":"XT-ONG"}"""))[0];
        Write("block_dynamic_set", $$"""{"edits":[{"handle":"{{elbow}}","name":"R","value":100},{"handle":"{{elbow}}","name":"W","value":550}]}""");
        var box = Read(tr => Open(tr, elbow).GeometricExtents);
        Check("đổi R, W thì hình đổi theo", Near(box.MinPoint, 9450, -550) && Near(box.MaxPoint, 10100, 100), box);
    }

    /// <summary>Khung nhìn xoay 90°: bản xem trước cũ hết hiệu lực, in lại vẫn ra tệp. Chiều trang phải nhìn bằng mắt trong PDF.</summary>
    private void TwistedPlot(string folder)
    {
        var pdf = Path.Combine(folder, "xoay.pdf").Replace('\\', '/');
        var config = $$"""{"path":"{{pdf}}","window":{"x1":7800,"y1":-200,"x2":9200,"y2":1000},"style":"monochrome.ctb"}""";
        var stale = Call("plot_pdf", config, null)["previewToken"]!.GetValue<string>();
        using var original = _doc.Editor.GetCurrentView();
        using (var view = _doc.Editor.GetCurrentView())
        {
            view.ViewTwist = Math.PI / 2;
            _doc.Editor.SetCurrentView(view);
        }

        try
        {
            var refused = Call("plot_pdf", config, stale);
            Check("xoay khung nhìn: xem trước cũ bị từ chối", Error(refused).StartsWith("E-PREVIEW-CHANGED", StringComparison.Ordinal), Error(refused));
            Write("plot_pdf", config);
            Check("plot với khung nhìn xoay 90°", File.Exists(pdf) && new FileInfo(pdf).Length > 500);
        }
        finally
        {
            _doc.Editor.SetCurrentView(original);
        }
    }

    private void FlatAndNestedCases(string copyOfDrawing, string plainText)
    {
        // Block thường lồng block thường: được. Lồng block nằm trên layer MEP: từ chối ngay lúc xem trước.
        var good = Created(Write("block_place", """{"name":"XT_TRONG","x":12000,"y":0,"layer":"XT-ONG"}"""))[0];
        Write("block_define", $$"""{"name":"XT_LONG","handles":["{{good}}"],"x":12000,"y":0}""");
        Write("layer_create", """{"name":"MEP-THU"}""");
        var mep = Created(Write("block_place", """{"name":"XT_TRONG","x":12500,"y":0,"layer":"MEP-THU"}"""))[0];
        var nested = Call("block_define", $$"""{"name":"XT_LONG_BA","handles":["{{mep}}"],"x":12500,"y":0}""", null);
        // Tên block mới không chứa chữ MEP, nên chỉ có thể bị chặn vì chính phần tử lồng bên trong.
        Check("block_define lồng block MEP bị từ chối theo phần tử", Error(nested).StartsWith($"E-FLAT-BLOCK: {mep}: lồng", StringComparison.Ordinal), Error(nested));

        var indirect = Call("block_define", $$"""{"name":"XT_LONG_HAI","handles":["{{good}}"],"x":12000,"y":0}""", null);
        Check("block con thành MEP vì bản chèn khác: cũng từ chối", Error(indirect).StartsWith("E-FLAT-BLOCK", StringComparison.Ordinal), Error(indirect));

        // Bản chép có XT_NGOAI chứa XT_TRONG. Đổi tên XT_NGOAI ở đây để nhập lại: block con XT_TRONG trùng tên.
        Rename("XT_NGOAI", "XT_NGOAI_CU");
        var clash = Call("block_import", $$"""{"path":"{{copyOfDrawing}}","names":["XT_NGOAI"]}""", null);
        Check("block_import nêu block con trùng tên", Error(clash).StartsWith("E-IMPORT-NESTED", StringComparison.Ordinal) && Error(clash).Contains("XT_TRONG"), Error(clash));
        Rename("XT_NGOAI_CU", "XT_NGOAI");

        string mtext;
        using (var tr = _doc.Database.TransactionManager.StartTransaction())
        {
            var space = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(_doc.Database), OpenMode.ForWrite);
            var m = new MText { Contents = "cu", Location = new Point3d(13000, 0, 0), Layer = "XT-DIM" };
            space.AppendEntity(m);
            tr.AddNewlyCreatedDBObject(m, true);
            mtext = m.Handle.ToString();
            tr.Commit();
        }

        const string coded = """a\\P{b}""";
        var format = Call("text_set", $$"""{"edits":[{"handle":"{{mtext}}","text":"{{coded}}"}]}""", null);
        Check("text_set không nhận mã định dạng cho MTEXT", Error(format).StartsWith("E-TEXT-REJECTED", StringComparison.Ordinal), Error(format));
        Write("text_set", $$"""{"edits":[{"handle":"{{plainText}}","text":"{{coded}}"},{"handle":"{{mtext}}","text":"moi"}]}""");
        Check("TEXT vẫn nhận \\ { }", Read(tr => ((DBText)Open(tr, plainText)).TextString == "a\\P{b}" && ((MText)Open(tr, mtext)).Contents == "moi"));
    }

    private void Rename(string from, string to)
    {
        using var tr = _doc.Database.TransactionManager.StartTransaction();
        var blocks = (BlockTable)tr.GetObject(_doc.Database.BlockTableId, OpenMode.ForRead);
        ((BlockTableRecord)tr.GetObject(blocks[from], OpenMode.ForWrite)).Name = to;
        tr.Commit();
    }

    private void BlockLibraryCases()
    {
        var path = Environment.GetEnvironmentVariable("XMCP_THU_KHO")!;
        var catalog = ((JsonArray)JsonNode.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(path)!, "danh-muc.json")))!["danh_muc"]!)
            .Select(i => i!["ma"]!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
        using var db = new Database(false, true);
        db.ReadDwgFile(path, FileOpenMode.OpenForReadAndAllShare, false, null);
        using var tr = db.TransactionManager.StartOpenCloseTransaction();
        var blocks = ((BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead)).Cast<ObjectId>()
            .Select(id => (BlockTableRecord)tr.GetObject(id, OpenMode.ForRead))
            .Where(b => b.Name.Split('-') is ["OG" or "NN" or "OD", "PK" or "ONG", ..]).ToList();
        var names = blocks.Select(b => b.Name).ToHashSet(StringComparer.Ordinal);
        Check("block trong kho khớp danh-muc.json", names.SetEquals(catalog),
            $"{names.Count(n => n.Contains("-PK-"))} phụ kiện, {names.Count(n => n.Contains("-ONG-"))} ống; lệch: {string.Join(", ", names.Except(catalog).Concat(catalog.Except(names)))}");
        Check("block nào cũng có hình", blocks.All(b => b.Cast<ObjectId>().Any(id => tr.GetObject(id, OpenMode.ForRead) is not AttributeDefinition)));

        // README của kho: thuộc tính ghi R, E, L, HXW, VITRI là thuộc tính ẩn.
        var written = blocks.SelectMany(b => b.Cast<ObjectId>().Select(id => tr.GetObject(id, OpenMode.ForRead)).OfType<AttributeDefinition>()
            .Where(a => a.Tag is "R" or "E" or "L" or "HXW" or "VITRI").Select(a => (Name: $"{b.Name}.{a.Tag}", a.Invisible))).ToList();
        Check("đủ thuộc tính co, lượn, giảm, bịt đầu", written.Count == 19, written.Count);
        Check("thuộc tính ghi phụ kiện đều ẩn", written.All(a => a.Invisible), "đang hiện: " + string.Join(", ", written.Where(a => !a.Invisible).Select(a => a.Name)));
    }

    private void RealBlockCases()
    {
        var wanted = (Environment.GetEnvironmentVariable("XMCP_THU_HANDLES") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        if (wanted.Count == 0)
        {
            wanted = Read(tr => ((BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(_doc.Database), OpenMode.ForRead)).Cast<ObjectId>()
                .Select(id => tr.GetObject(id, OpenMode.ForRead)).OfType<BlockReference>().Where(r => r.IsDynamicBlock)
                .GroupBy(r => r.DynamicBlockTableRecord).Select(g => g.First().Handle.ToString()).Take(40).ToList());
        }

        foreach (var handle in wanted)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var definitions = Definitions();
            var config = $$"""{"handles":["{{handle}}"]}""";
            var preview = Call("block_explode", config, null);
            if (preview["previewToken"] is null)
            {
                Check($"xem trước {handle}", false, Error(preview));
                continue;
            }

            var unchanged = Definitions() == definitions;
            var extents = Read(tr => Open(tr, handle).GeometricExtents);
            var done = Call("block_explode", config, preview["previewToken"]!.GetValue<string>());
            var ok = done["success"]!.GetValue<bool>();
            var drift = double.NaN;
            if (ok && Created(done) is { Count: > 0 } created)
            {
                drift = Read(tr =>
                {
                    Extents3d? union = null;
                    foreach (var piece in created.Select(h => Open(tr, h)))
                    {
                        try
                        {
                            var box = piece.GeometricExtents;
                            if (union is { } u) { u.AddExtents(box); union = u; } else { union = box; }
                        }
                        catch (Autodesk.AutoCAD.Runtime.Exception)
                        {
                            // mảnh không có khung bao
                        }
                    }

                    return union is { } all ? Math.Max(all.MinPoint.DistanceTo(extents.MinPoint), all.MaxPoint.DistanceTo(extents.MaxPoint)) : double.NaN;
                });
            }

            var note = ok ? $"{preview["summary"]} → {done["createdCount"]} mảnh, khung bao lệch {drift:0.###}, {clock.ElapsedMilliseconds} ms" : Error(done);
            Check($"phá {handle}", ok && unchanged, note);
        }
    }
}
