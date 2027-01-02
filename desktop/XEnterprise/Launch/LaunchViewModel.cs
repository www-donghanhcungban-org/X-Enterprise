using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using XEnterprise.Cleanup;
using XEnterprise.Records;
using XEnterprise.Services;
using XEnterprise.ViewModels;

namespace XEnterprise.Launch;

/// <summary>Một dòng trong danh sách dự án.</summary>
public sealed partial class ProjectRow(Project project) : ObservableObject
{
    public Project Project { get; } = project;
    public string Name => Project.Name;
    public string Path => ProjectPath.Show(Project.Path);
    public string OpenLabel => "Mở " + Name + ": " + LaunchViewModel.ModeName(Project);

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}

/// <summary>Máy chủ hoặc công cụ trong danh sách. Máy chủ và trợ lý hồ sơ có trang riêng, thứ khác bấm là mở.</summary>
public sealed partial class ToolRow(LocalTool tool) : ObservableObject
{
    public LocalTool Tool { get; } = tool;
    public string Name => Tool.Name;
    public string Detail => Tool.IsReady ? Tool.Detail : "Thiếu tệp kết nối";
    public string OpenLabel => "Mở " + Tool.Name;
    public bool HasPage => Tool.IsServer || Tool.IsRecords;
    public bool CanOpen => Tool.IsServer && Tool.IsReady;
    public string Label => HasPage ? Name : OpenLabel;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}

public sealed record CommandRow(ProjectCommand Command, bool IsDefault, bool IsMissing);

/// <summary>Thứ đang hiện ở trang giữa của X-Launch.</summary>
public enum LaunchPart { Project, Server, Records, Cleaning }

/// <summary>Trang X-Launch: danh sách dự án ở thanh bên, dự án đang chọn ở giữa.</summary>
public sealed partial class LaunchViewModel : ObservableObject
{
    readonly ProjectBook book;
    readonly ILauncher launcher;
    readonly Action<string> showFolder;
    readonly Action<string, string?, Action?> toast;
    IReadOnlyList<Project> projects = [];
    IReadOnlyList<LocalTool> tools = [];
    LaunchOptions options = new();
    IReadOnlyList<string> missing = [];

    internal LaunchViewModel(ProjectBook book, ILauncher launcher, IStudio studio, Action<string> showFolder, Action<string, string?, Action?> toast)
    {
        this.book = book;
        this.launcher = launcher;
        this.showFolder = showFolder;
        this.toast = toast;
        Cleanup = new(launcher.HostsAsync, new MergedWork(launcher.PullsAsync, () => DateTimeOffset.UtcNow), toast);
        Server = new(this);
        Records = new(studio, showFolder, text => CopyRequested?.Invoke(text), toast);
    }

    // ---- Phần đang hiện ----

    public ServerViewModel Server { get; }
    public RecordsViewModel Records { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsProject), nameof(IsServer), nameof(IsRecords), nameof(IsCleaning))]
    public partial LaunchPart Part { get; private set; }
    partial void OnPartChanged(LaunchPart oldValue, LaunchPart newValue)
    {
        if (oldValue == LaunchPart.Records) Records.Leave();
        Mark();
    }
    public bool IsProject => Part == LaunchPart.Project;
    public bool IsServer => Part == LaunchPart.Server;
    public bool IsRecords => Part == LaunchPart.Records;
    public bool IsCleaning => Part == LaunchPart.Cleaning;

    /// <summary>Về lại dự án đang chọn.</summary>
    [RelayCommand]
    public void ShowProjects() => Part = LaunchPart.Project;

    /// <summary>Hiện trang của một máy chủ hoặc của trợ lý hồ sơ.</summary>
    public void ShowTool(LocalTool tool)
    {
        Cancel();
        if (tool.IsServer) Server.Show(tool, Qwen);
        Part = tool.IsServer ? LaunchPart.Server : LaunchPart.Records;
        if (tool.IsRecords) Records.Enter(tool.Folder);
        Mark();
    }

    /// <summary>Ứng dụng vừa sang trang này hoặc sang trang khác. Việc tra hồ sơ không chạy tiếp ở chỗ khuất.</summary>
    internal void OnShown(bool shown)
    {
        if (!shown) Records.Leave();
        else if (IsRecords && tools.FirstOrDefault(tool => tool.IsRecords) is { } records) Records.Enter(records.Folder);
    }

    // ---- Dọn nhánh ----

    public CleanupViewModel Cleanup { get; }

    [RelayCommand]
    public void Clean()
    {
        Cancel();
        Part = LaunchPart.Cleaning;
        // Lần đầu thì quét luôn. Các lần sau giữ kết quả cũ cho tới khi bấm Quét.
        if (Cleanup.Summary.Length == 0 && !Cleanup.IsBusy) _ = Cleanup.ScanAsync();
    }

    // ---- Danh sách ----

    /// <summary>Tiêu đề nhóm và dự án, theo thứ tự hiển thị.</summary>
    public ObservableCollection<object> Rows { get; } = [];
    public bool NothingFound => Rows.Count == 0 && Search.Trim().Length > 0;

    [ObservableProperty]
    public partial string Search { get; set; } = "";
    partial void OnSearchChanged(string value) => Rebuild();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem), nameof(IsEmpty), nameof(ShowProject), nameof(ShowEditor))]
    public partial string? Problem { get; private set; }
    public bool HasProblem => Problem is not null;
    public bool IsEmpty => !HasProblem && Selected is null && Editor is null;

    /// <summary>Đọc lại tệp, vì bản X-Launch riêng có thể vừa sửa nó.</summary>
    [RelayCommand]
    public void Reload()
    {
        var before = projects;
        var toolsBefore = tools;
        tools = launcher.Tools();
        try
        {
            (projects, options) = book.Load();
            Problem = null;
            ShowOptions();
        }
        catch (LaunchProblem ex)
        {
            projects = [];
            Problem = ex.Message;
        }
        SyncTools();
        // Dựng lại danh sách làm mất tiêu điểm bàn phím, nên chỉ làm khi có thay đổi.
        if (projects.Count != before.Count || !projects.Zip(before).All(pair => pair.First.Same(pair.Second)) ||
            !tools.Select(Seen).SequenceEqual(toolsBefore.Select(Seen))) Show(Selected?.Id);
        static (string, string, bool) Seen(LocalTool tool) => (tool.Id, tool.Detail, tool.IsReady);
    }

    LocalTool? Qwen => tools.FirstOrDefault(tool => tool.Id == LocalTools.Qwen);

    /// <summary>Trang đang hiện theo đúng tệp trên máy. Máy chủ vừa bị xoá khỏi cấu hình thì về lại dự án.</summary>
    void SyncTools()
    {
        if (IsServer)
        {
            if (tools.FirstOrDefault(tool => tool.Id == Server.Tool?.Id) is { } server) Server.Show(server, Qwen);
            else ShowProjects();
        }
        else if (IsRecords && !tools.Any(tool => tool.IsRecords)) ShowProjects();
    }

    /// <summary>Chọn lại đúng dự án sau khi danh sách đổi. Lần đầu thì chọn dự án mở gần nhất.</summary>
    void Show(string? id)
    {
        Selected = projects.FirstOrDefault(project => project.Id == id) ?? projects.OrderByDescending(project => project.Opened).FirstOrDefault();
        Rebuild();
    }

    void Rebuild()
    {
        string wanted = Vietnamese.Fold(Search.Trim());
        var found = projects.Where(project => Vietnamese.Fold(project.Name + " " + ProjectPath.Show(project.Path) + " " + project.Path + " " + project.Description).Contains(wanted)).ToArray();
        Rows.Clear();
        Add("Yêu thích", found.Where(project => project.Favorite).OrderBy(project => project.Name, StringComparer.Create(Vietnamese.Culture, ignoreCase: true)));
        Add("Mở gần đây", found.Where(project => !project.Favorite && project.Opened is not null).OrderByDescending(project => project.Opened));
        Add("Dự án khác", found.Where(project => !project.Favorite && project.Opened is null));
        foreach (var group in tools.Where(tool => (tool.IsReady || tool.IsServer) && Vietnamese.Fold(tool.Name + " " + tool.Detail).Contains(wanted)).GroupBy(tool => tool.Group))
        {
            Rows.Add(new GroupHeader(group.Key));
            foreach (var tool in group) Rows.Add(new ToolRow(tool));
        }
        Mark();
        OnPropertyChanged(nameof(NothingFound));

        void Add(string title, IEnumerable<Project> group)
        {
            bool first = true;
            foreach (var project in group)
            {
                if (first) Rows.Add(new GroupHeader(title));
                first = false;
                Rows.Add(new ProjectRow(project));
            }
        }
    }

    /// <summary>Tô dòng của thứ đang hiện ở trang giữa. Đang thêm dự án mới hoặc dọn nhánh thì không dòng nào được tô.</summary>
    void Mark()
    {
        string? shown = !IsProject || Editor is { IsNew: true } ? null : Selected?.Id;
        foreach (var row in Rows.OfType<ProjectRow>()) row.IsSelected = row.Project.Id == shown;
        foreach (var row in Rows.OfType<ToolRow>()) row.IsSelected = IsServer && row.Tool.Id == Server.Tool?.Id || IsRecords && row.Tool.IsRecords;
    }

    // ---- Dự án đang chọn ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Commands), nameof(ShownPath), nameof(HasDescription), nameof(Facts), nameof(IsEmpty), nameof(ShowProject),
        nameof(IsTerminal), nameof(IsCommand), nameof(IsEditor), nameof(IsFolder), nameof(CommandLabel))]
    public partial Project? Selected { get; private set; }
    partial void OnSelectedChanging(Project? oldValue, Project? newValue)
    {
        if (oldValue is null || newValue is null || oldValue.Id != newValue.Id || !oldValue.Commands.SequenceEqual(newValue.Commands)) missing = [];
    }
    partial void OnSelectedChanged(Project? value) => Mark();

    public bool ShowProject => !HasProblem && Selected is not null && Editor is null;
    public string ShownPath => ProjectPath.Show(Selected?.Path ?? "");
    public bool HasDescription => Selected?.Description.Length > 0;
    public IReadOnlyList<CommandRow> Commands => [.. (Selected?.Commands ?? []).Select(command => new CommandRow(command, command == Selected!.Default, missing.Contains(command.Id)))];
    public string CommandLabel => "Chạy " + (Selected?.Default?.Label ?? "lệnh");
    public string Facts => string.Join("  ·  ", new[]
    {
        Selected is { Distro.Length: > 0 } project ? project.Distro : "",
        Selected?.Opened is { } opened ? "Mở lần cuối " + opened.ToLocalTime().ToString("HH:mm, dd/MM/yyyy", Vietnamese.Culture) : "Chưa mở lần nào",
    }.Where(fact => fact.Length > 0));

    // Cách mở mặc định của dự án là nút nổi bật.
    public bool IsTerminal => Selected?.Mode == OpenMode.Terminal;
    public bool IsCommand => Selected?.Mode == OpenMode.Command;
    public bool IsEditor => Selected?.Mode == OpenMode.Editor;
    public bool IsFolder => Selected?.Mode == OpenMode.Folder;

    internal static string ModeName(Project project) => project.Mode switch
    {
        OpenMode.Command => "chạy " + project.Default?.Label,
        OpenMode.Editor => "VS Code",
        OpenMode.Folder => "xem tệp",
        _ => "terminal",
    };

    public void Select(Project project)
    {
        Cancel();
        ShowProjects();
        Selected = project;
    }

    // ---- Mở ----

    /// <summary>Việc đang chạy, để nút không bị bấm hai lần khi WSL còn khởi động.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenCommand), nameof(RunCommand), nameof(TestCommand))]
    public partial string? Working { get; private set; }
    partial void OnWorkingChanged(string? value) => Server.Refresh();
    bool IsIdle => Working is null;
    internal TimeSpan Pause { get; set; } = TimeSpan.FromSeconds(1);

    [RelayCommand(CanExecute = nameof(IsIdle))]
    public Task OpenAsync(OpenMode mode) => Selected is { } project ? LaunchAsync(project, mode, project.Default) : Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(IsIdle))]
    public Task RunAsync(ProjectCommand command) => Selected is { } project ? LaunchAsync(project, OpenMode.Command, command) : Task.CompletedTask;

    /// <summary>Mở ngay từ danh sách bằng cách mặc định của dự án.</summary>
    public Task OpenDefaultAsync(Project project)
    {
        Select(project);
        return LaunchAsync(project, project.Mode, project.Default);
    }

    async Task LaunchAsync(Project project, OpenMode mode, ProjectCommand? command)
    {
        if (!IsIdle) return;
        // Lấy bản mới nhất, để không chạy lệnh cũ khi tệp vừa được sửa ở nơi khác.
        Reload();
        if (projects.FirstOrDefault(found => found.Id == project.Id) is not { } fresh) { toast(Problem ?? "Dự án này không còn trong danh sách.", null, null); return; }
        project = fresh;
        if (command is { Id: var wanted } && (command = fresh.Commands.FirstOrDefault(found => found.Id == wanted)) is null && mode == OpenMode.Command) { toast("Lệnh này vừa bị bỏ.", null, null); return; }
        Working = "Đang mở " + project.Name + "…";
        string? folder = null;
        try
        {
            switch (mode)
            {
                case OpenMode.Folder: folder = await launcher.FolderAsync(project); break;
                case OpenMode.Editor: await launcher.EditorAsync(project); break;
                case OpenMode.Command when command is null: throw new LaunchProblem("Dự án này chưa có lệnh nào. Bấm Sửa để thêm.");
                default: await launcher.TerminalAsync(project, mode == OpenMode.Command ? command : null, options); break;
            }
        }
        catch (LaunchProblem ex) { Working = null; toast(ex.Message, null, null); return; }
        // Không ghi được giờ mở thì dự án vẫn đã mở, không đáng báo lỗi.
        try { book.MarkOpened(project.Id, DateTimeOffset.UtcNow); Reload(); }
        catch (LaunchProblem) { }
        if (folder is not null) showFolder(folder);
        // Terminal mở xong gần như tức thì. Chờ thêm để bấm đúp không mở hai cửa sổ. Tính từ lúc này,
        // không từ lúc bấm: lần bấm thứ hai xếp hàng khi giao diện đang bận ghi vẫn phải bị bỏ qua.
        else await Task.Delay(Pause);
        Working = null;
    }

    /// <summary>Xem thư mục còn đó và chương trình của từng lệnh đã cài chưa. Không chạy lệnh nào.</summary>
    [RelayCommand(CanExecute = nameof(IsIdle))]
    public async Task TestAsync()
    {
        if (Selected is not { } project) return;
        Working = "Đang kiểm tra " + project.Name + "…";
        try
        {
            var found = await launcher.MissingAsync(project);
            string[] names = [.. project.Commands.Where(command => found.Contains(command.Id)).Select(command => command.Label)];
            toast(names.Length == 0 ? "Thư mục và mọi lệnh đều sẵn sàng." : "Chưa cài trong Linux: " + string.Join(", ", names) + ".", null, null);
            if (Selected?.Id != project.Id) return;
            missing = found;
            OnPropertyChanged(nameof(Commands));
        }
        catch (LaunchProblem ex) { toast(ex.Message, null, null); }
        finally { Working = null; }
    }

    /// <param name="withQwen">Mở terminal Qwen trước, rồi tới <paramref name="tool"/>. Hai cửa sổ không nối với nhau.</param>
    public async Task OpenToolAsync(LocalTool tool, bool withQwen = false)
    {
        if (Working is { } busy) { toast(busy + " Đợi xong rồi mở.", null, null); return; }
        // Tệp cấu hình hoặc tập lệnh có thể vừa đổi từ lúc danh sách được dựng.
        Reload();
        if (tools.FirstOrDefault(found => found.Id == tool.Id) is not { } fresh) { toast(tool.Name + " không còn trong danh sách.", null, null); return; }
        if (!fresh.IsReady) { toast("Chưa mở được " + tool.Name + ". Thiếu " + string.Join(", ", fresh.Missing) + ".", null, null); return; }
        var qwen = withQwen ? Qwen : null;
        if (withQwen && ServerViewModel.WhyNoQwen(qwen) is { } why) { toast(why, null, null); return; }
        Working = "Đang mở " + tool.Name + "…";
        bool chatting = false;
        try
        {
            if (qwen is not null) { launcher.OpenTool(qwen, options); chatting = true; }
            launcher.OpenTool(fresh, options);
            // Trang giữa có thể đang hiện một dự án khác, nên báo rõ thứ vừa mở.
            toast("Đã mở terminal cho " + (chatting ? "Qwen và " : "") + tool.Name + ".", null, null);
            await Task.Delay(Pause);
        }
        catch (LaunchProblem ex) { toast((chatting ? "Đã mở Qwen nhưng chưa mở được SSH. Thử lại bằng nút SSH. " : "") + ex.Message, null, null); }
        finally { Working = null; }
    }

    [RelayCommand]
    public void EditServers()
    {
        try { launcher.EditServers(); }
        catch (LaunchProblem ex) { toast(ex.Message, null, null); }
    }

    [RelayCommand]
    public void MakeShortcut(ProjectCommand command)
    {
        if (Selected is not { } project) return;
        try { launcher.CreateShortcut(project, command); toast("Đã tạo lối tắt “" + project.Name + " - " + command.Label + "” trên màn hình nền.", null, null); }
        catch (LaunchProblem ex) { toast(ex.Message, null, null); }
    }

    public event Action<string>? CopyRequested;

    [RelayCommand]
    public async Task CopyLineAsync(ProjectCommand command)
    {
        if (Selected is not { } project) return;
        CopyRequested?.Invoke(await launcher.LineAsync(project, command));
        toast("Đã sao chép lệnh " + command.Label + ". Dán vào PowerShell để chạy.", null, null);
    }

    // ---- Cài đặt ----

    static readonly string[] Terminals = ["auto", "windows-terminal", "console"];

    public int TerminalIndex
    {
        get => Math.Max(0, Array.IndexOf(Terminals, options.Terminal));
        set { if (value >= 0 && value != TerminalIndex) Save(options with { Terminal = Terminals[value] }); }
    }

    public bool KeepOpen
    {
        get => options.KeepOpen;
        set { if (value != options.KeepOpen) Save(options with { KeepOpen = value }); }
    }

    string? typed;

    /// <summary>Thư mục điền sẵn khi tải kho mã mới. Nhập kiểu Windows hay Linux đều được.</summary>
    public string Parent
    {
        get => typed ?? ProjectPath.Show(options.Parent);
        set
        {
            if (value == Parent) return;
            // Ô chỉ vẽ lại khi giá trị thật sự đổi, nên nhận nguyên văn trước rồi mới trả về bản gọn.
            typed = value;
            OnPropertyChanged();
            typed = null;
            Save(options with { Parent = ProjectPath.Parse(value).Path is { Length: > 0 } path ? path : "~" });
        }
    }

    void ShowOptions()
    {
        OnPropertyChanged(nameof(TerminalIndex));
        OnPropertyChanged(nameof(KeepOpen));
        OnPropertyChanged(nameof(Parent));
    }

    void Save(LaunchOptions changed)
    {
        // Công tắc chỉ vẽ lại khi giá trị thật sự đổi. Nhận giá trị mới trước, để khi không ghi được thì việc trả về có tác dụng.
        var before = options;
        options = changed;
        ShowOptions();
        try { book.Save(before, changed); }
        catch (LaunchProblem ex) { toast(ex.Message, null, null); }
        Reload();
    }

    public void Export(string path)
    {
        try { book.Export(path); toast("Đã xuất danh sách ra " + System.IO.Path.GetFileName(path) + ". Tệp có cả nội dung các lệnh.", null, null); }
        catch (LaunchProblem ex) { toast(ex.Message, null, null); }
    }

    internal void ExportTo(XDataRoot store, XDataRoot.FolderRef folder, string name)
    {
        try
        {
            store.CreateFile(folder, name, book.ExportBytes());
            toast("Đã lưu " + name + " trong x-workspaces. Tệp chứa cả nội dung lệnh.", null, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or LaunchProblem)
        { toast("Chưa thể xuất danh sách vào x-workspaces.", null, null); }
    }

    internal void ImportFrom(XDataRoot store, XDataRoot.FileRef file) =>
        ApplyImport(() => book.ImportText(() => System.Text.Encoding.UTF8.GetString(store.Read(file, 2 * 1024 * 1024)).TrimStart('\uFEFF')));

    public void Import(string path) => ApplyImport(() => book.Import(path));

    void ApplyImport(Func<(int Added, int Changed, Action Undo)> import)
    {
        (int Added, int Changed, Action Undo) done;
        try { done = import(); }
        catch (LaunchProblem ex) { toast(ex.Message, null, null); return; }
        string? id = Selected?.Id;
        Reload();
        if (done.Added + done.Changed == 0) { toast("Mọi dự án trong tệp đã có sẵn, không có gì thay đổi.", null, null); return; }
        string[] parts = [.. done.Added > 0 ? ["thêm " + done.Added + " dự án"] : Array.Empty<string>(), .. done.Changed > 0 ? ["cập nhật " + done.Changed + " dự án"] : Array.Empty<string>()];
        toast("Đã " + string.Join(", ", parts) + ".", "Hoàn tác", () => Restore(done.Undo, id));
    }

    // ---- Sửa danh sách ----

    [RelayCommand]
    public void ToggleFavorite()
    {
        if (Selected is { } project) Try(() => book.Update(project, project with { Favorite = !project.Favorite }), project.Id);
    }

    [RelayCommand]
    public void Remove()
    {
        if (Selected is not { } project) return;
        Action? restore = null;
        if (Try(() => restore = book.Remove(project.Id), null))
            toast("Đã bỏ “" + project.Name + "” khỏi danh sách. Thư mục trên máy vẫn còn.", "Hoàn tác", () => Restore(restore!, project.Id));
    }

    void Restore(Action restore, string? id)
    {
        try { restore(); }
        // Chưa đưa lại được thì vẫn còn nút để thử tiếp.
        catch (LaunchProblem ex) { toast(ex.Message, "Hoàn tác", () => Restore(restore, id)); return; }
        Reload();
        Show(id);
    }

    /// <param name="editor">Biểu mẫu đang lưu, nơi hiện lỗi. Không có thì lỗi hiện ở thông báo nổi.</param>
    bool Try(Action change, string? show, ProjectEditor? editor = null)
    {
        try { change(); }
        catch (LaunchProblem ex)
        {
            if (editor is null) toast(ex.Message, null, null);
            else editor.Problem = ex.Message;
            Reload();
            return false;
        }
        Reload();
        Show(show);
        return true;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditing), nameof(ShowEditor), nameof(ShowProject), nameof(IsEmpty))]
    public partial ProjectEditor? Editor { get; private set; }
    partial void OnEditorChanged(ProjectEditor? value)
    {
        if (value is not null) ShowProjects();
        Mark();
    }
    public bool IsEditing => Editor is not null;
    public bool ShowEditor => IsEditing && !HasProblem;

    [RelayCommand]
    public void Edit() { if (Selected is { } project) Editor = new ProjectEditor(project, options.Parent); }

    [RelayCommand]
    public void Add()
    {
        if (HasProblem) return;
        Cancel();
        Editor = new ProjectEditor(null, options.Parent);
    }

    [RelayCommand]
    public Task StoreAsync()
    {
        if (Editor is not { } editor) return Task.CompletedTask;
        editor.Problem = null;
        var project = editor.Read();
        if (editor.IsNew && editor.Url.Trim() is { Length: > 0 } url) return DownloadAsync(editor, project, url);
        if (Try(() => { if (editor.IsNew) book.Add(project); else book.Update(editor.Start, project); }, project.Id, editor)) Editor = null;
        return Task.CompletedTask;
    }

    /// <summary>Tên kho đang tải ở nền. Trong lúc đó vẫn mở và sửa được dự án khác.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDownloading))]
    public partial string? Downloading { get; private set; }
    public bool IsDownloading => Downloading is not null;

    async Task DownloadAsync(ProjectEditor editor, Project project, string url)
    {
        try
        {
            if (IsDownloading) throw new LaunchProblem("Đang tải một kho mã khác. Đợi xong rồi tải tiếp.");
            ProjectBook.Check(project);
            RepoClone.Check(url, project.Path);
        }
        catch (LaunchProblem ex) { editor.Problem = ex.Message; return; }
        Editor = null;
        Downloading = "Đang tải " + project.Name + " về. Kho lớn có thể mất vài phút.";
        try
        {
            string distro = await launcher.CloneAsync(project, url);
            // Đã tải xong. Nếu bước ghi danh sách hỏng thì lần Lưu sau chỉ ghi, không tải lại.
            editor.Url = "";
            if (distro.Length > 0) editor.Distro = distro;
            book.Add(editor.Read());
            Reload();
            toast("Đã tải xong " + project.Name + ".", "Xem", () => { if (projects.FirstOrDefault(found => found.Id == project.Id) is { } added) Select(added); });
        }
        catch (LaunchProblem ex)
        {
            // Người dùng có thể đang ở trang khác nên vẫn báo nổi. Lý do cũng nằm lại trong biểu mẫu.
            editor.Problem = ex.Message;
            if (Editor is null && !IsRecords) { Editor = editor; toast(ex.Message, null, null); }
            // Đang sửa dự án khác hoặc đang tra hồ sơ thì không chen ngang.
            else toast(ex.Message, "Mở lại", () => { Cancel(); Editor = editor; });
        }
        finally { Downloading = null; }
    }

    /// <summary>Đóng phần sửa. Có thay đổi thì vẫn lấy lại được.</summary>
    [RelayCommand]
    public void Cancel()
    {
        if (Editor is not { } editor) return;
        Editor = null;
        if (editor.IsChanged) toast("Đã bỏ phần đang sửa.", "Sửa tiếp", () => { Cancel(); Editor = editor; });
    }
}

public sealed partial class CommandDraft : ObservableObject
{
    public required string Id { get; init; }
    [ObservableProperty]
    public partial string Label { get; set; } = "";
    [ObservableProperty]
    public partial string Command { get; set; } = "";
    [ObservableProperty]
    public partial bool IsDefault { get; set; }
}

/// <summary>Bản nháp của một dự án. Chỉ thành thật khi bấm Lưu.</summary>
public sealed partial class ProjectEditor : ObservableObject
{
    readonly Project start, untouched;
    readonly string parent;
    internal Project Start => start;

    /// <summary>Lý do chưa lưu được, hiện cạnh nút Lưu tới lần bấm Lưu sau.</summary>
    [ObservableProperty]
    public partial string? Problem { get; internal set; }

    internal ProjectEditor(Project? project, string parent)
    {
        this.parent = parent;
        IsNew = project is null;
        start = project ?? new Project(NewId(), "", "", "", "", false, OpenMode.Terminal,
            [new("codex", "Codex", "codex"), new("claude", "Claude Code", "claude")], "codex", null);
        Name = start.Name;
        Path = ProjectPath.Show(start.Path);
        Description = start.Description;
        Distro = start.Distro;
        ModeIndex = (int)start.Mode;
        foreach (var command in start.Commands)
            Commands.Add(new CommandDraft { Id = command.Id, Label = command.Label, Command = command.Command, IsDefault = command == start.Default });
        untouched = Read();
    }

    static string NewId() => Guid.NewGuid().ToString("N");

    public bool IsNew { get; }
    public string Heading => IsNew ? "Thêm dự án" : "Sửa " + start.Name;
    public ObservableCollection<CommandDraft> Commands { get; } = [];

    /// <summary>Địa chỉ kho mã cần tải về trước khi thêm. Để trống khi thư mục đã có sẵn.</summary>
    [ObservableProperty]
    public partial string Url { get; set; } = "";
    partial void OnUrlChanged(string oldValue, string newValue)
    {
        // Chỉ điền hộ khi người dùng chưa tự gõ đường dẫn khác. Xoá địa chỉ thì giữ đường dẫn, vì thư mục đó có thể đã có sẵn.
        if (newValue.Trim().Length > 0 && (Path.Length == 0 || Path == Suggest(oldValue))) Path = Suggest(newValue);
        string Suggest(string url) => ProjectPath.Show(RepoClone.Suggest(url, parent));
    }

    [ObservableProperty]
    public partial string Name { get; set; }
    [ObservableProperty]
    public partial string Path { get; set; }
    [ObservableProperty]
    public partial string Description { get; set; }
    [ObservableProperty]
    public partial string Distro { get; set; }
    [ObservableProperty]
    public partial int ModeIndex { get; set; }

    [RelayCommand]
    public void AddCommand() => Commands.Add(new CommandDraft { Id = NewId(), IsDefault = Commands.Count == 0 });

    [RelayCommand]
    public void RemoveCommand(CommandDraft command)
    {
        Commands.Remove(command);
        if (command.IsDefault && Commands.Count > 0) Commands[0].IsDefault = true;
    }

    internal bool IsChanged => Url.Trim().Length > 0 || !Read().Same(untouched);

    internal Project Read()
    {
        var (path, distro) = ProjectPath.Parse(Path);
        string name = Name.Trim();
        return start with
        {
            // Chưa đặt tên thì lấy tên thư mục.
            Name = name.Length > 0 ? name : path.Split('/')[^1].Trim('~', ' '),
            Path = path, Distro = distro ?? Distro.Trim(), Description = Description.Trim(), Mode = (OpenMode)Math.Max(0, ModeIndex),
            Commands = [.. Commands.Select(command => new ProjectCommand(command.Id, command.Label.Trim(), command.Command.Replace("\r\n", "\n")))],
            DefaultCommand = Commands.FirstOrDefault(command => command.IsDefault)?.Id ?? "",
        };
    }
}
