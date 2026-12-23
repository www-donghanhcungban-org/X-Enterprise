using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using SkiaSharp;
using XEnterprise.Controls;
using XEnterprise.Services;
using XEnterprise.ViewModels;

namespace XEnterprise.Tests;

/// <summary>Lưới ảnh ở trang Tệp.</summary>
[Collection("ui")]
public class TilesTests(ITestOutputHelper output)
{
    static void Picture(string path, SKColor color, int wide = 60, int high = 40)
    {
        using var bitmap = new SKBitmap(wide, high);
        bitmap.Erase(color);
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 90);
        File.WriteAllBytes(path, png.ToArray());
    }

    static Task Run(Func<Host, string, Task> test, int files, double width = 1180) => Host.Run(async host =>
    {
        string root = Directory.CreateTempSubdirectory("xe-tiles-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "Bản vẽ"));
            for (int i = 0; i < files; i++) File.WriteAllText(Path.Combine(root, $"tệp {i:0000}.txt"), "");
            Picture(Path.Combine(root, "ảnh.png"), SKColors.Teal);
            await host.Model.Files.GoAsync(root);
            host.Model.Files.Tiles = true;
            await Host.Until(() => !host.Model.Files.Current.IsLoading && host.Window.GetVisualDescendants().OfType<TilePanel>().Any(panel => panel.Columns > 1 && panel.Built > 0));
            host.Find<ListBox>("List").Focus();
            await test(host, root);
        }
        finally
        {
            host.Model.Files.Dispose();
            Directory.Delete(root, true);
        }
    }, width: width, page: AppPage.Files);

    /// <summary>Hàng tiêu đề cột vẫn ở lại khi xem lưới, vì đó là chỗ duy nhất để đổi cách sắp.</summary>
    [Fact]
    public Task Column_headers_sort_the_tiles() => Run((host, _) =>
    {
        string First() => ((FileItem)List(host).ContainerFromIndex(1)!.DataContext!).Name;
        Assert.Equal("ảnh.png", First());
        host.Click(host.Window.GetVisualDescendants().OfType<Button>().Single(button => button.IsEffectivelyVisible && button.Tag as string == "Tên"));
        Assert.Equal("tệp 0004.txt", First());
        return Task.CompletedTask;
    }, files: 5);

    static TilePanel Grid(Host host) => host.Window.GetVisualDescendants().OfType<TilePanel>().First();
    static ListBox List(Host host) => host.Find<ListBox>("List");
    static string? Chosen(Host host) => host.Model.Files.Current.Selected is [var only] ? only.Name : null;
    static Thumb? Of(Host host, string name) => host.Window.GetVisualDescendants().OfType<Thumb>().FirstOrDefault(thumb => thumb.IsEffectivelyVisible && thumb.Item?.Name == name);

    /// <summary>Ô đang thấy không chồng nhau, không thiếu và nằm trong bề ngang của danh sách.</summary>
    static void Filled(Host host)
    {
        var panel = Grid(host);
        var scroll = (ScrollViewer)List(host).Scroll!;
        var tiles = panel.GetVisualChildren().OfType<ListBoxItem>().Where(tile => tile.IsVisible).ToArray();
        var places = tiles.Select(tile => tile.Bounds).ToArray();
        Assert.Equal(places.Length, places.Distinct().Count());
        Assert.All(places, place => Assert.InRange(place.Right, 0, panel.Bounds.Width + 0.5));
        int count = host.Model.Files.Current.Items.Count, first = (int)(scroll.Offset.Y / TilePanel.Tall) * panel.Columns;
        int last = Math.Min(count, (int)Math.Ceiling((scroll.Offset.Y + scroll.Viewport.Height) / TilePanel.Tall) * panel.Columns);
        for (int i = first; i < last; i++) Assert.Same(host.Model.Files.Current.Items[i], List(host).ContainerFromIndex(i)?.DataContext);
    }

    [Fact]
    public Task Only_tiles_in_view_are_built_however_large_the_folder() => Run(async (host, _) =>
    {
        Filled(host);
        Assert.InRange(Grid(host).Built, 1, 80);
        var scroll = (ScrollViewer)List(host).Scroll!;
        for (int i = 1; i <= 20; i++)
        {
            scroll.Offset = new Vector(0, scroll.Extent.Height * i / 20);
            Host.Settle();
            Filled(host);
        }
        Assert.InRange(Grid(host).Built, 1, 80);
        // Hẹp lại thì chia lại cột, và chỗ đang xem vẫn đầy đủ.
        int before = Grid(host).Columns;
        host.Window.Width = 700;
        Host.Settle();
        Assert.InRange(Grid(host).Columns, 1, before - 1);
        Filled(host);
        await Task.CompletedTask;
    }, files: 3000);

    [Fact]
    public Task Arrow_keys_walk_the_grid_in_both_directions() => Run((host, _) =>
    {
        int wide = Grid(host).Columns, count = host.Model.Files.Current.Items.Count;
        int At() => host.Model.Files.Current.Items.ToList().FindIndex(item => item.Name == Chosen(host));
        host.Press(Key.Down);
        Assert.Equal(0, At());
        host.Press(Key.Right);
        Assert.Equal(1, At());
        host.Press(Key.Down);
        Assert.Equal(1 + wide, At());
        host.Press(Key.Left);
        Assert.Equal(wide, At());
        // Lùi quá đầu hàng thì về cuối hàng trên, như Explorer của Windows.
        host.Press(Key.Left);
        Assert.Equal(wide - 1, At());
        host.Press(Key.Up);
        Assert.Equal(wide - 1, At());
        host.Press(Key.End);
        Assert.Equal(count - 1, At());
        host.Press(Key.Down);
        Assert.Equal(count - 1, At());
        Filled(host);
        host.Press(Key.PageUp);
        Assert.InRange(At(), 0, count - 1 - wide);
        host.Press(Key.Home);
        Assert.Equal(0, At());
        host.Press(Key.PageDown);
        Assert.InRange(At(), wide, count - 1);
        Assert.Equal(0, At() % wide);
        Filled(host);
        return Task.CompletedTask;
    }, files: 200);

    [Theory]
    // Hàng cuối thiếu ô: từ hàng trên đi xuống luôn tới được một ô ở hàng cuối.
    [InlineData(1)]
    [InlineData(3)]
    public Task Down_reaches_a_last_row_that_is_not_full(int extra) => Run(async (host, root) =>
    {
        int wide = Grid(host).Columns, have = host.Model.Files.Current.Items.Count, want = 2 * wide + extra;
        for (int i = have; i < want; i++) File.WriteAllText(Path.Combine(root, $"z {i:000}.txt"), "");
        await host.Model.Files.RefreshAsync();
        await Host.Until(() => host.Model.Files.Current.Items.Count == want);
        List(host).SelectedIndex = 2 * wide - 1;
        host.Model.Files.Current.Reveal = null;
        List(host).ContainerFromIndex(2 * wide - 1)!.Focus();
        host.Press(Key.Down);
        Assert.Equal(want - 1, List(host).SelectedIndex);
        host.Press(Key.Down);
        Assert.Equal(want - 1, List(host).SelectedIndex);
    }, files: 2);

    [Fact]
    public Task Switching_views_keeps_the_selection_and_home_stays_a_list() => Run(async (host, _) =>
    {
        var files = host.Model.Files;
        List(host).SelectedIndex = 150;
        await Host.Until(() => files.Current.Selected.Count == 1);
        string name = Chosen(host)!;
        foreach (bool tiles in (bool[])[false, true])
        {
            host.Press(Key.D2, RawInputModifiers.Control | RawInputModifiers.Shift);
            Assert.Equal(tiles, files.Tiles);
            await Host.Until(() => List(host).ContainerFromIndex(150) is { IsVisible: true } row && row.IsKeyboardFocusWithin);
            Assert.Equal(name, Chosen(host));
        }
        host.Press(Key.D6, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.False(files.Tiles);
        files.Tiles = true;
        await files.GoAsync(FolderTab.Home);
        await Host.Until(() => !files.Current.IsLoading);
        Assert.True(files.Tiles);
        Assert.Empty(host.Window.GetVisualDescendants().OfType<TilePanel>());
    }, files: 300);

    [Fact]
    public Task Pictures_appear_and_follow_the_file() => Run(async (host, root) =>
    {
        await Host.Until(() => Of(host, "ảnh.png")?.Picture is not null);
        var first = Of(host, "ảnh.png")?.Picture;
        // Tệp chữ và thư mục giữ biểu tượng.
        Assert.Null(Of(host, "tệp 0000.txt")!.Picture);
        Assert.Null(Of(host, "Bản vẽ")!.Picture);
        host.Shot("tep-luoi-anh");

        Picture(Path.Combine(root, "ảnh.png"), SKColors.Orange, 90, 90);
        await host.Model.Files.RefreshAsync();
        await Host.Until(() => Of(host, "ảnh.png")?.Picture is { } picture && picture != first && picture.PixelSize.Width == picture.PixelSize.Height);
    }, files: 4);

    [Fact]
    public Task Opening_a_tile_and_going_back_works_like_the_list() => Run(async (host, root) =>
    {
        var files = host.Model.Files;
        host.Press(Key.Down);
        Assert.Equal("Bản vẽ", Chosen(host));
        host.Press(Key.Enter);
        await Host.Until(() => files.Current.Path == Path.Combine(root, "Bản vẽ") && !files.Current.IsLoading);
        host.Press(Key.Back);
        await Host.Until(() => files.Current.Path == root && Chosen(host) == "Bản vẽ");
        // Bấm vào khoảng trống sau ô cuối thì bỏ chọn.
        var list = List(host);
        var empty = list.TranslatePoint(new Point(list.Bounds.Width - 60, list.Bounds.Height - 30), host.Window)!.Value;
        host.Window.MouseDown(empty, MouseButton.Left);
        host.Window.MouseUp(empty, MouseButton.Left);
        Host.Settle();
        Assert.Empty(files.Current.Selected);
    }, files: 3);

    [Fact]
    public Task Leaving_before_a_picture_is_ready_stops_waiting_for_it() => Run(async (host, root) =>
    {
        var never = new TaskCompletionSource();
        var asked = new List<string>();
        host.Files.BeforeThumb = item => { asked.Add(item.Name); return never.Task; };
        Picture(Path.Combine(root, "Bản vẽ", "chậm.png"), SKColors.Navy);
        await host.Model.Files.GoAsync(Path.Combine(root, "Bản vẽ"));
        await Host.Until(() => asked.Contains("chậm.png"));
        host.Files.BeforeThumb = null;
        await host.Model.Files.GoAsync(root);
        await Host.Until(() => Of(host, "ảnh.png")?.Picture is not null);
        await host.Model.Files.GoAsync(Path.Combine(root, "Bản vẽ"));
        await Host.Until(() => Of(host, "chậm.png")?.Picture is not null);
    }, files: 0);

    [Fact]
    public Task Long_names_keep_their_end_because_that_is_where_drawings_differ() => Run(async (host, root) =>
    {
        string[] names = ["SDG.MEP.MVAC.006.R1 BVTC ĐHKK & Thông gió căn hộ Tầng 5-29 - Tháp A.dwg", "SDG.MEP.MVAC.006.R1 BVTC ĐHKK & Thông gió căn hộ Tầng 5-29 - Tháp B.dwg", "ngắn.txt"];
        foreach (string name in names) File.WriteAllText(Path.Combine(root, name), "");
        await host.Model.Files.RefreshAsync();
        string[] Shown() => [.. host.Window.GetVisualDescendants().OfType<TileName>().Where(tile => tile.IsEffectivelyVisible && names.Contains(tile.Text)).Select(tile => tile.Shown).Order(StringComparer.Ordinal)];
        await Host.Until(() => Shown().Length == 3);
        Assert.Equal(3, Shown().Distinct().Count());
        Assert.Contains("ngắn.txt", Shown());
        Assert.All(Shown().Where(name => name != "ngắn.txt"), name =>
        {
            Assert.StartsWith("SDG.MEP.MVAC", name, StringComparison.Ordinal);
            Assert.Matches("….*Tháp [AB]\\.dwg$", name);
        });
        Assert.Equal("ngắn.txt", Avalonia.Automation.AutomationProperties.GetName(List(host).ContainerFromItem(Item(host, "ngắn.txt"))!));
        host.Shot("tep-luoi-ten-dai");
    }, files: 0);

    static FileItem Item(Host host, string name) => host.Model.Files.Current.Items.First(item => item.Name == name);

    [Theory]
    [InlineData("abcdefghij", 10, "abcdefghij")]
    [InlineData("abcdefghij", 7, "abc…hij")]
    [InlineData("abcdefghij", 6, "ab…hij")]
    [InlineData("abcdefghij", 1, "…")]
    [InlineData("", 0, "")]
    // Dấu rời và biểu tượng ghép là một chữ nhìn thấy, không bị tách đôi.
    [InlineData("a\u0301a\u0301a\u0301a\u0301", 6, "a\u0301…a\u0301")]
    [InlineData("😀😀😀😀", 5, "😀…😀")]
    // Không để khoảng trắng đứng cạnh dấu ba chấm.
    [InlineData("ab cdefgh ij", 7, "ab…h ij")]
    [InlineData("ab cdefgh ij", 6, "ab…ij")]
    public void Names_are_cut_in_the_middle(string name, int room, string shown) => Assert.Equal(shown, TileName.Shorten(name, text => text.Length <= room));

    [Fact]
    public Task Page_keys_move_the_selection_in_the_list_too() => Run((host, _) =>
    {
        host.Model.Files.Tiles = false;
        Host.Settle();
        var list = List(host);
        list.SelectedIndex = 0;
        host.Press(Key.PageDown);
        int step = list.SelectedIndex;
        Assert.InRange(step, 5, 40);
        host.Press(Key.PageDown);
        Assert.Equal(2 * step, list.SelectedIndex);
        Assert.True(list.ContainerFromIndex(2 * step)!.IsKeyboardFocusWithin);
        host.Press(Key.PageUp);
        host.Press(Key.PageUp);
        host.Press(Key.PageUp);
        Assert.Equal(0, list.SelectedIndex);
        return Task.CompletedTask;
    }, files: 200);

    /// <summary>Chỉ đọc. Đặt XE_REAL_TILES là một thư mục có bản vẽ và PDF để đo và chụp lại.</summary>
    [Theory]
    [InlineData(ThemeChoice.Dark)]
    [InlineData(ThemeChoice.Light)]
    public Task A_real_folder_shows_its_drawings(ThemeChoice theme)
    {
        string root = Environment.GetEnvironmentVariable("XE_REAL_TILES") ?? "";
        Assert.SkipUnless(Directory.Exists(root), "Đặt XE_REAL_TILES là một thư mục có bản vẽ");
        return Host.Run(async host =>
        {
            host.Model.Options.ThemeIndex = (int)theme;
            var files = host.Model.Files;
            files.Tiles = true;
            await files.GoAsync(root);
            await Host.Until(() => !files.Current.IsLoading);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var told = new HashSet<string>();
            while (clock.Elapsed < TimeSpan.FromSeconds(40))
            {
                Host.Settle();
                var tiles = host.Window.GetVisualDescendants().OfType<Thumb>().Where(tile => tile.IsEffectivelyVisible && tile.Item is { IsFolder: false }).ToArray();
                foreach (var tile in tiles.Where(tile => tile.IsReady && told.Add(tile.Item!.Name)))
                    output.WriteLine($"{clock.ElapsedMilliseconds,6} ms  {tile.Item!.Type}, {tile.Item.SizeText}: {(tile.Picture is { } made ? made.PixelSize.ToString() : "biểu tượng")}");
                if (tiles.Length > 0 && tiles.All(tile => tile.IsReady)) break;
                await Task.Delay(20, TestContext.Current.CancellationToken);
            }
            Assert.NotEmpty(told);
            host.Shot("luoi-that-" + theme.ToString().ToLowerInvariant());
        }, page: AppPage.Files);
    }

    // ---- Kho ảnh ----

    static FileItem Item(int number) => new(number + ".png", "C:\\" + number + ".png", FileKind.Image, "Ảnh", number, null);

    static ThumbShelf Shelf(int most, List<int> reads) => new(async (item, _) =>
    {
        await Task.Yield();
        lock (reads) reads.Add((int)item.Size!);
        if (item.Size == 13) throw new InvalidOperationException("tệp lạ");
        return item.Size == 0 ? null : new WriteableBitmap(new PixelSize(4, 4), new Vector(96, 96));
    }) { Most = most };

    [Fact]
    public Task The_shelf_forgets_the_oldest_but_never_a_picture_on_screen() => Host.Run(async _ =>
    {
        var cancel = TestContext.Current.CancellationToken;
        List<int> reads = [];
        var shelf = Shelf(3, reads);
        var kept = await shelf.TakeAsync(Item(1), cancel);
        for (int i = 2; i <= 6; i++) { await shelf.TakeAsync(Item(i), cancel); shelf.Return(Item(i)); }
        Assert.Equal(3, shelf.Count);
        // Ảnh đang hiện vẫn còn nguyên, dù là ảnh cũ nhất.
        Assert.True(shelf.TryTake(Item(1), out var again));
        Assert.Same(kept, again);
        Assert.Equal(4, again!.PixelSize.Width);
        shelf.Return(Item(1));
        Assert.False(shelf.TryTake(Item(2), out Bitmap? _));
        Assert.True(shelf.TryTake(Item(6), out Bitmap? _));
        shelf.Return(Item(6));
        // Tắt lưới: ảnh không ai giữ thì bỏ ngay, ảnh đang giữ bỏ lúc được trả.
        shelf.Most = 0;
        Assert.Equal(1, shelf.Count);
        shelf.Return(Item(1));
        Assert.Equal(0, shelf.Count);
    });

    [Fact]
    public Task The_shelf_remembers_files_without_a_picture_and_survives_strange_ones() => Host.Run(async _ =>
    {
        var cancel = TestContext.Current.CancellationToken;
        List<int> reads = [];
        var shelf = Shelf(10, reads);
        foreach (int number in (int[])[0, 13])
        {
            Assert.Null(await shelf.TakeAsync(Item(number), cancel));
            Assert.True(shelf.TryTake(Item(number), out var none));
            Assert.Null(none);
        }
        Assert.Equal([0, 13], reads);
        // Hai ô cùng xin một tệp thì nhận chung một ảnh.
        var both = await Task.WhenAll(shelf.TakeAsync(Item(7), cancel), shelf.TakeAsync(Item(7), cancel));
        Assert.Same(both[0], both[1]);
        using var stop = new CancellationTokenSource();
        var left = shelf.TakeAsync(Item(8), stop.Token);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => left);
        Assert.False(shelf.TryTake(Item(8), out Bitmap? _));
    });

    [Fact]
    public Task Switching_between_grid_and_list_does_not_pile_up_rows() => Run(async (host, _) =>
    {
        var files = host.Model.Files;
        int most = 0;
        for (int i = 0; i < 12; i++)
        {
            files.Tiles = !files.Tiles;
            Host.Settle();
            if (i == 1) most = List(host).GetLogicalChildren().Count();
        }
        Assert.InRange(List(host).GetLogicalChildren().Count(), 1, most);
        // Đi “Máy này” rồi quay lại cũng đổi giữa hai kiểu.
        for (int i = 0; i < 6; i++)
        {
            await files.GoAsync(FolderTab.Home);
            await files.BackAsync();
            await Host.Until(() => !files.Current.IsLoading && List(host).ItemCount == 62);
        }
        Assert.InRange(List(host).GetLogicalChildren().Count(), 1, most);
        Filled(host);
    }, files: 60);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task A_change_on_disk_leaves_the_scroll_position_alone(bool tiles) => Run(async (host, root) =>
    {
        host.Model.Files.Tiles = tiles;
        Host.Settle();
        void Hit(int index, RawInputModifiers modifiers)
        {
            List(host).ScrollIntoView(index);
            Host.Settle();
            var at = List(host).ContainerFromIndex(index)!.TranslatePoint(new Point(40, 15), host.Window)!.Value;
            host.Window.MouseDown(at, MouseButton.Left, modifiers);
            host.Window.MouseUp(at, MouseButton.Left, modifiers);
            Host.Settle();
        }
        Hit(1, RawInputModifiers.None);
        Hit(150, RawInputModifiers.Shift);
        double before = List(host).Scroll!.Offset.Y;
        Assert.True(before > 500);
        File.WriteAllText(Path.Combine(root, "zz mới.txt"), "");
        await Host.Until(() => List(host).ItemCount == 203 && List(host).SelectedItems!.Count == 150);
        Assert.Equal(before, List(host).Scroll!.Offset.Y, 1.0);
    }, files: 200);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Rereading_a_folder_with_everything_selected_stays_quick(bool tiles) => Run(async (host, root) =>
    {
        var files = host.Model.Files;
        files.Tiles = tiles;
        Host.Settle();
        List(host).SelectAll();
        Assert.Equal(1502, files.Current.Selected.Count);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        File.WriteAllText(Path.Combine(root, "zz mới.txt"), "");
        await files.RefreshAsync();
        await Host.Until(() => List(host).ItemCount == 1503 && files.Current.Selected.Count == 1502 && List(host).SelectedItems!.Count == 1502);
        output.WriteLine($"đọc lại khi chọn 1.502 mục: {clock.ElapsedMilliseconds} ms");
        Assert.InRange(clock.ElapsedMilliseconds, 0, 5000);
    }, files: 1500);
}
