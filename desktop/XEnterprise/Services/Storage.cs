using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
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
    public string Provider { get; set; } = "";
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
    public string? Revision { get; set; }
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
    public bool AutoUpdate { get; set; }
    public string? TypingExecutable { get; set; }
    public string? TypingDigest { get; set; }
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
    /// <summary>Thư mục gốc của từng tab, cùng thứ tự với Tabs. Chuỗi rỗng là không giới hạn.</summary>
    public List<string> TabRoots { get; set; } = [];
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
    public bool StudioBloodshot { get; set; }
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
    internal string KeyFolder { get; init; } = folder;
    string Chats => Path.Combine(Folder, "chats");
    string SettingsFile => Path.Combine(Folder, "settings.json");
    /// <summary>Cài đặt của bản 0.6.0 trở về trước, khi ghim và tab còn là thư mục bất kỳ trên máy.</summary>
    string OldSettingsFile => Path.Combine(Folder, "settings.truoc-x-workspaces.json");
    string DraftFile => Path.Combine(Folder, "bai-dang-soan.json");
    /// <summary>Bản nháp, tệp tạm của nó và các bản hỏng đã cất.</summary>
    internal const string Drafts = "bai-dang-soan.*";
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

    /// <summary>Tệp cài đặt, bản nháp cũ có chỗ không đọc được, nên phải cất đi trước lần ghi đầu.</summary>
    bool keep, keepDraft;

    /// <summary>Cài đặt còn ghim hoặc tab ngoài kho. Trang Tệp bỏ các mục này nên phải chép lại trước lần ghi đầu.</summary>
    bool copyOld;

    /// <summary>Còn ghim hoặc tab ngoài kho chưa chép lại.</summary>
    internal bool HasOldPlaces => copyOld;

    /// <summary>Câu báo khi cài đặt cũ không đọc được trọn vẹn, hoặc sau khi chép lại ghim và tab ngoài kho.</summary>
    public string? Problem { get; private set; }

    /// <summary>Null khi chưa có tệp. Tệp vẫn bị giữ sau nửa giây thì ném lỗi.</summary>
    static string? ReadText(string path)
    {
        for (int tries = 0; ; tries++)
            try { return File.Exists(path) ? File.ReadAllText(path) : null; }
            // Phần mềm diệt virus hay sao lưu thường chỉ giữ tệp một nhịp.
            catch (Exception ex) when (tries < 10 && ex is IOException or UnauthorizedAccessException) { Thread.Sleep(50); }
    }

    /// <summary>Đổi tên tệp cũ để giữ lại. False khi chưa cất được, lúc đó cũng không được ghi đè.</summary>
    static bool SetAside(string path)
    {
        try
        {
            if (File.Exists(path)) File.Move(path, Path.ChangeExtension(path, ".hong-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + ".json"));
            return true;
        }
        catch (Exception ex) when (IsFileProblem(ex)) { return false; }
    }

    Settings ReadSettings()
    {
        string? text;
        try { text = ReadText(SettingsFile); }
        catch (Exception ex) when (IsFileProblem(ex)) { keep = true; return new(); }
        if (text is null) return new();
        try { if (JsonSerializer.Deserialize<Settings>(text, Json) is { } whole) return whole; }
        catch (JsonException) { }
        keep = true;
        return Salvage(text);
    }

    /// <summary>Bỏ riêng những trường không đọc được, ví dụ trang mà chỉ bản mới hơn mới có.</summary>
    static Settings Salvage(string text)
    {
        try
        {
            if (JsonNode.Parse(text) is not JsonObject root) return new();
            foreach (string name in root.Select(pair => pair.Key).ToArray())
                try { new JsonObject { [name] = root[name]?.DeepClone() }.Deserialize<Settings>(Json); }
                catch (JsonException) { root.Remove(name); }
            return root.Deserialize<Settings>(Json) ?? new();
        }
        // Tệp cụt, hoặc một tên xuất hiện hai lần.
        catch (Exception ex) when (ex is JsonException or ArgumentException) { return new(); }
    }

    public Settings LoadSettings()
    {
        var settings = ReadSettings();
        if (keep) Problem = "Cài đặt cũ có chỗ không đọc được nên chỗ đó về mặc định. Tệp cũ được giữ lại với tên settings.hong-….json trong " + Folder + ".";
        settings.Server = LmStudioClient.ParseServer(settings.Server)?.ToString().TrimEnd('/')
            ?? LmStudioClient.DefaultServer;
        settings.TextSize = double.IsFinite(settings.TextSize) ? Math.Clamp(settings.TextSize, 12, 22) : 15;
        settings.Instructions ??= "";
        var tabs = (settings.Tabs ?? []).Select((path, i) => (Path: CleanPath(path, home: true), Root: CleanPath(settings.TabRoots?.ElementAtOrDefault(i), home: false)))
            .Where(tab => tab.Path is not null).ToArray();
        settings.Tabs = [.. tabs.Select(tab => tab.Path!)];
        settings.TabRoots = [.. tabs.Select(tab => tab.Root is { } root && VaultBrowser.IsIn(tab.Path!, root) ? root : "")];
        settings.Pins = [.. (settings.Pins ?? []).Select(path => CleanPath(path, home: false)).OfType<string>()];
        copyOld = settings.Tabs.Concat(settings.Pins).Any(path => path != "" && !VaultBrowser.IsVirtual(path));
        if (!Enum.IsDefined(settings.Page)) settings.Page = AppPage.Files;
        return settings;
    }

    /// <summary>Bỏ đường dẫn hỏng trong tệp cài đặt. Thư mục đã mất vẫn giữ, vì có thể là ổ chưa cắm.</summary>
    static string? CleanPath(string? path, bool home)
    {
        if (path is not null) path = VaultBrowser.Renamed(path);
        return (home && path == "") || VaultBrowser.IsVirtual(path) ? path : FileText.Clean(path);
    }

    public bool Save(Settings settings)
    {
        if (copyOld)
        {
            bool had = File.Exists(OldSettingsFile);
            if (!CopyOld()) return false;
            if (File.Exists(OldSettingsFile))
                Problem = (Problem is null ? "" : Problem + " ") + "Trang Tệp chỉ mở thư mục trong x-workspaces nên đã bỏ ghim và tab ở nơi khác. "
                    + (had ? "Bản sao cài đặt của lần nâng cấp đầu vẫn ở " : "Cài đặt cũ được giữ lại với tên ")
                    + Path.GetFileName(OldSettingsFile) + " trong " + Folder + ".";
        }
        copyOld = false;
        if (keep && !SetAside(SettingsFile)) return false;
        keep = false;
        return Write(SettingsFile, settings);
    }

    /// <summary>Chép tệp cài đặt cũ, không đè bản sao đã có. False khi chưa chép được, lúc đó cũng không được ghi đè.</summary>
    bool CopyOld()
    {
        try
        {
            if (File.Exists(OldSettingsFile) || !File.Exists(SettingsFile)) return true;
            // Chép dở vì mất điện thì không được coi là đã có bản sao.
            string temporary = OldSettingsFile + ".tmp";
            File.Copy(SettingsFile, temporary, overwrite: true);
            File.Move(temporary, OldSettingsFile);
            return true;
        }
        catch (Exception ex) when (IsFileProblem(ex)) { return false; }
    }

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

    /// <summary>Câu báo khi bản nháp cũ không đọc được.</summary>
    public string? DraftProblem { get; private set; }

    public StoredDraft? LoadDraft()
    {
        keepDraft = false;
        DraftProblem = null;
        try
        {
            if (ReadText(DraftFile) is not { } text) return null;
            if (JsonSerializer.Deserialize<StoredDraft>(text, Json) is { Title: not null, Lang: not null, Scenes: not null, Size: null or { Length: 2 } } draft &&
                draft.Scenes.TrueForAll(scene => scene is { Title: not null, Tip: not null, Say: not null, Points: not null, Focus: null or { Length: 4 } })) return draft;
        }
        catch (Exception ex) when (IsFileProblem(ex)) { }
        keepDraft = true;
        DraftProblem = "Chưa đọc được bài đang soạn dở lần trước. Tệp đó không bị xoá, khi soạn bài khác nó được giữ lại với tên bai-dang-soan.hong-….json trong " + Folder + ".";
        return null;
    }

    public bool Save(StoredDraft draft)
    {
        if (keepDraft && !SetAside(DraftFile)) return false;
        keepDraft = false;
        return Write(DraftFile, draft);
    }

    public void DeleteDraft()
    {
        // Bản nháp chưa đọc được không phải của bài vừa đóng.
        if (keepDraft) { keepDraft = !SetAside(DraftFile); return; }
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
