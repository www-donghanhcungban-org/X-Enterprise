using System.Diagnostics;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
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
        await test(host, host.Model.Launch);
    }, width: width, prepare: prepare ?? (host => Seed(host)), page: AppPage.Launch);

    static Task Run(Action<Host, LaunchViewModel> test, Action<Host>? prepare = null, double width = 1180) =>
        Run((host, launch) => { test(host, launch); return Task.CompletedTask; }, prepare, width);

    static string[] Rows(LaunchViewModel launch) => [.. launch.Rows.Select(row => row is GroupHeader header ? "# " + header.Title : ((ProjectRow)row).Name)];
    static Button Button(Host host, string content) => host.Window.GetVisualDescendants().OfType<Button>().First(button => button.IsEffectivelyVisible && (button.Content as string) == content);
    static void Click(Host host, Control control)
    {
        var point = control.TranslatePoint(new(control.Bounds.Width / 2, control.Bounds.Height / 2), host.Window)!.Value;
        Avalonia.Headless.HeadlessWindowExtensions.MouseDown(host.Window, point, MouseButton.Left);
        Avalonia.Headless.HeadlessWindowExtensions.MouseUp(host.Window, point, MouseButton.Left);
        Host.Settle();
    }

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
        launch.Store();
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
        launch.Store();
        Assert.True(launch.IsEditing);
        Assert.StartsWith("Nhập thư mục đầy đủ", host.Model.Toast);
        launch.Editor.Path = "~/du-an";
        launch.Editor.Commands[0].Command = " ";
        launch.Store();
        Assert.Contains("Codex", host.Model.Toast);
        foreach (var command in launch.Editor.Commands.ToArray()) launch.Editor.RemoveCommand(command);
        launch.Store();
        Assert.StartsWith("Mỗi dự án cần có", host.Model.Toast);
        Assert.Equal(before, File.ReadAllText(ConfigFile(host)));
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
        Assert.StartsWith("Bản X-Launch riêng đang mở", host.Model.Toast);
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
    public Task A_broken_file_is_reported_and_left_alone(string text) => Run((host, launch) =>
    {
        Assert.Contains("Tệp được giữ nguyên", launch.Problem);
        host.Press(Key.N, RawInputModifiers.Control);
        Assert.False(launch.IsEditing);
        Assert.Equal(text, File.ReadAllText(ConfigFile(host)));
        File.WriteAllText(ConfigFile(host), Saved);
        Click(host, Button(host, "Đọc lại"));
        Assert.Equal("X-Hub", launch.Selected!.Name);
    }, host => Seed(host, text));

    [Fact]
    public Task A_new_machine_starts_empty_and_writes_only_when_asked() => Run((host, launch) =>
    {
        Assert.True(launch.IsEmpty);
        Assert.False(File.Exists(ConfigFile(host)));
        launch.Add();
        launch.Editor!.Path = "~/du-an";
        launch.Store();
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
        launch.Edit();
        host.Shot("launch-" + name + "-3-edit");
        host.Model.Options.ThemeIndex = 1;
        launch.Cancel();
        host.Shot("launch-" + name + "-4-light");
        host.Model.Options.ThemeIndex = 0;
    }, width: width);

    // ---- Đường dẫn và lệnh ----

    [Theory]
    [InlineData(@"C:\X-Enterprise\Bản vẽ\", "/mnt/c/X-Enterprise/Bản vẽ", null)]
    [InlineData("\"d:/a b\"", "/mnt/d/a b", null)]
    [InlineData("C:", "/mnt/c", null)]
    [InlineData(@"C:\", "/mnt/c", null)]
    [InlineData(@"\\wsl.localhost\Ubuntu\home\ten\x", "/home/ten/x", "Ubuntu")]
    [InlineData(@"\\wsl$\Ubuntu-24.04", "/", "Ubuntu-24.04")]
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
        string[] all = [.. SystemLauncher.TabArguments(project, project.Default), .. SystemLauncher.Arguments(project.Distro, SystemLauncher.Run(project, project.Default!, false))];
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

    /// <summary>Chạy thật đoạn lệnh trong WSL, ẩn và chỉ đọc. Máy không có Ubuntu thì bỏ qua.</summary>
    [Theory]
    [InlineData("/usr/share", "pwd; exit 7", "/usr/share\n", 7)]
    [InlineData("~", "[ \"$PWD\" = \"$HOME\" ] && printf '%s' \"nháy ' và \\\"\"", "nháy ' và \"", 0)]
    [InlineData("/khong/co/thu/muc", "echo sai", "", 44)]
    public void The_script_really_runs_in_wsl(string path, string command, string expected, int code)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("XE_REAL_WSL") == "1", "Cần XE_REAL_WSL=1");
        var project = Sample(path, command);
        using var process = Process.Start(new ProcessStartInfo("wsl.exe", SystemLauncher.Arguments("Ubuntu", SystemLauncher.Run(project, project.Default!, keepOpen: false), login: false))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = System.Text.Encoding.UTF8,
        })!;
        process.StandardInput.Close();
        _ = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.Equal(code, process.ExitCode);
        Assert.Equal(expected, output.Split("\u001b[0m\n\n")[^1]);
    }
}
