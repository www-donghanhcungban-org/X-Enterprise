using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using XEnterprise.Services;
using XEnterprise.ViewModels;
using XEnterprise.Views;

namespace XEnterprise.Tests;

/// <summary>Hai thư mục cạnh nhau ở trang Tệp.</summary>
[Collection("ui")]
public partial class SplitTests
{
    static Task Run(Func<Host, string, Task> test, double width = 1180) => Host.Run(async host =>
    {
        string root = Directory.CreateTempSubdirectory("xe-split-").FullName;
        try
        {
            foreach (string folder in (string[])["Trái", "Phải"])
            {
                Directory.CreateDirectory(Path.Combine(root, folder));
                for (int i = 0; i < 5; i++) File.WriteAllText(Path.Combine(root, folder, $"{folder} {i}.txt"), folder);
            }
            var files = host.Model.Files;
            await files.GoAsync(Path.Combine(root, "Phải"));
            files.OpenTab(Path.Combine(root, "Trái"));
            await Host.Until(() => !files.Current.IsLoading && files.Current.Items.Count == 5);
            await test(host, root);
        }
        finally
        {
            host.Model.Files.Dispose();
            Directory.Delete(root, true);
        }
    }, width: width, page: AppPage.Files);

    static FolderPane Pane(Host host, string name) => host.Window.GetVisualDescendants().OfType<FolderPane>().First(pane => pane.Name == name);
    static ListBox List(Host host, string pane) => Pane(host, pane).GetVisualDescendants().OfType<ListBox>().First();
    static string? Shown(Host host, string pane) => Pane(host, pane) is { IsVisible: true } visible ? visible.Tab?.Title : null;

    static async Task Split(Host host)
    {
        host.Press(Key.OemPipe, RawInputModifiers.Control);
        await Host.Until(() => host.Model.Files.Other is { IsLoading: false } && List(host, "RightPane").ItemCount == 5 && List(host, "LeftPane").ItemCount == 5);
    }

    static void Click(Host host, Control target)
    {
        var at = target.TranslatePoint(new Point(40, target.Bounds.Height / 2), host.Window)!.Value;
        host.Window.MouseDown(at, MouseButton.Left);
        host.Window.MouseUp(at, MouseButton.Left);
        Host.Settle();
    }

    [Fact]
    public Task The_second_half_shows_the_tab_seen_before_and_closes_again() => Run(async (host, _) =>
    {
        var files = host.Model.Files;
        Assert.Equal((string?)null, Shown(host, "RightPane"));
        await Split(host);
        Assert.Equal(("Trái", "Phải"), (Shown(host, "LeftPane"), Shown(host, "RightPane")));
        Assert.Equal("Trái", files.Current.Title);
        Assert.Equal(2, files.Tabs.Count);
        host.Shot("tep-hai-khung");
        host.Press(Key.OemPipe, RawInputModifiers.Control);
        Assert.False(files.IsSplit);
        Assert.Equal(("Trái", null), (Shown(host, "LeftPane"), Shown(host, "RightPane")));
    });

    [Fact]
    public Task Clicking_or_f6_moves_work_to_the_other_half_without_moving_the_halves() => Run(async (host, root) =>
    {
        var files = host.Model.Files;
        await Split(host);
        List(host, "LeftPane").SelectedIndex = 1;
        Host.Settle();
        Click(host, List(host, "RightPane").ContainerFromIndex(2)!);
        Assert.Equal("Phải", files.Current.Title);
        Assert.Equal("Phải 2.txt", files.Current.Selected.Single().Name);
        // Khung kia giữ nguyên chỗ và lựa chọn.
        Assert.Equal(("Trái", "Phải"), (Shown(host, "LeftPane"), Shown(host, "RightPane")));
        Assert.Equal("Trái 1.txt", files.Other!.Selected.Single().Name);

        host.Press(Key.F6);
        Assert.Equal("Trái", files.Current.Title);
        await Host.Until(() => List(host, "LeftPane").IsKeyboardFocusWithin);
        host.Press(Key.Down);
        Assert.Equal("Trái 2.txt", files.Current.Selected.Single().Name);
        Assert.Equal("Phải 2.txt", files.Other!.Selected.Single().Name);

        // Đường dẫn, bộ lọc và Xoá đều theo khung đang dùng.
        host.Press(Key.F6);
        await Host.Until(() => List(host, "RightPane").IsKeyboardFocusWithin);
        host.Press(Key.Delete);
        await Host.Until(() => host.Files.Recycled.Count == 1);
        Assert.Equal("Phải 2.txt", host.Files.Recycled[0]);
        host.Type("4");
        await Host.Until(() => List(host, "RightPane").ItemCount == 1);
        Assert.Equal(5, List(host, "LeftPane").ItemCount);
    });

    [Fact]
    public Task Both_halves_follow_a_move_between_them_and_the_disk() => Run(async (host, root) =>
    {
        var files = host.Model.Files;
        host.Files.ReallyMoves = true;
        await Split(host);
        await files.TransferAsync([Path.Combine(root, "Trái", "Trái 0.txt")], Path.Combine(root, "Phải"), move: true);
        await Host.Until(() => List(host, "LeftPane").ItemCount == 4 && List(host, "RightPane").ItemCount == 6);
        // Ứng dụng khác ghi vào thư mục ở khung không dùng.
        File.WriteAllText(Path.Combine(root, "Phải", "mới.txt"), "");
        await Host.Until(() => List(host, "RightPane").ItemCount == 7);
        Assert.Equal("Trái", files.Current.Title);
        // Đổi khung rồi thôi hai khung: tab bị cất đi không còn theo dõi ổ đĩa.
        var hidden = files.Other!;
        files.IsSplit = false;
        Assert.False(hidden.IsShown);
    });

    [Fact]
    public Task Dropping_on_the_other_half_goes_into_its_folder() => Run(async (host, root) =>
    {
        await Split(host);
        string file = Path.Combine(root, "Trái", "Trái 3.txt");
        // Thả vào khoảng trống bên phải, trong khi khung trái đang được dùng.
        await ExplorerTests.DropOn(host, List(host, "RightPane"), RawInputModifiers.None, file);
        await Host.Until(() => host.Files.Transfers.Count == 1);
        var (paths, folder, move) = host.Files.Transfers[0];
        Assert.Equal([file], paths);
        Assert.Equal(Path.Combine(root, "Phải"), folder);
        Assert.True(move);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Closing_one_half_leaves_the_other_alone(bool active) => Run(async (host, _) =>
    {
        var files = host.Model.Files;
        await Split(host);
        var (closing, staying) = active ? (files.Current, files.Other!) : (files.Other!, files.Current);
        files.CloseTab(closing);
        Host.Settle();
        Assert.False(files.IsSplit);
        Assert.Same(staying, files.Current);
        Assert.Equal([staying], files.Tabs);
        Assert.Equal((staying.Title, null), (Shown(host, "LeftPane"), Shown(host, "RightPane")));
        Assert.Equal(5, List(host, "LeftPane").ItemCount);
    });

    [Fact]
    public Task Another_tab_opens_in_the_half_in_use() => Run(async (host, root) =>
    {
        var files = host.Model.Files;
        await Split(host);
        host.Press(Key.F6);
        files.OpenTab(root);
        await Host.Until(() => List(host, "RightPane").ItemCount == 2);
        Assert.Equal("Trái", Shown(host, "LeftPane"));
        Assert.Same(files.Right, files.Current);
        // Một tab duy nhất thì khung thứ hai mở cùng thư mục trong tab mới.
        files.IsSplit = false;
        foreach (var tab in files.Tabs.Where(tab => tab != files.Current).ToArray()) files.CloseTab(tab);
        files.IsSplit = true;
        Assert.Equal(2, files.Tabs.Count);
        Assert.Equal(files.Current.Path, files.Other!.Path);
        Assert.NotSame(files.Current, files.Other);
    });

    [Fact]
    public Task A_narrow_window_shows_only_the_half_in_use() => Run(async (host, _) =>
    {
        host.Model.IsSidebarOpen = false;
        await Split(host);
        host.Window.Width = host.Window.MinWidth;
        Host.Settle();
        Assert.Equal(("Trái", null), (Shown(host, "LeftPane"), Shown(host, "RightPane")));
        host.Press(Key.F6);
        Assert.Equal((null, "Phải"), (Shown(host, "LeftPane"), Shown(host, "RightPane")));
        Assert.InRange(Pane(host, "RightPane").Bounds.Width, 300, 560);
        host.Window.Width = 1180;
        Host.Settle();
        Assert.Equal(("Trái", "Phải"), (Shown(host, "LeftPane"), Shown(host, "RightPane")));
        Assert.InRange(Pane(host, "LeftPane").Bounds.Width, 400, 700);
    });

    [Fact]
    public Task Many_tabs_fit_in_the_smallest_window() => Run((host, root) =>
    {
        var files = host.Model.Files;
        while (files.Tabs.Count < 120) files.OpenTab(root, activate: false);
        host.Window.Width = host.Window.MinWidth;
        Host.Settle();
        var bar = host.Window.GetVisualDescendants().OfType<XEnterprise.Controls.TabPanel>().Single();
        Assert.Equal(120, bar.Children.Count);
        Assert.All(bar.Children, tab => Assert.InRange(tab.Bounds.Width, 0, bar.Bounds.Width + 1));
        return Task.CompletedTask;
    });

    [Fact]
    public async Task The_two_halves_come_back_after_a_restart()
    {
        string root = Directory.CreateTempSubdirectory("xe-split-").FullName, store = Directory.CreateTempSubdirectory("xe-split-").FullName;
        try
        {
            string a = Directory.CreateDirectory(Path.Combine(root, "A")).FullName, b = Directory.CreateDirectory(Path.Combine(root, "B")).FullName;
            await Host.Run(async host =>
            {
                var files = host.Model.Files;
                await files.GoAsync(a);
                files.OpenTab(b);
                files.IsSplit = true;
                files.Activate(files.Other!);
                Assert.Equal((b, a), (files.Left.Path, files.Right!.Path));
                files.Dispose();
            }, folder: store, page: AppPage.Files);
            await Host.Run(async host =>
            {
                var files = host.Model.Files;
                Assert.Equal((b, a, a), (files.Left.Path, files.Right?.Path, files.Current.Path));
                await Host.Until(() => Shown(host, "LeftPane") == "B" && Shown(host, "RightPane") == "A" && !files.Other!.IsLoading);
                files.Dispose();
            }, folder: store, page: AppPage.Files);
        }
        finally { Directory.Delete(root, true); Directory.Delete(store, true); }
    }
}
