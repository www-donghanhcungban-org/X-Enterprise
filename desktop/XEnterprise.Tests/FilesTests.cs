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
    public Func<Task>? BeforeFind { get; set; }
    public int Finds { get; private set; }
    /// <summary>Chuyển và chép thật trong thư mục tạm, thay cho hộp thoại của Windows.</summary>
    public bool ReallyMoves { get; set; }

    public async Task<IReadOnlyList<FileItem>> ListAsync(string folder, CancellationToken cancel)
    {
        if (BeforeList is { } wait) await wait(folder);
        return await disk.ListAsync(folder, cancel);
    }
    public async IAsyncEnumerable<IReadOnlyList<FileItem>> FindAsync(string folder, string name, bool hidden, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancel)
    {
        Finds++;
        if (BeforeFind is { } wait) await wait().WaitAsync(cancel);
        await foreach (var batch in disk.FindAsync(folder, name, hidden, cancel)) yield return batch;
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
    public Task<bool> RecycleAsync(IReadOnlyList<string> paths, nint owner)
    {
        LocalFiles.Writable(paths);
        foreach (string path in paths) { Recycled.Add(Path.GetFileName(path)); File.Delete(path); }
        return Task.FromResult(true);
    }
    public Task<bool> TransferAsync(IReadOnlyList<string> paths, string folder, bool move, nint owner)
    {
        if (ReallyMoves) LocalFiles.Writable(paths.Append(folder));
        Transfers.Add(([.. paths], folder, move));
        foreach (string path in ReallyMoves ? paths : [])
            if (move) Directory.Move(path, Path.Combine(folder, Path.GetFileName(path)));
            else File.Copy(path, Path.Combine(folder, Path.GetFileName(path)));
        return Task.FromResult(true);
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
        Assert.Equal(50, files.Tabs.Count);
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
        Assert.False(await host.Model.Files.RenameAsync(host.Model.Files.Current.Selected[0], "a/b"));
        Assert.False(await host.Model.Files.RenameAsync(host.Model.Files.Current.Selected[0], "ảnh.png"));
        Assert.True(File.Exists(Path.Combine(root, "ghi chú.txt")));
        Assert.True(await host.Model.Files.RenameAsync(host.Model.Files.Current.Selected[0], "Ghi Chú.txt"));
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
        if (!OperatingSystem.IsWindows()) return Task.CompletedTask;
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
    public Task Many_tabs_shrink_and_stay_inside_the_window() => Run((host, _) =>
    {
        for (int i = 0; i < 11; i++) host.Model.Files.NewTab();
        Host.Settle();
        var bar = host.Find<Control>("TabBar");
        var tabs = host.Find<ItemsControl>("Tabs").GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("tab")).ToArray();
        Assert.Equal(12, tabs.Length);
        double right = tabs.Max(tab => tab.TranslatePoint(new Point(tab.Bounds.Width, 0), host.Window)!.Value.X);
        Assert.True(right <= bar.TranslatePoint(new Point(bar.Bounds.Width, 0), host.Window)!.Value.X, "Tab tràn khỏi thanh trên");
        Assert.True(tabs.Min(tab => tab.Bounds.Width) >= 34);
        Assert.True(tabs.Single(tab => tab.Classes.Contains("current")).Bounds.Width >= 130, "Tab đang xem không đủ chỗ cho tên");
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

    /// <summary>Thao tác thật của Windows trên thư mục tạm riêng: chép rồi chuyển, kiểm nội dung còn nguyên.</summary>
    [Fact]
    public async Task Windows_copies_and_moves_real_files()
    {
        if (!OperatingSystem.IsWindows()) return;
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
