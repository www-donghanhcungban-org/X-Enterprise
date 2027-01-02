using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using XEnterprise.Services;
using XEnterprise.ViewModels;
using XEnterprise.Views;

namespace XEnterprise.Tests;

/// <summary>Đọc và đổi tên trên ổ đĩa thật trong thư mục tạm; phần gọi Windows chỉ ghi lại yêu cầu.</summary>
sealed class FakeFiles : IFiles
{
    readonly LocalFiles disk = new();
    public List<string> Opened { get; } = [];
    public List<string> Recycled { get; } = [];
    public List<(string[] Paths, string Folder, bool Move)> Transfers { get; } = [];
    public Func<string, Task>? BeforeList { get; set; }
    /// <summary>Mục có thêm trong danh sách. Windows không tạo được hai tên chỉ khác hoa thường, còn thư mục trong WSL thì có.</summary>
    public List<FileItem> Twins { get; } = [];
    /// <summary>Đặt vào để việc chép, chuyển hay xoá còn chạy tới khi bài kiểm cho phép.</summary>
    public Func<Task>? BeforeShell { get; set; }
    /// <summary>Nơi này có Thùng rác. Ổ mạng, USB và WSL thì không.</summary>
    public bool Bin { get; set; } = true;
    public bool HasBin(string path) => Bin;
    public Func<Task>? BeforeFind { get; set; }
    public int Finds { get; private set; }
    /// <summary>Chuyển và chép thật trong thư mục tạm, thay cho hộp thoại của Windows.</summary>
    public bool ReallyMoves { get; set; }

    public async Task<IReadOnlyList<FileItem>> ListAsync(string folder, CancellationToken cancel)
    {
        if (BeforeList is { } wait) await wait(folder);
        return [.. await disk.ListAsync(folder, cancel), .. Twins.Where(twin => Path.GetDirectoryName(twin.Path) == folder)];
    }
    public Func<Task>? BeforeResults { get; set; }
    public async IAsyncEnumerable<IReadOnlyList<FileItem>> FindAsync(string folder, string name, bool hidden, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancel)
    {
        Finds++;
        if (BeforeFind is { } wait) await wait().WaitAsync(cancel);
        await foreach (var batch in disk.FindAsync(folder, name, hidden, cancel))
        {
            if (BeforeResults is { } hold) await hold();
            yield return batch;
        }
    }
    public Func<FileItem, Task>? BeforeThumb { get; set; }
    public async Task<Avalonia.Media.Imaging.Bitmap?> ThumbAsync(FileItem item, CancellationToken cancel)
    {
        if (BeforeThumb is { } wait) await wait(item).WaitAsync(cancel);
        return await disk.ThumbAsync(item, cancel);
    }
    public Func<Task>? BeforePreview { get; set; }
    public async Task<Preview> PreviewAsync(FileItem item, CancellationToken cancel)
    {
        if (BeforePreview is { } wait) await wait();
        return await disk.PreviewAsync(item, cancel);
    }
    public Task<FolderSize> MeasureAsync(string folder, CancellationToken cancel) => disk.MeasureAsync(folder, cancel);
    public IReadOnlyList<FileItem> Drives() => [new("Hệ thống (C:)", Path.GetPathRoot(Path.GetTempPath())!, FileKind.Drive, "Trống 14 GB / 476 GB", null, null)];
    public bool FolderExists(string path) => disk.FolderExists(path);
    public bool FileExists(string path) => disk.FileExists(path);
    public void Open(string path) => Opened.Add(Path.GetFileName(path));
    public string CreateFolder(string parent) => disk.CreateFolder(parent);
    public string Rename(string path, string name) => disk.Rename(path, name);
    public async Task<bool> RecycleAsync(IReadOnlyList<string> paths, nint owner)
    {
        LocalFiles.Writable(paths);
        if (BeforeShell is { } wait) await wait();
        foreach (string path in paths) { Recycled.Add(Path.GetFileName(path)); File.Delete(path); }
        return true;
    }
    public async Task<bool> TransferAsync(IReadOnlyList<string> paths, string folder, bool move, nint owner)
    {
        if (ReallyMoves) LocalFiles.Writable(paths.Append(folder));
        Transfers.Add(([.. paths], folder, move));
        if (BeforeShell is { } wait) await wait();
        foreach (string path in ReallyMoves ? paths : [])
            if (move) Directory.Move(path, Path.Combine(folder, Path.GetFileName(path)));
            else File.Copy(path, Path.Combine(folder, Path.GetFileName(path)));
        return true;
    }
}

[Collection("ui")]
public class FilesTests
{
    /// <summary>Thư mục mẫu: hai thư mục con, vài tệp tên tiếng Việt, một tệp ẩn.</summary>
    static string Seed()
    {
        string root = Directory.CreateTempSubdirectory("xe-files-").FullName;
        Directory.CreateDirectory(Path.Combine(root, "Bản vẽ", "Tầng 6"));
        Directory.CreateDirectory(Path.Combine(root, "Hồ sơ"));
        foreach (var (name, size) in new[] { ("Tầng 10.dwg", 3000), ("Tầng 2.dwg", 2000), ("Bảo ôn ống gió.xlsx", 9000), ("ghi chú.txt", 10), ("ảnh.png", 500) })
            File.WriteAllBytes(Path.Combine(root, name), new byte[size]);
        string hidden = Path.Combine(root, ".nhap.tmp");
        File.WriteAllText(hidden, "");
        if (OperatingSystem.IsWindows()) File.SetAttributes(hidden, FileAttributes.Hidden);
        return root;
    }

    static Task Run(Func<Host, string, Task> test, double width = 1180) => Host.Run(async host =>
    {
        string root = Seed();
        try
        {
            await host.Model.Files.GoAsync(root);
            await Loaded(host);
            host.Find<ListBox>("List").Focus();
            await test(host, root);
        }
        finally
        {
            host.Model.Files.Dispose();
            Directory.Delete(root, true);
        }
    }, width: width, page: AppPage.Files);

    static Task Loaded(Host host) => Host.Until(() => !host.Model.Files.Current.IsLoading);
    static string[] Names(Host host) => [.. host.Model.Files.Current.Items.Select(item => item.Name)];

    static async Task Pick(Host host, params string[] names)
    {
        var list = host.Find<ListBox>("List");
        list.SelectedItems!.Clear();
        foreach (var item in host.Model.Files.Current.Items.Where(item => names.Contains(item.Name))) list.SelectedItems.Add(item);
        await Host.Until(() => host.Model.Files.Current.Selected.Count == names.Length);
    }

    [Fact]
    public async Task Closing_while_the_folder_keeps_changing_leaves_the_next_window_alone()
    {
        string busy = Directory.CreateTempSubdirectory("xe-ghi-").FullName;
        using var stop = new CancellationTokenSource();
        var writing = Task.Run(() =>
        {
            for (int i = 0; !stop.IsCancellationRequested; i++)
            {
                string file = Path.Combine(busy, "a" + i % 50);
                File.WriteAllText(file, "x");
                File.Delete(file);
            }
        }, TestContext.Current.CancellationToken);
        try { for (int i = 0; i < 12; i++) await Host.Run(host => host.Model.Files.GoAsync(busy), page: AppPage.Files); }
        finally
        {
            stop.Cancel();
            await writing;
            Directory.Delete(busy, recursive: true);
        }
    }

    [Fact]
    public Task Folders_come_first_and_numbers_sort_naturally() => Run((host, _) =>
    {
        Assert.Equal(["Bản vẽ", "Hồ sơ", "ảnh.png", "Bảo ôn ống gió.xlsx", "ghi chú.txt", "Tầng 2.dwg", "Tầng 10.dwg"], Names(host));
        var files = host.Model.Files;
        files.SortBy(SortKey.Size);
        Assert.Equal(["Bản vẽ", "Hồ sơ", "ghi chú.txt", "ảnh.png", "Tầng 2.dwg", "Tầng 10.dwg", "Bảo ôn ống gió.xlsx"], Names(host));
        files.SortBy(SortKey.Size);
        Assert.Equal("Bảo ôn ống gió.xlsx", Names(host)[2]);
        Assert.Equal("Bản vẽ", Names(host)[0]);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Filter_ignores_marks_and_is_cleared_by_escape() => Run((host, _) =>
    {
        host.Press(Key.F, RawInputModifiers.Control);
        host.Type("bao on");
        Assert.Equal(["Bảo ôn ống gió.xlsx"], Names(host));
        host.Press(Key.Escape);
        Assert.Equal(7, Names(host).Length);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Typing_in_the_list_filters_and_enter_opens_the_match() => Run(async (host, _) =>
    {
        host.Type("tang 2");
        Assert.Equal(["Tầng 2.dwg"], Names(host));
        host.Press(Key.Enter);
        await Host.Until(() => host.Model.Files.Current.Selected.Count == 1);
        host.Press(Key.Enter);
        Assert.Equal(["Tầng 2.dwg"], host.Files.Opened);
    });

    [Fact]
    public Task Keyboard_still_works_after_the_list_is_read_again() => Run(async (host, root) =>
    {
        host.Press(Key.End);
        await Host.Until(() => host.Model.Files.Current.Selected.Count == 1);
        Assert.Equal("Tầng 10.dwg", host.Model.Files.Current.Selected[0].Name);
        File.WriteAllText(Path.Combine(root, "a.txt"), "x");
        host.Press(Key.F5);
        await Host.Until(() => Names(host).Contains("a.txt"));
        host.Press(Key.Up);
        Assert.Equal("Tầng 2.dwg", Assert.Single(host.Model.Files.Current.Selected).Name);
    });

    [Fact]
    public Task Background_tabs_open_in_the_order_chosen() => Run(async (host, _) =>
    {
        await Pick(host, "Bản vẽ", "Hồ sơ");
        host.Press(Key.Enter, RawInputModifiers.Control);
        Assert.Equal(["Bản vẽ", "Hồ sơ"], host.Model.Files.Tabs.Skip(1).Select(tab => tab.Title));
        Assert.Same(host.Model.Files.Tabs[0], host.Model.Files.Current);
    });

    [Fact]
    public Task Tabs_keep_their_own_place_and_history() => Run(async (host, root) =>
    {
        var files = host.Model.Files;
        await Pick(host, "Bản vẽ");
        host.Press(Key.Enter, RawInputModifiers.Control);
        Assert.Equal(2, files.Tabs.Count);
        Assert.Equal(root, files.Current.Path);
        host.Press(Key.Tab, RawInputModifiers.Control);
        await Loaded(host);
        Assert.Equal("Bản vẽ", files.Current.Title);
        Assert.Equal(["Tầng 6"], Names(host));
        await files.OpenAsync(files.Current.Items[0]);
        host.Press(Key.Left, RawInputModifiers.Alt);
        await Loaded(host);
        Assert.Equal("Bản vẽ", files.Current.Title);
        Assert.True(files.Current.CanGoForward);
        host.Press(Key.D1, RawInputModifiers.Control);
        Assert.Equal(root, files.Current.Path);
        Assert.False(files.Current.CanGoForward);
    });

    [Fact]
    public Task Closed_tabs_come_back_and_the_last_one_is_never_lost() => Run(async (host, root) =>
    {
        var files = host.Model.Files;
        host.Press(Key.W, RawInputModifiers.Control);
        Assert.True(Assert.Single(files.Tabs).IsHome);
        host.Press(Key.T, RawInputModifiers.Control | RawInputModifiers.Shift);
        await Loaded(host);
        Assert.Equal(root, files.Current.Path);
        host.Press(Key.T, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.Equal(2, files.Tabs.Count);
        for (int i = 0; i < 80; i++) files.NewTab();
        Assert.Equal(82, files.Tabs.Count);
    });

    [Fact]
    public Task Tabs_survive_a_restart() => Run((host, root) =>
    {
        host.Model.Files.NewTab();
        host.Model.Files.OpenTab(Path.Combine(root, "Hồ sơ"));
        host.Model.Files.TogglePin(root);
        var saved = new Storage(host.Folder).LoadSettings();
        Assert.Equal([root, "", Path.Combine(root, "Hồ sơ")], saved.Tabs);
        Assert.Equal(2, saved.Tab);
        Assert.Equal([root], saved.Pins);
        Assert.Equal(AppPage.Files, saved.Page);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Going_up_selects_the_folder_just_left() => Run(async (host, root) =>
    {
        await host.Model.Files.GoAsync(Path.Combine(root, "Hồ sơ"));
        await Loaded(host);
        host.Press(Key.Up, RawInputModifiers.Alt);
        await Host.Until(() => host.Model.Files.Current.Selected.Count == 1);
        Assert.Equal("Hồ sơ", host.Model.Files.Current.Selected[0].Name);
    });

    [Fact]
    public Task A_slow_folder_never_overwrites_the_newer_one() => Run(async (host, root) =>
    {
        var gate = new TaskCompletionSource();
        host.Files.BeforeList = folder => folder.EndsWith("Bản vẽ", StringComparison.Ordinal) ? gate.Task : Task.CompletedTask;
        var tab = host.Model.Files.Current;
        var slow = tab.GoAsync(Path.Combine(root, "Bản vẽ"));
        await tab.GoAsync(Path.Combine(root, "Hồ sơ"));
        gate.SetResult();
        await slow;
        Host.Settle();
        Assert.Equal("Hồ sơ", tab.Title);
        Assert.Empty(tab.Items);
        Assert.True(tab.IsEmpty);
    });

    [Fact]
    public Task A_missing_folder_explains_itself_and_can_recover() => Run(async (host, root) =>
    {
        var tab = host.Model.Files.Current;
        await tab.GoAsync(Path.Combine(root, "Không có"));
        Assert.Contains("Không còn thấy", tab.Problem, StringComparison.Ordinal);
        Assert.False(tab.IsEmpty);
        await tab.BackAsync();
        Assert.Null(tab.Problem);
        Assert.Equal(7, tab.Items.Count);
    });

    [Fact]
    public Task Typed_paths_reach_folders_and_files() => Run(async (host, root) =>
    {
        host.Press(Key.L, RawInputModifiers.Control);
        var box = host.Find<TextBox>("PathBox");
        Assert.True(box.IsVisible);
        Assert.Equal(root, box.Text);
        box.Text = "\"" + Path.Combine(root, "Hồ sơ") + "\"";
        host.Press(Key.Enter);
        await Host.Until(() => host.Model.Files.Current.Title == "Hồ sơ");
        Assert.True(await host.Model.Files.GoToTextAsync(Path.Combine(root, "ghi chú.txt")));
        await Host.Until(() => host.Model.Files.Current.Selected.Count == 1);
        Assert.Equal("ghi chú.txt", host.Model.Files.Current.Selected[0].Name);
        Assert.False(await host.Model.Files.GoToTextAsync("khong co gi"));
        Assert.NotNull(host.Model.Toast);
    });

    [Fact]
    public Task Rename_keeps_the_extension_out_of_the_selection_and_refuses_bad_names() => Run(async (host, root) =>
    {
        await Pick(host, "ghi chú.txt");
        host.Press(Key.F2);
        var popup = host.Window.FindControl<FilesView>("FilesPage")!.FindControl<FolderPane>("LeftPane")!.FindControl<Avalonia.Controls.Primitives.Popup>("RenamePopup")!;
        var box = (TextBox)((Border)popup.Child!).Child!;
        Host.Settle();
        Assert.Equal("ghi chú", box.SelectedText);
        Assert.False(await host.Model.Files.RenameAsync(host.Model.Files.Current, host.Model.Files.Current.Selected[0], "a/b"));
        Assert.False(await host.Model.Files.RenameAsync(host.Model.Files.Current, host.Model.Files.Current.Selected[0], "ảnh.png"));
        Assert.True(File.Exists(Path.Combine(root, "ghi chú.txt")));
        Assert.True(await host.Model.Files.RenameAsync(host.Model.Files.Current, host.Model.Files.Current.Selected[0], "Ghi Chú.txt"));
        await Host.Until(() => Names(host).Contains("Ghi Chú.txt"));
        Assert.Equal(["Ghi Chú.txt"], host.Model.Files.Current.Selected.Select(item => item.Name));
    });

    [Fact]
    public Task Delete_goes_to_the_recycle_bin_and_never_touches_drives() => Run(async (host, _) =>
    {
        await Pick(host, "ảnh.png", "ghi chú.txt");
        host.Press(Key.Delete);
        await Host.Until(() => host.Files.Recycled.Count == 2);
        await Host.Until(() => Names(host).Length == 5);
        await host.Model.Files.GoAsync(FolderTab.Home);
        await Loaded(host);
        await Pick(host, host.Model.Files.Current.Items[0].Name);
        host.Press(Key.Delete);
        Assert.Equal(2, host.Files.Recycled.Count);
        Assert.Empty(host.Model.Files.Movable());
    });

    /// <summary>Đóng lúc Windows đang chép thì tệp đích có thể đủ kích thước mà sai nội dung.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Closing_while_files_are_being_worked_on_asks_first(bool delete) => Run(async (host, root) =>
    {
        await Pick(host, "ảnh.png");
        // Lần thứ hai là việc khác, nên phải hỏi lại chứ không đóng luôn vì đã hỏi một lần.
        foreach (string target in new[] { "Hồ sơ", "Bản vẽ" })
        {
            var gate = new TaskCompletionSource();
            host.Files.BeforeShell = () => gate.Task;
            var work = delete ? host.Model.Files.RecycleAsync() : host.Model.Files.TransferAsync([Path.Combine(root, "ảnh.png")], Path.Combine(root, target), move: false);
            host.Window.Close();
            Assert.True(host.Window.IsVisible);
            Assert.StartsWith("Đang chép, chuyển hoặc xoá tệp", host.Model.Toast, StringComparison.Ordinal);
            gate.SetResult();
            await work;
            host.Files.BeforeShell = null;
            if (delete) await Pick(host, "ghi chú.txt");
        }
    });

    [Theory]
    [InlineData(true, "Đã đưa “ảnh.png” vào Thùng rác.", "Đưa vào Thùng rác")]
    [InlineData(false, "Đã xoá hẳn “ảnh.png”.", "Xoá hẳn")]
    public Task Deleting_says_whether_it_can_be_taken_back(bool bin, string told, string label) => Run(async (host, root) =>
    {
        host.Files.Bin = bin;
        await host.Model.Files.GoAsync(Path.Combine(root, "Hồ sơ"));
        await host.Model.Files.GoAsync(root);
        await Loaded(host);
        await Pick(host, "ảnh.png");
        Assert.True(Named(host, label).IsEffectivelyEnabled);
        host.Press(Key.Delete);
        await Host.Until(() => host.Model.Toast == told);
    });

    /// <summary>Linux coi “Makefile” và “makefile” là hai tệp. Chọn một mà xoá cả hai là mất tệp.</summary>
    [Fact]
    public Task A_name_differing_only_in_case_is_not_chosen_too() => Run(async (host, root) =>
    {
        FileItem Twin(string name) => new(name, Path.Combine(root, name), FileKind.Other, "Tệp", 1, null);
        host.Files.Twins.AddRange([Twin("Makefile"), Twin("makefile")]);
        await host.Model.Files.RefreshAsync();
        await Pick(host, "Makefile");
        host.Files.Twins.Add(Twin("khác"));
        await host.Model.Files.RefreshAsync();
        await Host.Until(() => Names(host).Contains("khác"));
        Host.Settle();
        Assert.Equal(["Makefile"], host.Model.Files.Current.Selected.Select(item => item.Name));
        // Tới đúng một tệp cũng vậy.
        await host.Model.Files.ShowPlaceAsync(Twin("makefile"));
        Host.Settle();
        Assert.Equal(["makefile"], host.Model.Files.Current.Selected.Select(item => item.Name));
        // Cả hai cùng được chọn thì cả hai cùng đi.
        string[] linux = [@"\\wsl.localhost\Ubuntu\home\Makefile", @"\\wsl.localhost\Ubuntu\home\makefile"];
        Assert.Equal(linux, FileText.Outermost(linux));
        // Đổi tên một tệp thì tệp kia giữ tên.
        host.Model.Files.Current.Renamed(Path.Combine(root, "Makefile"), Path.Combine(root, "Build"));
        Assert.Contains("makefile", Names(host));
        Assert.Contains("Build", Names(host));
        Assert.DoesNotContain("Makefile", Names(host));
    });

    /// <summary>Trong Linux, đổi tên thư mục “a” không được kéo khung đang mở thư mục “A” theo. Trên ổ Windows thì hai cách viết là một.</summary>
    [Theory]
    [InlineData(@"\\wsl.localhost\Ubuntu\home\", false)]
    [InlineData(@"C:\khong-co\", true)]
    public Task Renaming_a_folder_moves_only_the_tabs_inside_it(string parent, bool follows) => Run(async (host, root) =>
    {
        host.Files.BeforeList = _ => Task.FromException(new FileProblem("không đọc đĩa trong bài này"));
        await host.Model.Files.Current.GoAsync(parent + "A");
        host.Model.Files.Current.Renamed(parent + "a", parent + "moi");
        await Host.Until(() => !host.Model.Files.Current.IsLoading);
        Assert.Equal(parent + (follows ? "moi" : "A"), host.Model.Files.Current.Path);
    });

    [Fact]
    public Task Cut_then_paste_moves_and_copy_then_paste_copies() => Run(async (host, root) =>
    {
        string target = Path.Combine(root, "Hồ sơ");
        foreach (bool move in new[] { true, false })
        {
            await host.Model.Files.GoAsync(root);
            await Loaded(host);
            host.Find<ListBox>("List").Focus();
            await Pick(host, "ảnh.png");
            host.Press(move ? Key.X : Key.C, RawInputModifiers.Control);
            await Host.Until(() => host.Model.Toast?.StartsWith(move ? "Đã cắt" : "Đã sao chép", StringComparison.Ordinal) == true);
            await host.Model.Files.GoAsync(target);
            await Loaded(host);
            host.Find<ListBox>("List").Focus();
            int before = host.Files.Transfers.Count;
            host.Press(Key.V, RawInputModifiers.Control);
            await Host.Until(() => host.Files.Transfers.Count == before + 1);
            var (paths, folder, moved) = host.Files.Transfers[^1];
            Assert.Equal([Path.Combine(root, "ảnh.png")], paths);
            Assert.Equal(target, folder);
            Assert.Equal(move, moved);
        }
    });

    [Fact]
    public Task Hidden_files_show_only_on_request() => Run((host, _) =>
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Thuộc tính ẩn của Windows");
        Assert.DoesNotContain(".nhap.tmp", Names(host));
        host.Press(Key.H, RawInputModifiers.Control);
        Assert.Contains(".nhap.tmp", Names(host));
        return Task.CompletedTask;
    });

    [Fact]
    public Task Changes_on_disk_appear_without_refresh() => Run(async (host, root) =>
    {
        File.WriteAllText(Path.Combine(root, "mới.txt"), "x");
        await Host.Until(() => Names(host).Contains("mới.txt"));
    });

    [Fact]
    public Task Opening_a_file_uses_its_default_app() => Run(async (host, _) =>
    {
        await Pick(host, "Tầng 2.dwg");
        host.Press(Key.Enter);
        Assert.Equal(["Tầng 2.dwg"], host.Files.Opened);
    });

    [Fact]
    public Task Many_tabs_stay_readable_and_the_strip_scrolls() => Run((host, _) =>
    {
        var files = host.Model.Files;
        for (int i = 0; i < 11; i++) files.NewTab();
        Host.Settle();
        var strip = host.Find<ItemsControl>("Tabs");
        Border[] Tabs() => [.. strip.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("tab"))];
        Rect Place(int index) => new(strip.ContainerFromIndex(index)!.TranslatePoint(default, strip)!.Value, strip.ContainerFromIndex(index)!.Bounds.Size);
        void AssertWhole(int index) => Assert.True(Place(index).Left >= -0.5 && Place(index).Right <= strip.Bounds.Width + 0.5, $"tab {index} ở {Place(index)}, dải rộng {strip.Bounds.Width}");
        Assert.Equal(12, Tabs().Length);
        // Tên ngắn như “Máy này” hiện đủ, tab đang xem còn chỗ cho nút đóng.
        Assert.All(Tabs(), tab => Assert.True(tab.GetVisualDescendants().OfType<TextBlock>().First().Bounds.Width >= 80, $"{tab.Bounds.Width}"));
        Assert.True(Tabs().Single(tab => tab.Classes.Contains("current")).Bounds.Width >= 130, "Tab đang xem không đủ chỗ cho tên");
        // Nút “+” vẫn trọn trong thanh.
        var bar = host.Find<Control>("TabBar");
        var plus = bar.GetVisualDescendants().OfType<Button>().Single(button => Avalonia.Automation.AutomationProperties.GetName(button) == "Tab mới");
        Assert.True(plus.TranslatePoint(new Point(plus.Bounds.Width, 0), bar)!.Value.X <= bar.Bounds.Width);

        // Tab đang xem luôn thấy trọn, chuyển bằng phím hay mở cũng vậy.
        AssertWhole(files.Tabs.IndexOf(files.Current));
        foreach (int index in new[] { 0, 11, 5 }) { files.Activate(files.Tabs[index]); Host.Settle(); AssertWhole(index); }

        // Lăn chuột cuộn dải, dừng ở hai đầu.
        void Wheel(double by) { host.Window.MouseWheel(strip.TranslatePoint(new Point(60, 20), host.Window)!.Value, new Vector(0, by)); Host.Settle(); }
        for (int i = 0; i < 40; i++) Wheel(1);
        Assert.Equal(0, Place(0).Left, 0.5);
        for (int i = 0; i < 40; i++) Wheel(-1);
        Assert.Equal(strip.Bounds.Width, Place(11).Right, 0.5);
        // Đóng tab nền khi đang cuộn thì dải không nhảy về tab đang xem.
        files.CloseTab(files.Tabs[10]);
        Host.Settle();
        Assert.Equal(strip.Bounds.Width, Place(10).Right, 0.5);
        Assert.True(Place(5).Left < 0);
        // Đủ chỗ trở lại thì không còn khoảng lệch.
        while (files.Tabs.Count > 2) files.CloseTab(files.Tabs[^1]);
        Host.Settle();
        Assert.Equal(0, Place(0).Left, 0.5);
        return Task.CompletedTask;
    });

    /// <summary>Kéo tab tới mép thì dải cuộn theo, tab đang kéo luôn trong tầm nhìn.</summary>
    [Fact]
    public Task Dragging_a_tab_past_the_edge_scrolls_the_strip() => Run((host, _) =>
    {
        var files = host.Model.Files;
        for (int i = 0; i < 11; i++) files.NewTab();
        files.Activate(files.Tabs[0]);
        Host.Settle();
        var first = files.Current;
        var strip = host.Find<ItemsControl>("Tabs");
        var from = strip.TranslatePoint(new Point(60, 20), host.Window)!.Value;
        host.Window.MouseDown(from, MouseButton.Left);
        double end = strip.Bounds.Width + 70;
        for (double x = 60; x < end; x += 15) { host.Window.MouseMove(from.WithX(from.X - 60 + x)); Host.Settle(); }
        for (int i = 0; i < 30; i++) { host.Window.MouseMove(from.WithX(from.X - 60 + end + i % 2)); Host.Settle(); }
        Assert.Same(first, files.Tabs[^1]);
        var last = strip.ContainerFromIndex(11)!;
        Assert.Equal(strip.Bounds.Width, last.TranslatePoint(new Point(last.Bounds.Width, 0), strip)!.Value.X, 0.5);
        host.Window.MouseUp(from.WithX(from.X - 60 + end), MouseButton.Left);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Tabs_are_dragged_picked_and_closed_with_the_mouse() => Run((host, root) =>
    {
        var files = host.Model.Files;
        files.OpenTab(Path.Combine(root, "Hồ sơ"), activate: false);
        files.OpenTab(Path.Combine(root, "Bản vẽ"), activate: false);
        Host.Settle();
        var strip = host.Find<ItemsControl>("Tabs");
        Point At(int index) => strip.ContainerFromIndex(index)!.TranslatePoint(new Point(60, 20), host.Window)!.Value;
        var first = files.Tabs[0];
        var end = At(2) + new Vector(80, 0);
        host.Window.MouseDown(At(0), MouseButton.Left);
        // Rung tay vài điểm ảnh thì tab đứng yên.
        host.Window.MouseMove(At(0) + new Vector(6, 0));
        Host.Settle();
        Assert.Same(first, files.Tabs[0]);
        for (double x = At(0).X; x < end.X; x += 15) { host.Window.MouseMove(new Point(x, end.Y)); Host.Settle(); }
        host.Window.MouseUp(end, MouseButton.Left);
        Host.Settle();
        Assert.Same(first, files.Tabs[2]);
        Assert.Same(first, files.Current);
        // Thả chuột rồi thì di chuột không kéo tab nữa.
        host.Window.MouseMove(At(0));
        Host.Settle();
        Assert.Same(first, files.Tabs[2]);
        host.Window.MouseDown(At(0), MouseButton.Left);
        host.Window.MouseUp(At(0), MouseButton.Left);
        Assert.Equal("Hồ sơ", files.Current.Title);
        host.Window.MouseDown(At(1), MouseButton.Middle);
        host.Window.MouseUp(At(1), MouseButton.Middle);
        Host.Settle();
        Assert.Equal(["Hồ sơ", first.Title], files.Tabs.Select(tab => tab.Title));
        return Task.CompletedTask;
    });

    // ---- Đang ở đâu, đang đọc hay đã xong ----

    static void Click(Host host, Control target, double x = 0.5)
    {
        var at = target.TranslatePoint(new Point(target.Bounds.Width * x, target.Bounds.Height / 2), host.Window)!.Value;
        host.Window.MouseMove(at);
        Host.Settle();
        host.Window.MouseDown(at, MouseButton.Left);
        host.Window.MouseUp(at, MouseButton.Left);
        Host.Settle();
    }

    static Button Named(Host host, string name) =>
        host.Find<FilesView>("FilesPage").GetVisualDescendants().OfType<Button>().First(button => Avalonia.Automation.AutomationProperties.GetName(button) == name);

    [Fact]
    public Task Clicking_the_middle_of_a_squeezed_tab_switches_instead_of_closing() => Run((host, _) =>
    {
        var files = host.Model.Files;
        for (int i = 0; i < 11; i++) files.NewTab();
        Host.Settle();
        var strip = host.Find<ItemsControl>("Tabs");
        for (int i = 0; i < 40; i++) host.Window.MouseWheel(strip.TranslatePoint(new Point(60, 20), host.Window)!.Value, new Vector(0, 1));
        Host.Settle();
        Click(host, strip.ContainerFromIndex(3)!);
        Assert.Equal((12, 3), (files.Tabs.Count, files.Tabs.IndexOf(files.Current)));
        // Tab đang xem đủ rộng nên vẫn có nút đóng.
        Click(host, strip.ContainerFromIndex(3)!.GetVisualDescendants().OfType<Button>().Single(button => button.IsVisible));
        Assert.Equal(11, files.Tabs.Count);
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_slow_folder_never_looks_empty() => Run(async (host, root) =>
    {
        var tab = host.Model.Files.Current;
        var said = new List<string>();
        tab.PropertyChanged += (_, _) => said.Add(tab.Status);
        var gate = new TaskCompletionSource();
        host.Files.BeforeList = _ => gate.Task;
        var going = tab.GoAsync(Path.Combine(root, "Bản vẽ"));
        Assert.Equal("", tab.Status);
        await Host.Until(() => tab.Status == "Đang đọc…");
        Assert.True(host.Find<TextBlock>("EmptyNote").IsEffectivelyVisible);
        Assert.Equal("Đang đọc thư mục…", host.Find<TextBlock>("EmptyNote").Text);
        host.Shot("tep-dang-doc");
        gate.SetResult();
        await going;
        Host.Settle();
        Assert.Equal("1 mục", tab.Status);
        Assert.False(host.Find<TextBlock>("EmptyNote").IsEffectivelyVisible);
        Assert.DoesNotContain("0 mục", said);

        // Thư mục rỗng thật thì nói rỗng, và đọc lại không làm chữ nháy.
        host.Files.BeforeList = null;
        await tab.GoAsync(Path.Combine(root, "Hồ sơ"));
        said.Clear();
        await tab.RefreshAsync();
        Assert.Equal(["0 mục"], said.Distinct());

        await tab.GoAsync(Path.Combine(root, "Không có"));
        Assert.Equal("Chưa đọc được", tab.Status);
        // Thử lại mà lâu thì thấy là đang đọc, không phải lời báo lỗi cũ.
        gate = new TaskCompletionSource();
        host.Files.BeforeList = _ => gate.Task;
        host.Press(Key.F5);
        await Host.Until(() => tab.Status == "Đang đọc…" && tab.Problem is null);
        gate.SetResult();
        await Host.Until(() => tab.Status == "Chưa đọc được");
    });

    [Fact]
    public Task A_filter_shows_its_share_and_offers_the_subfolders() => Run(async (host, _) =>
    {
        var tab = host.Model.Files.Current;
        host.Type("tang");
        Assert.Equal("2 / 7 mục khớp", tab.Status);
        host.Press(Key.Escape);
        Assert.Equal("7 mục", tab.Status);
        host.Type("tang 6");
        Assert.Equal("0 / 7 mục khớp", tab.Status);
        var deeper = host.Find<Button>("DeeperButton");
        Click(host, deeper);
        await Host.Until(() => Names(host) is ["Tầng 6"] && !tab.IsSearching);
        Assert.False(deeper.IsEffectivelyVisible);
        Assert.True(host.Find<ListBox>("List").IsKeyboardFocusWithin);

        await tab.GoAsync(FolderTab.Home);
        tab.Filter = "khong co";
        Host.Settle();
        Assert.Equal("Không có mục nào khớp bộ lọc.", host.Find<TextBlock>("EmptyNote").Text);
        Assert.False(deeper.IsEffectivelyVisible);
    });

    [Fact]
    public Task Dead_ends_offer_a_way_on() => Run(async (host, root) =>
    {
        var tab = host.Model.Files.Current;
        await tab.GoAsync(Path.Combine(root, "Không có"));
        Host.Settle();
        Click(host, host.Find<Button>("UpButton"));
        await Host.Until(() => tab.Path == root && tab.Items.Count == 7);
        if (!OperatingSystem.IsWindows()) return;
        string hidden = Path.Combine(root, "Hồ sơ", "~$a.docx");
        File.WriteAllText(hidden, "");
        File.SetAttributes(hidden, FileAttributes.Hidden);
        await tab.GoAsync(Path.Combine(root, "Hồ sơ"));
        Host.Settle();
        Assert.Equal("Chỉ có tệp ẩn.", host.Find<TextBlock>("EmptyNote").Text);
        host.Shot("tep-chi-co-tep-an");
        Click(host, host.Find<Button>("ShowHiddenButton"));
        Assert.Equal(["~$a.docx"], Names(host));
        Assert.True(host.Model.Files.ShowHidden);
    });

    [Fact]
    public Task The_open_folder_is_marked_in_the_sidebar() => Run(async (host, root) =>
    {
        var files = host.Model.Files;
        string[] Marked() => [.. host.Find<ItemsControl>("PlaceList").GetVisualDescendants().OfType<Button>()
            .Where(button => button.Classes.Contains("current")).Select(button => ((Place)button.DataContext!).Name)];
        files.TogglePin(root);
        Host.Settle();
        Assert.Equal([Path.GetFileName(root)], Marked());
        host.Press(Key.T, RawInputModifiers.Control);
        Assert.Equal(["Máy này"], Marked());
        host.Press(Key.Tab, RawInputModifiers.Control);
        Assert.Equal([Path.GetFileName(root)], Marked());
        await files.GoAsync(Path.Combine(root, "Hồ sơ"));
        Host.Settle();
        Assert.Empty(Marked());
        // Đọc lại mà không có gì đổi thì giữ nguyên các nút, để không mất tiêu điểm bàn phím.
        var before = files.Places.ToArray();
        host.Press(Key.F5);
        Assert.Equal(before, files.Places);
    });

    [Fact]
    public Task Folders_squeezed_out_of_the_path_are_one_menu_away() => Run(async (host, root) =>
    {
        var files = host.Model.Files;
        var more = host.Find<Button>("MoreCrumbs");
        string deep = root;
        for (int i = 1; i <= 5; i++) deep = Path.Combine(deep, "Cấp số_" + i + " có tên khá là dài");
        Directory.CreateDirectory(deep);
        await files.GoAsync(deep);
        Host.Settle();
        Assert.True(more.IsEffectivelyVisible);
        // Nút và đường dẫn đứng cạnh nhau, không đè lên nhau.
        var shown = host.Find<ItemsControl>("Crumbs").GetVisualDescendants().OfType<Button>().Where(button => button.TranslatePoint(default, host.Find<ItemsControl>("Crumbs"))!.Value.X >= 0).ToArray();
        Assert.True(shown[0].TranslatePoint(default, host.Window)!.Value.X >= more.TranslatePoint(new Point(more.Bounds.Width, 0), host.Window)!.Value.X);
        Click(host, more);
        var menu = TopLevel.GetTopLevel(more)!.GetVisualDescendants().OfType<MenuItem>().ToArray();
        Assert.Equal("Máy này", ((TextBlock)menu[0].Header!).Text);
        Assert.Equal(files.Current.Crumbs.Count, menu.Length + shown.Length);
        var row = menu.First(item => ((TextBlock)item.Header!).Text == Path.GetFileName(root));
        var top = TopLevel.GetTopLevel(row)!;
        var at = row.TranslatePoint(new Point(20, row.Bounds.Height / 2), top)!.Value;
        top.MouseMove(at);
        top.MouseDown(at, MouseButton.Left);
        top.MouseUp(at, MouseButton.Left);
        await Host.Until(() => files.Current.Path == root);
        await files.GoAsync(Path.GetPathRoot(root)!);
        await Loaded(host);
        Host.Settle();
        Assert.False(more.IsEffectivelyVisible);
    });

    // ---- Nút và phím chỉ làm được việc của mình, hoặc nói vì sao không ----

    [Fact]
    public Task Enter_opens_everything_chosen() => Run(async (host, root) =>
    {
        var files = host.Model.Files;
        await Pick(host, "Bản vẽ", "Tầng 2.dwg", "ảnh.png");
        host.Press(Key.Enter);
        Assert.Equal(["ảnh.png", "Tầng 2.dwg"], host.Files.Opened.Order(StringComparer.CurrentCulture));
        Assert.Equal((root, "Bản vẽ"), (files.Current.Path, files.Tabs[1].Title));

        await Pick(host, "Tầng 2.dwg", "ảnh.png");
        host.Press(Key.Enter, RawInputModifiers.Control);
        Assert.Equal("Chỉ thư mục mở được trong tab. Nhấn Enter để mở tệp.", host.Model.Toast);
        Assert.Equal((2, 2), (files.Tabs.Count, host.Files.Opened.Count));

        for (int i = 0; i < 16; i++) File.WriteAllText(Path.Combine(root, "Hồ sơ", i + ".txt"), "");
        await files.GoAsync(Path.Combine(root, "Hồ sơ"));
        await Loaded(host);
        await Pick(host, Names(host));
        host.Press(Key.Enter);
        Assert.Contains("tối đa 15 tệp", host.Model.Toast, StringComparison.Ordinal);
        Assert.Equal(2, host.Files.Opened.Count);
        await Pick(host, Names(host)[1..]);
        host.Press(Key.Enter);
        Assert.Equal(17, host.Files.Opened.Count);
    });

    [Fact]
    public Task Buttons_are_locked_when_they_cannot_work() => Run(async (host, _) =>
    {
        bool[] Usable() => [.. new[] { "Cắt", "Sao chép", "Đổi tên", "Đưa vào Thùng rác" }.Select(name => Named(host, name).IsEffectivelyEnabled)];
        await Pick(host, "ảnh.png");
        Assert.Equal([true, true, true, true], Usable());
        await Pick(host, "ảnh.png", "ghi chú.txt");
        Assert.Equal([true, true, false, true], Usable());
        await host.Model.Files.GoAsync(FolderTab.Home);
        await Loaded(host);
        await Pick(host, host.Model.Files.Current.Items[0].Name);
        Assert.Equal([false, false, false, false], Usable());
    });

    [Fact]
    public Task Turning_on_a_half_that_does_not_fit_says_why() => Run((host, _) =>
    {
        host.Model.IsSidebarOpen = false;
        Host.Settle();
        Click(host, host.Find<Avalonia.Controls.Primitives.ToggleButton>("PreviewButton"));
        Assert.True(host.Model.Files.ShowPreview);
        Assert.Contains("khung xem trước", host.Model.Toast, StringComparison.Ordinal);
        host.Model.Toast = null;
        host.Press(Key.P, RawInputModifiers.Alt);
        Assert.Null(host.Model.Toast);
        host.Press(Key.OemPipe, RawInputModifiers.Control);
        Assert.Contains("F6", host.Model.Toast, StringComparison.Ordinal);
        // Kéo cửa sổ thì không báo.
        host.Model.Toast = null;
        host.Window.Width = 1180;
        Host.Settle();
        host.Window.Width = 560;
        Host.Settle();
        Assert.Null(host.Model.Toast);
        return Task.CompletedTask;
    }, width: 580);

    // ---- Đổi tên ----

    static Avalonia.Controls.Primitives.Popup RenamePopup(Host host) =>
        host.Find<FolderPane>("LeftPane").FindControl<Avalonia.Controls.Primitives.Popup>("RenamePopup")!;

    static async Task BeginRename(Host host, string name)
    {
        await Pick(host, name);
        host.Press(Key.F2);
        Assert.True(RenamePopup(host).IsOpen);
        Assert.True(((Border)RenamePopup(host).Child!).Child!.IsFocused);
    }

    [Fact]
    public Task Clicking_away_keeps_the_new_name_and_escape_drops_it() => Run(async (host, root) =>
    {
        await BeginRename(host, "ghi chú.txt");
        host.Type("bor");
        host.Press(Key.Escape);
        Host.Settle();
        Assert.False(RenamePopup(host).IsOpen);
        Assert.True(File.Exists(Path.Combine(root, "ghi chú.txt")));

        await BeginRename(host, "ghi chú.txt");
        // Từ tiếng Anh đang gõ dở phải về đúng phím gốc, y như khi nhấn Enter.
        host.Type("kool");
        host.Shot("tep-doi-ten");
        Click(host, host.Find<ListBox>("List"), 0.9);
        Assert.False(RenamePopup(host).IsOpen);
        await Host.Until(() => Names(host).Contains("kool.txt"));
        Assert.False(File.Exists(Path.Combine(root, "ghi chú.txt")));

        // Tên không hợp lệ: giữ tên cũ và nói lý do.
        await BeginRename(host, "kool.txt");
        host.Type("a?");
        Click(host, host.Find<ListBox>("List"), 0.9);
        Assert.StartsWith("Tên không được chứa", host.Model.Toast, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(root, "kool.txt")));
    });

    [Fact]
    public Task Clicking_away_while_the_new_name_is_being_saved_does_not_save_twice() => Run(async (host, root) =>
    {
        await BeginRename(host, "ghi chú.txt");
        host.Type("moi");
        var gate = new TaskCompletionSource();
        host.Files.BeforeList = _ => gate.Task;
        host.Press(Key.Enter);
        Click(host, host.Find<ListBox>("List"), 0.9);
        gate.SetResult();
        await Host.Until(() => Names(host).Contains("moi.txt"));
        Assert.Null(host.Model.Toast);
    });

    [Fact]
    public Task A_change_on_disk_does_not_save_a_half_typed_name() => Run(async (host, root) =>
    {
        await BeginRename(host, "ghi chú.txt");
        host.Type("dang");
        File.WriteAllText(Path.Combine(root, "a.txt"), "");
        await Host.Until(() => Names(host).Contains("a.txt"));
        Assert.True(File.Exists(Path.Combine(root, "ghi chú.txt")));
        Assert.True(RenamePopup(host).IsOpen);
        host.Type(" go");
        host.Press(Key.Enter);
        await Host.Until(() => Names(host).Contains("dang go.txt"));
    });

    /// <summary>Chỉ bấm ra ngoài mới ghi tên. Mọi cách khác đưa người dùng rời ô đều đóng ô và bỏ chữ.</summary>
    [Theory]
    [InlineData("lên một cấp")] [InlineData("quay lại")] [InlineData("nhập đường dẫn")] [InlineData("tới ô đường dẫn")]
    [InlineData("tới ô lọc")] [InlineData("lọc")] [InlineData("lọc mà tệp vẫn còn")] [InlineData("tìm sâu")] [InlineData("đổi cách sắp")]
    [InlineData("lưới ảnh")] [InlineData("về danh sách")] [InlineData("tệp biến mất")] [InlineData("ẩn tệp ẩn")]
    [InlineData("tab mới")] [InlineData("tab kế")] [InlineData("tab đổi mà bàn phím đứng yên")] [InlineData("đóng tab")] [InlineData("tab đang xem")] [InlineData("hai khung")]
    [InlineData("Trò chuyện")] [InlineData("Studio")] [InlineData("X-Launch")] [InlineData("Cài đặt")] [InlineData("Trợ giúp")]
    [InlineData("cửa sổ mất kích hoạt")] [InlineData("đóng cửa sổ")]
    public Task Leaving_the_name_box_any_other_way_drops_the_name(string how) => Run(async (host, root) =>
    {
        var files = host.Model.Files;
        string path = Path.Combine(root, "ghi chú.txt");
        if (how is "tab kế" or "đóng tab" or "tab đổi mà bàn phím đứng yên") files.OpenTab(Path.Combine(root, "Hồ sơ"), activate: false);
        if (how == "về danh sách") files.Tiles = true;
        if (how == "ẩn tệp ẩn")
        {
            Assert.SkipUnless(OperatingSystem.IsWindows(), "Thuộc tính ẩn của Windows");
            files.ShowHidden = true;
            File.SetAttributes(path, FileAttributes.Hidden);
            await files.RefreshAsync();
        }
        Host.Settle();
        await BeginRename(host, "ghi chú.txt");
        host.Type("nua");
        const RawInputModifiers control = RawInputModifiers.Control, controlShift = RawInputModifiers.Control | RawInputModifiers.Shift;
        switch (how)
        {
            case "lên một cấp": host.Press(Key.Up, RawInputModifiers.Alt); break;
            case "quay lại": host.Press(Key.Left, RawInputModifiers.Alt); break;
            case "nhập đường dẫn":
                host.Press(Key.L, control);
                host.Find<TextBox>("PathBox").Text = Path.Combine(root, "Hồ sơ");
                host.Press(Key.Enter);
                await Host.Until(() => files.Current.Title == "Hồ sơ");
                break;
            case "tới ô đường dẫn": host.Press(Key.L, control); break;
            case "tới ô lọc": host.Press(Key.F, control); break;
            case "lọc": files.Current.Filter = "dwg"; break;
            case "lọc mà tệp vẫn còn": files.Current.Filter = "ghi"; break;
            case "tìm sâu": host.Press(Key.F, controlShift); break;
            case "đổi cách sắp": files.SortBy(SortKey.Size); break;
            case "lưới ảnh" or "về danh sách": host.Press(Key.D2, controlShift); break;
            case "tệp biến mất":
                File.Move(path, path + ".cu");
                await Host.Until(() => Names(host).Contains("ghi chú.txt.cu"));
                File.Move(path + ".cu", path);
                await Host.Until(() => Names(host).Contains("ghi chú.txt"));
                break;
            case "ẩn tệp ẩn": host.Press(Key.H, control); break;
            case "tab mới": host.Press(Key.T, control); break;
            case "tab kế": host.Press(Key.Tab, control); break;
            case "tab đổi mà bàn phím đứng yên": files.StepTab(1); break;
            case "đóng tab": host.Press(Key.W, control); break;
            case "tab đang xem": host.Press(Key.D1, control); break;
            case "hai khung": host.Press(Key.OemPipe, control); break;
            case "Trò chuyện": host.Press(Key.A, controlShift); break;
            case "Studio": host.Press(Key.G, controlShift); break;
            case "X-Launch": host.Press(Key.L, controlShift); break;
            case "Cài đặt": host.Press(Key.OemComma, control); break;
            case "Trợ giúp": host.Press(Key.F1); break;
            case "cửa sổ mất kích hoạt": Deactivate(host.Window); break;
            case "đóng cửa sổ": host.Window.Close(); break;
        }
        await Loaded(host);
        Host.Settle();
        Assert.False(RenamePopup(host).IsOpen);
        if (how != "đóng cửa sổ") Click(host, host.Window, 0.6);
        Assert.True(File.Exists(path));
        Assert.Empty(Directory.GetFiles(root, "nua*"));
    });

    static void Deactivate(Window window)
    {
        object native = typeof(TopLevel).GetProperty("PlatformImpl", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(window)!;
        ((Action)native.GetType().GetProperty("Deactivated")!.GetValue(native)!)();
        Host.Settle();
    }

    /// <summary>Những phím không rời khỏi tệp đang đổi tên thì không được làm mất chữ.</summary>
    [Fact]
    public Task Keys_that_stay_with_the_file_keep_the_name_box() => Run(async (host, root) =>
    {
        await BeginRename(host, "ghi chú.txt");
        host.Type("no");
        host.Press(Key.F5);
        await Loaded(host);
        host.Press(Key.P, RawInputModifiers.Alt);
        host.Press(Key.B, RawInputModifiers.Control);
        host.Window.Width = 1000;
        Host.Settle();
        host.Type("i");
        host.Press(Key.Enter);
        await Host.Until(() => Names(host).Contains("noi.txt"));
        Assert.True(host.Find<ListBox>("List").IsKeyboardFocusWithin);
    });

    /// <summary>Ghi tên xong thì bàn phím ở danh sách, dù mở ô từ đâu; không thì Enter kế tiếp bấm lại nút và tạo thêm thư mục.</summary>
    [Theory]
    [InlineData("nút", false)]
    [InlineData("ô lọc", false)]
    [InlineData("nút", true)]
    public Task After_naming_a_new_folder_enter_opens_it(string from, bool clickAway) => Run(async (host, root) =>
    {
        if (from == "nút") Click(host, Named(host, "Thư mục mới"));
        else
        {
            host.Press(Key.F, RawInputModifiers.Control);
            host.Press(Key.N, RawInputModifiers.Control | RawInputModifiers.Shift);
        }
        await Host.Until(() => RenamePopup(host).IsOpen);
        host.Type("zz");
        if (clickAway) Click(host, host.Find<ListBox>("List"), 0.9);
        else host.Press(Key.Enter);
        await Host.Until(() => Names(host).Contains("zz"));
        await Loaded(host);
        Host.Settle();
        // Bấm ra chỗ trống có thể bỏ chọn dòng vừa đặt tên.
        if (clickAway) await Pick(host, "zz");
        host.Press(Key.Enter);
        Host.Settle();
        Assert.False(RenamePopup(host).IsOpen);
        await Host.Until(() => host.Model.Files.Current.Title == "zz");
        Assert.Equal(3, Directory.GetDirectories(root).Length);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task After_renaming_from_the_button_the_list_has_the_keyboard(bool clickAway) => Run(async (host, _) =>
    {
        await Pick(host, "ghi chú.txt");
        Click(host, Named(host, "Đổi tên"));
        Assert.True(RenamePopup(host).IsOpen);
        host.Type("zz");
        if (clickAway) Click(host, host.Find<ListBox>("List"), 0.9);
        else host.Press(Key.Enter);
        await Host.Until(() => Names(host).Contains("zz.txt"));
        await Loaded(host);
        Host.Settle();
        Assert.True(host.Find<ListBox>("List").IsKeyboardFocusWithin);
    });

    [Fact]
    public Task The_first_arrow_moves_after_clicking_out_of_the_name_box() => Run(async (host, _) =>
    {
        await Pick(host, "ghi chú.txt");
        string before = Assert.Single(host.Model.Files.Current.Selected).Name;
        host.Press(Key.F2);
        Click(host, host.Find<ListBox>("List"), 0.9);
        Host.Settle();
        host.Press(Key.Up);
        Assert.NotEqual(before, Assert.Single(host.Model.Files.Current.Selected).Name);
    });

    static ListBoxItem? RowOf(Host host, string name) =>
        host.Find<ListBox>("List").GetRealizedContainers().OfType<ListBoxItem>().FirstOrDefault(row => (row.DataContext as FileItem)?.Name == name);

    /// <summary>
    /// Ô đổi tên nằm đè đúng tên tệp: ở danh sách thì chữ trong ô trùng chỗ với tên, ở lưới thì ô nằm gọn trong thẻ.
    /// Dòng bị mép trên danh sách che một phần thì ô dừng ở mép đó.
    /// </summary>
    static void AssertBoxOn(Host host, string name)
    {
        Assert.True(RenamePopup(host).IsOpen);
        Rect On(Control control) => new(control.TranslatePoint(default, host.Window)!.Value, control.Bounds.Size);
        bool tiles = host.Model.Files.Tiles;
        var row = RowOf(host, name)!;
        var words = row.GetVisualDescendants().OfType<Control>().First(control => tiles ? control is XEnterprise.Controls.TileName : control is TextBlock);
        var box = (TextBox)((Border)RenamePopup(host).Child!).Child!;
        Rect card = On(row), label = On(words), frame = On(box), typed = On(box.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.TextPresenter>().Single());
        string where = $"thẻ ở {card}, tên ở {label}, ô ở {frame}, chữ ở {typed}";
        Assert.True(frame.Left >= card.Left - 1 && frame.Right <= card.Right + 1, where);
        Assert.True(tiles ? Math.Abs(frame.Center.X - label.Center.X) < 1 : Math.Abs(typed.Left - label.Left) < 1, where);
        double off = tiles ? typed.Top - label.Top : typed.Center.Y - label.Center.Y;
        Assert.True(Math.Abs(off) < 2 || off > 0 && Math.Abs(frame.Top - On(host.Find<ListBox>("List")).Top) < 2, where);
    }

    static async Task Many(Host host, string root, bool tiles)
    {
        for (int i = 0; i < 90; i++) File.WriteAllText(Path.Combine(root, $"tep {i:00}.txt"), "");
        foreach (string name in new[] { "an 0.txt", "an 1.txt" })
        {
            File.WriteAllText(Path.Combine(root, name), "");
            if (OperatingSystem.IsWindows()) File.SetAttributes(Path.Combine(root, name), FileAttributes.Hidden);
        }
        host.Model.Files.Tiles = tiles;
        await host.Model.Files.RefreshAsync();
        await Loaded(host);
        Host.Settle();
    }

    static void Scroll(Host host, double by)
    {
        var scroll = host.Find<ListBox>("List").Scroll!;
        scroll.Offset = scroll.Offset.WithY(scroll.Offset.Y + by);
        Host.Settle();
    }

    /// <summary>Các dòng dịch chỗ mà tệp vẫn thấy được thì ô đi theo tệp, chữ đang gõ còn nguyên.</summary>
    [Theory]
    [InlineData("khung xem trước", true)] [InlineData("thu cửa sổ", true)] [InlineData("cuộn", true)] [InlineData("tệp mới", true)]
    [InlineData("hiện tệp ẩn", false)] [InlineData("cuộn", false)] [InlineData("tệp mới", false)] [InlineData("tệp mới khi đã cuộn sâu", false)]
    [InlineData("tệp mới khi đã cuộn sâu", true)] [InlineData("ẩn thanh bên", false)]
    public Task The_name_box_follows_its_file(string how, bool tiles) => Run(async (host, root) =>
    {
        await Many(host, root, tiles);
        string name = "tep 00.txt";
        if (how.EndsWith("sâu", StringComparison.Ordinal)) { host.Press(Key.End); name = "tep 80.txt"; }
        await BeginRename(host, name);
        AssertBoxOn(host, name);
        host.Type("nua");
        var before = RowOf(host, name)!.TranslatePoint(default, host.Window);
        switch (how)
        {
            case "khung xem trước": host.Press(Key.P, RawInputModifiers.Alt); break;
            case "thu cửa sổ": host.Window.Width = 900; break;
            case "cuộn": Scroll(host, 40); break;
            case "hiện tệp ẩn":
                Assert.SkipUnless(OperatingSystem.IsWindows(), "Thuộc tính ẩn của Windows");
                host.Press(Key.H, RawInputModifiers.Control);
                await Host.Until(() => Names(host).Contains("an 0.txt"));
                break;
            case "ẩn thanh bên": host.Press(Key.B, RawInputModifiers.Control); break;
            default:
                File.WriteAllText(Path.Combine(root, "a.txt"), "");
                await Host.Until(() => Names(host).Contains("a.txt"));
                break;
        }
        await Loaded(host);
        Host.Settle();
        Assert.NotEqual(before, RowOf(host, name)!.TranslatePoint(default, host.Window));
        AssertBoxOn(host, name);
        if (how is "khung xem trước" or "hiện tệp ẩn") host.Shot("tep-doi-ten-" + (tiles ? "luoi" : "danh-sach"));
        host.Press(Key.Enter);
        await Host.Until(() => Names(host).Contains("nua.txt"));
        Assert.False(File.Exists(Path.Combine(root, name)));
    });

    /// <summary>Tên dài trong lưới thì ô xuống dòng ngay trong thẻ, không tràn sang thẻ bên.</summary>
    [Fact]
    public Task A_long_name_wraps_inside_its_tile() => Run(async (host, root) =>
    {
        const string name = "a biên bản họp giao ban tuần 51 về tiến độ lắp đặt ống gió.docx";
        File.WriteAllText(Path.Combine(root, name), "");
        host.Model.Files.Tiles = true;
        await host.Model.Files.RefreshAsync();
        await Loaded(host);
        Host.Settle();
        await BeginRename(host, name);
        AssertBoxOn(host, name);
        Assert.InRange(RenamePopup(host).Child!.Bounds.Height, 50, 140);
        host.Shot("tep-doi-ten-dai");
    });

    /// <summary>Tệp ra khỏi khung nhìn thì danh sách cuộn lại tới nó. Đóng ô giữa lúc gõ thì phím kế tiếp thành lệnh của danh sách.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task The_name_box_stays_when_its_file_scrolls_out_of_view(bool tiles) => Run(async (host, root) =>
    {
        await Many(host, root, tiles);
        await BeginRename(host, "tep 07.txt");
        host.Type("nua");
        var list = host.Find<ListBox>("List");
        // Lăn chuột khi ô đang mở thì danh sách đứng yên.
        host.Window.MouseWheel(list.TranslatePoint(new Point(list.Bounds.Width * 0.9, 60), host.Window)!.Value, new Vector(0, -1));
        Host.Settle();
        AssertBoxOn(host, "tep 07.txt");
        for (int i = 0; i < 60; i++)
        {
            Scroll(host, 15);
            AssertBoxOn(host, "tep 07.txt");
        }
        // Nhảy xa tới mức dòng của tệp không còn được dựng.
        Scroll(host, list.Scroll!.Extent.Height);
        AssertBoxOn(host, "tep 07.txt");
        host.Type(" xong");
        host.Press(Key.Enter);
        await Host.Until(() => Names(host).Contains("nua xong.txt"));
        Assert.False(File.Exists(Path.Combine(root, "tep 07.txt")));
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task The_name_box_stays_when_a_shorter_window_hides_its_file(bool tiles) => Run(async (host, root) =>
    {
        await Many(host, root, tiles);
        string name = tiles ? "tep 07.txt" : "tep 09.txt";
        await BeginRename(host, name);
        host.Type("nua");
        host.Window.Height = host.Window.MinHeight;
        Host.Settle();
        AssertBoxOn(host, name);
        host.Shot("tep-doi-ten-cua-so-thap-" + (tiles ? "luoi" : "danh-sach"));
        host.Press(Key.Enter);
        await Host.Until(() => Names(host).Contains("nua.txt"));
    });

    /// <summary>Tệp ở dòng cuối bị đẩy ra ngoài giữa lúc gõ: Delete và Backspace vẫn sửa chữ, không xoá tệp và không rời thư mục.</summary>
    [Theory]
    [InlineData("khung xem trước", true)] [InlineData("tệp mới", true)] [InlineData("tệp mới", false)]
    public Task Keys_stay_in_the_name_box_when_its_file_is_pushed_out_of_view(string how, bool tiles) => Run(async (host, root) =>
    {
        await Many(host, root, tiles);
        var list = host.Find<ListBox>("List");
        string name = list.GetRealizedContainers().Where(row => row.TranslatePoint(new Point(0, row.Bounds.Height), list)!.Value.Y <= list.Bounds.Height)
            .Select(row => ((FileItem)row.DataContext!).Name).Where(each => each.StartsWith("tep", StringComparison.Ordinal)).Max()!;
        await BeginRename(host, name);
        host.Type("nua");
        if (how == "tệp mới")
        {
            File.WriteAllText(Path.Combine(root, "a.txt"), "");
            await Host.Until(() => Names(host).Contains("a.txt"));
        }
        else host.Press(Key.P, RawInputModifiers.Alt);
        // Con trỏ đứng trước đuôi tệp, nên Delete xoá dấu chấm.
        host.Press(Key.Delete);
        host.Press(Key.Back);
        host.Type("oc.");
        Assert.Empty(host.Files.Recycled);
        Assert.Equal((root, ""), (host.Model.Files.Current.Path, host.Model.Files.Current.Filter));
        AssertBoxOn(host, name);
        host.Press(Key.Enter);
        await Host.Until(() => Names(host).Contains("nuoc.txt"));
        Assert.False(File.Exists(Path.Combine(root, name)));
    });

    /// <summary>Tệp không còn thì ô đóng cùng lúc với danh sách đổi, không chờ lượt vẽ kế.</summary>
    [Fact]
    public Task The_name_box_closes_together_with_its_file() => Run(async (host, root) =>
    {
        await BeginRename(host, "ghi chú.txt");
        bool? open = null;
        host.Model.Files.Current.PropertyChanged += (_, change) => { if (change.PropertyName == nameof(FolderTab.Items)) open ??= RenamePopup(host).IsOpen; };
        File.Delete(Path.Combine(root, "ghi chú.txt"));
        await Host.Until(() => open is not null);
        Assert.False(open);
        Assert.True(host.Find<ListBox>("List").IsKeyboardFocusWithin);
    });

    [Fact]
    public Task The_name_box_opens_on_a_tile_in_the_smallest_window() => Run(async (host, root) =>
    {
        host.Window.Height = host.Window.MinHeight;
        await Many(host, root, tiles: true);
        await BeginRename(host, "tep 60.txt");
        Assert.True(RenamePopup(host).IsOpen);
    }, width: 560);

    /// <summary>Tên đã ghi thì ô đóng ngay. Chờ thư mục đọc lại mới đóng thì ô nằm lại trong lúc danh sách dịch chỗ.</summary>
    [Fact]
    public Task Enter_closes_the_name_box_before_a_slow_folder_is_read_again() => Run(async (host, root) =>
    {
        await BeginRename(host, "ghi chú.txt");
        host.Type("moi");
        var gate = new TaskCompletionSource();
        host.Files.BeforeList = _ => gate.Task;
        host.Press(Key.Enter);
        Assert.True(File.Exists(Path.Combine(root, "moi.txt")));
        Assert.False(RenamePopup(host).IsOpen);
        gate.SetResult();
        await Host.Until(() => Names(host).Contains("moi.txt"));
        Assert.Equal("moi.txt", host.Model.Files.Current.Selected.Single().Name);
        Assert.True(host.Find<ListBox>("List").IsKeyboardFocusWithin);
    });

    /// <summary>Thư mục đọc chậm: phím nhấn ngay sau khi ghi tên phải dùng tên mới, không phải đường dẫn đã mất.</summary>
    [Fact]
    public Task Keys_right_after_a_rename_use_the_new_path() => Run(async (host, root) =>
    {
        var gate = new TaskCompletionSource();
        host.Files.BeforeList = folder => folder == root ? gate.Task : Task.CompletedTask;
        var files = host.Model.Files;

        await BeginRename(host, "ghi chú.txt");
        host.Type("moi");
        host.Press(Key.Enter);
        host.Press(Key.Enter);
        Assert.Equal(["moi.txt"], host.Files.Opened);
        host.Press(Key.F2);
        AssertBoxOn(host, "moi.txt");
        host.Type("hai");
        // Đọc xong giữa lúc gõ thì ô vẫn mở.
        gate.SetResult();
        await Loaded(host);
        AssertBoxOn(host, "moi.txt");
        gate = new TaskCompletionSource();
        host.Press(Key.Enter);
        Assert.True(File.Exists(Path.Combine(root, "hai.txt")));
        Assert.Equal("hai.txt", files.Current.Selected.Single().Name);
        Assert.Null(host.Model.Toast);

        await BeginRename(host, "Bản vẽ");
        host.Type("ban ve moi");
        host.Press(Key.Enter);
        host.Press(Key.Enter);
        await Loaded(host);
        Assert.Equal((Path.Combine(root, "ban ve moi"), null), (files.Current.Path, files.Current.Problem));
        Assert.Equal(["Tầng 6"], Names(host));
        gate.SetResult();
    });

    /// <summary>Tên mới vào đúng chỗ theo cách sắp ngay, ở cả hai khung, và lượt đọc lại sau đó không đổi gì thêm.</summary>
    [Fact]
    public Task A_new_name_shows_everywhere_before_the_folder_is_read_again() => Run(async (host, root) =>
    {
        var files = host.Model.Files;
        files.ShowPreview = true;
        files.IsSplit = true;
        await Host.Until(() => !files.Right!.IsLoading);
        var other = host.Find<FolderPane>("RightPane").FindControl<ListBox>("List")!;
        other.SelectedItem = files.Right!.Items.First(item => item.Name == "ghi chú.txt");
        await BeginRename(host, "ghi chú.txt");
        await Host.Until(() => files.Card is { IsReady: true, Title: "ghi chú.txt" });
        int previews = 0;
        host.Files.BeforePreview = () => { previews++; return Task.CompletedTask; };
        var gate = new TaskCompletionSource();
        host.Files.BeforeList = _ => gate.Task;
        host.Press(Key.A, RawInputModifiers.Control);
        host.Type("a.csv");
        host.Press(Key.Enter);
        string[] sorted = ["Bản vẽ", "Hồ sơ", "a.csv", "ảnh.png", "Bảo ôn ống gió.xlsx", "Tầng 2.dwg", "Tầng 10.dwg"];
        foreach (var tab in new[] { files.Current, files.Right! })
        {
            Assert.Equal(sorted, tab.Items.Select(item => item.Name));
            var item = Assert.Single(tab.Selected);
            Assert.Equal((Path.Combine(root, "a.csv"), FileKind.Sheet, "Bảng CSV"), (item.Path, item.Kind, item.Type));
        }
        await Host.Until(() => files.Card is { IsReady: true, Title: "a.csv" });
        var before = files.Current.Items;
        gate.SetResult();
        await Loaded(host);
        Assert.Same(before, files.Current.Items);
        Assert.Equal(1, previews);
    });

    /// <summary>Kết quả tìm sâu nằm trong thư mục vừa đổi tên cũng đi theo tên mới.</summary>
    [Fact]
    public Task Late_search_results_cannot_restore_the_old_folder_name() => Run(async (host, root) =>
    {
        var tab = host.Model.Files.Current;
        tab.Deep = true;
        tab.Filter = "ve";
        await Host.Until(() => !tab.IsSearching && tab.Items.Count == 1);
        var results = new TaskCompletionSource();
        var list = new TaskCompletionSource();
        bool captured = false;
        host.Files.BeforeResults = () => { captured = true; return results.Task; };
        var previous = tab.RefreshAsync();
        await Host.Until(() => captured);
        host.Files.BeforeList = _ => list.Task;
        var rename = host.Model.Files.RenameAsync(tab, tab.Items.Single(), "ve moi");
        try
        {
            results.SetResult();
            await previous;
            Assert.Equal(Path.Combine(root, "ve moi"), Assert.Single(tab.Items).Path);
        }
        finally
        {
            list.SetResult();
            await rename;
        }
        Assert.Equal(Path.Combine(root, "ve moi"), Assert.Single(tab.Selected).Path);
    });

    [Fact]
    public Task Other_pane_drops_stale_results_after_nested_rename() => Run(async (host, root) =>
    {
        var files = host.Model.Files;
        string folder = Path.Combine(root, "Hồ sơ");
        Directory.CreateDirectory(Path.Combine(folder, "drawing123"));
        files.IsSplit = true;
        var search = files.Other!;
        await Host.Until(() => !search.IsLoading);
        await files.Current.GoAsync(folder);
        search.Deep = true;
        search.Filter = "drawing123";
        await Host.Until(() => !search.IsSearching && search.Items.Count == 1);
        var release = new TaskCompletionSource();
        bool captured = false;
        host.Files.BeforeResults = () => { captured = true; return release.Task; };
        var previous = search.RefreshAsync();
        try
        {
            await Host.Until(() => captured);
            host.Files.BeforeResults = null;
            var item = files.Current.Items.Single(i => i.Name == "drawing123");
            Assert.True(await files.RenameAsync(files.Current, item, "drawing123 new"));
        }
        finally { release.TrySetResult(); }
        await previous;
        await Host.Until(() => !search.IsSearching && !search.IsLoading);
        Assert.Equal(Path.Combine(folder, "drawing123 new"), Assert.Single(search.Items).Path);
    });

    [Fact]
    public Task Found_files_follow_the_new_name_of_their_folder() => Run(async (host, root) =>
    {
        var tab = host.Model.Files.Current;
        Directory.CreateDirectory(Path.Combine(root, "Bản vẽ", "vẽ con"));
        tab.Deep = true;
        tab.Filter = "ve";
        await Host.Until(() => !tab.IsSearching && tab.Items.Count == 2);
        await BeginRename(host, "Bản vẽ");
        host.Type("ve moi");
        var gate = new TaskCompletionSource();
        host.Files.BeforeList = _ => gate.Task;
        host.Press(Key.Enter);
        string folder = Path.Combine(root, "ve moi");
        Assert.Equal([folder, Path.Combine(folder, "vẽ con")], tab.Items.Select(item => item.Path).Order(StringComparer.Ordinal));
        Assert.Equal(folder, tab.Selected.Single().Path);
        gate.SetResult();
        await Host.Until(() => !tab.IsLoading && !tab.IsSearching && tab.Items.Any(item => item.Place == "ve moi"));
        Assert.Equal(folder, tab.Selected.Single().Path);
    });

    [Fact]
    public Task The_menu_of_the_name_box_does_not_save_or_drop_the_name() => Run(async (host, root) =>
    {
        await BeginRename(host, "ghi chú.txt");
        host.Type("moi");
        var box = (TextBox)((Border)RenamePopup(host).Child!).Child!;
        var top = TopLevel.GetTopLevel(box)!;
        var at = box.TranslatePoint(new Point(20, box.Bounds.Height / 2), top)!.Value;
        top.MouseDown(at, MouseButton.Right);
        top.MouseUp(at, MouseButton.Right);
        Host.Settle();
        var menu = Assert.IsType<MenuFlyout>(box.ContextFlyout, exactMatch: false);
        Assert.True(menu.IsOpen);
        var item = menu.Items.OfType<MenuItem>().First(item => item.IsEffectivelyEnabled);
        var place = TopLevel.GetTopLevel(item)!;
        at = item.TranslatePoint(new Point(20, item.Bounds.Height / 2), place)!.Value;
        place.MouseMove(at);
        place.MouseDown(at, MouseButton.Left);
        place.MouseUp(at, MouseButton.Left);
        Host.Settle();
        Assert.True(RenamePopup(host).IsOpen);
        Assert.True(File.Exists(Path.Combine(root, "ghi chú.txt")));
        host.Press(Key.Home);
        host.Type("a ");
        host.Press(Key.Enter);
        await Host.Until(() => Names(host).Contains("a moi.txt"));
    });

    [Fact]
    public Task A_refused_name_can_be_corrected_and_saved() => Run(async (host, root) =>
    {
        await BeginRename(host, "ghi chú.txt");
        host.Type("a?");
        host.Press(Key.Enter);
        Assert.True(RenamePopup(host).IsOpen);
        host.Type("\bb");
        host.Press(Key.Enter);
        await Host.Until(() => Names(host).Contains("ab.txt"));
        Assert.False(RenamePopup(host).IsOpen);
    });

    /// <summary>Thư mục đọc chậm: người dùng đã chọn tệp khác thì Delete phải xoá tệp đó, không phải tệp vừa đổi tên.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task A_file_chosen_while_the_name_is_being_saved_stays_chosen(bool enter) => Run(async (host, root) =>
    {
        var list = host.Find<ListBox>("List");
        await BeginRename(host, "ghi chú.txt");
        host.Type("moi");
        var gate = new TaskCompletionSource();
        host.Files.BeforeList = _ => gate.Task;
        if (enter) host.Press(Key.Enter);
        // Ô còn mở thì cú bấm đầu chỉ đóng ô.
        Click(host, list, 0.9);
        Click(host, list.ContainerFromIndex(Array.IndexOf(Names(host), "ảnh.png"))!, 0.1);
        Assert.Equal("ảnh.png", host.Model.Files.Current.Selected.Single().Name);
        gate.SetResult();
        await Host.Until(() => Names(host).Contains("moi.txt"));
        Assert.Equal("ảnh.png", host.Model.Files.Current.Selected.Single().Name);
        host.Press(Key.Delete);
        await Host.Until(() => host.Files.Recycled.Count > 0);
        Assert.Equal(["ảnh.png"], host.Files.Recycled);
    });

    [Fact]
    public void A_file_open_elsewhere_says_what_to_do()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Linux cho đổi tên tệp đang mở");
        string root = Seed(), path = Path.Combine(root, "Tầng 2.dwg");
        try
        {
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
                Assert.Equal("“Tầng 2.dwg” đang mở trong chương trình khác. Đóng tệp đó rồi thử lại.",
                    Assert.Throws<FileProblem>(() => new LocalFiles().Rename(path, "Tầng 3.dwg")).Message);
            // Tệp bên trong đang mở thì Windows báo thiếu quyền trên cả thư mục.
            File.WriteAllText(Path.Combine(root, "Bản vẽ", "đang mở.dwg"), "");
            using (File.Open(Path.Combine(root, "Bản vẽ", "đang mở.dwg"), FileMode.Open, FileAccess.Read, FileShare.Read))
                Assert.Equal("Chưa đổi được tên “Bản vẽ”. Có thể một tệp bên trong đang mở. Đóng tệp đó rồi thử lại.",
                    Assert.Throws<FileProblem>(() => new LocalFiles().Rename(Path.Combine(root, "Bản vẽ"), "Bản vẽ cũ")).Message);
            Assert.StartsWith("Không còn thấy “mất.dwg”", Assert.Throws<FileProblem>(() => new LocalFiles().Rename(Path.Combine(root, "mất.dwg"), "a.dwg")).Message, StringComparison.Ordinal);
        }
        finally { Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData("a.txt", true)] [InlineData("Bảo ôn (2).xlsx", true)] [InlineData(".gitignore", true)]
    [InlineData("", false)] [InlineData("a:b", false)] [InlineData("a\\b", false)] [InlineData("hỏi?", false)]
    [InlineData("cuối.", false)] [InlineData("cuối ", false)] [InlineData("CON", false)] [InlineData("nul.txt", false)]
    [InlineData("COM1.log", false)] [InlineData("console.log", true)] [InlineData("a\tb", false)]
    public void Windows_name_rules_are_checked_first(string name, bool valid) => Assert.Equal(valid, FileText.NameProblem(name) is null);

    [Theory]
    [InlineData(0, "0 B")] [InlineData(1023, "1.023 B")] [InlineData(1024, "1 KB")] [InlineData(1536, "1,5 KB")]
    [InlineData(6_600_000_000, "6,1 GB")]
    public void Sizes_read_like_vietnamese_numbers(long size, string text) => Assert.Equal(text, FileText.Bytes(size));

    [Fact]
    public void Typed_paths_are_cleaned_not_guessed()
    {
        Assert.Null(FileText.Clean(null));
        Assert.Null(FileText.Clean("thu-muc\\con"));
        Assert.Equal(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), FileText.Clean("~"));
        if (!OperatingSystem.IsWindows()) return;
        Assert.Equal(@"C:\", FileText.Clean("C:"));
        Assert.Equal(@"C:\Windows", FileText.Clean(" \"%SystemRoot%\\\" "), ignoreCase: true);
        Assert.Equal(@"\\may\chung", FileText.Clean(@"\\may\chung\"));
    }

    [Fact]
    public void A_folder_cannot_be_moved_into_itself()
    {
        string root = Path.GetTempPath(), folder = Path.Combine(root, "a"), sibling = Path.Combine(root, "ab");
        Assert.True(LocalFiles.Inside(folder, folder));
        Assert.True(LocalFiles.Inside(Path.Combine(folder, "b"), folder));
        Assert.False(LocalFiles.Inside(sibling, folder));
    }

    /// <summary>Bài kiểm lạc khỏi thư mục tạm của mình phải bị chặn trước khi chạm ổ đĩa. Đích dùng ở đây không có thật.</summary>
    [Fact]
    public async Task Tests_cannot_write_outside_their_own_temporary_folder()
    {
        string root = Seed();
        try
        {
            string inside = Path.Combine(root, "ghi chú.txt"), missing = "khong-co-that-" + Guid.NewGuid().ToString("N");
            string beside = Path.Combine(Path.GetTempPath(), missing), climbing = Path.Combine(root, "..", missing);
            foreach (IFiles files in new IFiles[] { new LocalFiles(), new FakeFiles { ReallyMoves = true } })
                foreach (string outside in new[] { beside, climbing, Path.Combine(Path.GetPathRoot(root)!, missing) })
                {
                    Assert.Throws<InvalidOperationException>(() => files.CreateFolder(outside));
                    Assert.Throws<InvalidOperationException>(() => files.Rename(outside, "tên khác.txt"));
                    await Assert.ThrowsAsync<InvalidOperationException>(() => files.RecycleAsync([outside], 0));
                    await Assert.ThrowsAsync<InvalidOperationException>(() => files.RecycleAsync([inside, outside], 0));
                    await Assert.ThrowsAsync<InvalidOperationException>(() => files.TransferAsync([outside], root, true, 0));
                }
            await Assert.ThrowsAsync<InvalidOperationException>(() => new LocalFiles().TransferAsync([inside], Path.GetTempPath(), false, 0));
            Assert.Throws<InvalidOperationException>(() => new LocalFiles().Open(beside));
            Assert.True(File.Exists(inside));
        }
        finally { Directory.Delete(root, true); }
    }

    /// <summary>Windows cắt dấu chấm và dấu cách cuối tên, nên lệnh nhắm vào “ho-so.” từng rơi vào “ho-so” nằm cạnh.</summary>
    [Theory]
    [InlineData(".")]
    [InlineData(" ")]
    public async Task A_name_windows_would_shorten_never_hits_its_neighbour(string tail)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Chỉ Windows cắt đuôi tên");
        // Tiền tố này cho tạo và xoá đúng tên đã ghi, kể cả tên có đuôi lạ.
        string root = Directory.CreateTempSubdirectory("xe-files-").FullName, raw = @"\\?\" + root + @"\";
        try
        {
            File.WriteAllText(raw + "ho-so", "nằm cạnh");
            File.WriteAllText(raw + "ho-so" + tail, "đang chọn");
            Directory.CreateDirectory(raw + "muc");
            Directory.CreateDirectory(raw + "muc" + tail);
            var disk = new LocalFiles();
            var items = await disk.ListAsync(root, TestContext.Current.CancellationToken);
            string file = items.Single(item => item.Name == "ho-so" + tail).Path, folder = items.Single(item => item.Name == "muc" + tail).Path;
            Assert.Contains("dấu chấm hoặc dấu cách", Assert.Throws<FileProblem>(() => disk.Rename(file, "ten-moi")).Message, StringComparison.Ordinal);
            await Assert.ThrowsAsync<FileProblem>(() => disk.ListAsync(folder, TestContext.Current.CancellationToken));
            Assert.Throws<FileProblem>(() => disk.CreateFolder(folder));
            Assert.Throws<FileProblem>(() => disk.Open(file));
            await Assert.ThrowsAsync<FileProblem>(() => disk.TransferAsync([file], Path.Combine(root, "muc"), move: true, 0));
            await Assert.ThrowsAsync<FileProblem>(() => disk.TransferAsync([Path.Combine(root, "ho-so")], folder, move: true, 0));
            await Assert.ThrowsAsync<FileProblem>(() => disk.RecycleAsync([file], 0));
            Assert.Equal(("nằm cạnh", "đang chọn"), (File.ReadAllText(raw + "ho-so"), File.ReadAllText(raw + "ho-so" + tail)));
        }
        finally { Directory.Delete(raw, true); }
    }

    [Theory]
    [InlineData(@"C:\a\b.txt", false)]
    [InlineData(@"C:\", false)]
    [InlineData(@"C:\a\.gitignore", false)]
    [InlineData(@"C:\a\b.", true)]
    [InlineData(@"C:\a\b...", true)]
    [InlineData(@"C:\a\b ", true)]
    [InlineData(@"C:\a.\b", true)]
    [InlineData(@"C:\a \b", true)]
    [InlineData(@"C:\a..\b", true)]
    [InlineData(@"C:\a\..\b", false)]
    [InlineData(@"\\may\chung\a.", true)]
    [InlineData(@"\\nas.local.\du-an", false)]
    [InlineData(@"\\nas.local.\du-an\x", false)]
    [InlineData(@"\\nas\share.\x", false)]
    [InlineData(@"\\nas\share\a.\x", true)]
    [InlineData(@"\\nas.local.\share\x.", true)]
    [InlineData(@"\\?\C:\a\b.", false)]
    public void Names_windows_would_shorten_are_known(string path, bool shortened)
    {
        Assert.Equal(shortened, FileText.IsShortened(path));
        // Chính .NET đã cắt thì chốt phải biết. Bộ chép tệp của Windows còn cắt nhiều hơn, xem bài dưới.
        if (OperatingSystem.IsWindows() && !path.Contains(@"\..\") && Path.GetFullPath(path) != path) Assert.True(shortened);
    }

    /// <summary>Tệp nằm trong thư mục “muc ” từng bị nhầm với tệp cùng tên trong thư mục “muc” nằm cạnh.</summary>
    [Theory]
    [InlineData(" ")]
    [InlineData("..")]
    public async Task A_file_inside_a_folder_windows_would_shorten_is_left_alone(string tail)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Bộ chép tệp của Windows");
        string root = Seed(), raw = @"\\?\" + root + @"\";
        try
        {
            Directory.CreateDirectory(raw + "muc");
            Directory.CreateDirectory(raw + "muc" + tail);
            File.WriteAllText(raw + @"muc\x.txt", "nằm cạnh");
            File.WriteAllText(raw + "muc" + tail + @"\x.txt", "đang chọn");
            string target = Path.Combine(root, "Hồ sơ");
            foreach (bool move in new[] { false, true })
                await Assert.ThrowsAsync<FileProblem>(() => new LocalFiles().TransferAsync([Path.Combine(root, "muc" + tail, "x.txt")], target, move, 0));
            Assert.False(File.Exists(Path.Combine(target, "x.txt")));
            Assert.Equal("nằm cạnh", File.ReadAllText(raw + @"muc\x.txt"));
        }
        finally { Directory.Delete(raw, true); }
    }

    [Fact]
    public void Only_a_fixed_drive_has_a_recycle_bin()
    {
        var files = new LocalFiles();
        Assert.False(files.HasBin(@"\\wsl.localhost\Ubuntu\home\a"));
        Assert.False(files.HasBin(@"\\may\chung"));
        Assert.True(files.HasBin(""));
        if (OperatingSystem.IsWindows()) Assert.True(files.HasBin(Environment.SystemDirectory));
    }

    /// <summary>Người dùng vẫn chọn thoát thì tiến trình chờ Windows chép xong tệp đang dở.</summary>
    [Fact]
    public void The_process_waits_for_windows_to_finish() => Assert.False(LocalFiles.Worker(() => { }).IsBackground);

    /// <summary>Thao tác thật của Windows trên thư mục tạm riêng: chép rồi chuyển, kiểm nội dung còn nguyên.</summary>
    [Fact]
    public async Task Windows_copies_and_moves_real_files()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Bộ chép tệp của Windows");
        string root = Seed();
        try
        {
            var disk = new LocalFiles();
            string from = Path.Combine(root, "ghi chú.txt"), target = Path.Combine(root, "Hồ sơ");
            File.WriteAllText(from, "nội dung");
            Assert.True(await disk.TransferAsync([from], target, move: false, 0));
            Assert.True(File.Exists(from));
            Assert.Equal("nội dung", File.ReadAllText(Path.Combine(target, "ghi chú.txt")));
            Assert.True(await disk.TransferAsync([from], Path.Combine(root, "Bản vẽ"), move: true, 0));
            Assert.False(File.Exists(from));
            Assert.Equal("nội dung", File.ReadAllText(Path.Combine(root, "Bản vẽ", "ghi chú.txt")));
        }
        finally { Directory.Delete(root, true); }
    }
}
