using System.Text.Json.Nodes;

namespace Xmcp;

/// <summary>Đọc tham số của đợt lệnh thứ hai: offset, sửa chữ/DIM, thuộc tính hiển thị, hatch, tạo block, tệp, zoom, plot.</summary>
public static partial class Pure
{
    public const int MaxTextEdits = 1000;

    public sealed record TextEdit(HandleRef Handle, string Text);

    public sealed record Offset(IReadOnlyList<HandleRef> Handles, double Distance);

    public sealed record Appearance(IReadOnlyList<HandleRef> Handles, int? ColorIndex, string? Linetype, double? LinetypeScale);

    public sealed record HatchPlan(IReadOnlyList<HandleRef> Boundaries, string Layer, string Pattern, double Scale, double AngleDeg);

    public sealed record BlockPlan(string Name, IReadOnlyList<HandleRef> Handles, double X, double Y);

    public readonly record struct Window(double MinX, double MinY, double MaxX, double MaxY);

    public sealed record PlotPlan(string Path, Window Window, string Media, string? Style);

    public static string? ParseTextEdits(JsonObject config, out List<TextEdit> edits)
    {
        edits = [];
        if (UnknownKey(config, "", "edits", "dryRun") is { } unknownTop)
        {
            return unknownTop;
        }

        if (config["edits"] is not JsonArray array || array.Count is 0 || array.Count > MaxTextEdits)
        {
            return $"E-ARGS: edits phải là mảng 1–{MaxTextEdits} dòng";
        }

        var result = new List<TextEdit>();
        var seen = new HashSet<long>();
        for (var i = 0; i < array.Count; i++)
        {
            var at = $"edits[{i}]";
            if (array[i] is not JsonObject o)
            {
                return $"E-ARGS: {at} phải là đối tượng";
            }

            if (UnknownKey(o, at + ".", "handle", "text") is { } unknown)
            {
                return unknown;
            }

            if (ParseHandles(new JsonArray(o["handle"]?.DeepClone()), at + ".handle", 1, out var handles) is { } handleError)
            {
                return handleError;
            }

            if (GetString(o, "text", out var text) is { } textError)
            {
                return $"{textError} ({at})";
            }

            if (text is null || text.Length > 2000 || text.Any(char.IsControl))
            {
                return $"E-ARGS: {at}.text bắt buộc (chuỗi rỗng để bỏ ghi đè DIM), tối đa 2000 ký tự, không ký tự điều khiển";
            }

            if (!seen.Add(handles[0].Value))
            {
                return $"E-ARGS: {at}: handle {handles[0].Text} được sửa hai lần";
            }

            result.Add(new(handles[0], text));
        }

        edits = result;
        return null;
    }

    public static string? ParseOffset(JsonObject config, out Offset? offset)
    {
        offset = null;
        if (UnknownKey(config, "", "handles", "distance", "dryRun") is { } unknown)
        {
            return unknown;
        }

        if (ParseHandles(config["handles"], "handles", MaxHandles, out var handles) is { } handleError)
        {
            return handleError;
        }

        if (!Finite(config["distance"], out var distance) || distance == 0)
        {
            return "E-ARGS: distance bắt buộc, khác 0; đổi dấu để sang phía kia";
        }

        offset = new(handles, distance);
        return null;
    }

    public static string? ParseAppearance(JsonObject config, out Appearance? appearance)
    {
        appearance = null;
        if (UnknownKey(config, "", "handles", "colorIndex", "linetype", "linetypeScale", "dryRun") is { } unknown)
        {
            return unknown;
        }

        if (ParseHandles(config["handles"], "handles", MaxHandles, out var handles) is { } handleError)
        {
            return handleError;
        }

        var error = new[] { GetInt(config, "colorIndex", out var color), GetString(config, "linetype", out var linetype), GetDouble(config, "linetypeScale", out var scale) }
            .FirstOrDefault(e => e is not null);
        if (error is not null)
        {
            return error;
        }

        if (color is < 0 or > 256)
        {
            return "E-ARGS: colorIndex phải trong 0–256 (0 = ByBlock, 256 = ByLayer)";
        }

        if (scale is <= 0 or > 1e6)
        {
            return "E-ARGS: linetypeScale phải trong (0, 1e6]";
        }

        linetype = string.IsNullOrWhiteSpace(linetype) ? null : linetype.Trim();
        if (color is null && linetype is null && scale is null)
        {
            return "E-ARGS: cần ít nhất một trong colorIndex, linetype, linetypeScale";
        }

        appearance = new(handles, color, linetype, scale);
        return null;
    }

    public static string? ParseHatch(JsonObject config, out HatchPlan? hatch)
    {
        hatch = null;
        if (UnknownKey(config, "", "boundaries", "layer", "pattern", "scale", "angleDeg", "dryRun") is { } unknown)
        {
            return unknown;
        }

        if (ParseHandles(config["boundaries"], "boundaries", MaxExplode, out var handles) is { } handleError)
        {
            return handleError;
        }

        var error = new[]
        {
            GetString(config, "layer", out var layer), GetString(config, "pattern", out var pattern),
            GetDouble(config, "scale", out var scale), GetDouble(config, "angleDeg", out var angle),
        }.FirstOrDefault(e => e is not null);
        if (error is not null)
        {
            return error;
        }

        layer = layer?.Trim();
        if (LayerNameError(layer, "layer") is { } layerError)
        {
            return layerError;
        }

        pattern = string.IsNullOrWhiteSpace(pattern) ? "SOLID" : pattern.Trim().ToUpperInvariant();
        if (pattern.Length > 31 || !pattern.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'))
        {
            return "E-ARGS: pattern là tên mẫu hatch (SOLID, ANSI31…)";
        }

        if (scale is <= 0 or > 1e6 || angle is < -360 or > 360)
        {
            return "E-ARGS: scale phải trong (0, 1e6], angleDeg trong [-360, 360]";
        }

        hatch = new(handles, layer!, pattern, scale ?? 1.0, angle ?? 0.0);
        return null;
    }

    public static string? ParseBlockDefine(JsonObject config, out BlockPlan? plan)
    {
        plan = null;
        if (UnknownKey(config, "", "name", "handles", "x", "y", "dryRun") is { } unknown)
        {
            return unknown;
        }

        if (GetString(config, "name", out var name) is { } nameError)
        {
            return nameError;
        }

        name = name?.Trim() ?? "";
        if (name.Length is 0 or > 255 || name.IndexOfAny(['*', '|', '<', '>', '/', '\\', '"', ':', ';', '?', ',', '=', '`']) >= 0)
        {
            return "E-BLOCK-NAME: name bắt buộc, tối đa 255 ký tự, không chứa ký tự AutoCAD cấm";
        }

        if (KhoNameError(name) is { } khoError)
        {
            return khoError;
        }

        if (IsMep(name))
        {
            return $"E-FLAT-BLOCK: \"{name}\" là tên block MEP; block MEP lấy từ kho (block_insert) hoặc nhập từ DWG (block_import)";
        }

        if (ParseHandles(config["handles"], "handles", MaxHandles, out var handles) is { } handleError)
        {
            return handleError;
        }

        if (!Finite(config["x"], out var x) || !Finite(config["y"], out var y))
        {
            return "E-ARGS: x và y (điểm gốc của block) bắt buộc";
        }

        plan = new(name, handles, x, y);
        return null;
    }

    /// <summary>
    /// Đường dẫn đầy đủ trên ổ đĩa, đúng đuôi. UNC và đường thiết bị bị từ chối vì AutoCAD sẽ tự gửi danh tính Windows ra mạng;
    /// việc đường dẫn có chạm kho x-workspaces hay không do hub kiểm (<c>cad_write.check_path</c>).
    /// </summary>
    /// <summary>Trạng thái chỉ đọc thật của bản vẽ sau drawing_open. Tab đang mở giữ nguyên chế độ của nó, readOnly không đổi được.</summary>
    /// <param name="openedReadOnly">Tab đang mở có ở chế độ chỉ đọc không; null = chưa mở.</param>
    public static string OpenNote(bool readOnly, bool? openedReadOnly) => (openedReadOnly ?? readOnly, readOnly) switch
    {
        (true, _) => " (chỉ đọc)",
        (false, true) => " (tab đang mở để ghi, không đổi sang chỉ đọc)",
        _ => "",
    };

    /// <summary>Thuộc tính mà định nghĩa trong kho có nhưng định nghĩa sẵn trong bản vẽ thiếu.</summary>
    public static List<string> MissingTags(IEnumerable<string> drawing, IEnumerable<string> library) =>
        library.Except(drawing, StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).ToList();

    public static string? LocalPath(JsonObject config, string extension, out string path)
    {
        var error = GetString(config, "path", out var raw);
        path = raw?.Trim() ?? "";
        if (error is not null)
        {
            return error;
        }

        return path.Length < 4 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] is not ('\\' or '/')
            || path.IndexOf(':', 2) >= 0 || !path.EndsWith(extension, StringComparison.OrdinalIgnoreCase)
            ? $"E-ARGS: path phải là đường dẫn đầy đủ tới tệp {extension} trên ổ đĩa (C:\\...), không nhận UNC"
            : null;
    }

    public static string? ParseWindow(JsonNode? node, out Window window)
    {
        window = default;
        if (node is not JsonObject o)
        {
            return "E-ARGS: window {x1, y1, x2, y2} bắt buộc";
        }

        if (UnknownKey(o, "window.", "x1", "y1", "x2", "y2") is { } unknown)
        {
            return unknown;
        }

        if (Point(o, "x1", "y1", "window", out var a) is { } first) { return first; }
        if (Point(o, "x2", "y2", "window", out var b) is { } second) { return second; }
        if (a.X == b.X || a.Y == b.Y)
        {
            return "E-ARGS: window phải có bề rộng và bề cao khác 0";
        }

        window = new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
        return null;
    }

    /// <summary>
    /// Khung bao của bốn góc vùng in sau khi đổi sang toạ độ khung nhìn (cửa sổ plot của AutoCAD dùng hệ này, không dùng hệ mô hình).
    /// Null khi vùng suy biến: khung nhìn nằm ngang mặt phẳng vẽ hoặc phép đổi không ra số hữu hạn.
    /// </summary>
    public static Window? PlotArea(Window w, Func<double, double, (double X, double Y)> toView)
    {
        (double X, double Y)[] c = [toView(w.MinX, w.MinY), toView(w.MaxX, w.MinY), toView(w.MaxX, w.MaxY), toView(w.MinX, w.MaxY)];
        if (!c.All(p => double.IsFinite(p.X) && double.IsFinite(p.Y)))
        {
            return null;
        }

        var area = new Window(c.Min(p => p.X), c.Min(p => p.Y), c.Max(p => p.X), c.Max(p => p.Y));
        return area.MaxX - area.MinX < 1e-9 || area.MaxY - area.MinY < 1e-9 ? null : area;
    }

    /// <summary>
    /// Tên block con đã có trong bản vẽ đích: nhập kiểu Ignore sẽ lặng lẽ dùng định nghĩa ở đích thay cho của tệp nguồn.
    /// Block ẩn danh ('*') bỏ qua vì AutoCAD tự đặt tên mới.
    /// </summary>
    public static List<string> NestedClashes(IEnumerable<string> nested, Func<string, bool> inDrawing) =>
        nested.Where(n => !n.StartsWith('*') && inDrawing(n)).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Mã kho MEP chỉ được định nghĩa từ KHO-BLOCK-MEP.dwg: có sẵn tên này là block_insert dùng luôn. AutoCAD so tên không phân biệt hoa thường.</summary>
    private static string? KhoNameError(string name) =>
        IsKhoBlockName(name.ToUpperInvariant())
            ? $"E-BLOCK-KHO: \"{name}\" là mã của kho MEP; chỉ block_insert được đưa định nghĩa này vào bản vẽ"
            : null;

    public static string? ParsePlot(JsonObject config, out PlotPlan? plot)
    {
        plot = null;
        if (UnknownKey(config, "", "path", "window", "media", "style", "dryRun") is { } unknown)
        {
            return unknown;
        }

        if (LocalPath(config, ".pdf", out var path) is { } pathError)
        {
            return pathError;
        }

        if (ParseWindow(config["window"], out var window) is { } windowError)
        {
            return windowError;
        }

        var error = new[] { GetString(config, "media", out var media), GetString(config, "style", out var style) }.FirstOrDefault(e => e is not null);
        if (error is not null)
        {
            return error;
        }

        media = string.IsNullOrWhiteSpace(media) ? "A3" : media.Trim().ToUpperInvariant();
        if (media is not ("A0" or "A1" or "A2" or "A3" or "A4"))
        {
            return "E-ARGS: media phải là A0, A1, A2, A3 hoặc A4";
        }

        style = string.IsNullOrWhiteSpace(style) ? null : style.Trim();
        if (style is not null && (style.IndexOfAny(['\\', '/', ':']) >= 0 || !style.EndsWith(".ctb", StringComparison.OrdinalIgnoreCase)))
        {
            return "E-ARGS: style là tên tệp .ctb (ví dụ monochrome.ctb)";
        }

        plot = new(path, window, media, style);
        return null;
    }
}
