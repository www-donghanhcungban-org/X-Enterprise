using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;

namespace XEnterprise.Services;

public sealed class StoredMessage
{
    public string Role { get; set; } = "user";
    public string Text { get; set; } = "";
    public string? Model { get; set; }
    public double? Seconds { get; set; }
    public int? Tokens { get; set; }
    public string? Notice { get; set; }
}

public sealed class StoredChat
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = "";
    public DateTimeOffset Updated { get; set; } = DateTimeOffset.UtcNow;
    public List<StoredMessage> Messages { get; set; } = [];
}

public sealed class StoredScene
{
    public string Title { get; set; } = "";
    public string Tip { get; set; } = "";
    public string Say { get; set; } = "";
    public string Points { get; set; } = "";
    public string? Image { get; set; }
    public string? After { get; set; }
    /// <summary>Trái, trên, rộng, cao: phần của ảnh từ 0 đến 1.</summary>
    public double[]? Focus { get; set; }
    public System.Text.Json.Nodes.JsonObject? Source { get; set; }
}

/// <summary>Bài đang soạn chưa lưu, để tắt ứng dụng hay mất điện không mất công soạn.</summary>
public sealed class StoredDraft
{
    /// <summary>Bài đang sửa, null khi là bài mới.</summary>
    public string? Path { get; set; }
    public string Title { get; set; } = "";
    public string Lang { get; set; } = "vi";
    public string Kind { get; set; } = "";
    public int[]? Size { get; set; }
    public List<StoredScene> Scenes { get; set; } = [];
}

public enum TypingMode { Auto, BuiltIn, Off }
public enum ThemeChoice { Dark, Light, System }
public enum AppPage { Files, Chat, Studio, Launch }

public sealed class Settings
{
    public string Server { get; set; } = LmStudioClient.DefaultServer;
    public string? Model { get; set; }
    /// <summary>Phân biệt các bản nén cùng tên.</summary>
    public string? ModelDetail { get; set; }
    /// <summary>Phân biệt hai bản trùng cả tên lẫn mô tả.</summary>
    public string? ModelId { get; set; }
    public ThemeChoice Theme { get; set; } = ThemeChoice.Dark;
    public double TextSize { get; set; } = 15;
    public string Instructions { get; set; } = "";
    public bool SaveHistory { get; set; } = true;
    public TypingMode Typing { get; set; } = TypingMode.Auto;
    public bool Vietnamese { get; set; } = true;
    public bool AutoCorrect { get; set; } = true;
    public bool Sentences { get; set; }
    public bool Capitals { get; set; } = true;
    public bool ModernTone { get; set; }
    public bool SidebarOpen { get; set; } = true;
    public AppPage Page { get; set; }
    /// <summary>Thư mục của từng tab; chuỗi rỗng là trang Máy này.</summary>
    public List<string> Tabs { get; set; } = [];
    public int Tab { get; set; }
    /// <summary>Tab ở khung bên cạnh, -1 khi chỉ có một khung.</summary>
    public int Beside { get; set; } = -1;
    public bool BesideIsLeft { get; set; }
    public List<string> Pins { get; set; } = [];
    public bool ShowHidden { get; set; }
    /// <summary>Danh sách tệp hiện thành lưới ảnh.</summary>
    public bool Tiles { get; set; }
    public bool Preview { get; set; }
    public double PreviewWidth { get; set; } = 340;
    public string? StudioVoice { get; set; }
    public bool StudioCheck { get; set; } = true;
    public bool StudioEffects { get; set; } = true;
}

/// <summary>Tệp JSON trong hồ sơ người dùng. Ghi qua tệp tạm nên mất điện không làm hỏng bản cũ.</summary>
public sealed class Storage(string folder)
{
    static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    public string Folder { get; } = folder;
    string Chats => Path.Combine(Folder, "chats");
    string SettingsFile => Path.Combine(Folder, "settings.json");
    string DraftFile => Path.Combine(Folder, "bai-dang-soan.json");
    /// <summary>Ảnh dán từ clipboard, nằm đây tới khi bài được lưu.</summary>
    public string Pasted => Path.Combine(Folder, "anh-dan");
    string ChatFile(Guid id) => Path.Combine(Chats, id.ToString("N") + ".json");

    public static string DefaultFolder =>
        Environment.GetEnvironmentVariable("XE_DESKTOP_DATA") is { Length: > 0 } custom ? custom :
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "X-Enterprise", "desktop");

    static bool IsFileProblem(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException;

    static T? Read<T>(string path) where T : class
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json) : null; }
        catch (Exception ex) when (IsFileProblem(ex)) { return null; }
    }

    static bool Write<T>(string path, T value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temporary = path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(value, Json));
            File.Move(temporary, path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (IsFileProblem(ex)) { return false; }
    }

    public Settings LoadSettings()
    {
        var settings = Read<Settings>(SettingsFile) ?? new Settings();
        settings.Server = LmStudioClient.ParseServer(settings.Server)?.ToString().TrimEnd('/')
            ?? LmStudioClient.DefaultServer;
        settings.TextSize = double.IsFinite(settings.TextSize) ? Math.Clamp(settings.TextSize, 12, 22) : 15;
        settings.Instructions ??= "";
        settings.Tabs = Folders(settings.Tabs, home: true);
        settings.Pins = Folders(settings.Pins, home: false);
        if (!Enum.IsDefined(settings.Page)) settings.Page = AppPage.Files;
        return settings;
    }

    /// <summary>Bỏ đường dẫn hỏng trong tệp cài đặt. Thư mục đã mất vẫn giữ, vì có thể là ổ chưa cắm.</summary>
    static List<string> Folders(List<string>? saved, bool home) =>
        [.. (saved ?? []).Select(path => home && path == "" ? path : FileText.Clean(path)).OfType<string>()];

    public bool Save(Settings settings) => Write(SettingsFile, settings);

    /// <summary>Tệp hỏng được bỏ qua và giữ nguyên trên đĩa để còn khôi phục.</summary>
    public IReadOnlyList<StoredChat> LoadChats()
    {
        string[] files;
        try { files = Directory.Exists(Chats) ? Directory.GetFiles(Chats, "*.json") : []; }
        catch (Exception ex) when (IsFileProblem(ex)) { return []; }
        return [.. files.Select(Read<StoredChat>).OfType<StoredChat>()
            .Where(chat => chat.Id != Guid.Empty && chat.Title is not null && chat.Messages is { Count: > 0 } &&
                chat.Messages.TrueForAll(m => m is { Text: not null, Role: "user" or "assistant" }))
            .OrderByDescending(chat => chat.Updated)];
    }

    public StoredChat? LoadChat(Guid id) => Read<StoredChat>(ChatFile(id));

    public bool Save(StoredChat chat) => Write(ChatFile(chat.Id), chat);

    public StoredDraft? LoadDraft() =>
        Read<StoredDraft>(DraftFile) is { Title: not null, Lang: not null, Scenes: not null } draft && draft.Size is null or { Length: 2 } &&
        draft.Scenes.TrueForAll(scene => scene is { Title: not null, Tip: not null, Say: not null, Points: not null, Focus: null or { Length: 4 } }) ? draft : null;

    public bool Save(StoredDraft draft) => Write(DraftFile, draft);

    public void DeleteDraft()
    {
        try { File.Delete(DraftFile); }
        catch (Exception ex) when (IsFileProblem(ex)) { }
    }

    public bool Delete(Guid id)
    {
        try { File.Delete(ChatFile(id)); return true; }
        catch (DirectoryNotFoundException) { return true; }
        catch (Exception ex) when (IsFileProblem(ex)) { return false; }
    }
}
