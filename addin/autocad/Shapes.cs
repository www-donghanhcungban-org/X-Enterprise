using System.Text.Json.Nodes;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace Xmcp;

/// <summary>Offset, sửa chữ/DIM, màu và kiểu nét, hatch, tạo block thường. Cùng hợp đồng xem trước với <c>Writes.cs</c>.</summary>
public static partial class Writes
{
    private static (List<Target> Targets, JsonObject? Failed) FindAll(IEnumerable<Pure.HandleRef> handles, Database db, Transaction tr, string code)
    {
        var problems = new List<string>();
        var targets = handles.Select(h => Find(h, db, tr, problems)).OfType<Target>().ToList();
        return (targets, problems.Count > 0 ? Rejected(code, problems) : null);
    }

    private static JsonObject TextSet(JsonObject config, Database db, Transaction tr, bool commit, string? expected)
    {
        if (Pure.ParseTextEdits(config, out var edits) is { } parseError)
        {
            return Failure(parseError);
        }

        var (targets, failed) = FindAll(edits.Select(e => e.Handle), db, tr, "E-TEXT-REJECTED");
        if (failed is not null)
        {
            return failed;
        }

        var problems = new List<string>();
        var plan = new List<(Target Target, string Old, string New)>();
        foreach (var (target, edit) in targets.Zip(edits))
        {
            var old = tr.GetObject(target.Id, OpenMode.ForRead) switch
            {
                DBText t when edit.Text.Length > 0 => t.TextString,
                MText m when edit.Text.Length > 0 => m.Contents,
                Dimension d => d.DimensionText,
                _ => null,
            };
            if (old is null)
            {
                problems.Add($"{target.Handle}: chỉ sửa TEXT, MTEXT (chữ không rỗng) hoặc DIM");
                continue;
            }

            if (target.Id.ObjectClass.DxfName == "MTEXT" && Pure.HasFormatChars(edit.Text))
            {
                problems.Add($"{target.Handle}: chữ cho MTEXT không chứa \\ {{ }} vì AutoCAD hiểu là mã định dạng");
                continue;
            }

            plan.Add((target, old, edit.Text));
        }

        if (problems.Count > 0)
        {
            return Rejected("E-TEXT-REJECTED", problems);
        }

        var digest = Pure.PlanDigest(plan.Select(p => $"txt:{p.Target.Handle}:{Pure.Sha256(p.Old)}>{Pure.Sha256(p.New)}"));
        if (Changed(digest, expected) is { } changed)
        {
            return changed;
        }

        var notes = plan.Select(p => $"{p.Target.Handle}: \"{Clip(p.Old)}\" → \"{Clip(p.New)}\"").ToList();
        var ids = plan.Select(p => p.Target.Handle).ToList();
        if (!commit)
        {
            return Done($"Sẽ sửa chữ {ids.Count} phần tử", ids.Count, ids, digest, notes);
        }

        foreach (var (target, _, text) in plan)
        {
            switch (tr.GetObject(target.Id, OpenMode.ForWrite))
            {
                case DBText t: t.TextString = text; break;
                case MText m: m.Contents = text; break;
                case Dimension d:
                    d.DimensionText = text;
                    d.RecomputeDimensionBlock(true);
                    break;
            }
        }

        return Done($"Đã sửa chữ {ids.Count} phần tử", ids.Count, ids, digest, notes);
    }

    private static JsonObject EntityOffset(JsonObject config, Database db, Transaction tr, bool commit, string? expected)
    {
        if (Pure.ParseOffset(config, out var parsed) is { } parseError)
        {
            return Failure(parseError);
        }

        var (targets, failed) = FindAll(parsed!.Handles, db, tr, "E-OFFSET-REJECTED");
        if (failed is not null)
        {
            return failed;
        }

        var problems = new List<string>();
        var pieces = new List<(Target Target, List<Entity> Curves)>();
        foreach (var target in targets)
        {
            if (tr.GetObject(target.Id, OpenMode.ForRead) is not Curve curve)
            {
                problems.Add($"{target.Handle}: không phải đường (line, polyline, cung, tròn…)");
                continue;
            }

            try
            {
                pieces.Add((target, curve.GetOffsetCurves(parsed.Distance).Cast<DBObject>().OfType<Entity>().ToList()));
            }
            catch (Autodesk.AutoCAD.Runtime.Exception ex)
            {
                problems.Add($"{target.Handle}: AutoCAD không offset được ({ex.ErrorStatus})");
            }
        }

        var total = pieces.Sum(p => p.Curves.Count);
        var digest = Pure.PlanDigest(pieces.Select(p => $"off:{p.Target.Handle}:{p.Target.Shape}:{Num(parsed.Distance)}:{p.Curves.Count}"));
        var blocked = problems.Count > 0 ? Rejected("E-OFFSET-REJECTED", problems) : Changed(digest, expected);
        if (blocked is not null || !commit)
        {
            pieces.ForEach(p => p.Curves.ForEach(c => c.Dispose())); // bản offset chưa vào bản vẽ
            return blocked ?? Done($"Sẽ offset {targets.Count} đường cách {Num(parsed.Distance)}, tạo {total} đường", total, [], digest);
        }

        var created = new List<string>();
        foreach (var (target, curves) in pieces)
        {
            var space = (BlockTableRecord)tr.GetObject(target.Owner, OpenMode.ForWrite);
            var source = (Entity)tr.GetObject(target.Id, OpenMode.ForRead);
            foreach (var curve in curves)
            {
                curve.SetPropertiesFrom(source);
                space.AppendEntity(curve);
                tr.AddNewlyCreatedDBObject(curve, true);
                created.Add(curve.Handle.ToString());
            }
        }

        return DoneCreated($"Đã offset {targets.Count} đường cách {Num(parsed.Distance)}", created, digest);
    }

    private static JsonObject EntityAppearance(JsonObject config, Database db, Transaction tr, bool commit, string? expected)
    {
        if (Pure.ParseAppearance(config, out var parsed) is { } parseError)
        {
            return Failure(parseError);
        }

        var a = parsed!;
        var linetypes = (LinetypeTable)tr.GetObject(db.LinetypeTableId, OpenMode.ForRead);
        if (a.Linetype is not null && !linetypes.Has(a.Linetype))
        {
            return Failure($"E-LINETYPE-MISSING: bản vẽ chưa nạp kiểu nét \"{a.Linetype}\"");
        }

        var (targets, failed) = FindAll(a.Handles, db, tr, "E-APPEARANCE-REJECTED");
        if (failed is not null)
        {
            return failed;
        }

        var digest = Pure.PlanDigest(targets.Select(t =>
        {
            var e = (Entity)tr.GetObject(t.Id, OpenMode.ForRead);
            return $"app:{t.Handle}:{e.ColorIndex}:{e.Linetype}:{Num(e.LinetypeScale)}>{a.ColorIndex}:{a.Linetype}:{a.LinetypeScale}";
        }));
        if (Changed(digest, expected) is { } changed)
        {
            return changed;
        }

        var what = string.Join(", ", new[]
        {
            a.ColorIndex is { } c ? $"màu {c}" : null,
            a.Linetype is null ? null : $"kiểu nét {a.Linetype}",
            a.LinetypeScale is { } s ? $"tỉ lệ nét {Num(s)}" : null,
        }.Where(x => x is not null));
        var ids = targets.Select(t => t.Handle).ToList();
        if (!commit)
        {
            return Done($"Sẽ đặt {what} cho {ids.Count} phần tử", ids.Count, ids, digest);
        }

        foreach (var target in targets)
        {
            var entity = (Entity)tr.GetObject(target.Id, OpenMode.ForWrite);
            if (a.ColorIndex is { } color) { entity.Color = Color.FromColorIndex(ColorMethod.ByAci, (short)color); }
            if (a.Linetype is not null) { entity.Linetype = a.Linetype; }
            if (a.LinetypeScale is { } scale) { entity.LinetypeScale = scale; }
        }

        return Done($"Đã đặt {what} cho {ids.Count} phần tử", ids.Count, ids, digest);
    }

    private static JsonObject HatchCreate(JsonObject config, Database db, Transaction tr, bool commit, string? expected)
    {
        if (Pure.ParseHatch(config, out var parsed) is { } parseError)
        {
            return Failure(parseError);
        }

        var h = parsed!;
        if (UsableLayer(h.Layer, db, tr, out var layerId) is { } layerError)
        {
            return Failure(layerError);
        }

        var (targets, failed) = FindAll(h.Boundaries, db, tr, "E-HATCH-REJECTED");
        if (failed is not null)
        {
            return failed;
        }

        var open = targets.Where(t => tr.GetObject(t.Id, OpenMode.ForRead) is not Curve { Closed: true }).Select(t => $"{t.Handle}: không phải đường khép kín").ToList();
        if (open.Count > 0)
        {
            return Rejected("E-HATCH-REJECTED", open);
        }

        var digest = Pure.PlanDigest(targets.Select(t => $"hatch:{t.Handle}:{t.Shape}:{layerId.Handle}:{h.Pattern}:{Num(h.Scale)}:{Num(h.AngleDeg)}"));
        if (Changed(digest, expected) is { } changed)
        {
            return changed;
        }

        var summary = $"hatch {h.Pattern} theo {targets.Count} đường bao trên layer \"{h.Layer}\"";
        if (!commit)
        {
            return Done("Sẽ vẽ " + summary, 1, [], digest);
        }

        var space = (BlockTableRecord)tr.GetObject(targets[0].Owner, OpenMode.ForWrite);
        var hatch = new Hatch();
        hatch.SetDatabaseDefaults(db);
        space.AppendEntity(hatch);
        tr.AddNewlyCreatedDBObject(hatch, true);
        hatch.LayerId = layerId;
        hatch.SetHatchPattern(HatchPatternType.PreDefined, h.Pattern);
        if (h.Pattern != "SOLID")
        {
            // Tỉ lệ và góc chỉ có nghĩa với mẫu nét (SOLID từ chối); đặt xong phải nạp lại mẫu để có hiệu lực.
            hatch.PatternScale = h.Scale;
            hatch.PatternAngle = h.AngleDeg * Math.PI / 180.0;
            hatch.SetHatchPattern(HatchPatternType.PreDefined, h.Pattern);
        }
        hatch.Associative = false;
        foreach (var target in targets)
        {
            hatch.AppendLoop(HatchLoopTypes.Default, new ObjectIdCollection { target.Id });
        }

        hatch.EvaluateHatch(true);
        return DoneCreated("Đã vẽ " + summary, [hatch.Handle.ToString()], digest);
    }

    private static JsonObject BlockDefine(JsonObject config, Database db, Transaction tr, bool commit, string? expected)
    {
        if (Pure.ParseBlockDefine(config, out var parsed) is { } parseError)
        {
            return Failure(parseError);
        }

        var p = parsed!;
        var blocks = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
        if (blocks.Has(p.Name))
        {
            return Failure($"E-BLOCK-EXISTS: bản vẽ đã có block \"{p.Name}\"; lệnh không ghi đè");
        }

        var (targets, failed) = FindAll(p.Handles, db, tr, "E-BLOCK-REJECTED");
        if (failed is not null)
        {
            return failed;
        }

        if (targets.Select(t => t.Owner).Distinct().Count() > 1)
        {
            return Failure("E-BLOCK-REJECTED: các phần tử phải cùng một không gian mô hình/layout");
        }

        if (FlatBlocks.Around(db, tr, p.Name, targets.Select(t => t.Id).ToList(), created: false) is { Count: > 0 } invalid)
        {
            return NotFlat(invalid);
        }

        var digest = Pure.PlanDigest(targets.Select(t => $"def:{p.Name}:{Num(p.X)},{Num(p.Y)}:{t.Handle}:{t.Shape}"));
        if (Changed(digest, expected) is { } changed)
        {
            return changed;
        }

        var summary = $"định nghĩa block \"{p.Name}\" từ {targets.Count} phần tử, gốc ({Num(p.X)}, {Num(p.Y)}); giữ nguyên bản gốc";
        if (!commit)
        {
            return Done("Sẽ tạo " + summary, targets.Count, [], digest);
        }

        blocks.UpgradeOpen();
        var record = new BlockTableRecord { Name = p.Name };
        blocks.Add(record);
        tr.AddNewlyCreatedDBObject(record, true);
        var map = new IdMapping();
        db.DeepCloneObjects(new ObjectIdCollection(targets.Select(t => t.Id).ToArray()), record.ObjectId, map, false);
        var back = Matrix3d.Displacement(new Vector3d(-p.X, -p.Y, 0));
        foreach (ObjectId id in record)
        {
            ((Entity)tr.GetObject(id, OpenMode.ForWrite)).TransformBy(back);
        }

        // Kiểm lại trên định nghĩa thật; lỗi thì giao dịch huỷ, không để lại block làm block_insert bị khoá.
        return FlatBlocks.Around(db, tr, p.Name, record.Cast<ObjectId>().ToList(), created: true) is { Count: > 0 } broken
            ? NotFlat(broken)
            : Done("Đã tạo " + summary, targets.Count, [], digest);
    }

    private static JsonObject NotFlat(IEnumerable<JsonNode> violations) =>
        Rejected("E-FLAT-BLOCK", violations.Select(v => v["reason"]!.GetValue<string>() == "MEP_NESTED"
            ? $"{v["handle"]}: lồng \"{v["child"]}\" trong \"{v["parent"]}\", block MEP không được lồng"
            : $"{v["handle"]}: proxy chưa xác minh trong \"{v["parent"]}\"").ToList());
}
