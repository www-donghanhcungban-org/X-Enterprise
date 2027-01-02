using System.Text;
using System.Text.Json.Nodes;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace Xmcp;

/// <summary>Các lệnh vẽ: phá block, đặt block có sẵn, chép, dời, DIM thẳng, lưu bản vẽ. Cùng hợp đồng xem trước với <c>Writes.cs</c>.</summary>
public static partial class Writes
{
    private const int MaxCreatedIds = 2000;
    private const int MaxExplodedPieces = 20_000;

    private sealed record Target(ObjectId Id, string Handle, string Kind, string Layer, ObjectId Owner, string Shape);

    /// <summary>Kết quả có phần tử mới: <c>createdIds</c> theo đúng thứ tự yêu cầu để người gọi thao tác tiếp.</summary>
    private static JsonObject DoneCreated(string summary, List<string> created, string digest, IEnumerable<string>? messages = null)
    {
        var result = Done(summary, created.Count, created, digest, messages);
        result["createdIds"] = new JsonArray(created.Take(MaxCreatedIds).Select(i => (JsonNode)JsonValue.Create(i)!).ToArray());
        result["createdCount"] = created.Count;
        return result;
    }

    private static JsonObject Rejected(string code, List<string> problems) =>
        Failure($"{code}: " + string.Join("; ", problems.Take(10))
            + (problems.Count > 10 ? $"; … (+{problems.Count - 10})" : "") + ". Chưa đổi gì");

    /// <summary>Tìm phần tử nằm trực tiếp ở mô hình/layout, trên layer không khoá và không đóng băng.</summary>
    private static Target? Find(Pure.HandleRef handle, Database db, Transaction tr, List<string> problems)
    {
        if (!db.TryGetObjectId(new Handle(handle.Value), out var id) || id.IsErased
            || !id.ObjectClass.IsDerivedFrom(Autodesk.AutoCAD.Runtime.RXObject.GetClass(typeof(Entity))))
        {
            problems.Add($"{handle.Text}: không có phần tử này");
            return null;
        }

        var entity = (Entity)tr.GetObject(id, OpenMode.ForRead);
        if (entity.OwnerId.ObjectClass.DxfName != "BLOCK_RECORD"
            || !((BlockTableRecord)tr.GetObject(entity.OwnerId, OpenMode.ForRead)).IsLayout)
        {
            problems.Add($"{handle.Text}: không nằm trực tiếp trong không gian mô hình/layout (trong block, thuộc tính hoặc đỉnh)");
            return null;
        }

        if (entity is Viewport)
        {
            problems.Add($"{handle.Text}: khung nhìn (viewport) không sửa qua lệnh này");
            return null;
        }

        var layer = (LayerTableRecord)tr.GetObject(entity.LayerId, OpenMode.ForRead);
        if (layer.IsLocked || layer.IsFrozen)
        {
            problems.Add($"{handle.Text}: layer \"{entity.Layer}\" đang {(layer.IsLocked ? "khoá" : "đóng băng")}");
            return null;
        }

        return new(id, handle.Text, id.ObjectClass.DxfName, entity.Layer, entity.OwnerId, ShapeOf(entity));
    }

    /// <summary>Dấu vị trí/hình của phần tử, để bản xem trước mất hiệu lực khi người dùng đã dời hay sửa phần tử.</summary>
    private static string ShapeOf(Entity entity)
    {
        if (entity is BlockReference reference)
        {
            return string.Join(',', reference.BlockTransform.ToArray().Select(Num));
        }

        // Tia và đường dựng dài vô hạn nên không có khung bao: thiếu nhánh này thì dời rồi mà xem trước cũ vẫn hợp lệ.
        if (entity is Xline line)
        {
            return Along(line.BasePoint, line.UnitDir);
        }

        if (entity is Ray ray)
        {
            return Along(ray.BasePoint, ray.UnitDir);
        }

        string box;
        try
        {
            var extents = entity.GeometricExtents;
            box = $"{At(extents.MinPoint)},{At(extents.MaxPoint)}";
        }
        catch (Autodesk.AutoCAD.Runtime.Exception)
        {
            box = entity is DBText text ? Along(text.Position, text.Normal) : "-"; // không có khung bao (chữ rỗng…)
        }

        if (entity is not Curve curve)
        {
            return box;
        }

        try
        {
            return box + ";" + CurveShape(curve);
        }
        catch (Autodesk.AutoCAD.Runtime.Exception)
        {
            return box + ";-"; // đường suy biến (dài 0…) không lấy mẫu được, vẫn giữ khung bao
        }

        static string Along(Point3d at, Vector3d way) => $"{At(at)};{Num(way.X)},{Num(way.Y)},{Num(way.Z)}";
    }

    private static string At(Point3d p) => $"{Num(p.X)},{Num(p.Y)},{Num(p.Z)}";

    /// <summary>
    /// Đỉnh, độ cong và chiều của đường. Đổi chiều hay dời đỉnh bên trong không đổi khung bao, nhưng đổi kết quả offset, hatch, kéo giãn.
    /// </summary>
    private static string CurveShape(Curve curve)
    {
        // Line dài 0 ném eDegenerateGeometry khi lấy điểm theo tham số, đọc thẳng hai đầu thì không.
        if (curve is Line line)
        {
            return $"{At(line.StartPoint)};{At(line.EndPoint)}";
        }

        if (curve is Polyline polyline)
        {
            return $"{polyline.Closed};" + string.Join(';', Enumerable.Range(0, polyline.NumberOfVertices)
                .Select(i => $"{At(polyline.GetPoint3dAt(i))},{Num(polyline.GetBulgeAt(i))}"));
        }

        // Polyline2d/3d có tham số nguyên ở đỉnh, nên bước 0,5 đi qua mọi đỉnh và giữa cung. Spline, elip lấy mẫu đều.
        double first = curve.StartParam, span = curve.EndParam - first;
        var steps = curve is Polyline2d or Polyline3d ? Math.Max(1, (int)Math.Ceiling(span * 2)) : 32;
        return $"{curve.Closed};" + string.Join(';', Enumerable.Range(0, steps + 1)
            .Select(i => At(curve.GetPointAtParameter(i == steps ? curve.EndParam : first + span * i / steps))));
    }

    private static string? UsableLayer(string name, Database db, Transaction tr, out ObjectId id)
    {
        id = ObjectId.Null;
        var layers = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
        if (!layers.Has(name))
        {
            return $"E-LAYER-MISSING: không có layer \"{name}\" (tạo bằng layer_create)";
        }

        id = layers[name];
        var layer = (LayerTableRecord)tr.GetObject(id, OpenMode.ForRead);
        return layer.IsLocked || layer.IsFrozen
            ? $"E-LAYER-LOCKED: layer \"{layer.Name}\" đang khoá hoặc đóng băng; mở ra rồi thử lại"
            : null;
    }

    // ---- dời / chép ----

    private static JsonObject EntityShift(bool copy, JsonObject config, Database db, Transaction tr, bool commit, string? expected)
    {
        if (Pure.ParseShifts(config, copy, out var shifts) is { } parseError)
        {
            return Failure(parseError);
        }

        var problems = new List<string>();
        var plan = shifts.Select(s => (Shift: s, Targets: s.Handles.Select(h => Find(h, db, tr, problems)).OfType<Target>().ToList())).ToList();
        if (problems.Count > 0)
        {
            return Rejected(copy ? "E-COPY-REJECTED" : "E-MOVE-REJECTED", problems);
        }

        var digest = Pure.PlanDigest(plan.SelectMany(p => p.Targets.Select(t =>
            $"{(copy ? "cp" : "mv")}:{t.Handle}:{t.Kind}:{t.Layer}:{t.Shape}>{Num(p.Shift.Dx)},{Num(p.Shift.Dy)},{Num(p.Shift.Dz)}")));
        if (Changed(digest, expected) is { } changed)
        {
            return changed;
        }

        var total = plan.Sum(p => p.Targets.Count);
        var notes = plan.Select(p => $"{p.Targets.Count} phần tử, dời ({Num(p.Shift.Dx)}, {Num(p.Shift.Dy)}, {Num(p.Shift.Dz)})").ToList();
        if (!commit)
        {
            return Done($"Sẽ {(copy ? "chép" : "dời")} {total} phần tử", total, plan.SelectMany(p => p.Targets).Select(t => t.Handle), digest, notes);
        }

        var created = new List<string>();
        foreach (var (shift, targets) in plan)
        {
            var displacement = Matrix3d.Displacement(new Vector3d(shift.Dx, shift.Dy, shift.Dz));
            var ids = targets.Select(t => t.Id).ToList();
            if (copy)
            {
                var clones = new Dictionary<ObjectId, ObjectId>();
                foreach (var owner in targets.GroupBy(t => t.Owner))
                {
                    using var map = new IdMapping();
                    db.DeepCloneObjects(new ObjectIdCollection(owner.Select(t => t.Id).ToArray()), owner.Key, map, false);
                    foreach (var t in owner)
                    {
                        clones[t.Id] = map[t.Id].Value;
                    }
                }

                ids = ids.Select(id => clones[id]).ToList();
                created.AddRange(ids.Select(id => id.Handle.ToString()));
            }

            foreach (var id in ids)
            {
                ((Entity)tr.GetObject(id, OpenMode.ForWrite)).TransformBy(displacement);
            }
        }

        return copy
            ? DoneCreated($"Đã chép {total} phần tử", created, digest, notes)
            : Done($"Đã dời {total} phần tử", total, plan.SelectMany(p => p.Targets).Select(t => t.Handle), digest, notes);
    }

    // ---- phá block ----

    private static JsonObject BlockExplode(JsonObject config, Database db, Transaction tr, bool commit, string? expected)
    {
        if (Pure.UnknownKey(config, "", "handles", "dryRun") is { } unknown)
        {
            return Failure(unknown);
        }

        if (Pure.ParseHandles(config["handles"], "handles", Pure.MaxExplode, out var handles) is { } parseError)
        {
            return Failure(parseError);
        }

        var problems = new List<string>();
        var plan = new List<(Target Target, string Name)>();
        var lines = new List<string>();
        var notes = new List<string>();
        var lost = new List<string>(); // thuộc tính ẩn có giá trị: phá block thì mất
        var clipped = new List<string>();
        var pieces = 0;
        foreach (var handle in handles)
        {
            if (Find(handle, db, tr, problems) is not { } target)
            {
                continue;
            }

            if (tr.GetObject(target.Id, OpenMode.ForRead) is not BlockReference reference || reference is MInsertBlock)
            {
                problems.Add($"{handle.Text}: không phải tham chiếu block đơn (mảng MINSERT cũng không phá được)");
                continue;
            }

            var definition = (BlockTableRecord)tr.GetObject(reference.BlockTableRecord, OpenMode.ForRead);
            var original = reference.IsDynamicBlock
                ? (BlockTableRecord)tr.GetObject(reference.DynamicBlockTableRecord, OpenMode.ForRead)
                : definition;
            if (FlatBlocks.External(definition))
            {
                problems.Add($"{handle.Text}: \"{original.Name}\" là xref, không phá");
                continue;
            }

            if (!definition.Explodable || !original.Explodable)
            {
                problems.Add($"{handle.Text}: block \"{original.Name}\" đặt chế độ không cho phá");
                continue;
            }

            // CHỈ đọc định nghĩa, không phá thử: phá thử block chứa block động có thể sinh block ẩn danh mới ngay lúc xem trước.
            var count = CountPieces(reference, definition, tr, out var contents, out var tags);
            lost.AddRange(tags.Select(tag => $"{target.Handle}: {tag}"));
            if (HasClip(reference, tr))
            {
                clipped.Add(target.Handle);
            }

            pieces += count;
            plan.Add((target, original.Name));
            lines.Add($"explode:{target.Handle}:{target.Layer}:{target.Shape}:{definition.Handle}:{contents}");
            notes.Add($"{target.Handle}: \"{original.Name}\" @ {target.Layer}, khoảng {count} mảnh");
        }

        if (problems.Count > 0)
        {
            return Rejected("E-EXPLODE-REJECTED", problems);
        }

        if (pieces > MaxExplodedPieces)
        {
            return Failure($"E-EXPLODE-TOO-MANY: khoảng {pieces} mảnh, tối đa {MaxExplodedPieces}; chia thành nhiều lần");
        }

        var digest = Pure.PlanDigest(lines);
        if (Changed(digest, expected) is { } changed)
        {
            return changed;
        }

        // Cảnh báo đứng ĐẦU danh sách: hub và add-in đều cắt bớt ghi chú, không được để mất chúng.
        List<string> Warnings(string verb, string shows)
        {
            var warnings = new List<string>();
            if (lost.Count > 0)
            {
                warnings.Add($"{verb} MẤT {lost.Count} thuộc tính ẩn có giá trị (phá block không giữ): {Some(lost)}");
            }

            if (clipped.Count > 0)
            {
                warnings.Add($"{clipped.Count} block đang bị XCLIP, phần bị che {shows} sau khi phá: {Some(clipped)}");
            }

            return warnings;

            static string Some(List<string> items) => string.Join(", ", items.Take(10)) + (items.Count > 10 ? $", … còn {items.Count - 10}" : "");
        }

        if (!commit)
        {
            notes.InsertRange(0, Warnings("SẼ", "SẼ HIỆN"));
            return Done($"Sẽ phá {plan.Count} block thành khoảng {pieces} mảnh", plan.Count, plan.Select(p => p.Target.Handle), digest, notes);
        }

        notes.InsertRange(0, Warnings("ĐÃ", "ĐÃ HIỆN"));

        var created = new List<string>();
        var hidden = 0;
        foreach (var (target, _) in plan)
        {
            var reference = (BlockReference)tr.GetObject(target.Id, OpenMode.ForWrite);
            var space = (BlockTableRecord)tr.GetObject(target.Owner, OpenMode.ForWrite);
            var parts = new DBObjectCollection();
            try
            {
                reference.Explode(parts);
                foreach (DBObject part in parts)
                {
                    if (part is AttributeDefinition definition)
                    {
                        // Thuộc tính thường lấy GIÁ TRỊ từ tham chiếu (bên dưới); chỉ thuộc tính hằng nằm trong định nghĩa.
                        if (definition.Constant && !definition.Invisible)
                        {
                            Append(AsText(definition, db), reference, inheritLayer: true);
                        }
                    }
                    else if (part is Entity { Visible: false })
                    {
                        hidden++; // trạng thái ẩn của block động
                    }
                    else if (part is Entity entity)
                    {
                        Append(entity, reference, inheritLayer: true);
                    }
                }

                foreach (ObjectId id in reference.AttributeCollection)
                {
                    if (tr.GetObject(id, OpenMode.ForRead) is AttributeReference { Invisible: false, TextString.Length: > 0 } attribute)
                    {
                        Append(AsText(attribute, db), reference, inheritLayer: false);
                    }
                }
            }
            finally
            {
                foreach (DBObject part in parts)
                {
                    if (part.ObjectId.IsNull)
                    {
                        part.Dispose(); // mảnh không đưa vào bản vẽ (hoặc lỗi giữa chừng)
                    }
                }
            }

            reference.Erase();

            void Append(Entity entity, BlockReference source, bool inheritLayer)
            {
                Inherit(entity, source, db, tr, inheritLayer);
                space.AppendEntity(entity);
                tr.AddNewlyCreatedDBObject(entity, true);
                created.Add(entity.Handle.ToString());
            }
        }

        if (hidden > 0)
        {
            notes.Add($"bỏ {hidden} mảnh đang ẩn của block động");
        }

        return DoneCreated($"Đã phá {plan.Count} block thành {created.Count} mảnh", created, digest, notes);
    }

    private static int CountPieces(BlockReference reference, BlockTableRecord definition, Transaction tr, out string contents, out List<string> lost)
    {
        lost = [];
        var count = 0;
        var text = new StringBuilder();
        foreach (ObjectId id in definition)
        {
            text.Append(id.Handle).Append(' ');
            var entity = (Entity)tr.GetObject(id, OpenMode.ForRead);
            if (entity is AttributeDefinition attribute ? attribute.Constant && !attribute.Invisible : entity.Visible)
            {
                count++;
            }

            if (entity is AttributeDefinition { Constant: true, Invisible: true, TextString.Length: > 0 } constant)
            {
                lost.Add(Valued(constant.Tag, constant.TextString));
                text.Append(constant.TextString).Append(' ');
            }
        }

        foreach (ObjectId id in reference.AttributeCollection)
        {
            if (tr.GetObject(id, OpenMode.ForRead) is AttributeReference { TextString.Length: > 0 } attribute)
            {
                text.Append(id.Handle).Append('=').Append(attribute.TextString).Append(' ');
                if (attribute.Invisible)
                {
                    lost.Add(Valued(attribute.Tag, attribute.TextString));
                }
                else
                {
                    count++;
                }
            }
        }

        contents = Pure.Sha256(text.ToString());
        return count;
    }

    private static string Valued(string tag, string value) => $"{tag}=\"{(value.Length > 40 ? value[..40] + "…" : value)}\"";

    private static bool HasClip(BlockReference reference, Transaction tr) =>
        !reference.ExtensionDictionary.IsNull
        && ((DBDictionary)tr.GetObject(reference.ExtensionDictionary, OpenMode.ForRead)).Contains("ACAD_FILTER");

    /// <summary>Mảnh ở layer 0 hoặc ByBlock nhận layer/màu/nét của tham chiếu, để bản vẽ nhìn không đổi sau khi phá.</summary>
    private static void Inherit(Entity entity, BlockReference source, Database db, Transaction tr, bool inheritLayer)
    {
        if (inheritLayer && entity.LayerId == db.LayerZero)
        {
            entity.LayerId = source.LayerId;
        }

        if (entity.Color.IsByBlock)
        {
            // ByLayer trên mảnh khác layer sẽ lấy màu của layer đích sau khi phá.
            entity.Color = source.Color.IsByLayer && entity.LayerId != source.LayerId
                ? ((LayerTableRecord)tr.GetObject(source.LayerId, OpenMode.ForRead)).Color
                : source.Color;
        }

        if (entity.LinetypeId == db.ByBlockLinetype)
        {
            entity.LinetypeId = source.LinetypeId;
        }

        if (entity.LineWeight == LineWeight.ByBlock)
        {
            entity.LineWeight = source.LineWeight;
        }
    }

    private static Entity AsText(DBText source, Database db)
    {
        if (source is AttributeReference { IsMTextAttribute: true } multi)
        {
            var mtext = (MText)multi.MTextAttribute.Clone();
            mtext.LayerId = source.LayerId;
            return mtext;
        }

        var text = new DBText();
        text.SetDatabaseDefaults(db);
        text.SetPropertiesFrom(source);
        text.TextStyleId = source.TextStyleId;
        text.Normal = source.Normal;
        text.Height = source.Height;
        text.WidthFactor = source.WidthFactor;
        text.Oblique = source.Oblique;
        text.Rotation = source.Rotation;
        text.IsMirroredInX = source.IsMirroredInX;
        text.IsMirroredInY = source.IsMirroredInY;
        text.TextString = source.TextString;
        text.Position = source.Position;
        if (source.Justify != AttachmentPoint.BaseLeft)
        {
            text.Justify = source.Justify;
            text.AlignmentPoint = source.AlignmentPoint;
            text.AdjustAlignment(db);
        }

        return text;
    }

    // ---- đặt block đã có định nghĩa ----

    private static JsonObject BlockPlace(JsonObject config, Database db, Transaction tr, bool commit, string? expected)
    {
        if (Pure.ParsePlacement(config, out var parsed) is { } parseError)
        {
            return Failure(parseError);
        }

        var p = parsed!;
        var blocks = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
        if (!blocks.Has(p.Name))
        {
            return Failure($"E-BLOCK-MISSING: bản vẽ chưa có định nghĩa block \"{p.Name}\" (tra cad_query blocks; block kho MEP dùng block_insert)");
        }

        var definition = (BlockTableRecord)tr.GetObject(blocks[p.Name], OpenMode.ForRead);
        if (definition.IsLayout || definition.IsAnonymous || FlatBlocks.External(definition))
        {
            return Failure($"E-BLOCK-NAME: \"{p.Name}\" là layout, block ẩn danh hoặc xref");
        }

        if (UsableLayer(p.Layer, db, tr, out var layerId) is { } layerError)
        {
            return Failure(layerError);
        }

        if (FlatBlocks.Inspect(db, tr, definition.ObjectId, p.Layer).Any())
        {
            return Failure($"E-FLAT-BLOCK: \"{p.Name}\" có block MEP lồng hoặc proxy chưa xác minh (tra nested_block_audit)");
        }

        var digest = Pure.PlanDigest([$"place:{definition.Handle}:{layerId.Handle}:{Num(p.X)}:{Num(p.Y)}:{Num(p.Z)}:{Num(p.RotationDeg)}:{Num(p.Scale)}"]);
        if (Changed(digest, expected) is { } changed)
        {
            return changed;
        }

        var where = $"\"{definition.Name}\" tại ({Num(p.X)}, {Num(p.Y)}, {Num(p.Z)}), xoay {Num(p.RotationDeg)}°, tỉ lệ {Num(p.Scale)}, layer \"{p.Layer}\"";
        if (!commit)
        {
            return Done("Sẽ đặt block " + where, 1, [], digest);
        }

        var space = (BlockTableRecord)tr.GetObject(blocks[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
        var reference = new BlockReference(new Point3d(p.X, p.Y, p.Z), definition.ObjectId);
        reference.SetDatabaseDefaults(db);
        reference.LayerId = layerId;
        reference.Rotation = p.RotationDeg * Math.PI / 180.0;
        reference.ScaleFactors = new Scale3d(p.Scale);
        space.AppendEntity(reference);
        tr.AddNewlyCreatedDBObject(reference, true);
        AppendDefaultAttributes(definition, reference, tr);
        return DoneCreated("Đã đặt block " + where, [reference.Handle.ToString()], digest);
    }

    /// <summary>Gắn thuộc tính (giá trị mặc định) cho tham chiếu vừa tạo; không có bước này thì attribute_set không ghi được.</summary>
    private static void AppendDefaultAttributes(BlockTableRecord definition, BlockReference reference, Transaction tr)
    {
        if (!definition.HasAttributeDefinitions)
        {
            return;
        }

        foreach (ObjectId id in definition)
        {
            if (tr.GetObject(id, OpenMode.ForRead) is AttributeDefinition { Constant: false } attribute)
            {
                var value = new AttributeReference();
                value.SetAttributeFromBlock(attribute, reference.BlockTransform);
                value.TextString = attribute.TextString;
                reference.AttributeCollection.AppendAttribute(value);
                tr.AddNewlyCreatedDBObject(value, true);
            }
        }
    }

    // ---- DIM thẳng ----

    private static JsonObject DimensionCreate(JsonObject config, Database db, Transaction tr, bool commit, string? expected)
    {
        if (Pure.ParseDimensions(config, out var rows) is { } parseError)
        {
            return Failure(parseError);
        }

        var styles = (DimStyleTable)tr.GetObject(db.DimStyleTableId, OpenMode.ForRead);
        var plan = new List<(Pure.DimRow Row, ObjectId Layer, ObjectId Style)>();
        foreach (var row in rows)
        {
            if (UsableLayer(row.Layer, db, tr, out var layerId) is { } layerError)
            {
                return Failure(layerError);
            }

            if (row.Style is not null && !styles.Has(row.Style))
            {
                return Failure($"E-DIMSTYLE-MISSING: bản vẽ không có DimStyle \"{row.Style}\"");
            }

            plan.Add((row, layerId, row.Style is null ? db.Dimstyle : styles[row.Style]));
        }

        var digest = Pure.PlanDigest(plan.Select(d =>
            $"dim:{Num(d.Row.X1)},{Num(d.Row.Y1)},{Num(d.Row.X2)},{Num(d.Row.Y2)},{Num(d.Row.Px)},{Num(d.Row.Py)}:{Num(d.Row.AngleDeg)}"
            + $":{d.Layer.Handle}:{d.Style.Handle}:{Pure.Sha256(d.Row.Text)}"));
        if (Changed(digest, expected) is { } changed)
        {
            return changed;
        }

        var notes = plan.Select(d => $"dài {Num(Math.Round(d.Row.Measurement, 3))}, góc {Num(Math.Round(d.Row.AngleDeg, 3))}°, layer \"{d.Row.Layer}\", kiểu \""
            + ((DimStyleTableRecord)tr.GetObject(d.Style, OpenMode.ForRead)).Name + "\""
            + (d.Row.Text.Length > 0 ? $", chữ ghi đè \"{Clip(d.Row.Text)}\"" : "")).ToList();
        if (!commit)
        {
            return Done($"Sẽ vẽ {plan.Count} DIM", plan.Count, [], digest, notes);
        }

        var space = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
        var created = new List<string>();
        foreach (var (row, layerId, styleId) in plan)
        {
            var dimension = new RotatedDimension(row.AngleDeg * Math.PI / 180.0, new Point3d(row.X1, row.Y1, 0), new Point3d(row.X2, row.Y2, 0),
                new Point3d(row.Px, row.Py, 0), row.Text, styleId);
            dimension.SetDatabaseDefaults(db);
            dimension.DimensionStyle = styleId; // SetDatabaseDefaults đưa về kiểu hiện hành
            dimension.LayerId = layerId;
            space.AppendEntity(dimension);
            tr.AddNewlyCreatedDBObject(dimension, true);
            dimension.RecomputeDimensionBlock(true);
            created.Add(dimension.Handle.ToString());
        }

        return DoneCreated($"Đã vẽ {plan.Count} DIM", created, digest, notes);
    }

    // ---- lưu bản vẽ ----

    /// <summary>
    /// Lưu về ĐÚNG tệp đang mở, ấn định đúng định dạng hiện có của tệp. Không dùng Save()/QSAVE: chúng lưu theo định dạng mặc định
    /// trong Options của máy, từng làm tệp 2018 bị hạ xuống 2007. Không nhận đường dẫn.
    /// Không chạy trong giao dịch: tệp trên đĩa không lùi được, nên kiểm lại tệp sau khi lưu rồi mới báo xong.
    /// </summary>
    private static JsonObject DrawingSave(JsonObject config, Document doc, bool commit, string? expected)
    {
        if (Pure.UnknownKey(config, "", "dryRun") is { } unknown)
        {
            return Failure(unknown);
        }

        if (!doc.IsNamedDrawing || !Path.IsPathRooted(doc.Name) || !File.Exists(doc.Name))
        {
            return Failure("E-SAVE-UNNAMED: bản vẽ chưa từng lưu thành tệp; người dùng lưu lần đầu trong AutoCAD");
        }

        if (!string.Equals(Path.GetExtension(doc.Name), ".dwg", StringComparison.OrdinalIgnoreCase))
        {
            return Failure("E-SAVE-TYPE: chỉ lưu tệp .dwg");
        }

        if (doc.IsReadOnly || File.GetAttributes(doc.Name).HasFlag(FileAttributes.ReadOnly))
        {
            return Failure("E-SAVE-READONLY: bản vẽ mở chỉ đọc hoặc tệp đặt thuộc tính chỉ đọc");
        }

        var before = new FileInfo(doc.Name);
        var (stamp, length) = (before.LastWriteTimeUtc, before.Length);
        if (DwgFormat(doc.Name) is not { } format)
        {
            return Failure("E-SAVE-READ: không đọc được phần đầu tệp DWG trên đĩa");
        }

        if (Pure.SaveAsType(format) is not { } saveType)
        {
            return Failure($"E-SAVE-FORMAT: định dạng {format} không lưu giữ nguyên được qua lệnh này; người dùng lưu trong AutoCAD");
        }

        // Tệp trên đĩa bị chương trình khác ghi sau khi xem trước thì phải xem lại, không ghi đè im lặng.
        var digest = Pure.PlanDigest([$"save:{doc.Name.ToUpperInvariant()}:{stamp.Ticks}:{length}:{format}"]);
        if (Changed(digest, expected) is { } changed)
        {
            return changed;
        }

        var note = $"định dạng {format}, lần lưu trước {stamp.ToLocalTime():yyyy-MM-dd HH:mm:ss}, {length} byte";
        if (!commit)
        {
            return Done($"Sẽ lưu đè \"{doc.Name}\"", 1, [], digest, [note, "chưa tự sao lưu: hãy sao lưu tệp trước khi ghi"]);
        }

        try
        {
            dynamic document = doc.GetAcadDocument();
            document.SaveAs(doc.Name, saveType);
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            return Failure($"E-SAVE: AutoCAD không lưu được (0x{ex.HResult:X8}); kiểm lại tệp trên đĩa");
        }

        var after = new FileInfo(doc.Name);
        if (!after.Exists || after.LastWriteTimeUtc == stamp)
        {
            return Failure("E-SAVE-UNCHANGED: AutoCAD không báo lỗi nhưng tệp trên đĩa không đổi; bản vẽ CHƯA được lưu");
        }

        var saved = DwgFormat(doc.Name);
        return saved == format
            ? Done($"Đã lưu \"{doc.Name}\"", 1, [], digest, [$"định dạng {saved}, {after.Length} byte"])
            : Failure($"E-SAVE-FORMAT: tệp ĐÃ được lưu nhưng định dạng đổi từ {format} sang {saved ?? "không đọc được"}; lấy lại bản sao lưu nếu cần định dạng cũ");
    }

    /// <summary>Mã định dạng ở 6 byte đầu tệp DWG (AC1021 = 2007, AC1032 = 2018).</summary>
    private static string? DwgFormat(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var head = new byte[6];
            stream.ReadExactly(head);
            var text = Encoding.ASCII.GetString(head);
            return text.StartsWith("AC", StringComparison.Ordinal) ? text : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
