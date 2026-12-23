using System.Text.Json;

namespace XEnterprise.Records;

/// <param name="Place">Chỗ trong nguồn, ví dụ DU-AN.md:12.</param>
/// <param name="Text">Rỗng khi trích đoạn này chính là câu trả lời đang hiện ở trên.</param>
/// <param name="File">Đường dẫn trong dự án, rỗng khi nguồn là bộ nhớ.</param>
public sealed record RecordSource(string Place, string Text, string File, long Line)
{
    public bool HasFile => File.Length > 0;
    public bool HasText => Text.Length > 0;
    public string OpenLabel => "Mở " + File + " trong trang Tệp";
}

/// <param name="CanRead">Bộ máy đọc được nội dung loại tệp này.</param>
public sealed record RecordFile(string Path, bool CanRead)
{
    public string OpenLabel => "Mở " + Path + " trong trang Tệp";
    public string ReadLabel => "Hỏi về " + Path;
}

/// <summary>Một câu trả lời của launcher.records. Chỉ nằm trong bộ nhớ, không ghi ra đĩa.</summary>
public sealed record RecordAnswer(string Question, string Kind, string Title, string Text, IReadOnlyList<RecordSource> Sources, IReadOnlyList<RecordFile> Files, bool More)
{
    static readonly HashSet<string> Readable = new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".pdf", ".docx", ".xlsx", ".xlsm", ".pptx" };
    internal static bool CanRead(string path) => Readable.Contains(System.IO.Path.GetExtension(path));
    internal static bool IsPicture(string path) => System.IO.Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg";

    public bool HasTitle => Title.Length > 0;
    public bool HasText => Text.Length > 0;
    public bool HasQuestion => Question.Length > 0;
    public bool HasSources => Sources.Count > 0;
    public bool HasFiles => Files.Count > 0;
    /// <summary>Chưa có căn cứ để trả lời.</summary>
    public bool IsUnsure => Kind == "unknown";
    /// <summary>Cả câu trả lời là danh sách tệp, tiêu đề đã nói rõ.</summary>
    public bool IsFileList => Kind == "files";
    /// <summary>Khi đọc một tệp, bộ máy đã ghi điều này ngay trong nội dung.</summary>
    public bool ShowsMore => More && Kind is not ("file" or "image");

    internal static RecordAnswer Parse(string question, JsonElement line)
    {
        string kind = RecordEngine.Text(line, "kind"), text = RecordEngine.Text(line, "text");
        return new(question, kind, RecordEngine.Text(line, "title"), text,
            [.. RecordEngine.List(line, "sources").Select(source => new RecordSource(RecordEngine.Text(source, "ref"),
                // Với table và model, câu trả lời là nguyên văn nguồn được chọn. Chỉ ghi chỗ của nó, không lặp lại chữ.
                RecordEngine.Flag(source, "chosen") && kind is "table" or "model" && RecordEngine.Text(source, "text") == text ? "" : RecordEngine.Text(source, "text"),
                RecordEngine.Text(source, "file"), RecordEngine.Number(source, "line")))],
            [.. RecordEngine.List(line, "files").Select(file => file.GetString() ?? "").Where(file => file.Length > 0)
                .Select(file => new RecordFile(file, kind is not ("file" or "image") && CanRead(file)))],
            RecordEngine.Flag(line, "more"));
    }

    /// <summary>Cả câu trả lời dạng chữ, để sao chép.</summary>
    public string ToText() => string.Join("\n\n", new[]
    {
        string.Join("\n", new[] { Title, Text }.Where(part => part.Length > 0)),
        string.Join("\n\n", Sources.Select(source => string.Join("\n", new[] { source.Place, source.Text }.Where(part => part.Length > 0)))),
        string.Join("\n", Files.Select(file => file.Path)),
    }.Where(part => part.Length > 0));
}
