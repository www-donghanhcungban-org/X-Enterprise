using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using SkiaSharp;

namespace XEnterprise.Services;

/// <summary>Một cảnh của bài. Image và After là đường dẫn đầy đủ. Focus là phần của ảnh, từ 0 đến 1, nên không phụ thuộc cỡ ảnh.</summary>
public sealed record LessonScene(string Title, string Tip, string Say, string? Image = null, string? After = null, Rect? Focus = null)
{
    public string[] Points { get; init; } = [];
    /// <summary>Cảnh như trong tệp, để giữ những trường trình soạn không hiển thị (điểm bấm, chuyển cảnh).</summary>
    public JsonObject? Source { get; init; }
}

public sealed record LessonContent(string Title, string Lang, string Kind, IReadOnlyList<LessonScene> Scenes)
{
    internal string? Revision { get; init; }
    /// <summary>Cỡ khung ảnh của bài. Null khi bài mới, lấy theo ảnh đầu tiên.</summary>
    public PixelSize? Size { get; init; }
}

/// <summary>Đọc và ghi bài của Studio, đúng định dạng mà launcher/tutorial.py kiểm khi dựng.</summary>
public static class LessonFile
{
    public const int FewestScenes = 3, MostScenes = 30, MostTitle = 100, MostTip = 180, MostPoints = 5, MostPoint = 90;
    public static readonly string[] Pictures = [".png", ".jpg", ".jpeg", ".webp"];
    const int LongestSide = 3840;
    static readonly PixelSize NoPicture = new(1920, 1080);
    static readonly JsonSerializerOptions Readable = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <exception cref="InvalidDataException">Tệp không phải một bài.</exception>
    public static LessonContent Load(string path)
    {
        try
        {
            string text = File.ReadAllText(path);
            var lesson = JsonNode.Parse(text)!.AsObject();
            string folder = Path.GetDirectoryName(path)!;
            var size = new PixelSize((int)lesson["size"]![0]!, (int)lesson["size"]![1]!);
            var scenes = lesson["scenes"]!.AsArray().Select(node =>
            {
                var scene = node!.AsObject();
                string? Picture(string name) => (string?)scene[name] is { } file ? Path.Combine(folder, Path.GetFileName(file)) : null;
                double[]? focus = scene["focus"]?.AsArray().Select(n => (double)n!).ToArray();
                return new LessonScene(Words(scene["title"]), Words(scene["tip"]), Words(scene["say"]), Picture("image"), Picture("after"),
                    focus is [var left, var top, var right, var bottom]
                        ? new Rect(new Point(left / size.Width, top / size.Height), new Point(right / size.Width, bottom / size.Height)) : null)
                {
                    Points = scene["points"]?.AsArray().Select(Words).ToArray() ?? [],
                    Source = scene,
                };
            }).ToArray();
            return new LessonContent(Words(lesson["title"]), Words(lesson["lang"]), (string?)lesson["kind"] ?? "huong-dan", scenes)
            { Size = size, Revision = RevisionOf(text) };
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or NullReferenceException or ArgumentException)
        {
            throw new InvalidDataException("Không đọc được bài " + Path.GetFileName(path) + ".", ex);
        }
    }

    internal static string RevisionOf(string text) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));

    /// <summary>Nội dung tệp bài khi ảnh đổi tên. Mọi thứ khác trong tệp giữ nguyên.</summary>
    internal static byte[] WithPictures(string path, IReadOnlyDictionary<string, string> renamed)
    {
        try
        {
            var lesson = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            foreach (var scene in lesson["scenes"]!.AsArray())
                foreach (string field in new[] { "image", "after" })
                    if ((string?)scene![field] is { } file && renamed.TryGetValue(Path.GetFileName(file), out var name)) scene[field] = name;
            return System.Text.Encoding.UTF8.GetBytes(lesson.ToJsonString(Readable));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or NullReferenceException or ArgumentException)
        {
            throw new InvalidDataException("Không đọc được bài " + Path.GetFileName(path) + ".", ex);
        }
    }

    static string Words(JsonNode? node) => (string?)node ?? throw new FormatException("Thiếu chữ.");

    /// <summary>Ảnh đã chép vào thư mục bài, để lần lưu sau dùng lại. Tệp gốc hay cỡ khung bài đổi thì phải chép lại.</summary>
    public sealed class Copies : Dictionary<(string Source, DateTime Written, PixelSize Canvas), (string Name, Rect Place)>;

    /// <summary>Ghi bài và chép ảnh vào cùng thư mục. Tệp bài ghi sau cùng, nên bài cũ còn nguyên nếu chép ảnh bị lỗi.</summary>
    public static void Save(LessonContent lesson, string path, Copies? copies = null) =>
        SaveRevision(lesson, path, copies);

    internal static string SaveRevision(LessonContent lesson, string path, Copies? copies)
    {
        string folder = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(folder);
        var canvas = lesson.Size ?? lesson.Scenes.Select(scene => scene.Image).OfType<string>().Select(SizeOf).FirstOrDefault(NoPicture);
        // Cùng một ảnh dùng ở nhiều cảnh thì chỉ chép một lần.
        copies ??= [];
        var scenes = new JsonArray();
        foreach (var scene in lesson.Scenes)
        {
            var made = scene.Source?.DeepClone().AsObject() ?? [];
            foreach (string name in new[] { "image", "after", "focus", "title", "tip", "say", "points" }) made.Remove(name);
            Rect place = default;
            if (scene.Image is { } image)
            {
                (string name, place) = Store(image);
                made["image"] = name;
                if (scene.After is { } after) made["after"] = Store(after).Name;
            }
            if (scene.Focus is { } focus && scene.Image is not null) made["focus"] = Corners(focus, place, canvas);
            // Điểm bấm tính theo ảnh cũ; đổi hoặc bỏ ảnh thì điểm đó không còn đúng chỗ.
            if (scene.Image is null || (string?)scene.Source?["image"] is { } before && before != Path.GetFileName(scene.Image)) made.Remove("click");
            (made["title"], made["tip"], made["say"]) = (scene.Title.Trim(), scene.Tip.Trim(), scene.Say.Trim());
            if (scene.Points.Length > 0) made["points"] = new JsonArray([.. scene.Points.Select(point => JsonValue.Create(point))]);
            scenes.Add(made);
        }
        var file = new JsonObject
        {
            ["title"] = lesson.Title.Trim(), ["lang"] = lesson.Lang, ["kind"] = lesson.Kind,
            ["size"] = new JsonArray(canvas.Width, canvas.Height), ["scenes"] = scenes,
        };
        string draft = path + ".tam";
        string text = file.ToJsonString(Readable);
        File.WriteAllText(draft, text);
        File.Move(draft, path, overwrite: true);
        return RevisionOf(text);

        (string Name, Rect Place) Store(string source)
        {
            var key = (source, File.GetLastWriteTimeUtc(source), canvas);
            if (copies.TryGetValue(key, out var known) && File.Exists(Path.Combine(folder, known.Name))) return known;
            var size = SizeOf(source);
            double scale = Math.Min((double)canvas.Width / size.Width, (double)canvas.Height / size.Height);
            var place = new Rect((canvas.Width - size.Width * scale) / 2, (canvas.Height - size.Height * scale) / 2, size.Width * scale, size.Height * scale);
            // Cùng tỷ lệ với bài thì giữ nguyên tệp, không mã hoá lại.
            bool fits = Math.Abs((double)size.Width * canvas.Height / ((double)size.Height * canvas.Width) - 1) < 0.015;
            if (fits) place = new Rect(0, 0, canvas.Width, canvas.Height);
            string name;
            if (fits && string.Equals(Path.GetDirectoryName(source), folder, StringComparison.OrdinalIgnoreCase)) name = Path.GetFileName(source);
            else if (fits && Pictures.Contains(Path.GetExtension(source).ToLowerInvariant()))
                File.Copy(source, Path.Combine(folder, name = Free(folder, Path.GetExtension(source).ToLowerInvariant())));
            else Compose(source, canvas, place, Path.Combine(folder, name = Free(folder, ".png")));
            return copies[key] = (name, place);
        }
    }

    static JsonArray Corners(Rect focus, Rect place, PixelSize canvas)
    {
        int X(double share) => Math.Clamp((int)Math.Round(place.X + share * place.Width), 0, canvas.Width);
        int Y(double share) => Math.Clamp((int)Math.Round(place.Y + share * place.Height), 0, canvas.Height);
        int left = Math.Min(X(focus.Left), canvas.Width - 1), top = Math.Min(Y(focus.Top), canvas.Height - 1);
        return new JsonArray(left, top, Math.Max(X(focus.Right), left + 1), Math.Max(Y(focus.Bottom), top + 1));
    }

    static string Free(string folder, string ending)
    {
        for (int number = 1; ; number++)
            if (!File.Exists(Path.Combine(folder, "anh-" + number + ending))) return "anh-" + number + ending;
    }

    /// <exception cref="InvalidDataException">Tệp không phải ảnh đọc được.</exception>
    public static PixelSize SizeOf(string path)
    {
        if (!File.Exists(path)) throw new InvalidDataException("Không tìm thấy ảnh " + Path.GetFileName(path) + ".");
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var codec = SKCodec.Create(stream);
        if (codec is null || codec.Info.Width <= 0 || codec.Info.Height <= 0) throw new InvalidDataException("Không mở được ảnh " + Path.GetFileName(path) + ".");
        var size = new PixelSize(codec.Info.Width, codec.Info.Height);
        double shrink = Math.Min(1, (double)LongestSide / Math.Max(size.Width, size.Height));
        return new PixelSize(Math.Max(1, (int)Math.Round(size.Width * shrink)), Math.Max(1, (int)Math.Round(size.Height * shrink)));
    }

    /// <summary>Đặt ảnh khác tỷ lệ vào giữa khung của bài, nền tối như nền video, thay vì kéo méo ảnh.</summary>
    static void Compose(string source, PixelSize canvas, Rect place, string target)
    {
        using var picture = SKBitmap.Decode(source) ?? throw new InvalidDataException("Không mở được ảnh " + Path.GetFileName(source) + ".");
        using var surface = SKSurface.Create(new SKImageInfo(canvas.Width, canvas.Height));
        surface.Canvas.Clear(new SKColor(0x12, 0x17, 0x16));
        using var image = SKImage.FromBitmap(picture);
        surface.Canvas.DrawImage(image, new SKRect((float)place.Left, (float)place.Top, (float)place.Right, (float)place.Bottom), new SKSamplingOptions(SKCubicResampler.Mitchell));
        using var made = surface.Snapshot();
        using var data = made.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = File.Create(target);
        data.SaveTo(stream);
    }
}
