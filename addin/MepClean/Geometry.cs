using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using System.Text.Json;

namespace Xmcp;

internal static class Geometry
{
    private static double[] P(Point3d p) => [p.X, p.Y, p.Z];
    private static double[] V(Vector3d v) => [v.X, v.Y, v.Z];

    // Edges of the evaluated definition, not the authoring block or its bounding box.
    private static List<double[][]>? Edges(BlockReference b, Transaction tr)
    {
        if (!b.IsDynamicBlock || b is MInsertBlock) return null;
        var result = new List<double[][]>();
        var actual = (BlockTableRecord)tr.GetObject(b.BlockTableRecord, OpenMode.ForRead);
        var transform = b.BlockTransform;
        void Add(Point3d start, Point3d end) =>
            result.Add([P(start.TransformBy(transform)), P(end.TransformBy(transform))]);
        foreach (ObjectId child in actual)
        {
            if (tr.GetObject(child, OpenMode.ForRead) is not Entity part || !part.Visible) continue;
            var layer = (LayerTableRecord)tr.GetObject(part.LayerId, OpenMode.ForRead);
            if (layer.IsOff || layer.IsFrozen) continue;
            if (part is Line line) Add(line.StartPoint, line.EndPoint);
            if (part is Polyline poly)
            {
                int n = poly.NumberOfVertices;
                for (int i = 0; i < (poly.Closed ? n : n - 1); i++)
                {
                    if (result.Count >= 256) return null;
                    if (poly.GetBulgeAt(i) == 0) Add(poly.GetPoint3dAt(i), poly.GetPoint3dAt((i + 1) % n));
                }
            }
            if (result.Count > 256) return null;
        }
        return result;
    }

    private static object? Shape(Entity e, Transaction tr)
    {
        switch (e)
        {
            case MLeader leader when leader.ContentType == ContentType.MTextContent:
                using (var label = leader.MText)
                {
                    if (label == null) return null;
                    var tips = new List<double[]>();
                    foreach (int group in leader.GetLeaderIndexes())
                        foreach (int index in leader.GetLeaderLineIndexes(group))
                            tips.Add(P(leader.GetFirstVertex(index)));
                    return new { annotation = label.Text, position = P(label.Location),
                        rotation = label.Rotation, tips };
                }
            case DBText t:
                return new { annotation = t.TextString, position = P(t.Position), rotation = t.Rotation };
            case MText mt:
                return new { annotation = mt.Text, position = P(mt.Location), rotation = mt.Rotation };
            case Spline sp:
                return new { points = new[] { P(sp.StartPoint), P(sp.EndPoint) },
                    samples = Enumerable.Range(1, 15).Select(i =>
                        P(sp.GetPointAtParameter(sp.StartParam + i * (sp.EndParam - sp.StartParam) / 16))).ToArray(),
                    length = sp.GetDistanceAtParameter(sp.EndParam) - sp.GetDistanceAtParameter(sp.StartParam),
                    closed = sp.Closed };
            case Line l:
                return new { points = new[] { P(l.StartPoint), P(l.EndPoint) }, length = l.Length, closed = false };
            case Polyline p:
                var vertices = Enumerable.Range(0, p.NumberOfVertices).ToArray();
                return new { points = vertices.Select(i => P(p.GetPoint3dAt(i))).ToArray(),
                    bulges = vertices.Select(p.GetBulgeAt).ToArray(), normal = V(p.Normal),
                    widths = vertices.Select(i => new[] { p.GetStartWidthAt(i), p.GetEndWidthAt(i) }).ToArray(),
                    length = p.Length, closed = p.Closed };
            case Arc a:
                return new { points = new[] { P(a.StartPoint), P(a.EndPoint) }, center = P(a.Center),
                    normal = V(a.Normal), radius = a.Radius, length = a.Length, closed = false };
            case Circle c:
                return new { center = P(c.Center), normal = V(c.Normal), radius = c.Radius };
            case BlockReference b:
                var def = (BlockTableRecord)tr.GetObject(b.DynamicBlockTableRecord, OpenMode.ForRead);
                var parameters = new List<object>();
                if (b.IsDynamicBlock)
                    foreach (DynamicBlockReferenceProperty prop in b.DynamicBlockReferencePropertyCollection)
                        if (prop.Value is string or double or int or short or bool)
                            parameters.Add(new { name = prop.PropertyName, value = prop.Value, visible = prop.VisibleInCurrentVisibilityState });
                var box = b.Bounds;
                var supports = new List<object>();
                if (def.Name is "SP" or "SP L1500")
                {
                    var actual = (BlockTableRecord)tr.GetObject(b.BlockTableRecord, OpenMode.ForRead);
                    foreach (ObjectId child in actual)
                    {
                        if (tr.GetObject(child, OpenMode.ForRead) is not Entity part || !part.Visible) continue;
                        if (part.Bounds is not Extents3d extents) continue;
                        extents.TransformBy(b.BlockTransform);
                        supports.Add(new { type = part.GetType().Name, part.Layer,
                            min = P(extents.MinPoint), max = P(extents.MaxPoint) });
                    }
                }
                return new { name = def.Name, position = P(b.Position), transform = b.BlockTransform.ToArray(),
                    parameters, supports, edges = Edges(b, tr), bounds = box.HasValue ? new[] { P(box.Value.MinPoint), P(box.Value.MaxPoint) } : null,
                    attributes = b.AttributeCollection.Cast<ObjectId>().Select(id =>
                    {
                        var attr = (AttributeReference)tr.GetObject(id, OpenMode.ForRead);
                        return new[] { attr.Tag, attr.TextString };
                    }).ToArray(), array = b is MInsertBlock };
            case Dimension d:
                double? measurement = null;
                try { measurement = d.Measurement; }
                catch (Autodesk.AutoCAD.Runtime.Exception ex) when (ex.ErrorStatus is
                    Autodesk.AutoCAD.Runtime.ErrorStatus.NotOpenForWrite or Autodesk.AutoCAD.Runtime.ErrorStatus.InvalidInput)
                {
                    // Do not regenerate missing measurements in the source.
                }
                var labels = new List<string>();
                if (!d.DimBlockId.IsNull && tr.GetObject(d.DimBlockId, OpenMode.ForRead) is BlockTableRecord dimBlock)
                    foreach (ObjectId id in dimBlock)
                        if (tr.GetObject(id, OpenMode.ForRead) is MText label) labels.Add(label.Text);
                double[][]? points = d switch
                {
                    RotatedDimension r => [P(r.XLine1Point), P(r.XLine2Point)],
                    AlignedDimension ad => [P(ad.XLine1Point), P(ad.XLine2Point)],
                    _ => null
                };
                return new { points, normal = V(d.Normal), position = P(d.TextPosition),
                    rotation = d is RotatedDimension rd ? (double?)rd.Rotation : null,
                    text = d.DimensionText, measurement, labels, factor = d.Dimlfac,
                    round = d.Dimrnd, digits = d.Dimdec, format = d.Dimlunit, style = d.DimensionStyleName };
            default:
                return null;
        }
    }

    internal static void Export(Database db, string output, string file)
    {
        using var tr = db.TransactionManager.StartTransaction();
        var table = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
        var model = (BlockTableRecord)tr.GetObject(table[BlockTableRecord.ModelSpace], OpenMode.ForRead);
        using var stream = File.Open(Path.Combine(output, file), FileMode.CreateNew);
        using var writer = new Utf8JsonWriter(stream);
        writer.WriteStartObject();
        writer.WriteString("units", db.Insunits.ToString());
        writer.WriteStartArray("items");
        foreach (ObjectId id in model)
        {
            if (tr.GetObject(id, OpenMode.ForRead) is not Entity e) continue;
            var layer = (LayerTableRecord)tr.GetObject(e.LayerId, OpenMode.ForRead);
            JsonSerializer.Serialize(writer, new { handle = e.Handle.ToString(), layer = e.Layer,
                type = e.GetType().Name, hidden = layer.IsOff || layer.IsFrozen || !e.Visible, shape = Shape(e, tr) });
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
    }
}
