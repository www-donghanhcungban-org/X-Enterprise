using System.Globalization;
using System.Text.Json.Nodes;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace Xmcp;

/// <summary>Đổi tham số block động, nhập block từ DWG, vẽ nét, xoay/lật, kéo giãn. Cùng hợp đồng xem trước với <c>Writes.cs</c>.</summary>
public static partial class Writes
{
    // ---- tham số block động ----

    private static JsonObject BlockDynamicSet(JsonObject config, Database db, Transaction tr, bool commit, string? expected)
    {
        if (Pure.ParseDynamicEdits(config, out var edits) is { } parseError)
        {
            return Failure(parseError);
        }

        var problems = new List<string>();
        var plan = new List<(Pure.DynamicEdit Edit, Target Target, object Value, string Old)>();
        foreach (var edit in edits)
        {
            if (Find(edit.Handle, db, tr, problems) is not { } target)
            {
                continue;
            }

            if (tr.GetObject(target.Id, OpenMode.ForRead) is not BlockReference { IsDynamicBlock: true } reference)
            {
                problems.Add($"{target.Handle}: không phải tham chiếu block động");
                continue;
            }

            if (Property(reference, edit.Name) is not { } property)
            {
                problems.Add($"{target.Handle}: không có tham số \"{edit.Name}\" (tra entity_geometry)");
                continue;
            }

            if (property.ReadOnly)
            {
                problems.Add($"{target.Handle}: tham số \"{edit.Name}\" chỉ đọc");
                continue;
            }

            object? value = (property.Value, edit.Number, edit.Text) switch
            {
                (double, { } n, _) => n,
                (short, { } n, _) when n == Math.Floor(n) && n is >= short.MinValue and <= short.MaxValue => (short)n,
                (int, { } n, _) when n == Math.Floor(n) && n is >= int.MinValue and <= int.MaxValue => (int)n,
                (string, _, { } s) => s,
                _ => null,
            };
            if (value is null)
            {
                problems.Add($"{target.Handle}: \"{edit.Name}\" không nhận kiểu giá trị này");
                continue;
            }

            var allowed = property.GetAllowedValues();
            if (allowed is { Length: > 0 } && !allowed.Any(a => SameValue(a, value)))
            {
                problems.Add($"{target.Handle}: \"{edit.Name}\" chỉ nhận {string.Join(", ", allowed.Take(20).Select(Shown))}");
                continue;
            }

            plan.Add((edit, target, value, Shown(property.Value)));
        }

        if (problems.Count > 0)
        {
            return Rejected("E-DYNAMIC-REJECTED", problems);
        }

        var digest = Pure.PlanDigest(plan.Select(p => $"dyn:{p.Target.Handle}:{p.Target.Shape}:{p.Edit.Name}:{p.Old}>{Shown(p.Value)}"));
        if (Changed(digest, expected) is { } changed)
        {
            return changed;
        }

        var notes = plan.Select(p => $"{p.Target.Handle}: {p.Edit.Name} {p.Old} → {Shown(p.Value)}").ToList();
        var ids = plan.Select(p => p.Target.Handle).Distinct().ToList();
        if (!commit)
        {
            return Done($"Sẽ đổi {plan.Count} tham số block động", ids.Count, ids, digest, notes);
        }

        foreach (var (edit, target, value, _) in plan)
        {
            var reference = (BlockReference)tr.GetObject(target.Id, OpenMode.ForWrite);
            Property(reference, edit.Name)!.Value = value;
        }

        // AutoCAD có thể lặng lẽ bỏ qua hoặc làm tròn giá trị: đọc lại, khác thì huỷ cả giao dịch.
        foreach (var (edit, target, value, _) in plan)
        {
            var reference = (BlockReference)tr.GetObject(target.Id, OpenMode.ForRead);
            var actual = Property(reference, edit.Name)!.Value;
            if (!SameValue(actual, value))
            {
                return Failure($"E-DYNAMIC-VALUE: {target.Handle}: \"{edit.Name}\" nhận {Shown(actual)} thay vì {Shown(value)}. Chưa đổi gì");
            }
        }

        return Done($"Đã đổi {plan.Count} tham số block động", ids.Count, ids, digest, notes);
    }

    private static DynamicBlockReferenceProperty? Property(BlockReference reference, string name)
    {
        foreach (DynamicBlockReferenceProperty property in reference.DynamicBlockReferencePropertyCollection)
        {
            if (string.Equals(property.PropertyName, name, StringComparison.OrdinalIgnoreCase))
            {
                return property;
            }
        }

        return null;
    }

    private static string Shown(object? value) => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";

    private static bool SameValue(object a, object b) =>
        a is string || b is string
            ? string.Equals(Shown(a), Shown(b), StringComparison.OrdinalIgnoreCase)
            : Math.Abs(Convert.ToDouble(a, CultureInfo.InvariantCulture) - Convert.ToDouble(b, CultureInfo.InvariantCulture)) < 1e-6;

    // ---- nhập định nghĩa block từ DWG khác ----

    private static JsonObject BlockImport(JsonObject config, Database db, Transaction tr, bool commit, string? expected)
    {
        if (Pure.ParseImport(config, out var parsed) is { } parseError)
        {
            return Failure(parseError);
        }

        var path = parsed!.Path;
        var file = new FileInfo(path);
        if (!file.Exists)
        {
            return Failure("E-IMPORT-FILE: không thấy tệp DWG nguồn");
        }

        var blocks = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
        var existing = parsed.Names.Where(blocks.Has).ToList();
        var missing = parsed.Names.Except(existing).ToList();
        if (missing.Count == 0)
        {
            return Failure("E-IMPORT-NOOP: bản vẽ đã có đủ các block này; lệnh không ghi đè định nghĩa cũ");
        }

        using var source = new Database(false, true);
        var wanted = new ObjectIdCollection();
        try
        {
            source.ReadDwgFile(path, FileOpenMode.OpenForReadAndAllShare, true, "");
            source.CloseInput(true);
            using var read = source.TransactionManager.StartOpenCloseTransaction();
            var table = (BlockTable)read.GetObject(source.BlockTableId, OpenMode.ForRead);
            var nested = new List<string>();
            foreach (var name in missing)
            {
                if (!table.Has(name))
                {
                    return Failure($"E-IMPORT-MISSING: tệp nguồn không có block \"{name}\"");
                }

                var definition = (BlockTableRecord)read.GetObject(table[name], OpenMode.ForRead);
                if (definition.IsLayout || FlatBlocks.External(definition))
                {
                    return Failure($"E-BLOCK-NAME: \"{name}\" là layout hoặc xref");
                }

                if (FlatBlocks.InvalidImport(source, table[name], "0"))
                {
                    return Failure($"E-FLAT-BLOCK: \"{name}\" có block MEP lồng hoặc proxy chưa xác minh");
                }

                nested.AddRange(FlatBlocks.NestedNames(read, definition.Cast<ObjectId>()));
                wanted.Add(table[name]);
            }

            // Nhập kiểu Ignore giữ định nghĩa ở đích: block nhập vào sẽ mang hình của block con khác mà không báo gì.
            if (Pure.NestedClashes(nested, blocks.Has) is { Count: > 0 } clashes)
            {
                return Rejected("E-IMPORT-NESTED", clashes.Select(n =>
                    $"block con \"{n}\" đã có trong bản vẽ, định nghĩa của tệp nguồn sẽ bị bỏ qua; đổi tên một bên, hoặc nhập các block dùng chung nó trong cùng một lệnh").ToList());
            }
        }
        catch (Autodesk.AutoCAD.Runtime.Exception ex)
        {
            return Failure("E-IMPORT-READ: không đọc được tệp DWG nguồn: " + ex.ErrorStatus);
        }

        var digest = Pure.PlanDigest([$"import:{path.ToUpperInvariant()}:{file.LastWriteTimeUtc.Ticks}:{file.Length}:{string.Join('|', missing)}"]);
        if (Changed(digest, expected) is { } changed)
        {
            return changed;
        }

        var notes = missing.Select(n => $"nhập \"{n}\"").Concat(existing.Select(n => $"giữ định nghĩa đã có \"{n}\"")).ToList();
        if (!commit)
        {
            return Done($"Sẽ nhập {missing.Count} định nghĩa block", missing.Count, [], digest, notes);
        }

        var map = new IdMapping();
        db.WblockCloneObjects(wanted, db.BlockTableId, map, DuplicateRecordCloning.Ignore, false);
        return Done($"Đã nhập {missing.Count} định nghĩa block", missing.Count, [], digest, notes);
    }

    // ---- vẽ đoạn thẳng, polyline, chữ ----

    private static JsonObject EntityCreate(JsonObject config, Database db, Transaction tr, bool commit, string? expected)
    {
        if (Pure.ParseNewEntities(config, out var rows) is { } parseError)
        {
            return Failure(parseError);
        }

        var plan = new List<(Pure.NewEntity Row, ObjectId Layer)>();
        foreach (var row in rows)
        {
            if (UsableLayer(row.Layer, db, tr, out var layerId) is { } layerError)
            {
                return Failure(layerError);
            }

            plan.Add((row, layerId));
        }

        var digest = Pure.PlanDigest(plan.Select(p =>
            $"new:{p.Row.Type}:{p.Layer.Handle}:{string.Join(';', p.Row.Points.Select(q => Num(q.X) + "," + Num(q.Y)))}"
            + $":{p.Row.Closed}:{Num(p.Row.Height)}:{Num(p.Row.RotationDeg)}:{Num(p.Row.EndDeg)}:{Pure.Sha256(p.Row.Text)}"));
        if (Changed(digest, expected) is { } changed)
        {
            return changed;
        }

        var notes = plan.GroupBy(p => (p.Row.Type, p.Row.Layer)).Select(g => $"{g.Count()} {g.Key.Type} trên layer \"{g.Key.Layer}\"").ToList();
        if (!commit)
        {
            return Done($"Sẽ vẽ {plan.Count} phần tử", plan.Count, [], digest, notes);
        }

        var space = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
        var created = new List<string>();
        foreach (var (row, layerId) in plan)
        {
            Entity entity;
            var first = new Point3d(row.Points[0].X, row.Points[0].Y, 0);
            if (row.Type == "line")
            {
                entity = new Line(first, new Point3d(row.Points[1].X, row.Points[1].Y, 0));
                entity.SetDatabaseDefaults(db);
            }
            else if (row.Type == "polyline")
            {
                var polyline = new Polyline(row.Points.Count);
                polyline.SetDatabaseDefaults(db);
                for (var i = 0; i < row.Points.Count; i++)
                {
                    polyline.AddVertexAt(i, new Point2d(row.Points[i].X, row.Points[i].Y), 0, 0, 0);
                }

                polyline.Closed = row.Closed;
                entity = polyline;
            }
            else if (row.Type is "circle" or "arc")
            {
                entity = row.Type == "circle"
                    ? new Circle(first, Vector3d.ZAxis, row.Height)
                    : new Arc(first, row.Height, row.RotationDeg * Math.PI / 180.0, row.EndDeg * Math.PI / 180.0);
                entity.SetDatabaseDefaults(db);
            }
            else
            {
                var text = new DBText();
                text.SetDatabaseDefaults(db);
                text.Position = first;
                text.Height = row.Height;
                text.Rotation = row.RotationDeg * Math.PI / 180.0;
                text.TextString = row.Text;
                entity = text;
            }

            entity.LayerId = layerId;
            space.AppendEntity(entity);
            tr.AddNewlyCreatedDBObject(entity, true);
            created.Add(entity.Handle.ToString());
        }

        return DoneCreated($"Đã vẽ {plan.Count} phần tử", created, digest, notes);
    }

    // ---- xoay / lật ----

    private static JsonObject EntityTransform(JsonObject config, Database db, Transaction tr, bool commit, string? expected)
    {
        if (Pure.ParseTransform(config, out var parsed) is { } parseError)
        {
            return Failure(parseError);
        }

        var t = parsed!;
        var problems = new List<string>();
        var targets = t.Handles.Select(h => Find(h, db, tr, problems)).OfType<Target>().ToList();
        if (problems.Count > 0)
        {
            return Rejected("E-TRANSFORM-REJECTED", problems);
        }

        var v = t.Values;
        var matrix = t.Mirror
            ? Matrix3d.Mirroring(new Line3d(new Point3d(v[0], v[1], 0), new Point3d(v[2], v[3], 0)))
            : Matrix3d.Rotation(v[2] * Math.PI / 180.0, Vector3d.ZAxis, new Point3d(v[0], v[1], 0));
        var what = t.Mirror
            ? $"lật qua trục ({Num(v[0])}, {Num(v[1])}) – ({Num(v[2])}, {Num(v[3])})"
            : $"xoay {Num(v[2])}° quanh ({Num(v[0])}, {Num(v[1])})";
        var digest = Pure.PlanDigest(targets.Select(x => $"tf:{x.Handle}:{x.Kind}:{x.Layer}:{x.Shape}>{t.Mirror}:{string.Join(',', v.Select(Num))}"));
        if (Changed(digest, expected) is { } changed)
        {
            return changed;
        }

        var ids = targets.Select(x => x.Handle).ToList();
        if (!commit)
        {
            return Done($"Sẽ {what}: {ids.Count} phần tử", ids.Count, ids, digest);
        }

        foreach (var target in targets)
        {
            ((Entity)tr.GetObject(target.Id, OpenMode.ForWrite)).TransformBy(matrix);
        }

        return Done($"Đã {what}: {ids.Count} phần tử", ids.Count, ids, digest);
    }

    // ---- kéo giãn theo cửa sổ ----

    private static JsonObject EntityStretch(JsonObject config, Database db, Transaction tr, bool commit, string? expected)
    {
        if (Pure.ParseStretch(config, out var parsed) is { } parseError)
        {
            return Failure(parseError);
        }

        var s = parsed!;
        var move = new Vector3d(s.Dx, s.Dy, 0);
        var problems = new List<string>();
        var plan = new List<(Target Target, List<int> Points)>();
        foreach (var handle in s.Handles)
        {
            if (Find(handle, db, tr, problems) is not { } target)
            {
                continue;
            }

            var entity = (Entity)tr.GetObject(target.Id, OpenMode.ForRead);
            if (StretchPoints(entity) is not { } points)
            {
                problems.Add($"{target.Handle}: không kéo giãn được loại {target.Kind}");
                continue;
            }

            var inside = Enumerable.Range(0, points.Count).Where(i => s.Holds(points[i].X, points[i].Y)).ToList();
            if (inside.Count > 0)
            {
                plan.Add((target, inside));
            }
        }

        if (problems.Count > 0)
        {
            return Rejected("E-STRETCH-REJECTED", problems);
        }

        if (plan.Count == 0)
        {
            return Failure("E-STRETCH-NOOP: không có điểm nào của các handle nằm trong window");
        }

        var digest = Pure.PlanDigest(plan.Select(p =>
            $"st:{p.Target.Handle}:{p.Target.Shape}:{string.Join(',', p.Points)}>{Num(s.Dx)},{Num(s.Dy)}"));
        if (Changed(digest, expected) is { } changed)
        {
            return changed;
        }

        var ids = plan.Select(p => p.Target.Handle).ToList();
        var notes = plan.Select(p => $"{p.Target.Handle} ({p.Target.Kind}): dời {p.Points.Count} điểm").ToList();
        if (!commit)
        {
            return Done($"Sẽ kéo giãn {ids.Count} phần tử theo ({Num(s.Dx)}, {Num(s.Dy)})", ids.Count, ids, digest, notes);
        }

        foreach (var (target, points) in plan)
        {
            var entity = (Entity)tr.GetObject(target.Id, OpenMode.ForWrite);
            switch (entity)
            {
                case Line line:
                    if (points.Contains(0)) { line.StartPoint += move; }
                    if (points.Contains(1)) { line.EndPoint += move; }
                    break;
                case Polyline polyline:
                    foreach (var i in points) { polyline.SetPointAt(i, polyline.GetPoint2dAt(i) + new Vector2d(s.Dx, s.Dy)); }
                    break;
                case RotatedDimension d:
                    if (points.Contains(0)) { d.XLine1Point += move; }
                    if (points.Contains(1)) { d.XLine2Point += move; }
                    if (points.Contains(2)) { d.DimLinePoint += move; }
                    d.RecomputeDimensionBlock(true);
                    break;
                case AlignedDimension d:
                    if (points.Contains(0)) { d.XLine1Point += move; }
                    if (points.Contains(1)) { d.XLine2Point += move; }
                    if (points.Contains(2)) { d.DimLinePoint += move; }
                    d.RecomputeDimensionBlock(true);
                    break;
                default:
                    entity.TransformBy(Matrix3d.Displacement(move)); // block, chữ: dời cả phần tử
                    break;
            }
        }

        return Done($"Đã kéo giãn {ids.Count} phần tử theo ({Num(s.Dx)}, {Num(s.Dy)})", ids.Count, ids, digest, notes);
    }

    /// <summary>Các điểm mà cửa sổ kéo giãn xét; null nếu loại phần tử không hỗ trợ.</summary>
    private static List<Point3d>? StretchPoints(Entity entity) => entity switch
    {
        Line line => [line.StartPoint, line.EndPoint],
        // Polyline nghiêng khỏi mặt XY thì toạ độ đỉnh không phải toạ độ mô hình: từ chối.
        Polyline p when p.Normal.IsEqualTo(Vector3d.ZAxis) =>
            Enumerable.Range(0, p.NumberOfVertices).Select(p.GetPoint3dAt).ToList(),
        RotatedDimension d => [d.XLine1Point, d.XLine2Point, d.DimLinePoint],
        AlignedDimension d => [d.XLine1Point, d.XLine2Point, d.DimLinePoint],
        BlockReference b => [b.Position],
        DBText t => [t.Position],
        MText m => [m.Location],
        _ => null,
    };
}
