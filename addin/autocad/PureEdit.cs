using System.Text.Json;
using System.Text.Json.Nodes;

namespace Xmcp;

/// <summary>Logic thuần của lệnh sửa: đổi tham số block động, nhập block từ DWG, vẽ nét, xoay/lật, kéo giãn.</summary>
public static partial class Pure
{
    public const int MaxDynamicEdits = 500;
    public const int MaxImportNames = 50;
    public const int MaxNewEntities = 500;
    public const int MaxVertices = 500;

    /// <summary><c>Number</c> có trị khi giá trị là số, <c>Text</c> khi là chuỗi.</summary>
    public sealed record DynamicEdit(HandleRef Handle, string Name, double? Number, string? Text);

    public sealed record ImportPlan(string Path, IReadOnlyList<string> Names);

    public sealed record NewEntity(
        string Type, string Layer, IReadOnlyList<(double X, double Y)> Points, bool Closed, string Text, double Height, double RotationDeg, double EndDeg);

    /// <summary><c>Values</c>: xoay = (x, y, góc độ); lật = (x1, y1, x2, y2) của trục.</summary>
    public sealed record Transform(IReadOnlyList<HandleRef> Handles, bool Mirror, double[] Values);

    public sealed record Stretch(IReadOnlyList<HandleRef> Handles, double MinX, double MinY, double MaxX, double MaxY, double Dx, double Dy)
    {
        public bool Holds(double x, double y) => x >= MinX && x <= MaxX && y >= MinY && y <= MaxY;
    }

    public static string? ParseDynamicEdits(JsonObject config, out List<DynamicEdit> edits)
    {
        edits = [];
        if (UnknownKey(config, "", "edits", "dryRun") is { } unknownTop)
        {
            return unknownTop;
        }

        if (config["edits"] is not JsonArray array || array.Count is 0 || array.Count > MaxDynamicEdits)
        {
            return $"E-ARGS: edits phải là mảng 1–{MaxDynamicEdits} dòng";
        }

        var result = new List<DynamicEdit>();
        var seen = new HashSet<(long, string)>();
        for (var i = 0; i < array.Count; i++)
        {
            var at = $"edits[{i}]";
            if (array[i] is not JsonObject o)
            {
                return $"E-ARGS: {at} phải là đối tượng";
            }

            if (UnknownKey(o, at + ".", "handle", "name", "value") is { } unknown)
            {
                return unknown;
            }

            if (ParseHandles(new JsonArray(o["handle"]?.DeepClone()), at + ".handle", 1, out var handles) is { } handleError)
            {
                return handleError;
            }

            if (GetString(o, "name", out var name) is { } nameError)
            {
                return $"{nameError} ({at})";
            }

            name = name?.Trim() ?? "";
            if (name.Length is 0 or > 255)
            {
                return $"E-ARGS: {at}.name bắt buộc, tối đa 255 ký tự";
            }

            double? number = null;
            string? text = null;
            if (o["value"] is JsonValue v && v.GetValueKind() == JsonValueKind.Number)
            {
                if (Coordinate(o, "value", out number) is { } numberError)
                {
                    return $"{numberError} ({at})";
                }
            }
            else if (o["value"] is JsonValue s && s.TryGetValue<string>(out var str) && str.Length is > 0 and <= 255)
            {
                text = str;
            }
            else
            {
                return $"E-ARGS: {at}.value phải là số hoặc chuỗi 1–255 ký tự";
            }

            if (!seen.Add((handles[0].Value, name.ToUpperInvariant())))
            {
                return $"E-ARGS: {at}: tham số \"{name}\" của handle {handles[0].Text} được đặt hai lần";
            }

            result.Add(new(handles[0], name, number, text));
        }

        edits = result;
        return null;
    }

    public static string? ParseImport(JsonObject config, out ImportPlan? plan)
    {
        plan = null;
        if (UnknownKey(config, "", "path", "names", "dryRun") is { } unknown)
        {
            return unknown;
        }

        if (GetString(config, "path", out var path) is { } pathError)
        {
            return pathError;
        }

        path = path?.Trim() ?? "";
        // Chỉ nhận đường dẫn ổ đĩa (X:\...): UNC và đường thiết bị làm AutoCAD tự gửi danh tính Windows ra mạng.
        if (path.Length < 4 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] is not ('\\' or '/')
            || !path.EndsWith(".dwg", StringComparison.OrdinalIgnoreCase))
        {
            return "E-ARGS: path phải là đường dẫn đầy đủ tới tệp .dwg trên ổ đĩa (C:\\...), không nhận UNC";
        }

        if (config["names"] is not JsonArray array || array.Count is 0 || array.Count > MaxImportNames)
        {
            return $"E-ARGS: names phải là mảng 1–{MaxImportNames} tên block";
        }

        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in array)
        {
            var name = node is JsonValue v && v.TryGetValue<string>(out var s) ? s.Trim() : "";
            if (name.Length is 0 or > 255 || name.StartsWith('*') || name.Contains('|'))
            {
                return "E-BLOCK-NAME: tên block 1–255 ký tự, không phải block ẩn danh/layout ('*') hay của xref ('|')";
            }

            if (seen.Add(name))
            {
                names.Add(name);
            }
        }

        plan = new(path, names);
        return null;
    }

    public static string? ParseNewEntities(JsonObject config, out List<NewEntity> rows)
    {
        rows = [];
        if (UnknownKey(config, "", "entities", "dryRun") is { } unknownTop)
        {
            return unknownTop;
        }

        if (config["entities"] is not JsonArray array || array.Count is 0 || array.Count > MaxNewEntities)
        {
            return $"E-ARGS: entities phải là mảng 1–{MaxNewEntities} phần tử";
        }

        var result = new List<NewEntity>();
        for (var i = 0; i < array.Count; i++)
        {
            var at = $"entities[{i}]";
            if (array[i] is not JsonObject o)
            {
                return $"E-ARGS: {at} phải là đối tượng";
            }

            if (GetString(o, "type", out var type) is { } typeError)
            {
                return $"{typeError} ({at})";
            }

            string[] allowed = type switch
            {
                "line" => ["type", "layer", "x1", "y1", "x2", "y2"],
                "polyline" => ["type", "layer", "points", "closed"],
                "text" => ["type", "layer", "x", "y", "text", "height", "rotationDeg"],
                "circle" => ["type", "layer", "x", "y", "radius"],
                "arc" => ["type", "layer", "x", "y", "radius", "startDeg", "endDeg"],
                _ => [],
            };
            if (allowed.Length == 0)
            {
                return $"E-ARGS: {at}.type phải là line, polyline, text, circle hoặc arc";
            }

            if (UnknownKey(o, at + ".", allowed) is { } unknown)
            {
                return unknown;
            }

            if (GetString(o, "layer", out var layer) is { } layerTypeError)
            {
                return $"{layerTypeError} ({at})";
            }

            layer = layer?.Trim();
            if (LayerNameError(layer, at + ".layer") is { } layerError)
            {
                return layerError;
            }

            var points = new List<(double, double)>();
            var (closed, text, height, rotation, end) = (false, "", 0.0, 0.0, 0.0);
            if (type == "line")
            {
                if (Point(o, "x1", "y1", at, out var a) is { } first) { return first; }
                if (Point(o, "x2", "y2", at, out var b) is { } second) { return second; }
                if (a == b) { return $"E-ARGS: {at} là đoạn dài 0"; }
                points.AddRange([a, b]);
            }
            else if (type == "polyline")
            {
                if (o["points"] is not JsonArray list || list.Count < 2 || list.Count > MaxVertices)
                {
                    return $"E-ARGS: {at}.points phải là mảng 2–{MaxVertices} điểm [x, y]";
                }

                foreach (var node in list)
                {
                    if (node is not JsonArray { Count: 2 } pair || !Finite(pair[0], out var x) || !Finite(pair[1], out var y))
                    {
                        return $"E-ARGS: {at}.points phải là mảng điểm [x, y] hữu hạn trong ±1e9";
                    }

                    points.Add((x, y));
                }

                if (GetBool(o, "closed", out var flag) is { } closedError)
                {
                    return $"{closedError} ({at})";
                }

                closed = flag ?? false;
            }
            else if (type is "circle" or "arc")
            {
                if (Point(o, "x", "y", at, out var center) is { } centerError) { return centerError; }
                if (!Finite(o["radius"], out var radius) || radius <= 0)
                {
                    return $"E-ARGS: {at}.radius phải lớn hơn 0";
                }

                if (type == "arc" && (!Finite(o["startDeg"], out rotation) || !Finite(o["endDeg"], out end)
                    || rotation is < -360 or > 360 || end is < -360 or > 360 || (end - rotation) % 360 == 0))
                {
                    return $"E-ARGS: {at}.startDeg, endDeg trong [-360, 360] và khác nhau";
                }

                points.Add(center);
                height = radius;
            }
            else
            {
                if (Point(o, "x", "y", at, out var position) is { } positionError) { return positionError; }
                var error = new[] { GetString(o, "text", out var value), GetDouble(o, "height", out var h), GetDouble(o, "rotationDeg", out var r) }
                    .FirstOrDefault(e => e is not null);
                if (error is not null)
                {
                    return $"{error} ({at})";
                }

                if (value is not { Length: > 0 and <= 200 } || value.Any(char.IsControl))
                {
                    return $"E-ARGS: {at}.text 1–200 ký tự, không ký tự điều khiển";
                }

                if (h is not ({ } size and > 0 and <= 1e6))
                {
                    return $"E-ARGS: {at}.height bắt buộc, trong (0, 1e6]";
                }

                if (r is < -360 or > 360)
                {
                    return $"E-ARGS: {at}.rotationDeg phải trong [-360, 360]";
                }

                points.Add(position);
                (text, height, rotation) = (value, size, r ?? 0.0);
            }

            result.Add(new(type!, layer!, points, closed, text, height, rotation, end));
        }

        rows = result;
        return null;
    }

    public static string? ParseTransform(JsonObject config, out Transform? transform)
    {
        transform = null;
        if (UnknownKey(config, "", "handles", "rotate", "mirror", "dryRun") is { } unknownTop)
        {
            return unknownTop;
        }

        if (ParseHandles(config["handles"], "handles", MaxHandles, out var handles) is { } handleError)
        {
            return handleError;
        }

        var mirror = config["mirror"] is not null;
        if (mirror == (config["rotate"] is not null) || config[mirror ? "mirror" : "rotate"] is not JsonObject o)
        {
            return "E-ARGS: cần đúng một trong rotate {x, y, angleDeg} hoặc mirror {x1, y1, x2, y2}";
        }

        var name = mirror ? "mirror" : "rotate";
        string[] keys = mirror ? ["x1", "y1", "x2", "y2"] : ["x", "y", "angleDeg"];
        if (UnknownKey(o, name + ".", keys) is { } unknown)
        {
            return unknown;
        }

        var values = new double[keys.Length];
        for (var i = 0; i < keys.Length; i++)
        {
            if (!Finite(o[keys[i]], out values[i]))
            {
                return $"E-ARGS: {name}.{keys[i]} phải là số hữu hạn trong ±1e9";
            }
        }

        if (mirror && values[0] == values[2] && values[1] == values[3])
        {
            return "E-ARGS: hai điểm của trục lật trùng nhau";
        }

        if (!mirror && (values[2] is < -360 or > 360 || values[2] % 360 == 0))
        {
            return "E-ARGS: rotate.angleDeg phải trong [-360, 360] và khác 0";
        }

        transform = new(handles, mirror, values);
        return null;
    }

    public static string? ParseStretch(JsonObject config, out Stretch? stretch)
    {
        stretch = null;
        if (UnknownKey(config, "", "handles", "window", "dx", "dy", "dryRun") is { } unknownTop)
        {
            return unknownTop;
        }

        if (ParseHandles(config["handles"], "handles", MaxHandles, out var handles) is { } handleError)
        {
            return handleError;
        }

        if (config["window"] is not JsonObject w)
        {
            return "E-ARGS: window {x1, y1, x2, y2} bắt buộc";
        }

        if (UnknownKey(w, "window.", "x1", "y1", "x2", "y2") is { } unknown)
        {
            return unknown;
        }

        if (Point(w, "x1", "y1", "window", out var a) is { } first) { return first; }
        if (Point(w, "x2", "y2", "window", out var b) is { } second) { return second; }
        if (!Finite(config["dx"], out var dx) || !Finite(config["dy"], out var dy) || (dx == 0 && dy == 0))
        {
            return "E-ARGS: dx và dy bắt buộc, hữu hạn, không cùng bằng 0";
        }

        stretch = new(handles, Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), dx, dy);
        return null;
    }

    private static bool Finite(JsonNode? node, out double value)
    {
        value = 0;
        return node is JsonValue v && v.GetValueKind() == JsonValueKind.Number
            && double.TryParse(v.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture, out value)
            && double.IsFinite(value) && Math.Abs(value) <= MaxCoordinate;
    }

    private static string? Point(JsonObject o, string xKey, string yKey, string at, out (double X, double Y) point)
    {
        point = default;
        if (!Finite(o[xKey], out var x) || !Finite(o[yKey], out var y))
        {
            return $"E-ARGS: {at}.{xKey} và {at}.{yKey} bắt buộc, hữu hạn trong ±1e9";
        }

        point = (x, y);
        return null;
    }
}
