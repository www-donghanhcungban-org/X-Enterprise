using System.Text.Json.Nodes;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace Xmcp;

public static partial class Queries
{
    private const int MaxGeometryHandles = 500;
    private const int MaxVertices = 500;

    /// <summary>
    /// Phần tử kèm hình học. Có <c>handles</c> thì đọc đúng các handle đó (kể cả trong block); không thì duyệt không gian mô hình,
    /// lọc theo <c>layer</c> và <c>type</c> (khớp cả tên, không phân biệt hoa thường).
    /// </summary>
    private static JsonObject EntityGeometry(Database db, Transaction tr, JsonObject? args, int limit, int offset)
    {
        args ??= [];
        var error = new[] { Pure.GetString(args, "layer", out var layer), Pure.GetString(args, "type", out var type) }.FirstOrDefault(e => e is not null);
        if (error is not null)
        {
            throw new ApiException(400, error);
        }

        var missing = new JsonArray();
        IEnumerable<ObjectId> ids;
        if (args["handles"] is { } node)
        {
            if (Pure.ParseHandles(node, "handles", MaxGeometryHandles, out var handles) is { } handleError)
            {
                throw new ApiException(400, handleError);
            }

            var found = new List<ObjectId>();
            foreach (var h in handles)
            {
                if (db.TryGetObjectId(new Handle(h.Value), out var id) && !id.IsErased
                    && id.ObjectClass.IsDerivedFrom(Autodesk.AutoCAD.Runtime.RXObject.GetClass(typeof(Entity))))
                {
                    found.Add(id);
                }
                else
                {
                    missing.Add(h.Text);
                }
            }

            ids = found;
        }
        else
        {
            ids = ModelSpace(db, tr);
        }

        IEnumerable<JsonNode> Rows()
        {
            foreach (var id in ids)
            {
                var typeName = TypeName(id);
                if (type is not null && !string.Equals(type, typeName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var entity = (Entity)tr.GetObject(id, OpenMode.ForRead);
                if (layer is null || string.Equals(layer, entity.Layer, StringComparison.OrdinalIgnoreCase))
                {
                    yield return Describe(entity, typeName, tr);
                }
            }
        }

        var page = Page("entities", Rows(), limit, offset);
        page["missing"] = missing;
        return page;
    }

    internal static string TypeName(ObjectId id)
    {
        var name = id.ObjectClass.Name;
        name = name.StartsWith("AcDb", StringComparison.Ordinal) ? name[4..] : name;
        return name == "Text" ? "DBText" : name; // cùng tên với bridge hiện có
    }

    /// <summary>Số hữu hạn làm tròn 6 chữ số; NaN/vô cực thành null vì JSON không chứa được.</summary>
    private static JsonNode? N(double value) => double.IsFinite(value) ? JsonValue.Create(Math.Round(value, 6)) : null;

    private static JsonArray P(Point3d p) => [N(p.X), N(p.Y), N(p.Z)];

    private static double Degrees(double radians) => radians * 180.0 / Math.PI;

    private static JsonObject Describe(Entity entity, string typeName, Transaction tr)
    {
        var row = new JsonObject
        {
            ["handle"] = entity.Handle.ToString(),
            ["type"] = typeName,
            ["layer"] = entity.Layer,
            ["colorIndex"] = (int)entity.Color.ColorIndex,
            ["visible"] = entity.Visible,
        };
        if (tr.GetObject(entity.OwnerId, OpenMode.ForRead) is BlockTableRecord { Name: var owner }
            && !owner.Equals(BlockTableRecord.ModelSpace, StringComparison.OrdinalIgnoreCase))
        {
            row["owner"] = owner;
        }

        try
        {
            var box = entity.GeometricExtents;
            row["min"] = P(box.MinPoint);
            row["max"] = P(box.MaxPoint);
        }
        catch (Autodesk.AutoCAD.Runtime.Exception)
        {
            // không có khung bao (tia, chữ rỗng…)
        }

        switch (entity)
        {
            case Line line:
                row["start"] = P(line.StartPoint);
                row["end"] = P(line.EndPoint);
                row["length"] = N(line.Length);
                break;
            case Arc arc:
                row["center"] = P(arc.Center);
                row["radius"] = N(arc.Radius);
                row["startDeg"] = N(Degrees(arc.StartAngle));
                row["endDeg"] = N(Degrees(arc.EndAngle));
                break;
            case Circle circle:
                row["center"] = P(circle.Center);
                row["radius"] = N(circle.Radius);
                break;
            case Polyline polyline:
                var vertices = new JsonArray();
                for (var i = 0; i < Math.Min(polyline.NumberOfVertices, MaxVertices); i++)
                {
                    var p = polyline.GetPoint3dAt(i);
                    vertices.Add(new JsonArray(N(p.X), N(p.Y), N(polyline.GetBulgeAt(i)))); // x, y, độ cong đoạn kế
                }

                row["vertices"] = vertices;
                row["vertexCount"] = polyline.NumberOfVertices; // lớn hơn số đỉnh trả về = đã cắt
                row["closed"] = polyline.Closed;
                row["length"] = N(polyline.Length);
                break;
            case BlockReference reference:
                row["block"] = BlockNameOf(reference, tr);
                row["position"] = P(reference.Position);
                row["rotationDeg"] = N(Degrees(reference.Rotation));
                row["scale"] = new JsonArray(N(reference.ScaleFactors.X), N(reference.ScaleFactors.Y), N(reference.ScaleFactors.Z));
                if (reference.IsDynamicBlock)
                {
                    var properties = new JsonObject();
                    foreach (DynamicBlockReferenceProperty property in reference.DynamicBlockReferencePropertyCollection)
                    {
                        properties[property.PropertyName] = property.Value is double d ? N(d) : JsonValue.Create(property.Value?.ToString());
                    }

                    row["dynamic"] = properties;
                }

                break;
            case Dimension dimension:
                row["measurement"] = N(dimension.Measurement);
                row["text"] = dimension.DimensionText;
                row["style"] = dimension.DimensionStyleName;
                row["textPosition"] = P(dimension.TextPosition);
                if (dimension is RotatedDimension rotated)
                {
                    row["from"] = P(rotated.XLine1Point);
                    row["to"] = P(rotated.XLine2Point);
                    row["linePoint"] = P(rotated.DimLinePoint);
                    row["rotationDeg"] = N(Degrees(rotated.Rotation));
                }
                else if (dimension is AlignedDimension aligned)
                {
                    row["from"] = P(aligned.XLine1Point);
                    row["to"] = P(aligned.XLine2Point);
                    row["linePoint"] = P(aligned.DimLinePoint);
                }

                break;
            case DBText text:
                row["text"] = text.TextString;
                row["position"] = P(text.Position);
                row["height"] = N(text.Height);
                row["rotationDeg"] = N(Degrees(text.Rotation));
                break;
            case MText mtext:
                row["text"] = mtext.Text;
                row["position"] = P(mtext.Location);
                row["height"] = N(mtext.TextHeight);
                row["rotationDeg"] = N(Degrees(mtext.Rotation));
                break;
            case MLeader { ContentType: ContentType.MTextContent } leader:
                row["text"] = leader.MText.Text;
                break;
            case Hatch hatch:
                row["pattern"] = hatch.PatternName;
                break;
        }

        return row;
    }
}
