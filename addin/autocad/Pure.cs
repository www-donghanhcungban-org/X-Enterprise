using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Xmcp;

/// <summary>
/// Logic thuần (KHÔNG tham chiếu AutoCAD) của đường ghi, để kiểm thử không cần AutoCAD: vân tay cấu hình, bản tóm kế hoạch,
/// phân tích handle, sửa chữ MText không đụng mã định dạng, đọc tham số chặt chẽ.
/// </summary>
public static partial class Pure
{
    public readonly record struct DrawingItem(long Layout, long Handle, string Type);

    // Chụp hẳn trước khi xoá vì read() có thể trả về iterator đọc trực tiếp bản vẽ.
    // Caller chỉ được commit giao dịch nếu kết quả là true.
    public static bool GuardPurge(Func<IEnumerable<DrawingItem>> read, Action erase)
    {
        var before = new HashSet<DrawingItem>();
        foreach (var item in read())
        {
            if (!before.Add(item)) return false;
        }
        if (before.Count == 0) return false;

        erase();
        foreach (var item in read())
        {
            if (!before.Remove(item)) return false;
        }
        return before.Count == 0;
    }

    private static readonly Regex MepPattern = new(@"(?:^|[^A-Z0-9])(?:MEP|HVAC|PCCC|FIRE|FP|ELV|ELEC|PLUMBING|DUCT|PIPE|SPRINKLER|SEAD|TEAD|FAD|RAD|SAD|EAD|CHWS|CHWR|FCU|AHU|CẤP NƯỚC|THOÁT NƯỚC|ĐIỆN)(?:$|[^A-Z0-9])|^(?:[0-9]+F[_-])?(?:VHT[_-])?(?:[MEP][_-]|(?:OG|NN|OD)[_-](?:PK|ONG)[_-])", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    public static bool IsMep(string value) => MepPattern.IsMatch(value.Trim().ToUpperInvariant().Split(" - ")[0]);

    /// <summary>Sắp khoá để cùng nội dung luôn cho cùng chuỗi, bất kể thứ tự client gửi.</summary>
    public static JsonNode? Canonical(JsonNode? node) => node switch
    {
        JsonObject o => new JsonObject(o.OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => new KeyValuePair<string, JsonNode?>(p.Key, Canonical(p.Value)))),
        JsonArray a => new JsonArray(a.Select(Canonical).ToArray()),
        null => null,
        _ => node.DeepClone(),
    };

    /// <summary>Vân tay của yêu cầu: lệnh + tài liệu + cấu hình (bỏ dryRun), độc lập thứ tự khoá.</summary>
    public static string Fingerprint(string command, JsonObject config, string document)
    {
        var copy = (JsonObject)Canonical(config)!;
        copy.Remove("dryRun");
        return Sha256(command + "\n" + document + "\n" + copy.ToJsonString());
    }

    /// <summary>Đọc thân yêu cầu thành đối tượng JSON; khoá trùng (ở mọi cấp) là lỗi JsonException, không để lọt tới lúc truy cập.</summary>
    public static JsonObject? ParseObject(string json) =>
        JsonNode.Parse(json, documentOptions: new System.Text.Json.JsonDocumentOptions { AllowDuplicateProperties = false }) as JsonObject;

    public static string Sha256(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    /// <summary>Bản tóm kế hoạch: cùng danh sách dòng (cùng thứ tự) thì cùng bản tóm.</summary>
    public static string PlanDigest(IEnumerable<string> lines) => Sha256(string.Join('\n', lines));

    /// <summary>Handle hợp lệ: 1–16 chữ số hex, không tiền tố, dương và vừa Int64. Trả dạng chuẩn (chữ hoa, bỏ số 0 đầu).</summary>
    public static bool TryParseHandle(string? text, out long value, out string canonical)
    {
        value = 0;
        canonical = "";
        var t = text?.Trim() ?? "";
        if (t.Length is 0 or > 16 || !t.All(Uri.IsHexDigit)
            || !long.TryParse(t, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value) || value <= 0)
        {
            return false;
        }

        canonical = value.ToString("X", CultureInfo.InvariantCulture);
        return true;
    }

    /// <summary>
    /// Thay chuỗi trong nội dung MText CHỈ ở các đoạn chữ thuần: mã định dạng (\P, \A1;, \H2.5x;, \f…;, nhóm { }) giữ nguyên.
    /// Chuỗi tìm không bao giờ khớp xuyên qua mã.
    /// </summary>
    public static string ReplaceInMText(string contents, string find, string replace, out int count)
    {
        var output = new StringBuilder();
        var segment = new StringBuilder();
        var total = 0;

        void Flush()
        {
            if (segment.Length == 0)
            {
                return;
            }

            var text = segment.ToString();
            var hits = Occurrences(text, find);
            if (hits > 0)
            {
                total += hits;
                text = text.Replace(find, replace, StringComparison.Ordinal);
            }

            output.Append(text);
            segment.Clear();
        }

        var i = 0;
        while (i < contents.Length)
        {
            var ch = contents[i];
            if (ch is '{' or '}')
            {
                Flush();
                output.Append(ch);
                i++;
            }
            else if (ch == '\\' && i + 1 < contents.Length)
            {
                Flush();
                var next = contents[i + 1];
                // `\p` thường là thụt lề và tab (`\pi-3,l3,t3;`); `\P` hoa là xuống dòng, không có dấu `;`.
                if ("AaCcFfHhpQqTtWwSs".Contains(next))
                {
                    var semi = contents.IndexOf(';', i + 2);
                    var stop = semi < 0 ? contents.Length : semi + 1;
                    output.Append(contents, i, stop - i);
                    i = stop;
                }
                else if (next is 'U' or 'M' && i + 2 < contents.Length && contents[i + 2] == '+')
                {
                    var stop = Math.Min(contents.Length, i + (next == 'U' ? 7 : 8)); // \U+2205, \M+1826F: mã ký tự
                    output.Append(contents, i, stop - i);
                    i = stop;
                }
                else
                {
                    output.Append(ch).Append(next); // \P \L \O \~ \\ \{ \} …
                    i += 2;
                }
            }
            else
            {
                segment.Append(ch);
                i++;
            }
        }

        Flush();
        count = total;
        return output.ToString();
    }

    public static bool HasFormatChars(string text) => text.IndexOfAny(['\\', '{', '}']) >= 0;

    private static int Occurrences(string text, string find)
    {
        var n = 0;
        for (var at = text.IndexOf(find, StringComparison.Ordinal); at >= 0;
             at = text.IndexOf(find, at + find.Length, StringComparison.Ordinal))
        {
            n++;
        }

        return n;
    }

    /// <summary>Đọc thân <c>/query</c> ({query, params?, documentId?}). Trả null khi hợp lệ.</summary>
    public static string? ParseQueryRequest(JsonObject? input, out string name, out JsonObject? args, out string? documentId)
    {
        name = "";
        args = null;
        documentId = null;
        if (input?["query"] is not JsonValue q || !q.TryGetValue<string>(out var query) || string.IsNullOrWhiteSpace(query))
        {
            return "Thân phải là JSON có trường query";
        }

        name = query;
        if (ParseTarget(input, "params", out args, out documentId) is { } error)
        {
            return error;
        }

        // Bộ lọc của các truy vấn: sai kiểu mà bỏ qua thì kết quả trông đúng nhưng không lọc/không phân trang như đã yêu cầu.
        // `patterns` do layer_standard_check tự kiểm.
        return args is null
            ? null
            : GetInt(args, "limit", out _) ?? GetInt(args, "offset", out _)
                ?? GetString(args, "nameContains", out _) ?? GetString(args, "groupByAttribute", out _)
                ?? GetBool(args, "excludeAnonymous", out _);
    }

    /// <summary>
    /// Phần chung của <c>/query</c> và <c>/execute</c>: đối tượng tham số (<paramref name="key"/>) và <c>documentId</c>. Vắng hoặc null
    /// thì bỏ qua; có mà sai kiểu là lỗi, không âm thầm chạy trên bản vẽ đang mở. Trả null khi hợp lệ.
    /// </summary>
    public static string? ParseTarget(JsonObject input, string key, out JsonObject? body, out string? documentId)
    {
        body = null;
        if (GetString(input, "documentId", out documentId) is { } error)
        {
            return error;
        }

        if (documentId is not null && string.IsNullOrWhiteSpace(documentId))
        {
            return "E-ARGS: documentId trống; bỏ hẳn nếu muốn dùng bản vẽ đang mở";
        }

        if (input[key] is { } node)
        {
            body = node as JsonObject;
            if (body is null)
            {
                return $"E-ARGS: {key} phải là đối tượng JSON";
            }
        }

        return null;
    }

    // ---- đọc tham số CHẶT: khoá có mặt mà sai kiểu là lỗi, không âm thầm đổi thành mặc định ----

    public static string? GetInt(JsonObject config, string key, out int? value)
    {
        value = null;
        if (!config.TryGetPropertyValue(key, out var node) || node is null)
        {
            return null;
        }

        if (node is JsonValue v && v.TryGetValue<int>(out var n))
        {
            value = n;
            return null;
        }

        return $"E-ARGS: {key} phải là số nguyên";
    }

    /// <summary>Một dòng của <c>entity_layer_assign</c>: phần tử (handle) sang layer đích; màu chỉ dùng khi phải tạo layer đích.</summary>
    public sealed record Assignment(long Handle, string HandleText, string Layer, int? ColorIndex);

    public const int MaxAssignments = 500;

    /// <summary>
    /// Đọc mảng <c>assignments</c> ({handle, layer, colorIndex?}). Một handle chỉ về MỘT layer: dòng lặp giống hệt (kể cả khác cách viết
    /// handle hoặc hoa/thường của tên layer) bị bỏ kèm ghi chú; cùng handle mà khác layer là lỗi. Cùng layer đích mà khác colorIndex
    /// cũng là lỗi (không đoán màu nào thắng). Sai kiểu/ngoài khoảng là lỗi cả lệnh. Trả null khi hợp lệ.
    /// </summary>
    public static string? ParseAssignments(JsonNode? node, out List<Assignment> rows, out List<string> notes)
    {
        rows = [];
        notes = [];
        if (node is not JsonArray array || array.Count is 0 || array.Count > MaxAssignments)
        {
            return $"E-ARGS: assignments phải là mảng 1–{MaxAssignments} dòng";
        }

        var byHandle = new Dictionary<long, (int Index, Assignment Row)>();
        var colors = new Dictionary<string, (int Index, int? Color)>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < array.Count; i++)
        {
            var at = $"assignments[{i}]";
            if (array[i] is not JsonObject o)
            {
                return $"E-ARGS: {at} phải là đối tượng";
            }

            var unknown = o.Select(p => p.Key).FirstOrDefault(k => k is not ("handle" or "layer" or "colorIndex"));
            if (unknown is not null)
            {
                return $"E-ARGS: {at}.{unknown} không phải trường hợp lệ (handle, layer, colorIndex)";
            }

            var error = new[]
            {
                GetString(o, "handle", out var handleText), GetString(o, "layer", out var rawLayer), GetInt(o, "colorIndex", out var color),
            }.FirstOrDefault(e => e is not null);
            if (error is not null)
            {
                return $"{error} ({at})";
            }

            if (!TryParseHandle(handleText, out var handle, out var canonical))
            {
                return $"E-ARGS: {at}.handle không phải handle hex 1–16 chữ số";
            }

            var layer = rawLayer?.Trim() ?? "";
            if (layer.Length is 0 or > 255 || layer.Contains('|'))
            {
                return $"E-LAYER-NAME: {at}.layer bắt buộc, tối đa 255 ký tự, không chứa '|'";
            }

            if (color is < 1 or > 255)
            {
                return $"E-LAYER-COLOR: {at}.colorIndex phải từ 1 đến 255";
            }

            if (colors.TryGetValue(layer, out var seenColor))
            {
                if (seenColor.Color != color && seenColor.Color is not null && color is not null)
                {
                    rows = [];
                    return $"E-LAYER-CONFLICT: layer đích \"{layer}\" có hai colorIndex khác nhau (assignments[{seenColor.Index}] và {at})";
                }

                if (seenColor.Color is null && color is not null)
                {
                    colors[layer] = (seenColor.Index, color);
                }
            }
            else
            {
                colors[layer] = (i, color);
            }

            var row = new Assignment(handle, canonical, layer, color);
            if (byHandle.TryGetValue(handle, out var first))
            {
                if (!string.Equals(first.Row.Layer, layer, StringComparison.OrdinalIgnoreCase))
                {
                    rows = [];
                    return $"E-ASSIGN-CONFLICT: handle {canonical} được gán hai layer khác nhau (assignments[{first.Index}] và {at})";
                }

                notes.Add($"{at}: handle {canonical} lặp assignments[{first.Index}], bỏ bản lặp");
                continue;
            }

            byHandle[handle] = (i, row);
            rows.Add(row);
        }

        // Màu hợp nhất theo layer đích (dòng nào có màu thì dùng, vì đã kiểm không xung đột).
        rows = rows.Select(r => r with { ColorIndex = colors[r.Layer].Color }).ToList();
        return null;
    }

    /// <summary>Loại đối tượng <c>drawing_purge</c> được phép dọn (mỗi loại phải bật tường minh).</summary>
    public static readonly string[] PurgeKinds = ["layers", "blocks", "linetypes", "textStyles", "dimStyles"];

    public const int MaxKeepPatterns = 50;

    /// <summary>
    /// Đọc cấu hình <c>drawing_purge</c>: các cờ loại (mặc định tắt hết, phải bật ít nhất một) và <c>keepLayerNameContains</c>
    /// (layer có tên chứa chuỗi này, không phân biệt hoa thường, luôn được giữ). Khoá lạ là lỗi (gõ nhầm tên cờ thì không âm thầm bỏ qua).
    /// </summary>
    public static string? ParsePurge(JsonObject config, out HashSet<string> kinds, out List<string> keep)
    {
        kinds = new(StringComparer.Ordinal);
        keep = [];
        var allowed = PurgeKinds.Concat(["keepLayerNameContains", "dryRun"]).ToHashSet();
        var unknown = config.Select(p => p.Key).FirstOrDefault(k => !allowed.Contains(k));
        if (unknown is not null)
        {
            return $"E-ARGS: {unknown} không phải trường hợp lệ ({string.Join(", ", PurgeKinds)}, keepLayerNameContains)";
        }

        foreach (var kind in PurgeKinds)
        {
            if (GetBool(config, kind, out var flag) is { } error)
            {
                return error;
            }

            if (flag == true)
            {
                kinds.Add(kind);
            }
        }

        if (kinds.Count == 0)
        {
            return $"E-PURGE-NONE: bật ít nhất một loại cần dọn ({string.Join(", ", PurgeKinds)}); mặc định không dọn gì";
        }

        if (config.TryGetPropertyValue("keepLayerNameContains", out var node) && node is not null)
        {
            if (node is not JsonArray array || array.Count > MaxKeepPatterns
                || array.Any(p => p is not JsonValue v || !v.TryGetValue<string>(out var s) || string.IsNullOrWhiteSpace(s) || s.Length > 255))
            {
                return $"E-ARGS: keepLayerNameContains phải là mảng tối đa {MaxKeepPatterns} chuỗi không rỗng";
            }

            keep = array.Select(p => p!.GetValue<string>().Trim()).ToList();
        }

        return null;
    }

    /// <summary>Layer có được giữ không: layer hệ thống, layer xref (có '|') hoặc tên chứa một chuỗi trong danh sách giữ.</summary>
    public static bool KeepLayer(string name, IReadOnlyList<string> keep) =>
        IsSystemLayer(name) || name.Contains('|') || keep.Any(k => name.Contains(k, StringComparison.OrdinalIgnoreCase));

    /// <summary>Một sửa thuộc tính: tham chiếu block (handle) + thẻ (tag) → giá trị mới.</summary>
    public sealed record AttrEdit(long Handle, string HandleText, string Tag, string Value);

    public const int MaxAttrEdits = 500;
    public const int MaxAttrValueLength = 2000;

    /// <summary>
    /// Đọc mảng <c>edits</c> ({handle, tag, value}). Tag so không phân biệt hoa thường như AutoCAD, không khoảng trắng; value ≤ 2000 ký tự,
    /// không ký tự điều khiển (xuống dòng làm hỏng thuộc tính một dòng). Cùng (handle, tag) lặp: giống hệt thì bỏ bản lặp, khác giá trị là lỗi.
    /// </summary>
    public static string? ParseAttrEdits(JsonNode? node, out List<AttrEdit> edits, out List<string> notes)
    {
        edits = [];
        notes = [];
        if (node is not JsonArray array || array.Count is 0 || array.Count > MaxAttrEdits)
        {
            return $"E-ARGS: edits phải là mảng 1–{MaxAttrEdits} dòng";
        }

        var seen = new Dictionary<(long, string), (int Index, AttrEdit Edit)>();
        for (var i = 0; i < array.Count; i++)
        {
            var at = $"edits[{i}]";
            if (array[i] is not JsonObject o)
            {
                return $"E-ARGS: {at} phải là đối tượng";
            }

            var unknown = o.Select(p => p.Key).FirstOrDefault(k => k is not ("handle" or "tag" or "value"));
            if (unknown is not null)
            {
                return $"E-ARGS: {at}.{unknown} không phải trường hợp lệ (handle, tag, value)";
            }

            var error = new[] { GetString(o, "handle", out var handleText), GetString(o, "tag", out var rawTag), GetString(o, "value", out var value) }
                .FirstOrDefault(e => e is not null);
            if (error is not null)
            {
                return $"{error} ({at})";
            }

            if (!TryParseHandle(handleText, out var handle, out var canonical))
            {
                return $"E-ARGS: {at}.handle không phải handle hex 1–16 chữ số";
            }

            var tag = rawTag?.Trim() ?? "";
            if (tag.Length is 0 or > 255 || tag.Any(char.IsWhiteSpace))
            {
                return $"E-ATTR-TAG: {at}.tag bắt buộc, tối đa 255 ký tự, không khoảng trắng";
            }

            if (value is null || value.Length > MaxAttrValueLength || value.Any(char.IsControl))
            {
                return $"E-ATTR-VALUE: {at}.value bắt buộc (được rỗng), tối đa {MaxAttrValueLength} ký tự, không ký tự điều khiển";
            }

            var edit = new AttrEdit(handle, canonical, tag, value);
            var key = (handle, tag.ToUpperInvariant());
            if (seen.TryGetValue(key, out var first))
            {
                if (!string.Equals(first.Edit.Value, value, StringComparison.Ordinal))
                {
                    edits = [];
                    return $"E-ATTR-CONFLICT: {canonical}/{tag} có hai giá trị khác nhau (edits[{first.Index}] và {at})";
                }

                notes.Add($"{at}: {canonical}/{tag} lặp edits[{first.Index}], bỏ bản lặp");
                continue;
            }

            seen[key] = (i, edit);
            edits.Add(edit);
        }

        return null;
    }

    /// <summary>Quy tắc của <c>layer_translate</c>: layer nguồn (tên chính xác, hoặc tiền tố + '*' ở cuối) → layer đích.</summary>
    public sealed record MapRule(string Source, string Target, int? ColorIndex)
    {
        public bool IsPrefix => Source.EndsWith('*');

        public bool Matches(string layer) =>
            IsPrefix ? layer.StartsWith(Source[..^1], StringComparison.OrdinalIgnoreCase)
                     : string.Equals(layer, Source, StringComparison.OrdinalIgnoreCase);
    }

    public const int MaxMapRules = 200;

    /// <summary>Layer hệ thống: "0" và Defpoints (không hoa thường). Không làm nguồn của layer_translate.</summary>
    public static bool IsSystemLayer(string name) =>
        name.Equals("0", StringComparison.OrdinalIgnoreCase) || name.Equals("Defpoints", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Đọc mảng <c>map</c> ({source, target, colorIndex?}). Source: tên chính xác hoặc tiền tố kết thúc bằng một '*' (không '*' ở giữa,
    /// không chỉ riêng '*'). Target: tên layer thường (không '|', không '*'). Cùng source hai đích khác nhau là lỗi; giống hệt thì bỏ bản lặp.
    /// Layer "0" và Defpoints không bao giờ là nguồn. Trả null khi hợp lệ.
    /// </summary>
    public static string? ParseLayerMap(JsonNode? node, out List<MapRule> rules)
    {
        rules = [];
        if (node is not JsonArray array || array.Count is 0 || array.Count > MaxMapRules)
        {
            return $"E-ARGS: map phải là mảng 1–{MaxMapRules} dòng";
        }

        var seen = new Dictionary<string, (int Index, MapRule Rule)>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < array.Count; i++)
        {
            var at = $"map[{i}]";
            if (array[i] is not JsonObject o)
            {
                return $"E-ARGS: {at} phải là đối tượng";
            }

            var unknown = o.Select(p => p.Key).FirstOrDefault(k => k is not ("source" or "target" or "colorIndex"));
            if (unknown is not null)
            {
                return $"E-ARGS: {at}.{unknown} không phải trường hợp lệ (source, target, colorIndex)";
            }

            var error = new[] { GetString(o, "source", out var rawSource), GetString(o, "target", out var rawTarget), GetInt(o, "colorIndex", out var color) }
                .FirstOrDefault(e => e is not null);
            if (error is not null)
            {
                return $"{error} ({at})";
            }

            var source = rawSource?.Trim() ?? "";
            var target = rawTarget?.Trim() ?? "";
            var stars = source.Count(c => c == '*');
            if (source.Length is 0 or > 255 || source.Contains('|') || stars > 1 || (stars == 1 && !source.EndsWith('*')) || source == "*")
            {
                return $"E-MAP-SOURCE: {at}.source là tên chính xác hoặc tiền tố có đúng một '*' ở cuối (không chỉ '*', không '|')";
            }

            if (IsSystemLayer(source))
            {
                return $"E-MAP-SOURCE: {at}: layer \"{source}\" là layer hệ thống, không dùng làm nguồn";
            }

            if (target.Length is 0 or > 255 || target.Contains('|') || target.Contains('*'))
            {
                return $"E-LAYER-NAME: {at}.target bắt buộc, tối đa 255 ký tự, không chứa '|' hay '*'";
            }

            if (color is < 1 or > 255)
            {
                return $"E-LAYER-COLOR: {at}.colorIndex phải từ 1 đến 255";
            }

            var rule = new MapRule(source, target, color);
            if (seen.TryGetValue(source, out var first))
            {
                if (!string.Equals(first.Rule.Target, target, StringComparison.OrdinalIgnoreCase) || first.Rule.ColorIndex != color)
                {
                    rules = [];
                    return $"E-MAP-CONFLICT: nguồn \"{source}\" có hai dòng khác nhau (map[{first.Index}] và {at})";
                }

                continue;
            }

            seen[source] = (i, rule);
            rules.Add(rule);
        }

        return null;
    }

    /// <summary>
    /// Đích của một layer theo bảng quy tắc: quy tắc tên chính xác thắng quy tắc tiền tố; nhiều quy tắc tiền tố khớp mà khác đích
    /// là mơ hồ (lỗi, không chọn theo thứ tự dòng). Trả null + null nếu không quy tắc nào khớp; layer đã mang tên đích thì không đổi.
    /// </summary>
    public static string? ResolveLayer(string layer, IReadOnlyList<MapRule> rules, out MapRule? rule)
    {
        rule = null;
        var exact = rules.FirstOrDefault(r => !r.IsPrefix && r.Matches(layer));
        if (exact is not null)
        {
            rule = exact;
            return null;
        }

        var prefixed = rules.Where(r => r.IsPrefix && r.Matches(layer)).ToList();
        if (prefixed.Select(r => r.Target).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1)
        {
            return $"E-MAP-AMBIGUOUS: layer \"{layer}\" khớp nhiều quy tắc tiền tố có đích khác nhau ({string.Join(", ", prefixed.Select(r => r.Source + "→" + r.Target))})";
        }

        rule = prefixed.FirstOrDefault();
        return null;
    }

    /// <summary>Chuẩn tên layer mặc định (kiểu AIA, gồm layer hệ thống 0 và Defpoints): A-WALL, S-COLS-GRID, OG-PK-CO90-W400…</summary>
    public const string DefaultLayerPattern = @"^(0|Defpoints|[A-Za-z]{1,2}-[A-Za-z0-9]{2,6}(-[A-Za-z0-9._]{1,12})*)\z";

    public const int MaxPatterns = 20;
    public const int MaxPatternLength = 200;

    /// <summary>
    /// Kiểm tên layer theo danh sách regex: hợp lệ nếu khớp ÍT NHẤT một mẫu. Mẫu do AI đưa nên: tối đa 20 mẫu × 200 ký tự, mỗi lần
    /// khớp có timeout 250 ms (chống ReDoS kiểu (A+)+$); mẫu sai cú pháp hoặc rỗng là LỖI cả lệnh (không bỏ qua im lặng: một mẫu
    /// rỗng khớp mọi tên sẽ làm phép kiểm báo "0 sai chuẩn" dù có sai). Hết giờ ở một tên thì tên đó tính là chưa kiểm được.
    /// </summary>
    public static string? CheckLayerNames(
        IEnumerable<string> names, IReadOnlyList<string>? patterns, out List<string> invalid, out List<string> unchecked_)
    {
        invalid = [];
        unchecked_ = [];
        var sources = patterns is { Count: > 0 } ? patterns : [DefaultLayerPattern];
        if (sources.Count > MaxPatterns)
        {
            return $"E-ARGS: tối đa {MaxPatterns} mẫu";
        }

        var compiled = new List<System.Text.RegularExpressions.Regex>();
        foreach (var source in sources)
        {
            if (string.IsNullOrWhiteSpace(source) || source.Length > MaxPatternLength)
            {
                return $"E-PATTERN: mẫu rỗng hoặc dài quá {MaxPatternLength} ký tự";
            }

            try
            {
                compiled.Add(new(source, System.Text.RegularExpressions.RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(250)));
            }
            catch (ArgumentException)
            {
                return $"E-PATTERN: mẫu không phải regex hợp lệ: {source}";
            }
        }

        foreach (var name in names)
        {
            try
            {
                if (!compiled.Any(r => r.IsMatch(name)))
                {
                    invalid.Add(name);
                }
            }
            catch (System.Text.RegularExpressions.RegexMatchTimeoutException)
            {
                unchecked_.Add(name);
            }
        }

        return null;
    }

    /// <summary>Một dòng của <c>layer_import</c>; ô null = giữ nguyên (layer có sẵn) hoặc mặc định (layer mới).</summary>
    public sealed record LayerRow(
        string Name, int? ColorIndex, string? Linetype, int? LineWeight, bool? Plottable, string? Description,
        bool? Frozen, bool? Off, bool? Locked);

    public const int MaxLayerRows = 500;

    /// <summary>
    /// Đọc mảng <c>layers</c> của <c>layer_import</c>. Sai kiểu/ngoài khoảng là lỗi (không âm thầm đổi). Tên layer không phân biệt
    /// hoa thường như AutoCAD: dòng lặp GIỐNG HỆT thì bỏ bản lặp (ghi chú), KHÁC nhau ở bất kỳ ô nào thì cả lệnh bị từ chối
    /// (kết quả không được phụ thuộc thứ tự dòng, không tự trộn hai dòng). Trả null khi hợp lệ.
    /// </summary>
    public static string? ParseLayerRows(JsonNode? node, out List<LayerRow> rows, out List<string> notes)
    {
        rows = [];
        notes = [];
        if (node is not JsonArray array || array.Count is 0 || array.Count > MaxLayerRows)
        {
            return $"E-ARGS: layers phải là mảng 1–{MaxLayerRows} dòng";
        }

        var seen = new Dictionary<string, (int Index, LayerRow Row)>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < array.Count; i++)
        {
            var at = $"layers[{i}]";
            if (array[i] is not JsonObject o)
            {
                return $"E-ARGS: {at} phải là đối tượng";
            }

            var unknown = o.Select(p => p.Key).FirstOrDefault(k => !LayerRowKeys.Contains(k));
            if (unknown is not null)
            {
                return $"E-ARGS: {at}.{unknown} không phải trường hợp lệ ({string.Join(", ", LayerRowKeys)})";
            }

            var error = new[]
            {
                GetString(o, "name", out var rawName), GetInt(o, "colorIndex", out var color),
                GetString(o, "linetype", out var linetype), GetInt(o, "lineWeight", out var weight),
                GetBool(o, "isPlottable", out var plottable), GetString(o, "description", out var description),
                GetBool(o, "isFrozen", out var frozen), GetBool(o, "isOff", out var off), GetBool(o, "isLocked", out var locked),
            }.FirstOrDefault(e => e is not null);
            if (error is not null)
            {
                return $"{error} ({at})";
            }

            var name = rawName?.Trim() ?? "";
            if (name.Length is 0 or > 255 || name.Contains('|'))
            {
                return $"E-LAYER-NAME: {at}.name bắt buộc, tối đa 255 ký tự, không chứa '|' (layer xref không sửa qua lệnh này)";
            }

            if (color is < 1 or > 255)
            {
                return $"E-LAYER-COLOR: {at}.colorIndex phải từ 1 đến 255";
            }

            if (linetype is { Length: > 255 } || description is { Length: > 1000 })
            {
                return $"E-ARGS: {at}.linetype tối đa 255 ký tự, description tối đa 1000";
            }

            var row = new LayerRow(name, color, linetype?.Trim(), weight, plottable, description, frozen, off, locked);
            if (seen.TryGetValue(name, out var first))
            {
                if (!SameLayerValues(first.Row, row))
                {
                    rows = [];
                    return $"E-LAYER-CONFLICT: layer \"{name}\" có hai dòng khác nhau (layers[{first.Index}] và {at}); "
                        + "không nhập dòng nào, sửa cho thống nhất";
                }

                notes.Add($"{at}: layer \"{name}\" lặp layers[{first.Index}] với cùng giá trị, bỏ bản lặp");
                continue;
            }

            seen[name] = (i, row);
            rows.Add(row);
        }

        return null;
    }

    private static readonly string[] LayerRowKeys =
        ["name", "colorIndex", "linetype", "lineWeight", "isPlottable", "description", "isFrozen", "isOff", "isLocked"];

    private static bool SameLayerValues(LayerRow a, LayerRow b) =>
        a with { Name = "", Linetype = a.Linetype?.ToUpperInvariant() } == b with { Name = "", Linetype = b.Linetype?.ToUpperInvariant() };

    /// <summary>Số thực HỮU HẠN (từ chối NaN/Infinity và chuỗi); khoá vắng thì value = null.</summary>
    public static string? GetDouble(JsonObject config, string key, out double? value)
    {
        value = null;
        if (!config.TryGetPropertyValue(key, out var node) || node is null)
        {
            return null;
        }

        if (node is JsonValue v && v.TryGetValue<double>(out var d) && double.IsFinite(d))
        {
            value = d;
            return null;
        }

        return $"E-ARGS: {key} phải là số hữu hạn";
    }

    /// <summary>
    /// Tên block của kho MEP: Hệ-PK-Loại-Cỡ hoặc Hệ-ONG-Cỡ (hệ OG, NN, OD). Chỉ chữ, số, '-', '.', '_'; không đường dẫn,
    /// không khoảng trắng. Kiểm hình dạng ở đây; có thật trong kho hay không thì do add-in tra KHO-BLOCK-MEP.dwg.
    /// </summary>
    public static bool IsKhoBlockName(string? name) =>
        name is { Length: > 0 and <= 80 } && KhoName.IsMatch(name);

    private static readonly System.Text.RegularExpressions.Regex KhoName =
        new(@"^(OG|NN|OD)-(PK|ONG)-[A-Za-z0-9][A-Za-z0-9._-]*\z", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    public static string? GetBool(JsonObject config, string key, out bool? value)
    {
        value = null;
        if (!config.TryGetPropertyValue(key, out var node) || node is null)
        {
            return null;
        }

        if (node is JsonValue v && v.TryGetValue<bool>(out var b))
        {
            value = b;
            return null;
        }

        return $"E-ARGS: {key} phải là true hoặc false";
    }

    public static string? GetString(JsonObject config, string key, out string? value)
    {
        value = null;
        if (!config.TryGetPropertyValue(key, out var node) || node is null)
        {
            return null;
        }

        if (node is JsonValue v && v.TryGetValue<string>(out var s))
        {
            value = s;
            return null;
        }

        return $"E-ARGS: {key} phải là chuỗi";
    }
}
