using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Text.Unicode;
using XEnterprise.Services;

namespace XEnterprise.Launch;

public sealed class LaunchProblem(string message) : Exception(message);

public enum OpenMode { Terminal, Command, Editor, Folder }

public sealed record ProjectCommand(string Id, string Label, string Command);

public sealed record Project(string Id, string Name, string Path, string Distro, string Description, bool Favorite,
    OpenMode Mode, IReadOnlyList<ProjectCommand> Commands, string DefaultCommand, DateTimeOffset? Opened)
{
    public ProjectCommand? Default => Commands.FirstOrDefault(command => command.Id == DefaultCommand) ?? Commands.FirstOrDefault();
    public bool Same(Project? other) => other is not null && this with { Commands = other.Commands } == other && Commands.SequenceEqual(other.Commands);
}

/// <param name="Terminal">auto, windows-terminal hoặc console, như bản X-Launch riêng.</param>
/// <param name="Parent">Nơi đặt kho mã mới tải về.</param>
public sealed record LaunchOptions(string Terminal = "auto", bool KeepOpen = true, string Parent = "~");

public sealed record LaunchBook(IReadOnlyList<Project> Projects, LaunchOptions Options);

/// <summary>
/// Danh sách dự án của X-Launch. Dùng chung config.json với bản X-Launch riêng, nên chỉ sửa đúng phần mình biết
/// và giữ mọi trường khác. Bản riêng từ chối cả tệp nếu một dự án sai luật, vì vậy luật ở đây phải chặt bằng nó.
/// </summary>
public sealed partial class ProjectBook(string folder)
{
    const int MostProjects = 200, MostCommands = 24, MostBytes = 2 * 1024 * 1024;
    static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.Create(UnicodeRanges.All) };

    string ConfigFile => Path.Combine(folder, "config.json");

    public static string DefaultFolder =>
        Environment.GetEnvironmentVariable("XE_DESKTOP_DATA") is { Length: > 0 } custom ? Path.Combine(custom, "x-launch") :
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AI-Launch");

    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9_-]{0,79}\z")]
    private static partial Regex Identifier { get; }
    [GeneratedRegex(@"\A#[0-9A-Fa-f]{6}\z")]
    private static partial Regex Color { get; }

    public LaunchBook Load()
    {
        var root = Read();
        try
        {
            var options = root["settings"] as JsonObject;
            return new([.. Projects(root).OfType<JsonObject>().Select(Parse)],
                new(Text(options, "terminal") is { Length: > 0 } terminal ? terminal : "auto", options?["keepOpen"]?.GetValue<bool>() ?? true,
                Text(options, "defaultProjectPath").Trim() is { Length: > 0 } parent ? parent : "~"));
        }
        catch (Exception ex) when (IsBadShape(ex)) { throw Broken(ex); }
    }

    public void Add(Project project)
    {
        project = Clean(project);
        Check(project);
        Change(projects => projects.Add(Entry(project)));
    }

    static JsonObject Entry(Project project, string color = "", string icon = "")
    {
        var made = new JsonObject
        {
            ["id"] = project.Id, ["color"] = Color.IsMatch(color) ? color : "#8af0c2", ["icon"] = icon.Length is > 0 and <= 40 ? icon : "terminal",
            ["lastOpened"] = project.Opened is { } opened ? Stamp(opened) : "",
        };
        foreach (var (name, value) in Fields(project)) made[name] = value;
        return made;
    }

    static string Stamp(DateTimeOffset time) => time.UtcDateTime.ToString("o", CultureInfo.InvariantCulture);

    // ---- Nhập và xuất ----

    /// <summary>Ghi cả danh sách ra một tệp mà bản X-Launch riêng cũng nhập được.</summary>
    internal byte[] ExportBytes() => System.Text.Encoding.UTF8.GetBytes(Read().ToJsonString(new(Json) { WriteIndented = true }));

    public void Export(string path)
    {
        string text = Read().ToJsonString(new(Json) { WriteIndented = true });
        LocalFiles.Writable(path);
        try { File.WriteAllText(path, text); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new LaunchProblem("Chưa xuất được. " + ex.Message); }
    }

    /// <summary>
    /// Thêm dự án chưa có và cập nhật dự án trùng mã. Dự án khác và mọi cài đặt giữ nguyên.
    /// Chỉ lấy những trường đã biết, và một dự án sai thì không nhập gì, vì bản riêng từ chối cả tệp nếu có một chỗ sai.
    /// </summary>
    public (int Added, int Changed, Action Undo) Import(string path) => ImportText(() =>
    {
        if (new FileInfo(path).Length > MostBytes) throw new LaunchProblem("Tệp vượt quá 2 MB nên không phải danh sách của X-Launch.");
        return File.ReadAllText(path);
    });

    internal (int Added, int Changed, Action Undo) ImportText(Func<string> read)
    {
        (Project Project, JsonObject Entry)[] incoming;
        try
        {
            var root = JsonNode.Parse(read()) as JsonObject;
            root = root?["config"] as JsonObject ?? root;
            if (root?["projects"] is not JsonArray list || root["version"]?.GetValue<int>() != 1) throw new FormatException();
            ValidateSettings(root);
            if (list.Count == 0) throw new LaunchProblem("Danh sách trong tệp đang trống.");
            if (list.Count > MostProjects) throw new LaunchProblem("Chưa nhập gì. Tệp có " + list.Count + " dự án, danh sách chỉ chứa được " + MostProjects + ".");
            incoming = [.. list.Select(Incoming)];
        }
        catch (Exception ex) when (ex is JsonException || IsBadShape(ex)) { throw new LaunchProblem("Tệp này không phải danh sách dự án xuất từ X-Launch."); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new LaunchProblem("Không đọc được tệp. " + ex.Message); }
        foreach (var (project, _) in incoming)
            try { Check(project); }
            catch (LaunchProblem ex) { throw new LaunchProblem("Chưa nhập gì. Dự án “" + project.Name + "” trong tệp không hợp lệ: " + ex.Message); }
        if (incoming.DistinctBy(item => item.Project.Id).Count() < incoming.Length) throw new LaunchProblem("Chưa nhập gì. Trong tệp có hai dự án trùng mã.");

        List<string> added = [];
        List<JsonNode> replaced = [];
        Dictionary<string, JsonNode> imported = [];
        Change(projects =>
        {
            foreach (var (project, entry) in incoming)
            {
                if (Find(projects, project.Id) is not { } saved)
                {
                    projects.Add(entry);
                    added.Add(project.Id);
                    imported.Add(project.Id, entry.DeepClone());
                }
                else if (!Parse(saved).Same(project with { Opened = Parse(saved).Opened }))
                {
                    replaced.Add(saved.DeepClone());
                    foreach (var (name, value) in Fields(project)) saved[name] = value;
                    imported.Add(project.Id, saved.DeepClone());
                }
            }
        });
        return (added.Count, replaced.Count, () => Change(projects =>
        {
            foreach (var (id, expected) in imported)
                if (!JsonNode.DeepEquals(Find(projects, id), expected))
                    throw new LaunchProblem("Một dự án vừa nhập đã bị sửa hoặc xóa ở nơi khác. Chưa hoàn tác dự án nào.");
            foreach (string id in added) if (Find(projects, id) is { } found) projects.Remove(found);
            foreach (var old in replaced) if (Find(projects, Text((JsonObject)old, "id")) is { } found) projects[projects.IndexOf(found)] = old.DeepClone();
        }));
    }

    /// <summary>Đọc chặt hơn <see cref="Parse"/>: chỗ nào bản riêng sẽ từ chối thì cũng không đoán hộ.</summary>
    static (Project, JsonObject) Incoming(JsonNode? node)
    {
        if (node is not JsonObject item || item["commands"] is not JsonArray commands || commands.Any(command => command is not JsonObject) ||
            Text(item, "launcherMode") is not ("" or "terminal" or "command" or "editor" or "folder")) throw new FormatException();
        var project = Parse(item);
        var made = Entry(project, Text(item, "color"), Text(item, "icon"));
        // Trang này không dùng, nhưng thiếu nó thì dự án đã ẩn sẽ hiện lại ở bản riêng.
        if (item["showOnLauncher"] is { } shown) made["showOnLauncher"] = shown.GetValue<bool>();
        return (project, made);
    }

    /// <summary>
    /// Chỉ ghi những trường đã đổi so với <paramref name="before"/>, vì bản X-Launch riêng có thể vừa sửa trường khác.
    /// Cả hai bên cùng sửa một trường thì dừng lại, không bên nào bị ghi đè lặng lẽ.
    /// </summary>
    public void Update(Project before, Project after)
    {
        after = Clean(after);
        Check(after);
        Change(projects =>
        {
            var saved = Find(projects, before.Id) ?? throw new LaunchProblem("Dự án này vừa bị bỏ khỏi danh sách ở nơi khác.");
            var now = Fields(Parse(saved));
            var old = Fields(before);
            foreach (var (name, value) in Fields(after))
            {
                if (JsonNode.DeepEquals(value, old[name]) || JsonNode.DeepEquals(value, now[name])) continue;
                if (!JsonNode.DeepEquals(now[name], old[name])) throw new LaunchProblem("Dự án này vừa được sửa ở nơi khác. Bấm Huỷ rồi sửa lại trên bản mới.");
                saved[name] = value;
            }
            // Lệnh và lệnh mặc định là hai trường, ghép lại có thể không còn khớp nhau.
            Check(Parse(saved));
        });
    }

    static Dictionary<string, JsonNode> Fields(Project project) => new()
    {
        ["name"] = project.Name, ["path"] = project.Path, ["distro"] = project.Distro, ["description"] = project.Description,
        ["favorite"] = project.Favorite, ["launcherMode"] = project.Mode.ToString().ToLowerInvariant(),
        ["commands"] = new JsonArray([.. project.Commands.Select(command =>
            (JsonNode)new JsonObject { ["id"] = command.Id, ["label"] = command.Label, ["command"] = command.Command })]),
        ["defaultCommandId"] = project.DefaultCommand,
    };

    /// <summary>Trả về cách đưa dự án vào lại đúng chỗ cũ.</summary>
    public Action Remove(string id)
    {
        JsonNode? removed = null;
        int index = 0;
        Change(projects =>
        {
            if (Find(projects, id) is not { } found) return;
            index = projects.IndexOf(found);
            projects.RemoveAt(index);
            removed = found;
        });
        return () => Change(projects =>
        {
            if (removed is not null && Find(projects, id) is null) projects.Insert(Math.Min(index, projects.Count), removed.DeepClone());
        });
    }

    /// <summary>Chỉ ghi cài đặt đã đổi so với <paramref name="before"/>, vì bản X-Launch riêng có thể vừa sửa cài đặt khác.</summary>
    public void Save(LaunchOptions before, LaunchOptions after)
    {
        if (after.Parent != before.Parent) CheckFolder(after.Parent);
        ChangeRoot(root =>
        {
            if (root["settings"] is not JsonObject settings) root["settings"] = settings = new JsonObject { ["theme"] = "dark" };
            if (after.Terminal != before.Terminal || settings["terminal"] is null) settings["terminal"] = after.Terminal;
            if (after.KeepOpen != before.KeepOpen || settings["keepOpen"] is null) settings["keepOpen"] = after.KeepOpen;
            if (after.Parent != before.Parent || settings["defaultProjectPath"] is null) settings["defaultProjectPath"] = after.Parent;
        });
    }

    public void MarkOpened(string id, DateTimeOffset now) => Change(projects =>
    {
        if (Find(projects, id) is { } found) found["lastOpened"] = Stamp(now);
    }, backup: false);

    // ---- Đọc và ghi tệp ----

    static void ValidateSettings(JsonObject root)
    {
        if (!root.TryGetPropertyValue("settings", out var node)) return;
        if (node is not JsonObject settings) throw new FormatException();
        foreach (string key in new[] { "terminal", "theme", "defaultProjectPath" })
            if (settings.TryGetPropertyValue(key, out var text) && text?.GetValueKind() != JsonValueKind.String)
                throw new FormatException();
        if (settings.TryGetPropertyValue("keepOpen", out var keep) &&
            keep?.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False)) throw new FormatException();
    }

    static JsonArray Projects(JsonObject root)
    {
        if (root["projects"] is JsonArray found) return found;
        if (root.ContainsKey("projects")) throw new FormatException();
        var made = new JsonArray();
        root["projects"] = made;
        return made;
    }

    static JsonObject? Find(JsonArray projects, string id) => projects.OfType<JsonObject>().FirstOrDefault(project => Text(project, "id") == id);

    static string Text(JsonObject? from, string name) => from?[name]?.GetValue<string>() ?? "";

    /// <summary>Đọc như bản riêng đọc: bỏ khoảng trắng thừa, thiếu lệnh mặc định thì lấy lệnh đầu.</summary>
    static Project Parse(JsonObject saved) => Clean(new(
        Text(saved, "id"), Text(saved, "name"), Text(saved, "path"), Text(saved, "distro"), Text(saved, "description"),
        saved["favorite"]?.GetValue<bool>() ?? false,
        Enum.TryParse<OpenMode>(Text(saved, "launcherMode"), ignoreCase: true, out var mode) && Enum.IsDefined(mode) ? mode : OpenMode.Terminal,
        [.. (saved["commands"] as JsonArray ?? []).OfType<JsonObject>().Select(command => new ProjectCommand(Text(command, "id"), Text(command, "label"), Text(command, "command")))],
        Text(saved, "defaultCommandId"),
        DateTimeOffset.TryParse(Text(saved, "lastOpened"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var opened) ? opened : null));

    static Project Clean(Project project) => project with
    {
        Name = project.Name.Trim(), Path = project.Path.Trim(), Distro = project.Distro.Trim(),
        Commands = [.. project.Commands.Select(command => command with { Label = command.Label.Trim(), Command = command.Command.Replace("\r\n", "\n") })],
        DefaultCommand = project.DefaultCommand.Length > 0 ? project.DefaultCommand : project.Commands.FirstOrDefault()?.Id ?? "",
    };

    /// <summary>Tệp là JSON nhưng sai kiểu, hoặc một khoá bị ghi hai lần.</summary>
    static bool IsBadShape(Exception ex) => ex is InvalidOperationException or FormatException or ArgumentException;

    LaunchProblem Broken(Exception ex) => new("Không đọc được " + ConfigFile + ". Tệp được giữ nguyên. " + ex.Message);

    JsonObject Read()
    {
        try
        {
            var file = new FileInfo(ConfigFile);
            if (!file.Exists) return new JsonObject
            {
                ["version"] = 1, ["projects"] = new JsonArray(),
                ["settings"] = new JsonObject { ["terminal"] = "auto", ["keepOpen"] = true, ["theme"] = "dark", ["defaultProjectPath"] = "~" },
            };
            if (file.Length > MostBytes) throw new LaunchProblem(ConfigFile + " vượt quá 2 MB. Tệp được giữ nguyên.");
            var root = JsonNode.Parse(File.ReadAllText(ConfigFile))?.AsObject() ?? throw new JsonException("Tệp trống.");
            if (root["version"]?.GetValue<int>() != 1) throw new JsonException("Phiên bản cấu hình chưa được hỗ trợ.");
            ValidateSettings(root);
            HashSet<string> ids = [];
            foreach (var item in Projects(root))
            {
                if (item is not JsonObject project || !ids.Add(Text(project, "id"))) throw new FormatException();
                if (project.TryGetPropertyValue("commands", out var commands) &&
                    (commands is not JsonArray list || list.Any(command => command is not JsonObject)))
                    throw new FormatException();
                _ = Parse(project);
            }
            return root;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException || IsBadShape(ex)) { throw Broken(ex); }
    }

    /// <summary>Bản X-Launch riêng giữ cấu hình trong bộ nhớ và ghi đè cả tệp, nên lúc nó mở thì không ghi từ đây.</summary>
    void Change(Action<JsonArray> change, bool backup = true) => ChangeRoot(root => change(Projects(root)), backup);

    void ChangeRoot(Action<JsonObject> change, bool backup = true)
    {
        LocalFiles.Writable(folder);
        using var single = Hold();
        // Luôn đọc lại, vì bản kia có thể vừa sửa rồi đóng.
        var root = Read();
        try
        {
            int before = Projects(root).Count;
            change(root);
            if (Projects(root).Count is var after && after > before && after > MostProjects) throw new LaunchProblem("Danh sách chỉ chứa được " + MostProjects + " dự án. Bỏ bớt để thêm.");
        }
        catch (Exception ex) when (IsBadShape(ex)) { throw Broken(ex); }
        byte[] bytes = Encoding.UTF8.GetBytes(root.ToJsonString(Json));
        if (bytes.Length > MostBytes) throw new LaunchProblem("Danh sách dự án vượt quá 2 MB nên chưa lưu. Rút gọn các lệnh dài.");
        string temporary = ConfigFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(folder);
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            if (File.Exists(ConfigFile)) File.Replace(temporary, ConfigFile, backup ? Path.Combine(folder, "config.backup.json") : null, ignoreMetadataErrors: true);
            else File.Move(temporary, ConfigFile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new LaunchProblem("Không ghi được " + ConfigFile + ". " + ex.Message); }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    Mutex Hold()
    {
        Mutex? held = null;
        try
        {
            held = new Mutex(false, MutexName(folder), out bool alone);
            if (alone) return held;
        }
        // Bản riêng chạy bằng quyền quản trị thì khoá của nó không cho mở, nhưng vẫn là đang mở.
        catch (UnauthorizedAccessException) { }
        held?.Dispose();
        throw new LaunchProblem("Bản X-Launch riêng đang chạy nên chưa lưu được. Bấm nút Thoát ở góc dưới bên trái của nó rồi thử lại.");
    }

    /// <summary>Đúng tên khoá mà bản X-Launch riêng của bộ cài cũ giữ suốt lúc cửa sổ của nó mở.</summary>
    internal static string MutexName(string folder) =>
        @"Local\AILaunch-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(folder).ToLowerInvariant())))[..24];

    // ---- Luật chung với bản X-Launch riêng của bộ cài cũ ----

    static bool OneLine(string text) => text.IndexOfAny(['\0', '\r', '\n']) < 0;

    static void CheckFolder(string path)
    {
        if (path.Length > 2048 || !OneLine(path) || path != "~" && path is not ['/', ..] and not ['~', '/', ..])
            throw new LaunchProblem(@"Nhập thư mục đầy đủ, ví dụ C:\X-Enterprise, /home/ten/du-an hoặc ~/du-an.");
    }

    internal static void Check(Project project)
    {
        if (!Identifier.IsMatch(project.Id)) throw new LaunchProblem("Mã dự án không hợp lệ.");
        if (project.Name.Length is 0 or > 80 || !OneLine(project.Name)) throw new LaunchProblem("Tên dự án cần có từ 1 đến 80 ký tự.");
        if (project.Description.Length > 400) throw new LaunchProblem("Mô tả dài tối đa 400 ký tự.");
        CheckFolder(project.Path);
        if (project.Distro.Length > 128 || !OneLine(project.Distro) || project.Distro.IndexOfAny([';', '"', '/', '\\']) >= 0 || project.Distro.StartsWith('-'))
            throw new LaunchProblem("Tên bản Linux không hợp lệ.");
        if (project.Commands.Count is 0 or > MostCommands) throw new LaunchProblem("Mỗi dự án cần có từ 1 đến " + MostCommands + " lệnh.");
        foreach (var command in project.Commands)
        {
            if (!Identifier.IsMatch(command.Id)) throw new LaunchProblem("Mã lệnh không hợp lệ.");
            if (command.Label.Length is 0 or > 60 || !OneLine(command.Label)) throw new LaunchProblem("Tên lệnh cần có từ 1 đến 60 ký tự.");
            if (string.IsNullOrWhiteSpace(command.Command) || command.Command.Contains('\0') || Encoding.UTF8.GetByteCount(command.Command) > 8192)
                throw new LaunchProblem("Lệnh “" + command.Label + "” đang trống hoặc dài quá 8.192 byte.");
        }
        if (project.Commands.Select(command => command.Id).Distinct().Count() != project.Commands.Count) throw new LaunchProblem("Có hai lệnh trùng mã.");
        if (project.Commands.All(command => command.Id != project.DefaultCommand)) throw new LaunchProblem("Chọn một lệnh mặc định.");
    }
}
