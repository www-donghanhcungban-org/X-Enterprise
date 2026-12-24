using System.Text.Json.Nodes;

namespace Xmcp;

/// <summary>Logic thuần của các lệnh vẽ (phá block, đặt block, chép, dời, DIM): đọc tham số chặt và tính góc, số đo.</summary>
public static partial class Pure
{
    /// <summary>Trần số handle của một lần gọi; vừa trần cấu hình 64 KB của hub.</summary>
    public const int MaxHandles = 5000;

    public const int MaxExplode = 100;
    public const int MaxDimensions = 500;
    public const double MaxCoordinate = 1e9;

    public readonly record struct HandleRef(long Value, string Text);

    /// <summary>Một nhóm phần tử cùng độ dời.</summary>
    public sealed record Shift(IReadOnlyList<HandleRef> Handles, double Dx, double Dy, double Dz);

    public sealed record DimRow(
        double X1, double Y1, double X2, double Y2, double Px, double Py, double AngleDeg, double Measurement,
        string Layer, string? Style, string Text);

    public sealed record Placement(string Name, double X, double Y, double Z, double RotationDeg, double Scale, string Layer);

    /// <summary>Mã 6 byte đầu tệp DWG → hằng AcSaveAsType của AutoCAD; null nếu AutoCAD 2026 không ghi lại được đúng định dạng đó.</summary>
    public static int? SaveAsType(string format) => format switch
    {
        "AC1015" => 12, // 2000
        "AC1018" => 24, // 2004
        "AC1021" => 36, // 2007
        "AC1024" => 48, // 2010
        "AC1027" => 60, // 2013
        "AC1032" => 64, // 2018
        _ => null,
    };

    public static string? UnknownKey(JsonObject o, string where, params string[] allowed)
    {
        var unknown = o.Select(p => p.Key).FirstOrDefault(k => !allowed.Contains(k));
        return unknown is null ? null : $"E-ARGS: {where}{unknown} không phải trường hợp lệ ({string.Join(", ", allowed)})";
    }

    /// <summary>Mảng handle hex. Trùng (kể cả khác cách viết) gộp làm một; một phần tử sai là lỗi cả lệnh.</summary>
    public static string? ParseHandles(JsonNode? node, string where, int max, out List<HandleRef> handles)
    {
        handles = [];
        if (node is not JsonArray array || array.Count is 0 || array.Count > max)
        {
            return $"E-ARGS: {where} phải là mảng 1–{max} chuỗi hex";
        }

        var seen = new HashSet<long>();
        for (var i = 0; i < array.Count; i++)
        {
            var text = array[i] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
            if (!TryParseHandle(text, out var value, out var canonical))
            {
                handles = [];
                return $"E-ARGS: {where}[{i}] không phải handle hex 1–16 chữ số";
            }

            if (seen.Add(value))
            {
                handles.Add(new(value, canonical));
            }
        }

        return null;
    }

    /// <summary>
    /// Đọc <c>groups</c> ({handles, dx, dy, dz?}) của entity_move/entity_copy. Dời: mỗi handle chỉ một nhóm.
    /// Chép: một handle được chép tới nhiều chỗ, nhưng hai bản cùng độ dời (chồng khít) là lỗi.
    /// </summary>
    public static string? ParseShifts(JsonObject config, bool copy, out List<Shift> shifts)
    {
        shifts = [];
        if (UnknownKey(config, "", "groups", "dryRun") is { } unknownTop)
        {
            return unknownTop;
        }

        if (config["groups"] is not JsonArray array || array.Count is 0 || array.Count > MaxHandles)
        {
            return $"E-ARGS: groups phải là mảng 1–{MaxHandles} nhóm";
        }

        var result = new List<Shift>();
        var seen = new HashSet<(long, double, double, double)>();
        var total = 0;
        for (var i = 0; i < array.Count; i++)
        {
            var at = $"groups[{i}]";
            if (array[i] is not JsonObject o)
            {
                return $"E-ARGS: {at} phải là đối tượng";
            }

            if (UnknownKey(o, at + ".", "handles", "dx", "dy", "dz") is { } unknown)
            {
                return unknown;
            }

            if (ParseHandles(o["handles"], at + ".handles", MaxHandles, out var handles) is { } handleError)
            {
                return handleError;
            }

            var numberError = new[] { Coordinate(o, "dx", out var dx), Coordinate(o, "dy", out var dy), Coordinate(o, "dz", out var dz) }
                .FirstOrDefault(e => e is not null);
            if (numberError is not null)
            {
                return $"{numberError} ({at})";
            }

            if (dx is null || dy is null)
            {
                return $"E-ARGS: {at} cần dx và dy";
            }

            var (x, y, z) = (dx.Value, dy.Value, dz ?? 0.0);
            if (x == 0 && y == 0 && z == 0)
            {
                return $"E-ARGS: {at} có độ dời bằng 0";
            }

            total += handles.Count;
            if (total > MaxHandles)
            {
                return $"E-ARGS: tối đa {MaxHandles} phần tử mỗi lần; chia thành nhiều lần";
            }

            foreach (var h in handles)
            {
                if (!seen.Add(copy ? (h.Value, x, y, z) : (h.Value, 0, 0, 0)))
                {
                    return copy
                        ? $"E-ARGS: {at}: handle {h.Text} được chép hai lần tới cùng một chỗ"
                        : $"E-ARGS: {at}: handle {h.Text} đã nằm ở nhóm khác";
                }
            }

            result.Add(new(handles, x, y, z));
        }

        shifts = result;
        return null;
    }

    /// <summary>Đọc <c>dimensions</c>; tính sẵn góc và số đo để người duyệt thấy trước khi vẽ.</summary>
    public static string? ParseDimensions(JsonObject config, out List<DimRow> rows)
    {
        rows = [];
        if (UnknownKey(config, "", "dimensions", "dryRun") is { } unknownTop)
        {
            return unknownTop;
        }

        if (config["dimensions"] is not JsonArray array || array.Count is 0 || array.Count > MaxDimensions)
        {
            return $"E-ARGS: dimensions phải là mảng 1–{MaxDimensions} dòng";
        }

        var result = new List<DimRow>();
        for (var i = 0; i < array.Count; i++)
        {
            var at = $"dimensions[{i}]";
            if (array[i] is not JsonObject o)
            {
                return $"E-ARGS: {at} phải là đối tượng";
            }

            if (UnknownKey(o, at + ".", "x1", "y1", "x2", "y2", "px", "py", "rotationDeg", "layer", "style", "text") is { } unknown)
            {
                return unknown;
            }

            var numbers = new double[6];
            string[] keys = ["x1", "y1", "x2", "y2", "px", "py"];
            for (var k = 0; k < keys.Length; k++)
            {
                if (Coordinate(o, keys[k], out var value) is { } error)
                {
                    return $"{error} ({at})";
                }

                if (value is null)
                {
                    return $"E-ARGS: {at}.{keys[k]} bắt buộc";
                }

                numbers[k] = value.Value;
            }

            var argError = new[]
            {
                GetDouble(o, "rotationDeg", out var rotation), GetString(o, "layer", out var layer),
                GetString(o, "style", out var style), GetString(o, "text", out var text),
            }.FirstOrDefault(e => e is not null);
            if (argError is not null)
            {
                return $"{argError} ({at})";
            }

            if (rotation is < -360 or > 360)
            {
                return $"E-ARGS: {at}.rotationDeg phải trong [-360, 360]";
            }

            layer = layer?.Trim();
            if (LayerNameError(layer, at + ".layer") is { } layerError)
            {
                return layerError;
            }

            if (text is { Length: > 200 } || text?.Any(char.IsControl) == true)
            {
                return $"E-ARGS: {at}.text tối đa 200 ký tự, không ký tự điều khiển";
            }

            var (dx, dy) = (numbers[2] - numbers[0], numbers[3] - numbers[1]);
            var angle = rotation ?? ReadableAngle(dx, dy);
            var measurement = MeasureAlong(dx, dy, angle);
            if (measurement < 1e-6)
            {
                return $"E-DIM-ZERO: {at} có số đo bằng 0 (hai điểm trùng nhau hoặc vuông góc với hướng đo)";
            }

            result.Add(new(numbers[0], numbers[1], numbers[2], numbers[3], numbers[4], numbers[5], angle, measurement,
                layer!, string.IsNullOrWhiteSpace(style) ? null : style.Trim(), text ?? ""));
        }

        rows = result;
        return null;
    }

    /// <summary>Góc đoạn thẳng theo độ, quy về (-90, 90] để chữ DIM không bị ngược.</summary>
    public static double ReadableAngle(double dx, double dy)
    {
        var angle = Math.Atan2(dy, dx) * 180.0 / Math.PI;
        if (angle > 90) { angle -= 180; }
        if (angle <= -90) { angle += 180; }
        return angle;
    }

    /// <summary>Độ dài hình chiếu của (dx, dy) lên hướng <paramref name="angleDeg"/>.</summary>
    public static double MeasureAlong(double dx, double dy, double angleDeg)
    {
        var a = angleDeg * Math.PI / 180.0;
        return Math.Abs((dx * Math.Cos(a)) + (dy * Math.Sin(a)));
    }

    public static string? ParsePlacement(JsonObject config, out Placement? placement)
    {
        placement = null;
        if (UnknownKey(config, "", "name", "x", "y", "z", "rotationDeg", "scale", "layer", "dryRun") is { } unknown)
        {
            return unknown;
        }

        var error = new[]
        {
            GetString(config, "name", out var name), Coordinate(config, "x", out var x), Coordinate(config, "y", out var y),
            Coordinate(config, "z", out var z), GetDouble(config, "rotationDeg", out var rotation), GetDouble(config, "scale", out var scale),
            GetString(config, "layer", out var layer),
        }.FirstOrDefault(e => e is not null);
        if (error is not null)
        {
            return error;
        }

        name = name?.Trim() ?? "";
        if (name.Length is 0 or > 255 || name.StartsWith('*') || name.Contains('|'))
        {
            return "E-BLOCK-NAME: name bắt buộc, tối đa 255 ký tự, không phải block ẩn danh/layout ('*') hay block của xref ('|')";
        }

        if (x is null || y is null)
        {
            return "E-ARGS: x và y (toạ độ điểm chèn) bắt buộc";
        }

        if (rotation is < -360 or > 360)
        {
            return "E-ARGS: rotationDeg phải trong [-360, 360]";
        }

        if (scale is <= 0 or > 1000)
        {
            return "E-ARGS: scale phải trong (0, 1000]";
        }

        layer = layer?.Trim();
        if (LayerNameError(layer, "layer") is { } layerError)
        {
            return layerError;
        }

        placement = new(name, x.Value, y.Value, z ?? 0.0, rotation ?? 0.0, scale ?? 1.0, layer!);
        return null;
    }

    private static string? LayerNameError(string? layer, string where) =>
        layer is null or { Length: 0 or > 255 } || layer.Contains('|')
            ? $"E-LAYER-NAME: {where} bắt buộc, tối đa 255 ký tự, không chứa '|'"
            : null;

    private static string? Coordinate(JsonObject o, string key, out double? value) =>
        GetDouble(o, key, out value) ?? (value is { } v && Math.Abs(v) > MaxCoordinate ? $"E-ARGS: {key} vượt giới hạn ±1e9" : null);
}
