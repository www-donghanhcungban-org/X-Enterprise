using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using SkiaSharp;
using XEnterprise.Services;
using XEnterprise.ViewModels;
using XEnterprise.Views;

namespace XEnterprise.Tests;

/// <summary>Tìm trong thư mục con, xem trước và kéo thả.</summary>
[Collection("ui")]
public class ExplorerTests
{
    static string Seed()
    {
        string root = Directory.CreateTempSubdirectory("xe-explorer-").FullName;
        Directory.CreateDirectory(Path.Combine(root, "Bản vẽ", "Tầng 6"));
        Directory.CreateDirectory(Path.Combine(root, "Hồ sơ"));
        File.WriteAllText(Path.Combine(root, "ghi chú.txt"), "Kiểm tra bảo ôn tầng 6\n");
        File.WriteAllText(Path.Combine(root, "Bản vẽ", "bảo ôn chung.txt"), "a");
        File.WriteAllText(Path.Combine(root, "Bản vẽ", "Tầng 6", "Bảo ôn ống gió.xlsx"), "abc");
        File.WriteAllText(Path.Combine(root, "Bản vẽ", "Tầng 6", "Tầng 6.dwg"), "abcd");
        using var bitmap = new SKBitmap(60, 40);
        bitmap.Erase(SKColors.Teal);
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 90);
        File.WriteAllBytes(Path.Combine(root, "ảnh.png"), png.ToArray());
        return root;
    }

    static Task Run(Func<Host, string, Task> test, double width = 1180) => Host.Run(async host =>
    {
        string root = Seed();
        try
        {
            await host.Model.Files.GoAsync(root);
            await Host.Until(() => !host.Model.Files.Current.IsLoading);
            host.Find<ListBox>("List").Focus();
            await test(host, root);
        }
        finally
        {
            host.Model.Files.Dispose();
            Directory.Delete(root, true);
        }
    }, width: width, page: AppPage.Files);

    static string[] Names(Host host) => [.. host.Model.Files.Current.Items.Select(item => item.Name)];
    static bool Done(Host host) => host.Model.Files.Current is { IsSearching: false, IsLoading: false };
    static FileItem Item(Host host, string name) => host.Model.Files.Current.Items.First(item => item.Name == name);

    static async Task Pick(Host host, params string[] names)
    {
        var list = host.Find<ListBox>("List");
        list.SelectedItems!.Clear();
        foreach (var item in host.Model.Files.Current.Items.Where(item => names.Contains(item.Name))) list.SelectedItems.Add(item);
        await Host.Until(() => host.Model.Files.Current.Selected.Count == names.Length);
    }

    // ---- Tìm trong thư mục con ----

    [Fact]
    public Task Search_reaches_subfolders_without_marks_and_shows_where() => Run(async (host, _) =>
    {
        host.Press(Key.F, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.True(host.Model.Files.Current.Deep);
        host.Type("bao on");
        await Host.Until(() => Done(host) && Names(host).Length == 2);
        Assert.Equal(["bảo ôn chung.txt", "Bảo ôn ống gió.xlsx"], Names(host));
        Assert.Equal("Bản vẽ", Item(host, "bảo ôn chung.txt").Place);
        Assert.Equal(Path.Combine("Bản vẽ", "Tầng 6"), Item(host, "Bảo ôn ống gió.xlsx").Place);
        Assert.Equal("2 kết quả", host.Model.Files.Current.Status);

        // Tắt tìm sâu thì trở lại lọc trong thư mục đang mở.
        host.Press(Key.F, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.False(host.Model.Files.Current.Deep);
        Assert.Empty(Names(host));
        Assert.Contains("Ctrl+Shift+F", host.Model.Files.Current.EmptyText, StringComparison.Ordinal);
    });

    [Fact]
    public Task A_result_opens_the_folder_that_holds_it() => Run(async (host, root) =>
    {
        var files = host.Model.Files;
        files.Current.Deep = true;
        files.Current.Filter = "ong gio";
        await Host.Until(() => Done(host) && Names(host).Length == 1);
        await files.ShowPlaceAsync(files.Current.Items[0]);
        await Host.Until(() => Done(host) && files.Current.Selected.Count == 1);
        Assert.Equal(Path.Combine(root, "Bản vẽ", "Tầng 6"), files.Current.Path);
        Assert.Equal("Bảo ôn ống gió.xlsx", files.Current.Selected[0].Name);
        Assert.Equal("", files.Current.Filter);
    });

    [Fact]
    public Task A_path_to_a_file_in_the_open_folder_selects_it() => Run(async (host, root) =>
    {
        var files = host.Model.Files;
        string folder = Path.Combine(root, "Bản vẽ", "Tầng 6");
        await files.GoAsync(folder);
        string[] names = [.. files.Current.Items.Where(item => !item.IsFolder).Select(item => item.Name)];
        Assert.True(names.Length > 0);
        // Danh sách không đổi, nhưng lựa chọn vẫn phải theo đường dẫn vừa dán.
        foreach (string name in names)
        {
            Assert.True(await files.GoToTextAsync(Path.Combine(folder, name)));
            await Host.Until(() => files.Current.Selected is [var only] && only.Name == name);
            Assert.Null(files.Current.Reveal);
        }
    });

    [Fact]
    public Task A_file_that_is_not_listed_never_steals_the_selection_later() => Run(async (host, root) =>
    {
        var files = host.Model.Files;
        string folder = Path.Combine(root, "Bản vẽ", "Tầng 6"), hidden = Path.Combine(folder, ".an.txt");
        File.WriteAllText(hidden, "ẩn");
        // Windows ẩn theo thuộc tính, Linux ẩn theo dấu chấm đầu tên.
        if (OperatingSystem.IsWindows()) File.SetAttributes(hidden, FileAttributes.Hidden);
        Assert.True(await files.GoToTextAsync(hidden));
        await Host.Until(() => files.Current.Items.Count > 0);
        Assert.DoesNotContain(files.Current.Items, item => item.Name == ".an.txt");
        Assert.Null(files.Current.Reveal);
    });

    [Fact]
    public Task Leaving_the_folder_drops_the_search() => Run(async (host, root) =>
    {
        var tab = host.Model.Files.Current;
        tab.Deep = true;
        tab.Filter = "tang";
        await host.Model.Files.GoAsync(Path.Combine(root, "Hồ sơ"));
        await Task.Delay(500, TestContext.Current.CancellationToken);
        Host.Settle();
        Assert.False(tab.IsSearching);
        Assert.Empty(tab.Items);
    });

    [Fact]
    public async Task Search_skips_hidden_files_and_survives_links_back_to_the_top()
    {
        string root = Seed();
        try
        {
            string hidden = Path.Combine(root, "Hồ sơ", ".bảo ôn nháp.txt");
            File.WriteAllText(hidden, "");
            if (OperatingSystem.IsWindows()) File.SetAttributes(hidden, FileAttributes.Hidden);
            // Windows chỉ cho tạo lối tắt thư mục khi bật chế độ nhà phát triển.
            try { Directory.CreateSymbolicLink(Path.Combine(root, "Hồ sơ", "vòng lặp"), root); } catch (IOException) { }
            Assert.Equal(2, (await Found(root, "BẢO ÔN", hidden: false)).Count);
            Assert.Equal(3, (await Found(root, "bao on", hidden: true)).Count);
            await Assert.ThrowsAsync<FileProblem>(() => Found(Path.Combine(root, "không có"), "a", hidden: false));
        }
        finally { Directory.Delete(root, true); }
    }

    static async Task<List<FileItem>> Found(string root, string name, bool hidden)
    {
        var found = new List<FileItem>();
        await foreach (var batch in new LocalFiles().FindAsync(root, name, hidden, TestContext.Current.CancellationToken)) found.AddRange(batch);
        return found;
    }

    // ---- Xem trước ----

    [Fact]
    public Task Preview_follows_the_selection() => Run(async (host, _) =>
    {
        var files = host.Model.Files;
        Assert.Null(files.Card);
        host.Press(Key.P, RawInputModifiers.Alt);
        Assert.True(files.ShowPreview);
        Assert.Contains("Chọn một tệp", files.Card!.Note, StringComparison.Ordinal);

        await Pick(host, "ghi chú.txt");
        await Host.Until(() => files.Card is { IsReady: true, Text: not null });
        Assert.Equal("Kiểm tra bảo ôn tầng 6", files.Card.Text);

        await Pick(host, "ảnh.png");
        await Host.Until(() => files.Card is { IsReady: true, Picture: not null });
        Assert.Contains(new PreviewFact("Khổ ảnh", "60 × 40 px"), files.Card.Facts);
        Assert.Equal(60, files.Card.Picture!.PixelSize.Width);

        await Pick(host, "Bản vẽ");
        await Host.Until(() => files.Card is { IsReady: true, Item.Name: "Bản vẽ" });
        Assert.Contains(new PreviewFact("Bên trong", "3 tệp, 1 thư mục"), files.Card.Facts);
        Assert.Contains(new PreviewFact("Dung lượng", "8 B"), files.Card.Facts);

        await Pick(host, "ghi chú.txt", "ảnh.png");
        await Host.Until(() => files.Card?.Title == "Đã chọn 2 mục");
        host.Press(Key.P, RawInputModifiers.Alt);
        Assert.Null(files.Card);
    });

    [Fact]
    public Task Preview_keeps_the_last_of_many_quick_choices() => Run(async (host, _) =>
    {
        var files = host.Model.Files;
        files.ShowPreview = true;
        await Pick(host, "ảnh.png");
        await Pick(host, "Bản vẽ");
        await Pick(host, "ghi chú.txt");
        await Host.Until(() => files.Card is { IsReady: true, Item: not null });
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Host.Settle();
        Assert.Equal("ghi chú.txt", files.Card!.Title);
        Assert.Null(files.Card.Picture);
    });

    [Fact]
    public Task Preview_gives_way_to_the_list_in_a_narrow_window() => Run((host, _) =>
    {
        host.Model.Files.ShowPreview = true;
        host.Model.IsSidebarOpen = false;
        Host.Settle();
        Assert.Equal(0, host.Find<Grid>("PreviewPane").Bounds.Width);
        Assert.True(host.Find<ListBox>("List").Bounds.Width > 500);
        return Task.CompletedTask;
    }, width: 600);

    [Fact]
    public void Text_is_read_in_the_encodings_found_in_old_project_folders()
    {
        Assert.Equal("Bảo ôn", PreviewText.Read(Encoding.UTF8.GetBytes("Bảo ôn\r\n"), cut: false));
        Assert.Equal("Bảo ôn", PreviewText.Read([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("Bảo ôn")], cut: false));
        Assert.Equal("Bảo ôn", PreviewText.Read([0xFF, 0xFE, .. Encoding.Unicode.GetBytes("Bảo ôn")], cut: false));
        // Windows-1258: ả là a kèm dấu hỏi rời (0xD2).
        Assert.Equal("Bảo ôn", PreviewText.Read([(byte)'B', (byte)'a', 0xD2, (byte)'o', (byte)' ', 0xF4, (byte)'n'], cut: false));
        // Cắt ở 64 KB có thể rơi giữa một chữ có dấu.
        byte[] cut = Encoding.UTF8.GetBytes("bảo");
        Assert.Equal("b", PreviewText.Read(cut.AsSpan(0, 2), cut: true));
        Assert.Null(PreviewText.Read([0x50, 0x4B, 3, 4, 0, 0, 1, 2], cut: false));
        Assert.Equal("", PreviewText.Read([], cut: false));
        string wide = PreviewText.Read(Encoding.UTF8.GetBytes(new string('x', 5000)), cut: false)!;
        Assert.Equal(PreviewText.MostColumns + 1, wide.Length);
        Assert.Equal(PreviewText.MostLines, PreviewText.Read(Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("a\n", 9000))), cut: false)!.Split('\n').Length);
    }

    [Fact]
    public void Drawings_lose_the_white_frame_around_them()
    {
        const uint W = 0xFFFFFFFF, D = 0xFF202830;
        uint[] framed = [W, W, W, W, W, D, W, W, W, D, D, W, W, W, W, W];
        Assert.Equal(new PixelRect(1, 1, 2, 2), LocalFiles.Trim(framed, 4, 4));
        Assert.Equal(new PixelRect(0, 0, 4, 4), LocalFiles.Trim([.. Enumerable.Repeat(D, 16)], 4, 4));
        // Bản vẽ trắng tinh vẫn hiện ra thay vì biến mất.
        Assert.Equal(new PixelRect(0, 0, 4, 4), LocalFiles.Trim([.. Enumerable.Repeat(W, 16)], 4, 4));
        // Ảnh phóng từ 256 điểm: hàng pha giữa viền và hình cũng bỏ, cạnh không có viền thì giữ nguyên.
        uint[] scaled = [.. Enumerable.Repeat(W, 512 * 10), .. Enumerable.Repeat(0xFF909498u, 512 * 2), .. Enumerable.Repeat(D, 512 * 500)];
        Assert.Equal(new PixelRect(0, 12, 512, 500), LocalFiles.Trim(scaled, 512, 512));
        // Chỉ có một nét mảnh trên nền trắng thì không cắt mất nét đó.
        uint[] thin = [.. Enumerable.Repeat(W, 512 * 256), .. Enumerable.Repeat(D, 512), .. Enumerable.Repeat(W, 512 * 255)];
        Assert.Equal(new PixelRect(0, 0, 512, 512), LocalFiles.Trim(thin, 512, 512));
        // Kênh trong suốt để trống vẫn là màu trắng.
        Assert.Equal(new PixelRect(0, 1, 4, 3), LocalFiles.Trim([.. Enumerable.Repeat(0x00FFFFFFu, 4), .. Enumerable.Repeat(D, 12)], 4, 4));
    }

    [Fact]
    public Task Preview_never_locks_the_file() => Run(async (host, _) =>
    {
        var disk = new LocalFiles();
        var item = Item(host, "ảnh.png");
        using (File.Open(item.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
            Assert.NotNull((await disk.PreviewAsync(item, TestContext.Current.CancellationToken)).Picture);
        File.Delete(item.Path);
        Assert.Contains("Không còn thấy", (await disk.PreviewAsync(item, TestContext.Current.CancellationToken)).Note, StringComparison.Ordinal);
    });

    // ---- Kéo thả ----

    static readonly string Disk = OperatingSystem.IsWindows() ? @"C:\" : "/";

    [Theory]
    [InlineData("a/tệp.txt", "b", false, false, true)]     // cùng ổ thì chuyển
    [InlineData("a/tệp.txt", "b", true, false, false)]     // Ctrl ép chép
    [InlineData("a/tệp.txt", "a", false, false, null)]     // đã ở đó rồi
    [InlineData("a/tệp.txt", "a", true, false, false)]     // Ctrl trong cùng thư mục: tạo bản sao
    [InlineData("a", "a", false, false, null)]             // vào chính nó
    [InlineData("a", "a/con", true, false, null)]          // vào con của chính nó
    [InlineData("a", "ab", false, false, true)]            // chỉ giống phần đầu tên
    public void Dropping_moves_or_copies_like_windows(string from, string to, bool control, bool shift, bool? moves) =>
        Assert.Equal(moves, FileText.DropMoves([Path.GetFullPath(Path.Combine(Disk, from))], Path.GetFullPath(Path.Combine(Disk, to)), control, shift));

    [Fact]
    public void Dropping_on_another_drive_copies_unless_shift()
    {
        Assert.Null(FileText.DropMoves([Path.Combine(Disk, "a")], FolderTab.Home, false, false));
        if (!OperatingSystem.IsWindows()) return;
        Assert.False(FileText.DropMoves([@"C:\a.txt"], @"D:\b", false, false));
        Assert.True(FileText.DropMoves([@"C:\a.txt"], @"D:\b", false, true));
    }

    static async Task<DataTransfer> Carry(Host host, params string[] paths)
    {
        var data = new DataTransfer();
        foreach (string path in paths)
        {
            IStorageItem? item = Directory.Exists(path)
                ? await host.Window.StorageProvider.TryGetFolderFromPathAsync(path) : await host.Window.StorageProvider.TryGetFileFromPathAsync(path);
            data.Add(DataTransferItem.CreateFile(item!));
        }
        return data;
    }

    static Point Middle(Host host, Visual control) => control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), host.Window)!.Value;

    static ListBoxItem Row(Host host, string name) => (ListBoxItem)host.Find<ListBox>("List").ContainerFromItem(Item(host, name))!;

    static async Task DropOn(Host host, Visual target, RawInputModifiers keys, params string[] paths)
    {
        var at = Middle(host, target);
        const DragDropEffects both = DragDropEffects.Copy | DragDropEffects.Move;
        var data = await Carry(host, paths);
        host.Window.DragDrop(at, RawDragEventType.DragEnter, data, both, keys);
        host.Window.DragDrop(at, RawDragEventType.DragOver, data, both, keys);
        Host.Settle();
        host.Window.DragDrop(at, RawDragEventType.Drop, data, both, keys);
        Host.Settle();
    }

    [Fact]
    public Task Files_drop_into_a_folder_row_a_place_or_a_tab() => Run(async (host, root) =>
    {
        string note = Path.Combine(root, "ghi chú.txt"), papers = Path.Combine(root, "Hồ sơ");
        await DropOn(host, Row(host, "Hồ sơ"), RawInputModifiers.None, note);
        await Host.Until(() => host.Files.Transfers.Count == 1);
        Assert.Equal((papers, true), (host.Files.Transfers[0].Folder, host.Files.Transfers[0].Move));
        Assert.Equal([note], host.Files.Transfers[0].Paths);

        await DropOn(host, Row(host, "Hồ sơ"), RawInputModifiers.Control, note);
        await Host.Until(() => host.Files.Transfers.Count == 2);
        Assert.False(host.Files.Transfers[1].Move);

        // Thả lên một tệp thì vào thư mục đang mở; tệp đang ở sẵn đó nên không có gì để làm.
        await DropOn(host, Row(host, "ảnh.png"), RawInputModifiers.None, note);
        // Thư mục không thả được vào chính nó.
        await DropOn(host, Row(host, "Hồ sơ"), RawInputModifiers.None, papers);
        Assert.Equal(2, host.Files.Transfers.Count);

        host.Model.Files.TogglePin(papers);
        host.Model.Files.OpenTab(Path.Combine(root, "Bản vẽ"), activate: false);
        Host.Settle();
        var place = host.Find<ItemsControl>("PlaceList").GetVisualDescendants().OfType<Button>().Last(button => button.DataContext is Place { Pinned: true });
        await DropOn(host, place, RawInputModifiers.None, note);
        await Host.Until(() => host.Files.Transfers.Count == 3);
        Assert.Equal(papers, host.Files.Transfers[2].Folder);
        Assert.DoesNotContain("drop", place.Classes);

        var tab = host.Window.GetVisualDescendants().OfType<Border>().First(border => border.Classes.Contains("tab") && border.DataContext is FolderTab { IsCurrent: false });
        await DropOn(host, tab, RawInputModifiers.None, note);
        await Host.Until(() => host.Files.Transfers.Count == 4);
        Assert.Equal(Path.Combine(root, "Bản vẽ"), host.Files.Transfers[3].Folder);
    });

    [Fact]
    public Task Holding_files_over_a_tab_opens_it() => Run(async (host, root) =>
    {
        var files = host.Model.Files;
        files.OpenTab(Path.Combine(root, "Bản vẽ"), activate: false);
        Host.Settle();
        var tab = host.Window.GetVisualDescendants().OfType<Border>().First(border => border.Classes.Contains("tab") && border.DataContext is FolderTab { IsCurrent: false });
        var data = await Carry(host, Path.Combine(root, "ghi chú.txt"));
        host.Window.DragDrop(Middle(host, tab), RawDragEventType.DragEnter, data, DragDropEffects.Move, RawInputModifiers.None);
        host.Window.DragDrop(Middle(host, tab), RawDragEventType.DragOver, data, DragDropEffects.Move, RawInputModifiers.None);
        await Host.Until(() => files.Current.Path == Path.Combine(root, "Bản vẽ"));
        host.Window.DragDrop(Middle(host, tab), RawDragEventType.DragLeave, data, DragDropEffects.Move, RawInputModifiers.None);
        Assert.Empty(host.Files.Transfers);
    });

    [Fact]
    public Task A_move_can_be_undone_unless_it_met_a_file_of_the_same_name() => Run(async (host, root) =>
    {
        host.Files.ReallyMoves = true;
        var files = host.Model.Files;
        string note = Path.Combine(root, "ghi chú.txt"), papers = Path.Combine(root, "Hồ sơ"), moved = Path.Combine(papers, "ghi chú.txt");
        Assert.True(await files.TransferAsync([note], papers, move: true));
        Assert.Equal("Hoàn tác", host.Model.ToastAction);
        Assert.False(File.Exists(note));
        host.Model.RunToast();
        await Host.Until(() => File.Exists(note) && !File.Exists(moved));

        host.Files.ReallyMoves = false;
        File.WriteAllText(moved, "bản khác");
        Assert.True(await files.TransferAsync([note], papers, move: true));
        Assert.Null(host.Model.ToastAction);
    });

    [Fact]
    public Task Pressing_one_of_several_chosen_files_keeps_the_group_until_release() => Run(async (host, _) =>
    {
        await Pick(host, "ghi chú.txt", "ảnh.png");
        var at = Middle(host, Row(host, "ảnh.png"));
        host.Window.MouseDown(at, MouseButton.Left);
        Host.Settle();
        Assert.Equal(2, host.Model.Files.Current.Selected.Count);
        host.Window.MouseUp(at, MouseButton.Left);
        Host.Settle();
        Assert.Equal("ảnh.png", Assert.Single(host.Model.Files.Current.Selected).Name);
    });

    static void Press(Host host, string name, RawInputModifiers keys = RawInputModifiers.None)
    {
        host.Window.MouseDown(Middle(host, Row(host, name)), MouseButton.Left, keys);
        Host.Settle();
    }

    static void Lift(Host host, string name, RawInputModifiers keys = RawInputModifiers.None)
    {
        host.Window.MouseUp(Middle(host, Row(host, name)), MouseButton.Left, keys);
        Host.Settle();
    }

    static string Chosen(Host host) => string.Join(" ", host.Model.Files.Current.Selected.Select(item => item.Name).Order(StringComparer.Ordinal));
    static string Cargo(Host host) => string.Join(" ", host.Window.GetVisualDescendants().OfType<FilesView>().Single().Cargo.Select(Path.GetFileName).Order(StringComparer.Ordinal));

    static Task RunLetters(Func<Host, string, Task> test) => Run(async (host, root) =>
    {
        string folder = Directory.CreateDirectory(Path.Combine(root, "chữ")).FullName;
        foreach (string name in new[] { "a", "b", "c", "d" }) File.WriteAllText(Path.Combine(folder, name), name);
        await host.Model.Files.GoAsync(folder);
        await Host.Until(() => host.Model.Files.Current.Items.Count == 4);
        await test(host, folder);
    });

    [Theory]
    [InlineData("a b", "b", RawInputModifiers.None, "a b", "b")]
    [InlineData("a b", "b", RawInputModifiers.Control, "a b", "a")]
    [InlineData("a", "a", RawInputModifiers.Control, "a", "")]
    [InlineData("a", "b", RawInputModifiers.Control, "a b", "a b")]
    [InlineData("a b", "c", RawInputModifiers.None, "c", "c")]
    public Task The_file_under_the_pointer_is_always_carried(string chosen, string pressed, RawInputModifiers keys, string carried, string left) => RunLetters(async (host, _) =>
    {
        await Pick(host, chosen.Split(' '));
        Press(host, pressed, keys);
        Assert.Equal(carried, Cargo(host));
        // Nhả chuột tại chỗ là một cú bấm bình thường.
        Lift(host, pressed, keys);
        Assert.Equal(left, Chosen(host));
        Assert.Equal("", Cargo(host));
    });

    [Fact]
    public Task Shift_on_a_chosen_file_still_picks_the_range() => RunLetters((host, _) =>
    {
        Press(host, "a");
        Lift(host, "a");
        Press(host, "d", RawInputModifiers.Shift);
        Lift(host, "d", RawInputModifiers.Shift);
        Assert.Equal("a b c d", Chosen(host));
        Press(host, "b", RawInputModifiers.Shift);
        Assert.Equal("a b c d", Cargo(host));
        Lift(host, "b", RawInputModifiers.Shift);
        Assert.Equal("a b", Chosen(host));
        Press(host, "c", RawInputModifiers.Shift);
        Lift(host, "c", RawInputModifiers.Shift);
        Assert.Equal("a b c", Chosen(host));
        // Bàn phím đi tiếp từ dòng vừa bấm, không phải từ dòng đầu của nhóm.
        Press(host, "b", RawInputModifiers.Shift);
        Lift(host, "b", RawInputModifiers.Shift);
        host.Press(Key.Down, RawInputModifiers.Shift);
        Assert.Equal("a b c", Chosen(host));
        return Task.CompletedTask;
    });

    [Fact]
    public Task Pressing_again_quickly_carries_the_group_and_two_clicks_still_open() => RunLetters((host, _) =>
    {
        Press(host, "a");
        Lift(host, "a");
        Press(host, "b", RawInputModifiers.Control);
        Lift(host, "b", RawInputModifiers.Control);
        // Lần nhấn thứ hai sát lần trước được tính là bấm đúp.
        Press(host, "b");
        Assert.Equal("a b", Cargo(host));
        Lift(host, "b");
        Press(host, "c");
        Lift(host, "c");
        host.Files.Opened.Clear();
        Press(host, "c");
        Lift(host, "c");
        Assert.Equal(["c"], host.Files.Opened);
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData(PointerType.Pen)]
    [InlineData(PointerType.Touch)]
    public Task Pens_and_fingers_scroll_instead_of_dragging(PointerType type) => RunLetters(async (host, _) =>
    {
        await Pick(host, "a");
        var row = Row(host, "b");
        row.RaiseEvent(new PointerPressedEventArgs(row, new Pointer(77, type, true), host.Window, Middle(host, row), 1,
            new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None));
        Host.Settle();
        Assert.Equal("", Cargo(host));
    });

    [Fact]
    public Task Search_results_only_drop_onto_a_folder() => Run(async (host, root) =>
    {
        host.Files.ReallyMoves = true;
        var tab = host.Model.Files.Current;
        tab.Deep = true;
        tab.Filter = "bảo ôn";
        await Host.Until(() => Done(host) && tab.Items.Count == 2);
        string[] all = [.. tab.Items.Select(item => item.Path)];
        await DropOn(host, Row(host, "Bảo ôn ống gió.xlsx"), RawInputModifiers.None, Item(host, "Bảo ôn ống gió.xlsx").Path);
        await DropOn(host, Row(host, "bảo ôn chung.txt"), RawInputModifiers.None, all);
        Assert.Empty(host.Files.Transfers);
        Assert.All(all, path => Assert.True(File.Exists(path)));

        tab.Filter = "tầng 6";
        await Host.Until(() => Done(host) && tab.Items.Any(item => item.IsFolder));
        string papers = Path.Combine(root, "Bản vẽ", "Tầng 6"), note = Path.Combine(root, "ghi chú.txt");
        await DropOn(host, Row(host, "Tầng 6"), RawInputModifiers.None, note);
        await Host.Until(() => File.Exists(Path.Combine(papers, "ghi chú.txt")));
    });

    [Theory]
    [InlineData("a b c", "b", "a b c")]
    [InlineData("a", "a", "a")]
    [InlineData("a b", "d", "a b")]
    public Task Files_stay_chosen_when_another_app_writes_to_them(string chosen, string changed, string left) => RunLetters(async (host, folder) =>
    {
        await Pick(host, chosen.Split(' '));
        File.AppendAllText(Path.Combine(folder, changed), "thêm nhiều chữ hơn");
        await host.Model.Files.RefreshAsync();
        Host.Settle();
        Assert.Equal(left, Chosen(host));
        Assert.Equal(left, string.Join(" ", host.Find<ListBox>("List").SelectedItems!.OfType<FileItem>().Select(item => item.Name).Order(StringComparer.Ordinal)));
        Assert.Equal(left.Split(' ').Length, host.Model.Files.Movable().Length);

        // Tệp bị xoá thật thì thôi chọn, và tệp mới trùng tên không tự được chọn.
        string gone = Path.Combine(folder, chosen[..1]);
        File.Delete(gone);
        await host.Model.Files.RefreshAsync();
        Host.Settle();
        Assert.DoesNotContain(chosen[..1], Chosen(host), StringComparison.Ordinal);
        File.WriteAllText(gone, "");
        await host.Model.Files.RefreshAsync();
        Host.Settle();
        Assert.DoesNotContain(chosen[..1], Chosen(host), StringComparison.Ordinal);
    });

    [Fact]
    public Task A_folder_and_a_file_inside_it_travel_together_both_ways() => Run(async (host, root) =>
    {
        host.Files.ReallyMoves = true;
        string floor = Path.Combine(root, "Bản vẽ", "Tầng 6"), drawing = Path.Combine(floor, "Tầng 6.dwg"), papers = Path.Combine(root, "Hồ sơ");
        foreach (string[] picked in new[] { new[] { drawing, floor }, [floor, drawing] })
        {
            Assert.True(await host.Model.Files.TransferAsync(picked, papers, move: true));
            Assert.Equal([floor], host.Files.Transfers[^1].Paths);
            Assert.True(File.Exists(Path.Combine(papers, "Tầng 6", "Tầng 6.dwg")));
            Assert.Equal("Hoàn tác", host.Model.ToastAction);
            host.Model.RunToast();
            await Host.Until(() => File.Exists(drawing) && host.Model.Toast == "Đã trả về chỗ cũ.");
            Assert.Empty(Directory.GetFileSystemEntries(papers));
        }
        Assert.Equal([floor, papers], FileText.Outermost([drawing, floor, papers, floor + " cũ", floor.ToUpperInvariant()]).Except([floor + " cũ"]));
    });

    [Fact]
    public Task Undo_returns_each_file_to_its_own_folder() => Run(async (host, root) =>
    {
        host.Files.ReallyMoves = true;
        string papers = Path.Combine(root, "Hồ sơ");
        string[] before = [Path.Combine(root, "Bản vẽ", "bảo ôn chung.txt"), Path.Combine(root, "Bản vẽ", "Tầng 6", "Tầng 6.dwg"), Path.Combine(root, "ghi chú.txt")];
        Assert.True(await host.Model.Files.TransferAsync(before, papers, move: true));
        Assert.Equal(3, Directory.GetFiles(papers).Length);
        Assert.Equal("Hoàn tác", host.Model.ToastAction);
        host.Model.RunToast();
        await Host.Until(() => before.All(File.Exists) && host.Model.Toast == "Đã trả về chỗ cũ.");
        Assert.Empty(Directory.GetFiles(papers));
    });

    /// <summary>Windows đổi tên tệp thành tên thư mục đã mất mà không báo gì.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_missing_folder_refuses_files_instead_of_renaming_them(bool move)
    {
        string root = Seed();
        try
        {
            string note = Path.Combine(root, "ghi chú.txt"), gone = Path.Combine(root, "đã xoá");
            var problem = await Assert.ThrowsAsync<FileProblem>(() => new LocalFiles().TransferAsync([note], gone, move, 0));
            Assert.Contains("đã xoá", problem.Message, StringComparison.Ordinal);
            Assert.True(File.Exists(note));
            Assert.False(Path.Exists(gone));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public Task A_folder_that_keeps_changing_still_shows_search_results() => Run(async (host, root) =>
    {
        host.Files.BeforeFind = () => Task.Delay(700);
        var tab = host.Model.Files.Current;
        tab.Deep = true;
        tab.Filter = "bảo ôn";
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < 4000)
        {
            File.AppendAllText(Path.Combine(root, "đang tải.part"), "x");
            await Task.Delay(50);
            Host.Settle();
        }
        Assert.Equal(2, tab.Items.Count);
        // Mỗi lượt gần một giây và nghỉ bằng chừng đó, nên bốn giây không quá bốn lượt.
        Assert.InRange(host.Files.Finds, 2, 4);
    });

    [Fact]
    public Task Another_folder_does_not_wait_for_the_last_search() => Run(async (host, root) =>
    {
        host.Files.BeforeFind = () => Task.Delay(1500);
        var tab = host.Model.Files.Current;
        tab.Deep = true;
        tab.Filter = "bảo ôn";
        await Host.Until(() => Done(host) && tab.Items.Count == 2);
        // Đổi ở đây bắt đầu quãng nghỉ dài bằng lượt tìm vừa rồi.
        File.WriteAllText(Path.Combine(root, "mới.txt"), "");
        await Task.Delay(150);
        Host.Settle();
        string papers = Path.Combine(root, "Hồ sơ");
        await host.Model.Files.GoAsync(papers);
        File.WriteAllText(Path.Combine(papers, "biên bản.txt"), "");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await Host.Until(() => tab.Items.Count == 1);
        Assert.InRange(clock.ElapsedMilliseconds, 0, 1100);
    });

    // ---- Thư mục thật ----

    /// <summary>Đặt XE_REAL_FOLDER để đo tìm kiếm và xem trước trên hồ sơ thật. Chỉ đọc, không chạm vào tệp.</summary>
    [Fact]
    public Task A_real_folder_is_searched_and_previewed_quickly()
    {
        string root = Environment.GetEnvironmentVariable("XE_REAL_FOLDER") ?? "";
        Assert.SkipUnless(root.Length > 0, "Chưa đặt XE_REAL_FOLDER");
        return Host.Run(async host =>
        {
            var output = TestContext.Current.TestOutputHelper!;
            var disk = new LocalFiles();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var size = await disk.MeasureAsync(root, TestContext.Current.CancellationToken);
            output.WriteLine($"đếm {size.Files} tệp, {size.Folders} thư mục, {FileText.Bytes(size.Bytes)}: {clock.ElapsedMilliseconds} ms");
            foreach (string name in new[] { "khong co ten nay", "a" })
            {
                clock.Restart();
                long first = -1;
                int count = 0;
                await foreach (var batch in disk.FindAsync(root, name, true, TestContext.Current.CancellationToken))
                {
                    if (first < 0) first = clock.ElapsedMilliseconds;
                    count += batch.Count;
                }
                output.WriteLine($"tìm “{name}”: {count} kết quả, đầu tiên sau {first} ms, xong sau {clock.ElapsedMilliseconds} ms");
            }
            var files = host.Model.Files;
            files.ShowPreview = true;
            foreach (string kind in (string[])[".dwg", ".pdf", ".xlsx", ".docx", ".mp4", ".rvt"])
            {
                var found = new List<FileItem>();
                await foreach (var batch in disk.FindAsync(root, kind, true, TestContext.Current.CancellationToken)) found.AddRange(batch);
                if (found.Where(i => i.Name.EndsWith(kind, StringComparison.OrdinalIgnoreCase)).MaxBy(i => i.Size) is not { } item) { output.WriteLine(kind + ": không có"); continue; }
                clock.Restart();
                using var made = (await disk.PreviewAsync(item, TestContext.Current.CancellationToken)).Picture;
                output.WriteLine($"{kind} {item.SizeText}: {(made is null ? "không có hình" : made.PixelSize.ToString())} sau {clock.ElapsedMilliseconds} ms");
                await files.ShowPlaceAsync(item);
                await Host.Until(() => files.Card is { IsReady: true, Item: not null } card && card.Item.Path == item.Path);
                host.Shot("that" + kind.Replace('.', '-'));
            }
        }, page: AppPage.Files);
    }

    // ---- Ảnh ----

    [Theory]
    [InlineData(ThemeChoice.Dark)]
    [InlineData(ThemeChoice.Light)]
    public Task Search_and_preview_render(ThemeChoice theme) => Run(async (host, root) =>
    {
        string name = theme.ToString().ToLowerInvariant();
        host.Model.Options.ThemeIndex = (int)theme;
        var files = host.Model.Files;
        File.WriteAllText(Path.Combine(root, "kiểm lưu lượng.py"), """
            def luu_luong(dien_tich: float, van_toc: float) -> float:
                # m³/h, diện tích tính bằng m²
                return round(dien_tich * van_toc * 3600, 1)


            for tang in range(2, 11):
                print(tang, luu_luong(0.35 * 0.25, 6.5))
            """);
        files.ShowPreview = true;
        await files.RefreshAsync();
        await Pick(host, "kiểm lưu lượng.py");
        await Host.Until(() => files.Card is { IsReady: true, Text: not null });
        host.Shot(name + "-20-preview-text");
        await Pick(host, "ảnh.png");
        await Host.Until(() => files.Card is { IsReady: true, Picture: not null });
        host.Shot(name + "-21-preview-picture");
        files.Current.Deep = true;
        files.Current.Filter = "tang 6";
        await Host.Until(() => Done(host) && Names(host).Length == 2);
        await Pick(host, "Tầng 6.dwg");
        await Host.Until(() => files.Card is { IsReady: true, Kind: FileKind.Cad });
        Assert.NotNull(files.Card!.Note);
        host.Shot(name + "-22-search");
    });
}
