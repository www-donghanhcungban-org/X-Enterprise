using System.Diagnostics;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using XEnterprise.Cleanup;
using XEnterprise.Launch;
using XEnterprise.Services;
using XEnterprise.ViewModels;

namespace XEnterprise.Tests;

/// <summary>Ghi lại việc được yêu cầu, không mở gì trên máy.</summary>
sealed class FakeLauncher : ILauncher
{
    public List<string> Opened { get; } = [];
    public string? Problem { get; set; }
    public string Folder { get; set; } = "";
    public TaskCompletionSource? Gate { get; set; }

    async Task Note(string text)
    {
        if (Gate is not null) await Gate.Task;
        if (Problem is not null) throw new LaunchProblem(Problem);
        Opened.Add(text);
    }

    public Task TerminalAsync(Project project, ProjectCommand? command, LaunchOptions options) => Note(project.Name + " terminal " + (command?.Command ?? "-") + (options.KeepOpen ? "" : " đóng"));
    public Task EditorAsync(Project project) => Note(project.Name + " editor");
    public async Task<string> FolderAsync(Project project) { await Note(project.Name + " folder"); return Folder; }
    public IReadOnlyList<string> Missing { get; set; } = [];
    public List<LocalTool> Local { get; } = [];
    public IReadOnlyList<LocalTool> Tools() => [.. Local];
    /// <summary>Mã công cụ không mở được, những thứ khác vẫn mở.</summary>
    public string? Broken { get; set; }
    public void OpenTool(LocalTool tool, LaunchOptions options)
    {
        if (Problem is not null || Broken == tool.Id) throw new LaunchProblem(Problem ?? "Chưa mở được " + tool.Program + ".");
        Opened.Add("công cụ " + tool.Id);
    }
    public int Starts { get; private set; }
    public Task StartQwenAsync(LocalTool qwen) { Starts++; return Note("khởi động " + qwen.Id); }
    public void EditServers() => Opened.Add("sửa máy chủ");
    public List<IGitHost> Hosts { get; } = [];
    public List<MergedPull>? Pulls { get; set; } = [];
    public Task<IReadOnlyList<IGitHost>> HostsAsync() => Task.FromResult<IReadOnlyList<IGitHost>>([.. Hosts]);
    public Task<IReadOnlyList<MergedPull>?> PullsAsync(string repository) => Task.FromResult<IReadOnlyList<MergedPull>?>(Pulls);
    public async Task<IReadOnlyList<string>> MissingAsync(Project project) { await Note(project.Name + " kiểm"); return Missing; }
    public async Task<string> CloneAsync(Project project, string url) { await Note(url + " > " + project.Path); return "Ubuntu-24.04"; }
    public Task<string> LineAsync(Project project, ProjectCommand command) => Task.FromResult(SystemLauncher.Line("Ubuntu", project.Path, command.Command));
    public void CreateShortcut(Project project, ProjectCommand command) => Opened.Add("lối tắt " + Shortcut.FileName(project, command) + " " + Shortcut.Arguments(project, command));
}

[Collection("ui")]
public class LaunchTests
{
    /// <summary>Đúng dạng tệp bản X-Launch riêng đang ghi, kèm các trường trang này không hiện.</summary>
    internal const string Saved = """
        {"version":1,"projects":[
        {"id":"x-hub","name":"X-Hub","description":"Hub MCP cục bộ","path":"/home/ten/x-hub","distro":"Ubuntu","color":"#adbcff","icon":"cube","favorite":false,"showOnLauncher":false,"launcherMode":"command",
         "commands":[{"id":"codex","label":"Codex","command":"codex"},{"id":"dev","label":"Dev server","command":"npm run dev"}],"defaultCommandId":"dev","lastOpened":"2026-12-20T03:00:00.0000000Z"},
        {"id":"ban-ve","name":"Bản vẽ","description":"","path":"/mnt/c/Du an/Ban ve","distro":"","color":"#8af0c2","icon":"layers","favorite":true,"launcherMode":"terminal",
         "commands":[{"id":"claude","label":"Claude Code","command":"claude"}],"defaultCommandId":"claude","lastOpened":""}],
        "settings":{"terminal":"auto","keepOpen":false,"theme":"ocean","defaultProjectPath":"~/projects"}}
        """;

    static string ConfigFile(Host host) => Path.Combine(host.LaunchFolder, "config.json");
    static JsonNode Config(Host host) => JsonNode.Parse(File.ReadAllText(ConfigFile(host)))!;
    static JsonNode Entry(Host host, string id) => Config(host)["projects"]!.AsArray().First(project => (string)project!["id"]! == id)!;

    static void Seed(Host host, string text = Saved)
    {
        Directory.CreateDirectory(host.LaunchFolder);
        File.WriteAllText(ConfigFile(host), text);
    }

    static Task Run(Func<Host, LaunchViewModel, Task> test, Action<Host>? prepare = null, double width = 1180) => Host.Run(async host =>
    {
        host.Model.Launch.Pause = TimeSpan.FromMilliseconds(50);
        await test(host, host.Model.Launch);
    }, width: width, prepare: prepare ?? (host => Seed(host)), page: AppPage.Launch);

    static Task Run(Action<Host, LaunchViewModel> test, Action<Host>? prepare = null, double width = 1180) =>
        Run((host, launch) => { test(host, launch); return Task.CompletedTask; }, prepare, width);

    static string[] Rows(LaunchViewModel launch) => [.. launch.Rows.Select(row => row is GroupHeader header ? "# " + header.Title : ((ProjectRow)row).Name)];
    static Button Button(Host host, string content) => host.Window.GetVisualDescendants().OfType<Button>().First(button => button.IsEffectivelyVisible && (button.Content as string) == content);
    static void Click(Host host, Control control) => host.Click(control);
    static string[] Marked(Host host) => [.. host.Find<ProjectList>("Projects").GetVisualDescendants().OfType<Button>()
        .Where(button => button.IsEffectivelyVisible && button.Classes.Contains("current")).Select(button => Avalonia.Automation.AutomationProperties.GetName(button)!)];

    [Fact]
    public Task The_page_lists_the_saved_projects() => Run((host, launch) =>
    {
        Assert.Equal(["# Yêu thích", "Bản vẽ", "# Mở gần đây", "X-Hub"], Rows(launch));
        Assert.Equal("X-Hub", launch.Selected!.Name);
        Assert.Equal("Chạy Dev server", launch.CommandLabel);
        Assert.Equal(@"C:\Du an\Ban ve", launch.Rows.OfType<ProjectRow>().First().Path);
        launch.Search = "ban ve";
        Assert.Equal(["# Yêu thích", "Bản vẽ"], Rows(launch));
        launch.Search = "không có";
        Assert.True(launch.NothingFound);
    });

    [Fact]
    public Task A_new_machine_is_not_told_that_nothing_matches() => Run((host, launch) =>
    {
        Assert.Empty(launch.Rows);
        Assert.False(launch.NothingFound);
        launch.Search = "x";
        Assert.True(launch.NothingFound);
    }, host => host.Launcher.Local.Add(ServerTests.Qwen(@"C:\ai\AI.ps1")));

    [Fact]
    public Task Enter_opens_the_usual_way_and_only_touches_the_time() => Run(async (host, launch) =>
    {
        var before = Config(host);
        host.Press(Key.Enter);
        await Host.Until(() => host.Launcher.Opened.Count == 1 && launch.Working is null);
        Assert.Equal(["X-Hub terminal npm run dev đóng"], host.Launcher.Opened);
        var after = Config(host);
        Assert.NotEqual((string)before["projects"]![0]!["lastOpened"]!, (string)after["projects"]![0]!["lastOpened"]!);
        after["projects"]![0]!["lastOpened"] = (string)before["projects"]![0]!["lastOpened"]!;
        Assert.True(JsonNode.DeepEquals(before, after));
        Assert.False(File.Exists(Path.Combine(host.LaunchFolder, "config.backup.json")));
    });

    [Fact]
    public Task Every_way_goes_to_its_own_place() => Run(async (host, launch) =>
    {
        await launch.OpenAsync(OpenMode.Terminal);
        await launch.OpenAsync(OpenMode.Editor);
        await launch.RunAsync(launch.Selected!.Commands[0]);
        Assert.Equal(["X-Hub terminal - đóng", "X-Hub editor", "X-Hub terminal codex đóng"], host.Launcher.Opened);
        host.Launcher.Folder = host.Folder;
        int tabs = host.Model.Files.Tabs.Count;
        await launch.OpenAsync(OpenMode.Folder);
        await Host.Until(() => host.Model.IsFiles && host.Model.Files.Current.Path == host.Folder);
        Assert.Equal(tabs + 1, host.Model.Files.Tabs.Count);
    });

    [Fact]
    public Task A_second_press_waits_for_the_first() => Run(async (host, launch) =>
    {
        // Mở xong tức thì vẫn không nhận lần bấm thứ hai của một cú bấm đúp.
        launch.Pause = TimeSpan.FromMilliseconds(300);
        var quick = launch.OpenAsync(OpenMode.Terminal);
        await launch.OpenDefaultAsync(launch.Selected!);
        await quick;
        Assert.Single(host.Launcher.Opened);
        host.Launcher.Opened.Clear();
        host.Launcher.Gate = new TaskCompletionSource();
        var first = launch.OpenAsync(OpenMode.Terminal);
        Assert.False(launch.OpenCommand.CanExecute(OpenMode.Terminal));
        await launch.OpenDefaultAsync(launch.Selected!);
        host.Launcher.Gate.SetResult();
        await first;
        Assert.Single(host.Launcher.Opened);
        Assert.True(launch.OpenCommand.CanExecute(OpenMode.Terminal));
    });

    [Fact]
    public Task A_failure_is_told_and_not_counted_as_opened() => Run(async (host, launch) =>
    {
        string before = File.ReadAllText(ConfigFile(host));
        host.Launcher.Problem = "Máy chưa có WSL.";
        await launch.OpenAsync(OpenMode.Terminal);
        Assert.Equal("Máy chưa có WSL.", host.Model.Toast);
        Assert.Null(launch.Working);
        Assert.Equal(before, File.ReadAllText(ConfigFile(host)));
    });

    [Fact]
    public Task Adding_a_windows_folder_keeps_the_file_valid_for_the_old_app() => Run((host, launch) =>
    {
        host.Press(Key.N, RawInputModifiers.Control);
        Assert.True(launch.IsEditing);
        // Con trỏ đã ở ô Thư mục.
        host.Window.GetVisualDescendants().OfType<TextBox>().First(box => box.IsFocused).Text = "\"D:\\Du an\\Nha may\\\"";
        Host.Settle();
        Click(host, Button(host, "Lưu"));
        Assert.False(launch.IsEditing);
        Assert.Equal("Nha may", launch.Selected!.Name);
        var saved = Entry(host, launch.Selected.Id);
        Assert.Equal("/mnt/d/Du an/Nha may", (string)saved["path"]!);
        Assert.Equal("terminal", (string)saved["launcherMode"]!);
        // Bản riêng đòi đủ các trường này, thiếu một trường là nó từ chối cả tệp.
        foreach (string field in new[] { "color", "icon", "distro", "description", "defaultCommandId", "lastOpened" }) Assert.NotNull(saved[field]);
        Assert.Equal(2, saved["commands"]!.AsArray().Count);
        Assert.True(File.Exists(Path.Combine(host.LaunchFolder, "config.backup.json")));
    });

    [Fact]
    public Task Editing_keeps_what_this_page_does_not_know() => Run((host, launch) =>
    {
        launch.Edit();
        var editor = launch.Editor!;
        editor.Name = "X-Hub mới";
        editor.AddCommand();
        editor.Commands[^1].Label = "Kiểm";
        editor.Commands[^1].Command = "npm test\r\nnpm run lint";
        editor.RemoveCommand(editor.Commands.First(command => command.IsDefault));
        launch.StoreCommand.Execute(null);
        var saved = Entry(host, "x-hub");
        Assert.Equal("X-Hub mới", (string)saved["name"]!);
        Assert.Equal("#adbcff", (string)saved["color"]!);
        Assert.False((bool)saved["showOnLauncher"]!);
        Assert.Equal("codex", (string)saved["defaultCommandId"]!);
        Assert.Equal("npm test\nnpm run lint", (string)saved["commands"]![1]!["command"]!);
        Assert.Equal("ocean", (string)Config(host)["settings"]!["theme"]!);
    });

    [Fact]
    public Task A_bad_entry_never_reaches_the_file() => Run((host, launch) =>
    {
        string before = File.ReadAllText(ConfigFile(host));
        launch.Edit();
        launch.Editor!.Path = "du-an";
        launch.StoreCommand.Execute(null);
        Assert.True(launch.IsEditing);
        Assert.StartsWith("Nhập thư mục đầy đủ", launch.Editor.Problem);
        launch.Editor.Path = "~/du-an";
        launch.Editor.Commands[0].Command = " ";
        launch.StoreCommand.Execute(null);
        Assert.Contains("Codex", launch.Editor.Problem);
        foreach (var command in launch.Editor.Commands.ToArray()) launch.Editor.RemoveCommand(command);
        launch.StoreCommand.Execute(null);
        Assert.StartsWith("Mỗi dự án cần có", launch.Editor.Problem);
        Assert.Null(host.Model.Toast);
        Assert.Equal(before, File.ReadAllText(ConfigFile(host)));
    });

    [Fact]
    public Task A_refused_save_says_why_beside_the_button() => Run(async (host, launch) =>
    {
        launch.Edit();
        for (int i = 0; i < 4; i++) launch.Editor!.AddCommand();
        Host.Settle();
        // Nhiều lệnh tới đâu thì nút Lưu vẫn nằm trong cửa sổ, bên phải nút Huỷ.
        var (save, cancel, problem) = (Button(host, "Lưu"), Button(host, "Huỷ"), host.Find<TextBlock>("EditProblem"));
        Point At(Control control) => control.TranslatePoint(default, host.Window)!.Value;
        Assert.InRange(At(save).Y, 600, 780 - save.Bounds.Height);
        Assert.True(At(save).X > At(cancel).X);
        Click(host, save);
        Assert.True(launch.IsEditing);
        Assert.Equal(launch.Editor!.Problem, problem.Text);
        Assert.True(problem.IsEffectivelyVisible && problem.Text!.Length > 0);
        Assert.False(host.Model.HasToast);
        await StudioTests.Look(host, "launch-11-refused");
        foreach (var command in launch.Editor.Commands.Skip(2).ToArray()) launch.Editor.RemoveCommand(command);
        Click(host, save);
        Assert.False(launch.IsEditing || save.IsEffectivelyVisible);
    });

    [Fact]
    public Task Only_the_place_on_screen_is_marked() => Run(async (host, launch) =>
    {
        Assert.Equal(["X-Hub"], Marked(host));
        host.Press(Key.N, RawInputModifiers.Control);
        Assert.Empty(Marked(host));
        launch.Search = "x";
        Host.Settle();
        Assert.Empty(Marked(host));
        launch.Search = "";
        host.Press(Key.Escape);
        Assert.Equal(["X-Hub"], Marked(host));

        Click(host, Button(host, "Dọn nhánh"));
        Assert.True(launch.IsCleaning);
        Assert.Empty(Marked(host));
        Assert.Contains("current", Button(host, "Dọn nhánh").Classes);
        Assert.DoesNotContain("current", Button(host, "Dự án").Classes);
        await Host.Until(() => !launch.Cleanup.IsBusy);
        // Quét xong thì Enter là quét lại.
        Assert.True(host.Find<Button>("ScanButton").IsFocused);
        Click(host, Button(host, "Dự án"));
        Assert.False(launch.IsCleaning);
        Assert.Equal(["X-Hub"], Marked(host));
        Assert.True(host.Find<Button>("WayCommand").IsFocused);

        launch.Edit();
        Host.Settle();
        Assert.Equal(["X-Hub"], Marked(host));
    });

    [Fact]
    public Task Escape_drops_the_draft_but_it_can_come_back() => Run((host, launch) =>
    {
        launch.Edit();
        host.Press(Key.Escape);
        Assert.False(launch.IsEditing);
        Assert.Null(host.Model.Toast);
        launch.Edit();
        launch.Editor!.Name = "Tên khác";
        host.Press(Key.Escape);
        Assert.False(launch.IsEditing);
        host.Model.RunToast();
        Assert.Equal("Tên khác", launch.Editor!.Name);
    });

    [Fact]
    public Task Removing_can_be_undone_in_place() => Run((host, launch) =>
    {
        var before = Config(host);
        launch.Remove();
        Assert.Equal(["# Yêu thích", "Bản vẽ"], Rows(launch));
        Assert.Equal("Bản vẽ", launch.Selected!.Name);
        host.Model.RunToast();
        Assert.True(JsonNode.DeepEquals(before, Config(host)));
        Assert.Equal("X-Hub", launch.Selected!.Name);
    });

    [Fact]
    public Task A_repository_is_downloaded_before_it_joins_the_list() => Run(async (host, launch) =>
    {
        launch.Add();
        var editor = launch.Editor!;
        editor.Url = "https://github.com/ten/kho-moi.git";
        Assert.Equal("~/projects/kho-moi/kho-moi", editor.Path);
        editor.Url = "git@github.com:ten/khac";
        Assert.Equal("~/projects/khac/khac", editor.Path);
        // Đường dẫn tự gõ thì không bị điền đè.
        editor.Path = "/a/khac/khac";
        editor.Url = "https://github.com/ten/kho-moi.git";
        Assert.Equal("/a/khac/khac", editor.Path);

        // Đường dẫn điền sẵn phải còn nguyên khi thử lại hay khi xoá địa chỉ để dùng thư mục đã có.
        editor.Path = "";
        editor.Url = "git@github.com:ten/khac.git";
        Assert.Equal("~/projects/khac/khac", editor.Path);

        host.Launcher.Problem = "Git không tải được.";
        await launch.StoreAsync();
        Assert.Same(editor, launch.Editor);
        Assert.Equal(2, Config(host)["projects"]!.AsArray().Count);

        host.Launcher.Problem = null;
        // Tải xong mà chưa ghi được danh sách: lần Lưu sau chỉ ghi, không tải lại vào thư mục đã có.
        using (new Mutex(false, ProjectBook.MutexName(host.LaunchFolder))) await launch.StoreAsync();
        Assert.True(launch.IsEditing);
        await launch.StoreAsync();
        Assert.False(launch.IsEditing);
        Assert.Equal(["git@github.com:ten/khac.git > ~/projects/khac/khac"], host.Launcher.Opened);
        Assert.Equal(("khac", "~/projects/khac/khac", "Ubuntu-24.04"), (launch.Selected!.Name, launch.Selected.Path, launch.Selected.Distro));
    });

    [Fact]
    public Task A_download_runs_behind_and_never_interrupts() => Run(async (host, launch) =>
    {
        host.Launcher.Gate = new TaskCompletionSource();
        launch.Add();
        var editor = launch.Editor!;
        editor.Url = "https://github.com/ten/kho.git";
        var download = launch.StoreAsync();
        Assert.False(launch.IsEditing);
        Assert.Contains("Đang tải kho", launch.Downloading);
        Host.Settle();

        // Trong lúc tải: đóng cửa sổ được hỏi lại, kho thứ hai phải đợi, dự án khác vẫn sửa được.
        host.Window.Close();
        Assert.True(host.Window.IsVisible);
        Assert.Contains("Đóng lần nữa", host.Model.Toast);
        launch.Add();
        launch.Editor!.Url = "https://github.com/ten/hai.git";
        await launch.StoreAsync();
        Assert.StartsWith("Đang tải một kho mã khác", launch.Editor.Problem);
        launch.Editor.Url = "";
        launch.Cancel();
        launch.Edit();
        launch.Editor!.Description = "đang gõ dở";

        host.Launcher.Problem = "Git không tải được.";
        host.Launcher.Gate.SetResult();
        await download;
        Assert.Equal("đang gõ dở", launch.Editor!.Description);
        Assert.Equal("Mở lại", host.Model.ToastAction);
        host.Model.RunToast();
        Assert.Same(editor, launch.Editor);
        // Thông báo nổi đã tắt, lý do vẫn nằm trong biểu mẫu.
        Assert.Equal("Git không tải được.", launch.Editor!.Problem);

        host.Launcher.Problem = null;
        host.Launcher.Gate = new TaskCompletionSource();
        download = launch.StoreAsync();
        launch.Select(launch.Rows.OfType<ProjectRow>().First(row => row.Name == "Bản vẽ").Project);
        host.Launcher.Gate.SetResult();
        await download;
        Assert.Equal("Bản vẽ", launch.Selected!.Name);
        host.Model.RunToast();
        Assert.Equal("kho", launch.Selected.Name);
        Assert.False(launch.IsDownloading);
    });

    [Fact]
    public Task A_check_marks_the_commands_that_are_not_installed() => Run(async (host, launch) =>
    {
        host.Launcher.Missing = ["codex"];
        await launch.TestAsync();
        Assert.Equal("Chưa cài trong Linux: Codex.", host.Model.Toast);
        Assert.Equal([true, false], launch.Commands.Select(row => row.IsMissing));
        launch.Select(launch.Rows.OfType<ProjectRow>().First().Project);
        Assert.DoesNotContain(launch.Commands, row => row.IsMissing);
        host.Launcher.Missing = [];
        await launch.TestAsync();
        Assert.StartsWith("Thư mục và mọi lệnh đều sẵn sàng", host.Model.Toast);
    });

    [Fact]
    public Task Options_are_shared_with_the_old_app() => Run((host, launch) =>
    {
        host.Model.IsSettingsOpen = true;
        Host.Settle();
        var choice = host.Find<ComboBox>("TerminalChoice");
        choice.SelectedIndex = 2;
        var keep = host.Window.GetVisualDescendants().OfType<ToggleSwitch>().First(toggle => Avalonia.Automation.AutomationProperties.GetName(toggle) == "Giữ cửa sổ khi lệnh xong");
        keep.IsChecked = true;
        var settings = Config(host)["settings"]!;
        Assert.Equal(("console", true, "ocean"), ((string)settings["terminal"]!, (bool)settings["keepOpen"]!, (string)settings["theme"]!));
        using var other = new Mutex(false, ProjectBook.MutexName(host.LaunchFolder));
        choice.SelectedIndex = 1;
        Host.Settle();
        Assert.StartsWith("Bản X-Launch riêng đang chạy", host.Model.Toast);
        Assert.Equal(2, launch.TerminalIndex);
        Assert.Equal(2, choice.SelectedIndex);
        keep.IsChecked = false;
        Host.Settle();
        Assert.True(launch.KeepOpen);
        Assert.True(keep.IsChecked);
    });

    [Fact]
    public Task Changing_one_option_keeps_what_the_old_app_just_changed() => Run((host, launch) =>
    {
        var config = Config(host);
        config["settings"]!["defaultProjectPath"] = "~/vua-doi";
        config["settings"]!["terminal"] = "windows-terminal";
        File.WriteAllText(ConfigFile(host), config.ToJsonString());
        bool keep = !launch.KeepOpen;
        launch.KeepOpen = keep;
        var settings = Config(host)["settings"]!;
        Assert.Equal(("~/vua-doi", "windows-terminal", keep), ((string)settings["defaultProjectPath"]!, (string)settings["terminal"]!, (bool)settings["keepOpen"]!));
        Assert.Equal(("~/vua-doi", 1), (launch.Parent, launch.TerminalIndex));
    });

    [Fact]
    public Task The_folder_for_new_repositories_is_kept_the_linux_way() => Run((host, launch) =>
    {
        host.Model.IsSettingsOpen = true;
        Host.Settle();
        var box = host.Find<TextBox>("ParentFolder");
        Assert.Equal("~/projects", box.Text);
        // Rời ô thì mới lưu, và ô hiện lại đúng thứ đã lưu.
        Type(@"C:\Du an\");
        Assert.Equal("/mnt/c/Du an", (string)Config(host)["settings"]!["defaultProjectPath"]!);
        Assert.Equal(@"C:\Du an", box.Text);
        Type(@"C:\Du an\\");
        Assert.Equal(@"C:\Du an", box.Text);
        Type("du-an");
        Assert.StartsWith("Nhập thư mục đầy đủ", host.Model.Toast);
        Assert.Equal(@"C:\Du an", box.Text);
        Assert.Equal("/mnt/c/Du an", (string)Config(host)["settings"]!["defaultProjectPath"]!);
        launch.Add();
        launch.Editor!.Url = "https://github.com/ten/kho.git";
        Assert.Equal(@"C:\Du an\kho\kho", launch.Editor.Path);
        Type("");
        Assert.Equal("~", box.Text);
        // Đóng Cài đặt khi con trỏ còn trong ô cũng tính là đã nhập.
        box.Focus();
        box.Text = "~/khac";
        host.Model.IsSettingsOpen = false;
        Host.Settle();
        Assert.Equal("~/khac", (string)Config(host)["settings"]!["defaultProjectPath"]!);

        void Type(string text)
        {
            box.Focus();
            box.Text = text;
            host.Find<ComboBox>("TerminalChoice").Focus();
            Host.Settle();
        }
    });

    [Fact]
    public Task A_command_is_copied_as_one_line() => Run(async (host, launch) =>
    {
        List<string> copied = [];
        host.Model.CopyRequested += copied.Add;
        Click(host, host.Window.GetVisualDescendants().OfType<Button>().First(button => button.IsEffectivelyVisible && Avalonia.Automation.AutomationProperties.GetName(button) == "Sao chép để chạy trong PowerShell"));
        await Host.Until(() => copied.Count == 1);
        Assert.Equal("wsl.exe --distribution Ubuntu --exec bash -lic 'cd -- ''/home/ten/x-hub'' && eval -- ''codex'''", copied[0]);
        Assert.Equal("Đã sao chép lệnh Codex. Dán vào PowerShell để chạy.", host.Model.Toast);
        Assert.Empty(host.Launcher.Opened);
    });

    [Fact]
    public Task A_list_moves_to_another_machine_and_back() => Run((host, launch) =>
    {
        string file = Path.Combine(host.Folder, "ra.json");
        launch.Export(file);
        Assert.StartsWith("Đã xuất danh sách ra ra.json.", host.Model.Toast);
        // Xuất nguyên vẹn, kể cả trường trang này không hiện, để bản riêng nhập lại được.
        Assert.True(JsonNode.DeepEquals(Config(host), JsonNode.Parse(File.ReadAllText(file))));
        launch.Import(file);
        Assert.StartsWith("Mọi dự án trong tệp đã có sẵn", host.Model.Toast);

        launch.Remove();
        launch.Select(launch.Rows.OfType<ProjectRow>().Single().Project);
        launch.ToggleFavorite();
        string before = Config(host).ToJsonString();
        launch.Import(file);
        Assert.Equal("Đã thêm 1 dự án, cập nhật 1 dự án.", host.Model.Toast);
        Assert.Equal(["# Yêu thích", "Bản vẽ", "# Mở gần đây", "X-Hub"], Rows(launch));
        Assert.Equal(("#adbcff", "cube", "2026-12-20T03:00:00.0000000Z"), ((string)Entry(host, "x-hub")["color"]!, (string)Entry(host, "x-hub")["icon"]!, (string)Entry(host, "x-hub")["lastOpened"]!));
        host.Model.RunToast();
        Assert.Equal(before, Config(host).ToJsonString());
        Assert.Equal(["# Dự án khác", "Bản vẽ"], Rows(launch));
    });

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public Task ImportGuardChecksWholeBatch(int index, bool remove) => Run((host, _) =>
    {
        var root = Config(host);
        var list = root["projects"]!.AsArray();
        list[0]!["name"] = "Đã đổi";
        list.RemoveAt(1);
        var extra = list[0]!.DeepClone();
        extra["id"] = "ngoai";
        list.Add(extra);
        Seed(host, root.ToJsonString());
        string file = Path.Combine(host.Folder, "nhập.json");
        File.WriteAllText(file, Saved);
        var batch = new ProjectBook(host.LaunchFolder).Import(file);
        Assert.Equal((1, 1), (batch.Added, batch.Changed));
        var other = new ProjectBook(host.LaunchFolder);
        string id = index == 0 ? "x-hub" : index == 1 ? "ban-ve" : "ngoai";
        if (remove) other.Remove(id);
        else other.MarkOpened(id, DateTimeOffset.UnixEpoch);
        if (index == 2)
        {
            batch.Undo();
            Assert.Equal(2, other.Load().Projects.Count);
            Assert.Equal(DateTimeOffset.UnixEpoch, other.Load().Projects.Single(p => p.Id == id).Opened);
            Assert.Equal("Đã đổi", other.Load().Projects[0].Name);
            return;
        }
        var before = File.ReadAllBytes(ConfigFile(host));
        string backup = Path.Combine(host.LaunchFolder, "config.backup.json");
        var previous = File.ReadAllBytes(backup);
        Assert.Throws<LaunchProblem>(batch.Undo);
        Assert.Equal(before, File.ReadAllBytes(ConfigFile(host)));
        Assert.Equal(previous, File.ReadAllBytes(backup));
    });

    [Theory]
    [InlineData("projects", "{}")]
    [InlineData("projects", "null")]
    [InlineData("projects", "[null]")]
    [InlineData("settings", "[]")]
    [InlineData("settings", """{"keepOpen":"false"}""")]
    public Task ImportGuardRejectsInvalidConfig(string key, string value) => Run((host, _) =>
    {
        var book = new ProjectBook(host.LaunchFolder);
        var options = book.Load().Options;
        var root = Config(host);
        root[key] = JsonNode.Parse(value);
        Seed(host, root.ToJsonString());
        var before = File.ReadAllBytes(ConfigFile(host));
        string file = Path.Combine(host.Folder, "nhập.json");
        File.WriteAllText(file, Saved);
        string backup = Path.Combine(host.LaunchFolder, "config.backup.json");
        File.WriteAllText(backup, "cũ");
        Assert.Throws<LaunchProblem>(() => book.Save(options, options with { KeepOpen = true }));
        Assert.Throws<LaunchProblem>(() => book.Import(file));
        Assert.Equal(before, File.ReadAllBytes(ConfigFile(host)));
        Assert.Equal("cũ", File.ReadAllText(backup));
        Seed(host, """{"version":1}""");
        book.Save(options, options with { KeepOpen = true });
        Assert.Empty(book.Load().Projects);
    });

    [Fact]
    public Task Importing_keeps_what_the_file_does_not_mention() => Run((host, launch) =>
    {
        string file = Path.Combine(host.Folder, "vao.json");
        File.WriteAllText(file, """{"config":{"version":1,"projects":[{"id":"moi","name":"Mới","path":"~/moi","color":"đỏ","icon":"","la":1,"showOnLauncher":false,"commands":[{"id":"c","label":"Lệnh","command":"true"}]}],"settings":{"terminal":"console","defaultProjectPath":"/khac"}}}""");
        var settings = Config(host)["settings"]!.ToJsonString();
        launch.Import(file);
        Assert.Equal("Đã thêm 1 dự án.", host.Model.Toast);
        Assert.Equal(3, Config(host)["projects"]!.AsArray().Count);
        Assert.Equal(settings, Config(host)["settings"]!.ToJsonString());
        var made = Entry(host, "moi");
        Assert.Equal(("#8af0c2", "terminal", "terminal", "c"), ((string)made["color"]!, (string)made["icon"]!, (string)made["launcherMode"]!, (string)made["defaultCommandId"]!));
        Assert.Null(made["la"]);
        Assert.False((bool)made["showOnLauncher"]!);
        // Bản riêng từ chối cả tệp nếu tên biểu tượng dài hơn 40 ký tự.
        File.WriteAllText(file, File.ReadAllText(file).Replace("\"moi\"", "\"moi-2\"").Replace("\"icon\":\"\"", "\"icon\":\"" + new string('a', 41) + "\""));
        launch.Import(file);
        Assert.Equal("terminal", (string)Entry(host, "moi-2")["icon"]!);
    });

    [Theory]
    [InlineData("không phải JSON", "không phải danh sách")]
    [InlineData("[]", "không phải danh sách")]
    [InlineData("""{"version":2,"projects":[{"id":"a"}]}""", "không phải danh sách")]
    [InlineData("""{"version":1,"projects":[]}""", "đang trống")]
    [InlineData("""{"version":1,"projects":[{"id":"a","name":"A","path":"/a","launcherMode":"1","commands":[{"id":"c","label":"L","command":"true"}]}]}""", "không phải danh sách")]
    [InlineData("""{"version":1,"projects":[{"id":"a","name":"A","path":"/a","commands":[null,{"id":"c","label":"L","command":"true"}]}]}""", "không phải danh sách")]
    [InlineData("QUA-NHIEU", "Tệp có 201 dự án")]
    [InlineData("""{"version":1,"projects":[null]}""", "không phải danh sách")]
    [InlineData("""{"version":1,"projects":[{"id":5}]}""", "không phải danh sách")]
    [InlineData("""{"version":1,"projects":[{"id":"a","id":"b"}]}""", "không phải danh sách")]
    [InlineData("""{"version":1,"projects":[TOT,{"id":"b","name":"Hỏng","path":"C:/x","commands":[{"id":"c","label":"L","command":"true"}]}]}""", "Dự án “Hỏng” trong tệp không hợp lệ")]
    [InlineData("""{"version":1,"projects":[TOT,TOT]}""", "trùng mã")]
    public Task A_bad_file_changes_nothing(string text, string said) => Run((host, launch) =>
    {
        string file = Path.Combine(host.Folder, "vao.json"), before = File.ReadAllText(ConfigFile(host));
        if (text == "QUA-NHIEU") text = """{"version":1,"projects":[""" + string.Join(',', Enumerable.Repeat("TOT", 201)) + "]}";
        File.WriteAllText(file, text.Replace("TOT", """{"id":"a","name":"Tốt","path":"/a","commands":[{"id":"c","label":"L","command":"true"}]}"""));
        launch.Import(file);
        Assert.Contains(said, host.Model.Toast);
        launch.Import(file + ".khong-co");
        Assert.StartsWith("Không đọc được tệp.", host.Model.Toast);
        Assert.Equal(before, File.ReadAllText(ConfigFile(host)));
    });

    [Fact]
    public Task A_shortcut_opens_the_exact_command() => Run(async (host, launch) =>
    {
        launch.MakeShortcut(launch.Selected!.Commands[0]);
        Assert.Equal(["lối tắt X-Hub - Codex --launch x-hub --command codex"], host.Launcher.Opened);
        host.Launcher.Opened.Clear();
        var book = new ProjectBook(host.LaunchFolder);
        Assert.Null(await Shortcut.OpenAsync(book, host.Launcher, "x-hub", "codex"));
        Assert.Null(await Shortcut.OpenAsync(book, host.Launcher, "x-hub", null));
        Assert.Equal(["X-Hub terminal codex đóng", "X-Hub terminal npm run dev đóng"], host.Launcher.Opened);
        Assert.NotEqual("2026-12-20T03:00:00.0000000Z", (string)Entry(host, "x-hub")["lastOpened"]!);
        Assert.Contains("không còn", await Shortcut.OpenAsync(book, host.Launcher, "mat", null));
        Assert.Contains("không còn", await Shortcut.OpenAsync(book, host.Launcher, "x-hub", "mat"));
        Assert.False(Shortcut.Handle([]));
        Assert.False(Shortcut.Handle(["--launch"]));
    });

    internal static LocalTool Server(string name) => new("ssh:" + name, "Máy chủ", name, "SSH", "ssh.exe", [name], "");

    [Fact]
    public Task Servers_and_tools_sit_below_the_projects_and_open_once() => Run(async (host, launch) =>
    {
        host.Launcher.Local.AddRange([Server("web"), new("qwen", "Công cụ trên máy", "Qwen trong terminal", "Nạp model", "pwsh.exe", [], "")]);
        launch.Reload();
        Assert.Equal(["Bản vẽ", "X-Hub", "web", "Qwen trong terminal"], launch.Rows.Where(row => row is not GroupHeader).Select(row => row is ToolRow tool ? tool.Name : ((ProjectRow)row).Name));
        Host.Settle();
        host.Shot("launch-wide-7-tools");
        launch.Pause = TimeSpan.FromSeconds(1);
        // Công cụ không có trang riêng thì bấm là mở, bấm đúp không mở hai cửa sổ.
        var button = host.Window.GetVisualDescendants().OfType<Button>().First(button => button.DataContext is ToolRow { Tool.Id: "qwen" });
        Click(host, button);
        Click(host, button);
        await Host.Until(() => launch.Working is null);
        Assert.Equal(["công cụ qwen"], host.Launcher.Opened);
        Assert.True(launch.IsProject);
        Assert.Equal("X-Hub", launch.Selected!.Name);

        launch.Search = "qwen";
        Assert.Single(launch.Rows.OfType<ToolRow>());
        host.Launcher.Problem = "Chưa mở được ssh.exe.";
        await launch.OpenToolAsync(Server("web"));
        Assert.Equal("Chưa mở được ssh.exe.", host.Model.Toast);
        Assert.Null(launch.Working);

        // Đang bận thì nói ra, không im lặng.
        host.Launcher.Problem = null;
        host.Launcher.Gate = new TaskCompletionSource();
        var testing = launch.TestAsync();
        await launch.OpenToolAsync(Server("web"));
        Assert.Contains("Đợi xong", host.Model.Toast);
        host.Launcher.Gate.SetResult();
        await testing;
    });

    [Fact]
    public Task Tools_show_even_without_projects() => Run((host, launch) =>
    {
        Assert.True(launch.IsEmpty);
        var row = Assert.Single(launch.Rows.OfType<ToolRow>());
        // Đọc lại khi không có gì đổi thì danh sách giữ nguyên, để không mất tiêu điểm bàn phím.
        launch.Reload();
        Assert.Same(row, launch.Rows.OfType<ToolRow>().Single());
        host.Model.IsSettingsOpen = true;
        Host.Settle();
        var edit = Button(host, "Sửa tệp");
        edit.BringIntoView();
        Host.Settle();
        Click(host, edit);
        Assert.Equal(["sửa máy chủ"], host.Launcher.Opened);
    }, host => host.Launcher.Local.Add(Server("web")));

    static void Outside(Host host, Action<JsonNode> change)
    {
        var config = Config(host);
        change(config["projects"]![0]!);
        File.WriteAllText(ConfigFile(host), config.ToJsonString());
    }

    [Fact]
    public Task Only_changed_fields_are_written_over_an_outside_edit() => Run(async (host, launch) =>
    {
        Outside(host, project => { project["name"] = "Tên ở nơi khác"; project["commands"]![1]!["command"] = "npm run moi"; });
        launch.ToggleFavorite();
        var saved = Entry(host, "x-hub");
        Assert.Equal("Tên ở nơi khác", (string)saved["name"]!);
        Assert.Equal("npm run moi", (string)saved["commands"]![1]!["command"]!);
        Assert.True((bool)saved["favorite"]!);

        launch.Edit();
        Outside(host, project => project["commands"]![1]!["command"] = "npm run moi-nua");
        launch.Editor!.Description = "Mô tả mới";
        launch.StoreCommand.Execute(null);
        Assert.False(launch.IsEditing);
        Assert.Equal("npm run moi-nua", (string)Entry(host, "x-hub")["commands"]![1]!["command"]!);

        // Lệnh được chạy là lệnh đang nằm trong tệp.
        Outside(host, project => project["commands"]![1]!["command"] = "npm run cuoi");
        await launch.OpenAsync(OpenMode.Command);
        Assert.Equal(["Tên ở nơi khác terminal npm run cuoi đóng"], host.Launcher.Opened);
    });

    [Fact]
    public Task Two_edits_of_one_field_stop_instead_of_overwriting() => Run((host, launch) =>
    {
        launch.Edit();
        Outside(host, project => project["name"] = "Tên ở nơi khác");
        launch.Editor!.Name = "Tên ở đây";
        launch.StoreCommand.Execute(null);
        Assert.True(launch.IsEditing);
        Assert.Contains("vừa được sửa ở nơi khác", launch.Editor.Problem);
        Assert.Equal("Tên ở nơi khác", (string)Entry(host, "x-hub")["name"]!);
    });

    [Fact]
    public Task Undo_stays_until_it_works() => Run((host, launch) =>
    {
        launch.Remove();
        using (new Mutex(false, ProjectBook.MutexName(host.LaunchFolder))) host.Model.RunToast();
        Assert.Equal("Hoàn tác", host.Model.ToastAction);
        host.Model.RunToast();
        Assert.Equal("X-Hub", launch.Selected!.Name);
    });

    [Fact]
    public Task Enter_opens_right_after_a_click_in_the_list_and_again() => Run(async (host, launch) =>
    {
        Click(host, host.Window.GetVisualDescendants().OfType<Button>().First(button => button.DataContext is ProjectRow { Name: "Bản vẽ" }));
        for (int i = 1; i <= 2; i++)
        {
            host.Press(Key.Enter);
            await Host.Until(() => host.Launcher.Opened.Count == i && launch.Working is null);
        }
        Assert.All(host.Launcher.Opened, opened => Assert.Equal("Bản vẽ terminal - đóng", opened));
    });

    [Fact]
    public Task Escape_closes_the_open_choice_first() => Run((host, launch) =>
    {
        launch.Edit();
        Host.Settle();
        var box = host.Window.GetVisualDescendants().OfType<ComboBox>().First(box => box.IsEffectivelyVisible);
        box.Focus();
        box.IsDropDownOpen = true;
        host.Press(Key.Escape);
        Assert.True(launch.IsEditing);
        Assert.False(box.IsDropDownOpen);
        host.Press(Key.Escape);
        Assert.False(launch.IsEditing);
    });

    [Fact]
    public Task Favourites_move_to_the_top_group() => Run((_, launch) =>
    {
        launch.ToggleFavorite();
        Assert.Equal(["# Yêu thích", "Bản vẽ", "X-Hub"], Rows(launch));
        Assert.True(launch.Selected!.Favorite);
    });

    [Fact]
    public Task Nothing_is_written_while_the_old_app_is_open() => Run(async (host, launch) =>
    {
        string before = File.ReadAllText(ConfigFile(host));
        using var other = new Mutex(false, ProjectBook.MutexName(host.LaunchFolder));
        launch.ToggleFavorite();
        Assert.StartsWith("Bản X-Launch riêng đang chạy", host.Model.Toast);
        host.Model.Toast = null;
        await launch.OpenAsync(OpenMode.Terminal);
        Assert.Single(host.Launcher.Opened);
        Assert.Null(host.Model.Toast);
        Assert.Equal(before, File.ReadAllText(ConfigFile(host)));
    });

    [Theory]
    [InlineData("{ hỏng")]
    [InlineData("[]")]
    [InlineData("""{"version":2,"projects":[]}""")]
    [InlineData("""{"version":1,"projects":[{"id":5}]}""")]
    [InlineData("""{"version":1,"projects":[{"id":"a","id":"a"}]}""")]
    [InlineData("""{"version":1,"projects":[],"settings":{"terminal":"auto","terminal":"auto"}}""")]
    public Task A_broken_file_is_reported_and_left_alone(string text) => Run((host, launch) =>
    {
        Assert.Contains("Tệp được giữ nguyên", launch.Problem);
        host.Press(Key.N, RawInputModifiers.Control);
        Assert.False(launch.IsEditing);
        Assert.Equal(text, File.ReadAllText(ConfigFile(host)));
        File.WriteAllText(ConfigFile(host), Saved);
        Click(host, Button(host, "Thử lại"));
        Assert.Equal("X-Hub", launch.Selected!.Name);
    }, host => Seed(host, text));

    [Fact]
    public Task A_new_machine_starts_empty_and_writes_only_when_asked() => Run((host, launch) =>
    {
        Assert.True(launch.IsEmpty);
        Assert.False(File.Exists(ConfigFile(host)));
        launch.Add();
        launch.Editor!.Path = "~/du-an";
        launch.StoreCommand.Execute(null);
        Assert.Equal(1, (int)Config(host)["version"]!);
        Assert.Equal("du-an", launch.Selected!.Name);
    }, _ => { });

    [Fact]
    public Task Shortcut_opens_the_page_and_reads_the_file_again() => Host.Run(host =>
    {
        Seed(host);
        host.Press(Key.L, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.True(host.Model.IsLaunch);
        Assert.Equal("X-Hub", host.Model.Launch.Selected!.Name);
        Assert.Equal(AppPage.Launch, new Storage(host.Folder).LoadSettings().Page);
        // Phím của trang Trò chuyện không chạy ngầm ở đây.
        host.Press(Key.M, RawInputModifiers.Control);
        Assert.False(host.Model.IsModelMenuOpen);
        host.Press(Key.K, RawInputModifiers.Control);
        Assert.True(host.Find<TextBox>("ProjectSearch").IsFocused);
    });

    [Theory]
    [InlineData(1180, "wide")]
    [InlineData(600, "narrow")]
    public Task Shots(double width, string name) => Run(async (host, launch) =>
    {
        host.Shot("launch-" + name + "-1");
        if (width < 860)
        {
            host.Press(Key.B, RawInputModifiers.Control);
            await Task.Delay(400, TestContext.Current.CancellationToken);
            host.Shot("launch-" + name + "-2-list");
            host.Press(Key.Escape);
            await Task.Delay(400, TestContext.Current.CancellationToken);
        }
        launch.Add();
        host.Shot("launch-" + name + "-5-add");
        launch.Cancel();
        launch.Edit();
        host.Shot("launch-" + name + "-3-edit");
        host.Model.Options.ThemeIndex = 1;
        launch.Cancel();
        host.Shot("launch-" + name + "-4-light");
        host.Model.Options.ThemeIndex = 0;
        host.Launcher.Missing = ["codex"];
        await launch.TestAsync();
        host.Shot("launch-" + name + "-6-check");
        host.Model.IsSettingsOpen = true;
        host.Shot("launch-" + name + "-7-settings");
    }, width: width);

    // ---- Luật của tệp chung. Các con số lấy từ bản X-Launch riêng, không lấy từ mã đang kiểm ----

    static Project Good => new("a", "Tên", "/a", "", "", false, OpenMode.Terminal, [new("c", "Lệnh", "true")], "c", null);
    static IReadOnlyList<ProjectCommand> Many(int count) => [.. Enumerable.Range(0, count).Select(i => new ProjectCommand("c" + i, "Lệnh", "true"))];

    public static TheoryData<string, bool> Limits => new()
    {
        { "id 80", true }, { "id 81", false }, { "id _a", false }, { "id a b", false }, { "name 80", true }, { "name 81", false }, { "name 0", false }, { "name dòng", false },
        { "description 400", true }, { "description 401", false }, { "path 2048", true }, { "path 2049", false }, { "path dòng", false }, { "path ~", true }, { "path ~a", false }, { "path C:", false },
        { "distro 128", true }, { "distro 129", false }, { "distro -x", false }, { "distro a;b", false }, { "distro a/b", false }, { "distro a\\b", false }, { "distro a\"b", false },
        { "label 60", true }, { "label 61", false }, { "label 0", false }, { "command 8192", true }, { "command 8193", false }, { "command nul", false },
        { "commands 24", true }, { "commands 25", false }, { "commands 0", false }, { "commands trùng", false }, { "default lạ", false },
    };

    [Theory]
    [MemberData(nameof(Limits))]
    public void The_rules_match_the_old_app(string what, bool allowed)
    {
        string[] parts = what.Split(' ', 2);
        string text = int.TryParse(parts[1], out int size) ? new string('a', size) : parts[1] switch { "dòng" => "/a\nb", "nul" => "a\0b", _ => parts[1] };
        ProjectCommand command = Good.Commands[0];
        Project project = parts[0] switch
        {
            "id" => Good with { Id = text },
            "name" => Good with { Name = text },
            "description" => Good with { Description = text },
            "path" => Good with { Path = size > 0 ? "/" + text[1..] : text },
            "distro" => Good with { Distro = text },
            "label" => Good with { Commands = [command with { Label = text }] },
            "command" => Good with { Commands = [command with { Command = text }] },
            "default" => Good with { DefaultCommand = "khac" },
            _ => Good with { Commands = parts[1] == "trùng" ? [command, command] : Many(size), DefaultCommand = parts[1] == "trùng" ? "c" : "c0" },
        };
        if (allowed) ProjectBook.Check(project);
        else Assert.Throws<LaunchProblem>(() => ProjectBook.Check(project));
    }

    static void InBook(Action<ProjectBook, string> test)
    {
        string folder = Directory.CreateTempSubdirectory("xe-so-").FullName;
        try { test(new ProjectBook(folder), Path.Combine(folder, "config.json")); }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public void The_file_never_grows_past_what_the_old_app_reads() => InBook((book, file) =>
    {
        var heavy = Good with { Commands = [.. Many(24).Select(command => command with { Command = new string('x', 8000) })], DefaultCommand = "c0" };
        for (int i = 0; i < 10; i++) book.Add(heavy with { Id = "p" + i });
        string before = File.ReadAllText(file);
        Assert.Contains("2 MB", Assert.Throws<LaunchProblem>(() => book.Add(heavy with { Id = "p10" })).Message);
        Assert.Equal(before, File.ReadAllText(file));
        Assert.Equal(10, book.Load().Projects.Count);
    });

    [Fact]
    public void Two_hundred_projects_is_the_most_even_through_undo() => InBook((book, file) =>
    {
        var config = new JsonObject { ["version"] = 1, ["projects"] = new JsonArray([.. Enumerable.Range(0, 200).Select(i => (JsonNode)new JsonObject { ["id"] = "p" + i, ["name"] = "Tên", ["path"] = "/a", ["commands"] = new JsonArray(new JsonObject { ["id"] = "c", ["label"] = "Lệnh", ["command"] = "true" }) })]) };
        File.WriteAllText(file, config.ToJsonString());
        Assert.Throws<LaunchProblem>(() => book.Add(Good));
        var restore = book.Remove("p5");
        book.Add(Good);
        Assert.Throws<LaunchProblem>(restore);
        Assert.Equal(200, book.Load().Projects.Count);
        // Thiếu lệnh mặc định vẫn là tệp hợp lệ với bản riêng.
        book.Update(book.Load().Projects[0], book.Load().Projects[0] with { Favorite = true });
        Assert.True(book.Load().Projects[0].Favorite);
    });

    [Fact]
    public void Stray_spaces_are_trimmed_like_the_old_app() => InBook((book, _) =>
    {
        book.Add(Good with { Name = " Tên ", Distro = " Ubuntu ", Commands = [new("c", " Lệnh ", "true")] });
        var saved = book.Load().Projects[0];
        Assert.Equal(("Tên", "Ubuntu", "Lệnh"), (saved.Name, saved.Distro, saved.Commands[0].Label));
        Assert.Throws<LaunchProblem>(() => book.Add(Good with { Id = "b", Name = "  " }));
        Assert.Throws<LaunchProblem>(() => book.Add(Good with { Id = "b", Distro = " -x" }));
    });

    [Fact]
    public void The_lock_has_the_very_name_the_old_app_holds()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Đường dẫn Windows");
        // Tính riêng bằng Python: SHA-256 của đường dẫn viết thường, 24 ký tự đầu.
        Assert.Equal(@"Local\AILaunch-1EB1FA2D9EF11FB387529C76", ProjectBook.MutexName(@"C:\Users\Tên\AppData\Roaming\AI-Launch"));
    }

    // ---- Máy chủ và công cụ ----

    static readonly string[] SshLines = ["Host web", "  HostName 10.0.0.1", "host Kho-2 # ghi chú", "Host *", "Host a b", "Host -oProxyCommand=id", "Host DHCB", "Host web", "Match host x", "IdentityFile ~/.ssh/khoa"];

    static LocalTool[] Servers(Func<string, bool> exists, params string[] lines) => [.. LocalTools.Find(exists, lines, null).Where(tool => tool.IsServer)];

    [Fact]
    public void Only_plain_host_names_become_servers()
    {
        var found = Servers(path => path.EndsWith("ssh.exe", StringComparison.Ordinal), SshLines);
        // Máy không có C:\VPS thì Host DHCB vẫn là một máy chủ SSH bình thường.
        Assert.Equal(["ssh:web", "ssh:Kho-2", "ssh:DHCB"], found.Select(tool => tool.Id));
        Assert.DoesNotContain(LocalTools.Find(_ => true, SshLines, null), tool => tool.Id == "ssh:DHCB");
        Assert.Equal(["-o", "ForwardAgent=no", "-o", "ClearAllForwardings=yes", "web"], found[0].Arguments);
        Assert.Empty(Servers(_ => false, SshLines));
        // Có thư mục mà thiếu tập lệnh thì dòng riêng bị khoá, còn bí danh vẫn mở được.
        Assert.Equal([("dhcb", false), ("vps-cu", false), ("instabox", false), ("ssh:DHCB", true)],
            Servers(path => !path.EndsWith(".ps1", StringComparison.Ordinal), "Host DHCB").Select(tool => (tool.Id, tool.IsReady)));
    }

    [Theory]
    [InlineData("a;calc")]
    [InlineData("a&calc")]
    [InlineData("a|b")]
    [InlineData("a$(b)")]
    [InlineData("\"a\"")]
    [InlineData("a*")]
    [InlineData("a?")]
    [InlineData("!a")]
    [InlineData("-oProxyCommand=x")]
    [InlineData("a/../b")]
    [InlineData("\u212Aho")]
    [InlineData("máy")]
    [InlineData("a b")]
    public void A_strange_host_never_becomes_a_command(string host) => Assert.Empty(Servers(path => path.EndsWith("ssh.exe", StringComparison.Ordinal), "Host " + host));

    [Theory]
    [InlineData("Connect-Vps.ps1", "dhcb,vps-cu")]
    [InlineData("XAgent.ps1", "instabox")]
    [InlineData(@"3CPUx3GB\.env", "vps-cu")]
    [InlineData("powershell.exe", "dhcb,vps-cu,instabox")]
    [InlineData("ssh.exe", "dhcb,vps-cu,instabox")]
    public void A_private_server_says_which_file_is_missing(string gone, string locked)
    {
        gone = gone.Replace('\\', Path.DirectorySeparatorChar);
        var found = Servers(path => !path.EndsWith(gone, StringComparison.Ordinal));
        Assert.Equal(["dhcb", "vps-cu", "instabox"], found.Select(tool => tool.Id));
        Assert.Equal(locked, string.Join(",", found.Where(tool => !tool.IsReady).Select(tool => tool.Id)));
        Assert.All(found.Where(tool => !tool.IsReady), tool => Assert.EndsWith(gone, Assert.Single(tool.Missing), StringComparison.Ordinal));
        Assert.Empty(Servers(path => path != @"C:\VPS"));
    }

    [Theory]
    [InlineData("records.py", "dhcb,vps-cu,instabox,qwen")]
    [InlineData("Connect-Vps.ps1", "instabox,qwen,ho-so")]
    [InlineData("XAgent.ps1", "dhcb,vps-cu,qwen,ho-so")]
    [InlineData(".env", "qwen,ho-so")]
    [InlineData("AI.ps1", "dhcb,vps-cu,instabox,ho-so")]
    [InlineData("chat.py", "dhcb,vps-cu,instabox,ho-so")]
    [InlineData("lmstudio-9b.enabled", "dhcb,vps-cu,instabox,ho-so")]
    [InlineData("Qwen3.5-9B-Q5_K_M.gguf", "dhcb,vps-cu,instabox,ho-so")]
    [InlineData("pwsh.exe", "dhcb,vps-cu,instabox,ho-so")]
    [InlineData("powershell.exe", "qwen,ho-so")]
    [InlineData("ssh.exe", "qwen,ho-so")]
    [InlineData("python.exe", "dhcb,vps-cu,instabox,qwen")]
    [InlineData("khong thieu gi", "dhcb,vps-cu,instabox,qwen,ho-so")]
    public void A_tool_with_a_missing_file_is_not_offered(string gone, string left)
    {
        var found = LocalTools.Find(path => !path.EndsWith(gone, StringComparison.Ordinal), [], "goc");
        Assert.Equal(left, string.Join(",", found.Where(tool => tool.IsReady).Select(tool => tool.Id)));
    }

    [Fact]
    public void Every_tool_opens_exactly_its_own_thing()
    {
        string vps = @"C:\VPS", connect = Path.Combine(vps, "Connect-Vps.ps1"), agent = Path.Combine(vps, "INSTABOX.SH", "XAgent.ps1");
        string qwen = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "LocalAI9B");
        var found = LocalTools.Find(_ => true, [], "goc").ToDictionary(tool => tool.Id);
        Is("dhcb", "powershell.exe", Path.GetDirectoryName(connect)!, "-NoProfile", "-NoExit", "-File", connect, "dhcb");
        Is("vps-cu", "powershell.exe", Path.GetDirectoryName(connect)!, "-NoProfile", "-NoExit", "-File", connect, "vps-cu");
        Is("instabox", "powershell.exe", Path.GetDirectoryName(agent)!, "-NoProfile", "-NoExit", "-File", agent, "Shell");
        Is("qwen", "pwsh.exe", qwen, "-NoProfile", "-File", Path.Combine(qwen, "AI.ps1"), "Max", "-Interactive");
        // Trợ lý hồ sơ là một trang, không có lệnh nào để mở.
        Is("ho-so", "", "goc");

        void Is(string id, string program, string folder, params string[] arguments)
        {
            Assert.Equal((program, folder), (Path.GetFileName(found[id].Program), found[id].Folder));
            Assert.Equal(arguments, found[id].Arguments);
        }
    }

    [Fact]
    public void A_tab_starts_in_the_folder_and_a_semicolon_means_no_tab()
    {
        Assert.Equal(["-w", "new", "new-tab", "--title", "a·b", "--suppressApplicationTitle", "-d", @"C:\Dự án"], SystemLauncher.TabArguments("a;b", @"C:\Dự án"));
        Assert.DoesNotContain("-d", SystemLauncher.TabArguments("a", null));
        Assert.False(SystemLauncher.Splits("a.exe", ["b"], null));
        Assert.True(SystemLauncher.Splits("a.exe", ["b;c"], null));
        Assert.True(SystemLauncher.Splits("a;.exe", [], null));
        Assert.True(SystemLauncher.Splits("a.exe", [], @"C:\a;b"));
    }

    // ---- Tải kho mã ----

    [Theory]
    [InlineData("https://github.com/ten/kho.git", "~/kho/kho")]
    [InlineData("HTTPS://github.com:443/ten/kho/", "~/kho/kho")]
    [InlineData("ssh://git@host:22/ten/kho.git", "~/kho/kho")]
    [InlineData("git@host:ten/kho.git", "~/kho/kho")]
    [InlineData("https://ten:matkhau@github.com/ten/kho.git", "")]
    [InlineData("https://token@github.com/ten/kho.git", "")]
    [InlineData("http://github.com/ten/kho.git", "")]
    [InlineData("file:///etc/kho", "")]
    [InlineData("ext::sh -c id", "")]
    [InlineData("--upload-pack=id", "")]
    [InlineData("git@host:-x/kho", "")]
    [InlineData("https://github.com/ten/kho.git?a=1", "")]
    [InlineData("https://github.com/ten/%0akho", "")]
    [InlineData("https://github.com/", "")]
    [InlineData("https://github.com/..", "")]
    public void Only_plain_network_addresses_are_accepted(string url, string path)
    {
        Assert.Equal(path, RepoClone.Suggest(url, "~"));
        if (path.Length > 0) RepoClone.Check(url, path);
        else Assert.Throws<LaunchProblem>(() => RepoClone.Check(url, "~/kho/.."));
    }

    [Theory]
    [InlineData("~/kho")]
    [InlineData("~/a/kho")]
    [InlineData("/kho")]
    [InlineData("~/kho/../kho/kho")]
    public void A_clone_needs_its_own_outer_folder(string path) => Assert.Throws<LaunchProblem>(() => RepoClone.Check("https://github.com/ten/kho.git", path));

    /// <summary>Tải thật một kho nằm ngay trên máy. Hook và bộ lọc của kho không được chạy, thư mục đã có thì không đụng tới.</summary>
    [Fact]
    public void Cloning_really_works_and_runs_nothing_from_the_repository()
    {
        // Mã thật chỉ cho HTTPS và SSH; bài kiểm mở thêm “file” để không cần mạng.
        string script = RepoClone.Script("https://x/kho", "/KHO/ra/kho/kho").Replace("GIT_ALLOW_PROTOCOL=https", "GIT_ALLOW_PROTOCOL=file")
            .Replace("url='https://x/kho'", "url=\"file://$root/goc\"").Replace("dest='/KHO/ra/kho/kho'", "dest=\"$root/ra/kho/kho\"");
        string setup = """
            root=$(mktemp -d /tmp/xe-kho-XXXXXX)
            git init -q "$root/goc"
            printf 'xin chào' > "$root/goc/a.txt"
            printf '*.txt filter=x\n' > "$root/goc/.gitattributes"
            git -C "$root/goc" add .
            git -C "$root/goc" -c user.name=t -c user.email=t@example.invalid commit -q -m a
            # Cấu hình riêng của người dùng có bộ lọc và hook. Chạy một cái là để lại dấu.
            export HOME="$root/nha" XDG_CONFIG_HOME="$root/nha" WSL_DISTRO_NAME=
            mkdir -p "$HOME/hook"
            for hook in post-checkout reference-transaction; do
              printf '#!/bin/sh\ntouch "%s/dau-hook"\n' "$root" > "$HOME/hook/$hook"
              chmod +x "$HOME/hook/$hook"
            done
            git config --global core.hooksPath "$HOME/hook"
            git config --global filter.x.smudge "touch '$root/dau-loc'; cat"

            """.ReplaceLineEndings("\n");
        const string Report = "cat \"$root/ra/kho/kho/a.txt\"; ls -A \"$root/ra/kho\"\n( " ;
        var (code, output) = Bash(setup + "(\n" + script + ")\necho \"lan1=$?\"\n" + Report + "\n" + script + ")\necho \"lan2=$?\"\ncat \"$root/ra/kho/kho/a.txt\"\nls \"$root\" | grep dau\ncase \"$root\" in /tmp/xe-kho-*) rm -r -- \"$root\" ;; esac\n");
        Assert.Equal(0, code);
        Assert.Equal("\nlan1=0\nxin chàokho\nlan2=63\nxin chào", output);
    }

    [Fact]
    public void A_clone_keeps_every_guard()
    {
        string script = RepoClone.Script("HTTPS://Host/Ten/kho", "~/kho/kho").ReplaceLineEndings("\n");
        Assert.Contains("url='https://Host/Ten/kho'", script);
        foreach (string guard in new[]
        {
            "GIT_ALLOW_PROTOCOL=https\n", "GIT_TERMINAL_PROMPT=0", "GCM_INTERACTIVE=Never", "GIT_ASKPASS=/bin/false", "SSH_ASKPASS_REQUIRE=never", "-oBatchMode=yes", "-oStrictHostKeyChecking=yes",
            "http.followRedirects=false", "--no-checkout", "--no-recurse-submodules", "--template= -- ", "GIT_CONFIG_NOSYSTEM=1 GIT_CONFIG_GLOBAL=/dev/null GIT_ATTR_NOSYSTEM=1", "submodule.recurse=false",
            "trap 'rmdir -- \"$dest\"", "trap 'exit 124' TERM",
        }) Assert.Contains(guard, script);
        Assert.Contains("GIT_ALLOW_PROTOCOL=ssh\n", RepoClone.Script("git@host:ten/kho", "~/kho/kho").ReplaceLineEndings("\n"));
    }

    [Fact]
    public void The_check_only_asks_and_never_runs_the_commands()
    {
        var project = Sample("/usr/share") with { Commands = [new("co", "a", "bash -c 'echo CHAY'"), new("khong", "b", "khong-co-lenh-nay --x"), new("ghep", "c", "(echo CHAY)"), new("chay", "d", "echo CHAY")] };
        var (code, output) = Bash(SystemLauncher.Probe(project));
        Assert.Equal(0, code);
        Assert.Equal("xe-thieu:khong", output.Trim());
        Assert.Equal(44, Bash(SystemLauncher.Probe(project with { Path = "/khong/co" })).Code);
    }

    [Fact]
    public void A_shortcut_file_really_points_to_the_app()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Lối tắt Windows");
        if (!OperatingSystem.IsWindows()) return;
        string folder = Directory.CreateTempSubdirectory("xe-lnk-").FullName;
        try
        {
            string path = Path.Combine(folder, Shortcut.FileName(Sample("/a") with { Name = "Bản/vẽ: 1" }, new("c", "Chạy?", "x")) + ".lnk");
            Assert.EndsWith("Bản-vẽ- 1 - Chạy-.lnk", path);
            string program = Path.Combine(folder, "Ứng dụng của Tên.exe");
            File.WriteAllText(program, "");
            Shortcut.Write(path, program, "--launch a --command c", "Mở");
            string raw = System.Text.Encoding.Unicode.GetString(File.ReadAllBytes(path)) + System.Text.Encoding.Unicode.GetString(File.ReadAllBytes(path)[1..]);
            Assert.Contains("--launch a --command c", raw);
            Assert.Contains("Ứng dụng của Tên.exe", raw);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    // ---- Đường dẫn và lệnh ----

    [Fact]
    public async Task Windows_folders_open_with_Windows_tools_not_WSL()
    {
        var command = new ProjectCommand("c", "Kiểm", "git status");
        var project = new Project("a", "A", "/mnt/c/Du an/it's", "Ubuntu", "", false, OpenMode.Terminal, [command], "c", null);
        Assert.Equal(@"Set-Location -LiteralPath 'C:\Du an\it''s'; git status", await new SystemLauncher().LineAsync(project, command));
        string[] arguments = SystemLauncher.WindowsArguments(SystemLauncher.WindowsRun(@"C:\a;b", "git status", keepOpen: true), stay: true);
        Assert.Equal(["-NoLogo", "-NoExit", "-EncodedCommand"], arguments[..3]);
        string script = System.Text.Encoding.Unicode.GetString(Convert.FromBase64String(arguments[3]));
        Assert.Contains(@"Set-Location -LiteralPath 'C:\a;b'", script);
        Assert.Contains("'git status'", script);
        Assert.DoesNotContain(';', arguments[3]);
    }

    public static TheoryData<string, string, bool> WindowsCommands()
    {
        var all = new TheoryData<string, string, bool>();
        foreach (string shell in new[] { "powershell.exe", "pwsh.exe" })
        {
            all.Add(shell, "if (", true);
            all.Add(shell, "'chưa đóng", true);
            all.Add(shell, "khong-co-lenh-nay", true);
            all.Add(shell, "cmd /c exit 2", true);
            all.Add(shell, "cmd /c exit 0 # xong", false);
            all.Add(shell, "khong-co-lenh-nay\r\nWrite-Output 'it''s ’ok‘'", false);
            all.Add(shell, "return", false);
            all.Add(shell, "throw 'hong'", true);
            all.Add(shell, "$ErrorActionPreference = 'Stop'\nGet-Item 'C:\\khong-co-tep-nay'\nWrite-Output 'khong toi day'", true);
        }
        // PowerShell 5.1 không có &&, bản 7 thì có.
        all.Add("powershell.exe", "cmd /c exit 0 && cmd /c exit 0", true);
        all.Add("pwsh.exe", "cmd /c exit 0 && cmd /c exit 0", false);
        return all;
    }

    /// <summary>Lệnh viết sai làm PowerShell bỏ cả kịch bản, nên phần giữ cửa sổ không được nằm chung với lệnh.</summary>
    [Theory]
    [MemberData(nameof(WindowsCommands))]
    public void A_broken_windows_command_waits_so_the_error_can_be_read(string shell, string command, bool waits)
    {
        string script = SystemLauncher.WindowsRun(Path.GetTempPath(), command, keepOpen: false);
        var (code, output) = PowerShell(shell, SystemLauncher.WindowsArguments(script, stay: true), "\n");
        // Trong cửa sổ console thật, exit ở prompt bị bỏ qua lần đầu nên phải bấm Enter hai lần. Đầu vào chuyển hướng như ở bài này không lộ ra điều đó.
        Assert.DoesNotContain("exit 1", script);
        Assert.Equal((waits ? 1 : 0, waits ? 1 : 0), (output.Split("Nhan Enter de dong cua so").Length - 1, code));
    }

    /// <summary>PipelineStoppedException là cách PowerShell dừng lệnh khi bấm Ctrl+C. Không có lỗi nào để đọc thì không giữ cửa sổ.</summary>
    [Theory]
    [InlineData("powershell.exe", "", 0)]
    [InlineData("pwsh.exe", "", 0)]
    [InlineData("powershell.exe", "khong-co-lenh-nay\n", 1)]
    [InlineData("pwsh.exe", "khong-co-lenh-nay\n", 1)]
    public void Stopping_a_command_is_not_reported_as_an_error(string shell, string before, int asks)
    {
        string script = SystemLauncher.WindowsRun(Path.GetTempPath(), before + "throw [Management.Automation.PipelineStoppedException]::new()", keepOpen: false);
        var (code, output) = PowerShell(shell, SystemLauncher.WindowsArguments(script, stay: true), "\n");
        Assert.Equal((asks, 1), (output.Split("Nhan Enter de dong cua so").Length - 1, code));
        Assert.DoesNotContain("Lenh bi loi", output);
    }

    [Theory]
    [InlineData("powershell.exe")]
    [InlineData("pwsh.exe")]
    public void A_broken_command_in_a_kept_window_still_leaves_you_in_the_project(string shell)
    {
        string folder = Path.Combine(Environment.SystemDirectory, "drivers");
        string[] arguments = SystemLauncher.WindowsArguments(SystemLauncher.WindowsRun(folder, "if (", keepOpen: true), stay: true);
        Assert.Contains("o:" + folder, PowerShell(shell, arguments, "'o:' + (Get-Location).Path\nexit\n").Output, StringComparison.OrdinalIgnoreCase);
    }

    static (int Code, string Output) PowerShell(string shell, string[] arguments, string input)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "PowerShell của Windows");
        string? path = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Where(Path.IsPathFullyQualified)
            .Select(folder => Path.Combine(folder, shell)).FirstOrDefault(File.Exists);
        Assert.SkipWhen(path is null, "Máy chưa có " + shell);
        using var process = Process.Start(new ProcessStartInfo(path!, arguments)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
        })!;
        process.StandardInput.Write(input);
        process.StandardInput.Close();
        _ = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output);
    }

    [Theory]
    [InlineData(@"C:\X-Enterprise\Bản vẽ\", "/mnt/c/X-Enterprise/Bản vẽ", null)]
    [InlineData("\"d:/a b\"", "/mnt/d/a b", null)]
    [InlineData("C:", "/mnt/c", null)]
    [InlineData(@"C:\", "/mnt/c", null)]
    [InlineData(@"\\wsl.localhost\Ubuntu\home\ten\x", "/home/ten/x", "Ubuntu")]
    [InlineData(@"\\wsl$\Ubuntu-24.04", "/", "Ubuntu-24.04")]
    [InlineData(@"\\wsl$\ -x\home", "/home", "-x")]
    [InlineData(@"C:\a\ \", "/mnt/c/a", null)]
    [InlineData("~/kho//kho/", "~/kho/kho", null)]
    [InlineData("/a//b/", "/a/b", null)]
    [InlineData("/", "/", null)]
    [InlineData("~/", "~", null)]
    [InlineData(" ~/du-an ", "~/du-an", null)]
    [InlineData("/home/ten", "/home/ten", null)]
    [InlineData("C:du-an", "C:du-an", null)]
    public void Any_path_style_is_saved_the_linux_way(string typed, string path, string? distro) => Assert.Equal((path, distro), ProjectPath.Parse(typed));

    [Theory]
    [InlineData("/mnt/c/a/b", @"C:\a\b")]
    [InlineData("/mnt/c", @"C:\")]
    [InlineData("/mnt/data/x", null)]
    [InlineData("/home/ten", null)]
    public void Windows_folders_are_shown_the_windows_way(string path, string? shown) => Assert.Equal(shown, ProjectPath.Windows(path));

    [Fact]
    public void Ubuntu_is_picked_like_the_old_app()
    {
        const string List = "  NAME              STATE           VERSION\r\n* docker-desktop    Running         2\r\n  Ubuntu-22.04      Stopped         2\r\n  Ubuntu            Stopped         2\r\n";
        Assert.Equal("Ubuntu", SystemLauncher.PickUbuntu(List));
        Assert.Equal("Ubuntu-22.04", SystemLauncher.PickUbuntu(List.Replace("  Ubuntu            Stopped         2\r\n", "")));
        Assert.Equal("", SystemLauncher.PickUbuntu(List.Replace("Stopped         2", "Stopped         1")));
    }

    static Project Sample(string path, string command = "true") => new("a", "Tên; lạ 'nháy'", path, "Ubuntu", "", false, OpenMode.Command, [new("c", "Chạy", command)], "c", null);

    [Fact]
    public void Nothing_in_the_arguments_can_split_a_terminal_command()
    {
        var project = Sample("/tmp/a; b", "echo 1; echo \"2\"");
        string[] all = [.. SystemLauncher.TabArguments(project.Name, @"C:\a"), .. SystemLauncher.Arguments(project.Distro, SystemLauncher.Run(project, project.Default!, false))];
        Assert.DoesNotContain(all, argument => argument.Contains(';') || argument.Contains('\n') || argument.Contains('"'));
        Assert.Equal("new", all[1]);
    }

    /// <summary>Mở terminal thật trên màn hình, nên chỉ chạy khi được gọi đích danh và chạy một mình.</summary>
    [Theory]
    [InlineData("windows-terminal")]
    [InlineData("console")]
    public async Task A_real_window_runs_the_command(string terminal)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("XE_REAL_TERMINAL") == "1", "Cần XE_REAL_TERMINAL=1");
        string? fence = LocalFiles.OnlyUnder;
        string folder = Directory.CreateTempSubdirectory("xe-that; ").FullName;
        LocalFiles.OnlyUnder = null;
        try
        {
            var launcher = new SystemLauncher();
            var project = Sample(ProjectPath.Parse(folder).Path, "echo \"xong; $PWD\" > ket-qua.txt") with { Distro = "" };
            await launcher.TerminalAsync(project, project.Default, new(terminal, KeepOpen: false));
            string result = Path.Combine(folder, "ket-qua.txt");
            for (int i = 0; i < 200 && !(File.Exists(result) && new FileInfo(result).Length > 0); i++) await Task.Delay(100, TestContext.Current.CancellationToken);
            Assert.Equal("xong; " + project.Path + "\n", File.ReadAllText(result));
            Assert.Equal(folder, await launcher.FolderAsync(project));
            string home = await launcher.FolderAsync(project with { Path = "~" });
            Assert.True(Directory.Exists(home), home);
            await Assert.ThrowsAsync<LaunchProblem>(() => launcher.FolderAsync(project with { Path = "/khong/co" }));
        }
        finally
        {
            LocalFiles.OnlyUnder = fence;
            await Task.Delay(1000, TestContext.Current.CancellationToken);
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>Chạy thật đoạn lệnh, ẩn và chỉ đọc: bằng bash của máy trên Linux, trong WSL trên Windows.</summary>
    static (int Code, string Output) Bash(string script, string input = "")
    {
        bool windows = OperatingSystem.IsWindows();
        Assert.SkipUnless(!windows || Environment.GetEnvironmentVariable("XE_REAL_WSL") == "1", "Cần XE_REAL_WSL=1");
        string[] arguments = SystemLauncher.Arguments("Ubuntu", script, login: false);
        Assert.Equal(["--distribution", "Ubuntu", "--exec", "bash", "-c"], arguments[..5]);
        using var process = Process.Start(new ProcessStartInfo(windows ? "wsl.exe" : "bash", windows ? arguments : arguments[4..])
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = System.Text.Encoding.UTF8,
        })!;
        process.StandardInput.Write(input);
        process.StandardInput.Close();
        _ = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output);
    }

    /// <summary>Lệnh thường thì đọc được. Chạy ở mọi máy, không cần PowerShell.</summary>
    [Theory]
    [InlineData("/a b", "ls -la", "'cd -- ''/a b'' && eval -- ''ls -la'''")]
    [InlineData("~", "it's", @"'cd -- ~ && eval -- ''it''\''''s'''")]
    [InlineData("~/x", "echo ’a‘", "'cd -- ~/''x'' && eval -- ''echo ’’a‘‘'''")]
    public void The_copied_line_is_quoted_for_powershell(string path, string command, string end) =>
        Assert.Equal("wsl.exe --distribution Ubuntu --exec bash -lic " + end, SystemLauncher.Line("Ubuntu", path, command));

    /// <summary>Ô nhập lệnh nuốt tab, tách dòng ở ký tự xuống dòng, còn PowerShell 5 làm mất nháy kép.</summary>
    [Theory]
    [InlineData("printf \"a  b\"")]
    [InlineData("printf 1\nprintf 2")]
    [InlineData("cut -d'\t' -f1")]
    [InlineData("echo 1; # ghi chu\recho 2")]
    [InlineData("printf '\u001b'")]
    public void What_a_prompt_would_break_is_copied_encoded(string command)
    {
        string line = SystemLauncher.Line("Ubuntu", "/a", command);
        Assert.DoesNotContain(line, c => c == '"' || char.IsControl(c));
        string packed = line.Split("printf %s ")[1].Split(' ')[0];
        Assert.Equal("cd -- '/a' && eval -- '" + command.Replace("'", @"'\''") + "'", System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(packed)));
    }

    /// <summary>Chạy thật trong PowerShell: thứ bash nhận phải đúng từng ký tự.</summary>
    [Theory]
    [InlineData("/tmp", "printf '%s|' \"a  b\"", "a  b|")]
    [InlineData("/tmp", "printf '%s|' 'a\tb'", "a\tb|")]
    [InlineData("/usr/share", "printf '%s|' \"$PWD\" 'a  b'", "/usr/share|a  b|")]
    [InlineData("~", "printf '%s|' ’cong‘ $((1+2)) %PATH% `echo x`", "’cong‘|3|%PATH%|x|")]
    [InlineData("~/", "printf %s 'it'\\''s'; [ $PWD = $HOME ] && echo ' nha'", "it's nha\n")]
    [InlineData("/tmp", "printf a\nprintf b", "ab")]
    public void The_copied_line_really_runs_in_powershell(string path, string command, string expected)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("XE_REAL_WSL") == "1", "Cần XE_REAL_WSL=1");
        string line = "[Console]::OutputEncoding = [Text.Encoding]::UTF8; " + SystemLauncher.Line("Ubuntu", path, command);
        using var process = Process.Start(new ProcessStartInfo("powershell.exe", ["-NoProfile", "-NonInteractive", "-EncodedCommand", Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(line))])
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = System.Text.Encoding.UTF8 })!;
        process.StandardInput.Close();
        var error = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        Assert.Equal(expected, process.StandardOutput.ReadToEnd().ReplaceLineEndings("\n").TrimStart('\uFEFF'));
        process.WaitForExit();
    }

    [Fact]
    public void An_empty_terminal_waits_for_commands_in_the_folder()
    {
        var (code, output) = Bash(SystemLauncher.Shell(Sample("/usr/share")), "pwd\nexit 3\n");
        Assert.Equal(3, code);
        Assert.Contains("/usr/share", output);
    }

    [Fact]
    public void Keeping_the_window_open_leaves_a_shell_after_the_command()
    {
        var project = Sample("/usr/share", "exit 7");
        var (code, output) = Bash(SystemLauncher.Run(project, project.Default!, keepOpen: true), "exit 5\n");
        Assert.Equal(5, code);
        Assert.Contains("ma thoat: 7", output);
    }

    [Theory]
    [InlineData("/usr/share", "pwd; exit 7", "/usr/share\n", 7)]
    [InlineData("~", "[ \"$PWD\" = \"$HOME\" ] && printf '%s' \"nháy ' và \\\"\"", "nháy ' và \"", 0)]
    [InlineData("/khong/co/thu/muc", "echo sai", "", 44)]
    public void The_script_really_runs_in_wsl(string path, string command, string expected, int code)
    {
        var project = Sample(path, command);
        var (exit, output) = Bash(SystemLauncher.Run(project, project.Default!, keepOpen: false));
        Assert.Equal(code, exit);
        Assert.Equal(expected, output.Split("\u001b[0m\n\n")[^1]);
    }
}
