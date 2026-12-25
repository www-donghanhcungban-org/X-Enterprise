using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Input.Raw;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using XEnterprise.ViewModels;
using XEnterprise.Views;

namespace XEnterprise.Tests;

/// <summary>Có hai khung thì phím tắt, menu và thao tác tệp không được nhầm bên.</summary>
public partial class SplitTests
{
    /// <summary>Khung trái đang dùng, chọn “Trái 1”. Khung phải có sẵn “Phải 2” được chọn.</summary>
    static async Task Ready(Host host)
    {
        await Split(host);
        Click(host, List(host, "RightPane").ContainerFromIndex(2)!);
        Click(host, List(host, "LeftPane").ContainerFromIndex(1)!);
        Assert.Equal(("Trái", "Trái 1.txt"), (host.Model.Files.Current.Title, host.Model.Files.Current.Selected.Single().Name));
    }

    static void RightClick(Host host, Control target, Point at)
    {
        var point = target.TranslatePoint(at, host.Window)!.Value;
        host.Window.MouseDown(point, MouseButton.Right);
        host.Window.MouseUp(point, MouseButton.Right);
        Host.Settle();
        Assert.True(List(host, "RightPane").ContextMenu!.IsOpen);
    }

    static async Task Pick(Host host, string name)
    {
        var item = List(host, "RightPane").ContextMenu!.Items.OfType<MenuItem>().First(item => item.Name == name);
        var top = TopLevel.GetTopLevel(item)!;
        var at = item.TranslatePoint(new Point(20, item.Bounds.Height / 2), top)!.Value;
        top.MouseMove(at);
        top.MouseDown(at, MouseButton.Left);
        top.MouseUp(at, MouseButton.Left);
        Host.Settle();
        await Host.Until(() => !List(host, "RightPane").ContextMenu!.IsOpen);
    }

    static Popup Rename(Host host, string pane) => Pane(host, pane).FindControl<Popup>("RenamePopup")!;
    static TextBox NameBox(Host host, string pane) => (TextBox)((Border)Rename(host, pane).Child!).Child!;

    static async Task DeleteHits(Host host, string name)
    {
        host.Press(Key.Delete);
        await Host.Until(() => host.Files.Recycled.Count > 0);
        Assert.Equal([name], host.Files.Recycled);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public Task After_a_menu_in_the_other_half_the_keys_stay_there(bool tiles, bool copies) => Run(async (host, _) =>
    {
        host.Model.Files.Tiles = tiles;
        await Ready(host);
        RightClick(host, List(host, "RightPane").ContainerFromIndex(3)!, new Point(40, 15));
        if (copies) await Pick(host, "MenuCopy"); else host.Press(Key.Escape);
        Assert.Equal("Phải", host.Model.Files.Current.Title);
        await DeleteHits(host, "Phải 3.txt");
    });

    [Fact]
    public Task Shift_extends_the_same_range_after_the_folder_is_read_again() => Run(async (host, root) =>
    {
        void Hit(int index, RawInputModifiers modifiers)
        {
            var at = List(host, "LeftPane").ContainerFromIndex(index)!.TranslatePoint(new Point(40, 15), host.Window)!.Value;
            host.Window.MouseDown(at, MouseButton.Left, modifiers);
            host.Window.MouseUp(at, MouseButton.Left, modifiers);
            Host.Settle();
        }
        Hit(1, RawInputModifiers.None);
        Hit(3, RawInputModifiers.Shift);
        // Tệp mới đứng đầu, nên mọi mục lùi một dòng.
        File.WriteAllText(Path.Combine(root, "Trái", "A.txt"), "");
        await Host.Until(() => List(host, "LeftPane").ItemCount == 6 && List(host, "LeftPane").SelectedItems!.Count == 3);
        Hit(5, RawInputModifiers.Shift);
        Assert.Equal(["Trái 1.txt", "Trái 2.txt", "Trái 3.txt", "Trái 4.txt"], host.Model.Files.Current.Selected.Select(item => item.Name).Order());
    });

    [Fact]
    public Task Rename_and_new_folder_from_that_menu_open_the_box_in_that_half() => Run(async (host, root) =>
    {
        await Ready(host);
        var list = List(host, "RightPane");
        RightClick(host, list.ContainerFromIndex(3)!, new Point(40, 15));
        host.Press(Key.Escape);
        host.Press(Key.F2);
        Assert.Equal((false, true), (Rename(host, "LeftPane").IsOpen, Rename(host, "RightPane").IsOpen));
        Assert.Equal("Phải 3.txt", NameBox(host, "RightPane").Text);
        host.Press(Key.Escape);

        RightClick(host, list, new Point(120, list.Bounds.Height - 60));
        await Pick(host, "MenuNew");
        await Host.Until(() => Rename(host, "RightPane").IsOpen && NameBox(host, "RightPane").IsFocused);
        host.Type("ab");
        host.Press(Key.Enter);
        await Host.Until(() => Directory.Exists(Path.Combine(root, "Phải", "ab")));
        Assert.Equal(("", ""), (host.Model.Files.Left.Filter, host.Model.Files.Right!.Filter));
    });

    /// <summary>Clipboard của ứng dụng khác đang bận nên trả lời chậm.</summary>
    public class BusyClipboard : DispatchProxy
    {
        public IClipboard Real = null!;
        public readonly TaskCompletionSource Gate = new();
        protected override object? Invoke(MethodInfo? method, object?[]? args) =>
            method!.Name == nameof(IClipboard.TryGetDataAsync) ? LateAsync() : method.Invoke(Real, args);
        async Task<IAsyncDataTransfer?> LateAsync() { await Gate.Task; return await Real.TryGetDataAsync(); }
    }

    internal static void Use(IClipboard clipboard)
    {
        var locator = typeof(AvaloniaObject).Assembly.GetType("Avalonia.AvaloniaLocator")!;
        object bound = locator.GetMethod("Bind")!.MakeGenericMethod(typeof(IClipboard)).Invoke(locator.GetProperty("CurrentMutable")!.GetValue(null), null)!;
        bound.GetType().GetMethod("ToConstant")!.MakeGenericMethod(typeof(IClipboard)).Invoke(bound, [clipboard]);
    }

    [Fact]
    public Task Paste_goes_where_it_was_asked_even_if_the_clipboard_answers_late() => Run(async (host, root) =>
    {
        await Ready(host);
        var data = new DataTransfer();
        data.Add(DataTransferItem.CreateFile((await host.Window.StorageProvider.TryGetFileFromPathAsync(Path.Combine(root, "Phải", "Phải 0.txt")))!));
        var real = host.Window.Clipboard!;
        await real.SetDataAsync(data);
        var slow = DispatchProxy.Create<IClipboard, BusyClipboard>();
        ((BusyClipboard)(object)slow).Real = real;
        Use(slow);
        try
        {
            host.Press(Key.V, RawInputModifiers.Control);
            host.Press(Key.F6);
            Assert.Equal("Phải", host.Model.Files.Current.Title);
            ((BusyClipboard)(object)slow).Gate.SetResult();
            await Host.Until(() => host.Files.Transfers.Count == 1);
            Assert.Equal(Path.Combine(root, "Trái"), host.Files.Transfers[0].Folder);
        }
        finally { Use(real); }
    });

    [Fact]
    public Task Leaving_while_a_rename_is_still_reading_does_not_pull_you_back() => Run(async (host, _) =>
    {
        await Ready(host);
        host.Press(Key.F2);
        Host.Settle();
        NameBox(host, "LeftPane").Text = "Trái đã đổi.txt";
        var gate = new TaskCompletionSource();
        host.Files.BeforeList = folder => folder.EndsWith("Trái") ? gate.Task : Task.CompletedTask;
        host.Press(Key.Enter);
        host.Press(Key.F6);
        gate.SetResult();
        host.Files.BeforeList = null;
        await Host.Until(() => host.Model.Files.Left is { IsLoading: false } left && left.Items.Any(item => item.Name == "Trái đã đổi.txt"));
        Host.Settle();
        Assert.Equal("Phải", host.Model.Files.Current.Title);
        await DeleteHits(host, "Phải 2.txt");
    });

    [Theory]
    [InlineData(Key.F6, RawInputModifiers.None)]
    [InlineData(Key.Tab, RawInputModifiers.Control)]
    public Task Going_to_the_other_half_closes_the_rename_box(Key key, RawInputModifiers modifiers) => Run(async (host, _) =>
    {
        await Ready(host);
        host.Press(Key.F2);
        Assert.True(Rename(host, "LeftPane").IsOpen);
        host.Press(key, modifiers);
        Assert.False(Rename(host, "LeftPane").IsOpen);
        Assert.Equal("Phải", host.Model.Files.Current.Title);
        Assert.True(List(host, "RightPane").IsKeyboardFocusWithin);
    });

    [Fact]
    public Task Resting_a_drag_on_a_tab_moves_the_keyboard_too() => Run(async (host, root) =>
    {
        await Ready(host);
        var tab = host.Window.GetVisualDescendants().OfType<Border>().First(border => border.Classes.Contains("tab") && border.DataContext is FolderTab { IsCurrent: false });
        var data = new DataTransfer();
        data.Add(DataTransferItem.CreateFile((await host.Window.StorageProvider.TryGetFileFromPathAsync(Path.Combine(root, "Trái", "Trái 1.txt")))!));
        var at = tab.TranslatePoint(new Point(tab.Bounds.Width / 2, tab.Bounds.Height / 2), host.Window)!.Value;
        foreach (var type in (RawDragEventType[])[RawDragEventType.DragEnter, RawDragEventType.DragOver])
            host.Window.DragDrop(at, type, data, DragDropEffects.Move, RawInputModifiers.None);
        await Host.Until(() => host.Model.Files.Current.Title == "Phải");
        host.Window.DragDrop(at, RawDragEventType.DragLeave, data, DragDropEffects.Move, RawInputModifiers.None);
        Host.Settle();
        Assert.True(List(host, "RightPane").IsKeyboardFocusWithin);
        Assert.False(List(host, "LeftPane").IsKeyboardFocusWithin);
    });

    [Fact]
    public Task Dragging_a_selected_file_out_of_the_other_half_keeps_the_keyboard_alive() => Run(async (host, root) =>
    {
        host.Files.ReallyMoves = true;
        await Ready(host);
        var row = List(host, "RightPane").ContainerFromIndex(2)!;
        var at = row.TranslatePoint(new Point(40, 15), host.Window)!.Value;
        host.Window.MouseDown(at, MouseButton.Left, RawInputModifiers.Control);
        host.Window.MouseMove(at + new Vector(0, 40), RawInputModifiers.LeftMouseButton | RawInputModifiers.Control);
        Host.Settle();
        await ExplorerTests.DropOn(host, List(host, "LeftPane"), RawInputModifiers.Control, Path.Combine(root, "Phải", "Phải 2.txt"));
        await Host.Until(() => List(host, "LeftPane").ItemCount == 6);
        host.Window.MouseUp(at + new Vector(0, 40), MouseButton.Left);
        Host.Settle();
        Assert.True(List(host, "RightPane").IsKeyboardFocusWithin);
        await DeleteHits(host, "Phải 2.txt");
    });

    [Fact]
    public Task Tab_reaches_the_status_buttons_without_changing_halves() => Run(async (host, _) =>
    {
        await Ready(host);
        string? name = null;
        for (int i = 0; i < 40 && name != "Đưa vào Thùng rác"; i++)
        {
            host.Press(Key.Tab);
            name = host.Window.FocusManager?.GetFocusedElement() is Control at ? Avalonia.Automation.AutomationProperties.GetName(at) : null;
            Assert.Equal("Trái", host.Model.Files.Current.Title);
        }
        host.Press(Key.Enter);
        await Host.Until(() => host.Files.Recycled.Count > 0);
        Assert.Equal(["Trái 1.txt"], host.Files.Recycled);
    });

    [Fact]
    public Task Only_the_half_in_use_looks_chosen() => Run(async (host, _) =>
    {
        await Ready(host);
        Avalonia.Media.IBrush? Fill(string pane, int index) => List(host, pane).ContainerFromIndex(index)!.GetVisualDescendants()
            .OfType<Avalonia.Controls.Presenters.ContentPresenter>().First(part => part.Name == "PART_ContentPresenter").Background;
        var clear = Avalonia.Media.Brushes.Transparent;
        Assert.NotEqual(clear, Fill("LeftPane", 1));
        Assert.Equal(clear, Fill("RightPane", 2));
        host.Shot("tep-hai-khung-chon");
        host.Press(Key.F6);
        // Bỏ chuột khỏi dòng vừa bấm.
        host.Window.MouseMove(new Point(5, 5));
        Host.Settle();
        Assert.Equal(clear, Fill("LeftPane", 1));
        Assert.NotEqual(clear, Fill("RightPane", 2));
        // Còn một khung thì mục chọn không bao giờ bị làm mờ.
        host.Model.Files.IsSplit = false;
        Host.Settle();
        Assert.DoesNotContain("idle", Pane(host, "LeftPane").Classes);
    });

    [Theory]
    [InlineData(1180, true)]
    [InlineData(900, false)]
    public Task Two_halves_keep_the_date_until_names_need_the_room(double width, bool date) => Run(async (host, _) =>
    {
        await Split(host);
        bool Shows(string kind) => List(host, "LeftPane").ContainerFromIndex(0)!.GetVisualDescendants().OfType<TextBlock>().Single(cell => cell.Classes.Contains(kind)).IsEffectivelyVisible;
        Assert.Equal((date, !date, false), (Shows("date"), Shows("size"), Shows("kind")));
        // Tiêu đề cột đi cùng, nếu không thì hết cách sắp theo cột đang thấy.
        Assert.Equal(date, Pane(host, "LeftPane").GetVisualDescendants().OfType<Button>().Single(button => button.Classes.Contains("date")).IsEffectivelyVisible);
    }, width: width);

    [Fact]
    public Task Clicking_the_other_half_saves_the_name_in_the_first() => Run(async (host, root) =>
    {
        await Ready(host);
        host.Press(Key.F2);
        host.Type("moi");
        Click(host, List(host, "RightPane").ContainerFromIndex(3)!);
        await Host.Until(() => host.Model.Files.Left.Items.Any(item => item.Name == "moi.txt"));
        Assert.True(File.Exists(Path.Combine(root, "Trái", "moi.txt")));
        // Bàn phím nằm ở đúng khung đang được chọn, không bị việc ghi tên kéo sang khung khác.
        Assert.True(List(host, host.Model.Files.Current.Title == "Phải" ? "RightPane" : "LeftPane").IsKeyboardFocusWithin);
        // Đổi khung bằng phím thì bỏ tên đang gõ.
        Click(host, List(host, "LeftPane").ContainerFromIndex(1)!);
        string name = host.Model.Files.Current.Selected.Single().Name;
        host.Press(Key.F2);
        host.Type("khac");
        host.Press(Key.F6);
        Host.Settle();
        Assert.Equal((true, false), (File.Exists(Path.Combine(root, "Trái", name)), File.Exists(Path.Combine(root, "Trái", "khac.txt"))));
    });

    // ---- Khung kia đang mở chính thư mục bị đổi ----

    [Theory]
    [InlineData("Cha", "rename")]
    [InlineData("Cha/Con", "rename")]
    [InlineData("Cha/Con", "move")]
    public Task A_folder_open_in_the_other_half_can_still_be_renamed_or_moved(string open, string how) => Run(async (host, root) =>
    {
        host.Files.ReallyMoves = true;
        var files = host.Model.Files;
        foreach (string folder in (string[])["Cha/Con/Cháu", "Đích"]) Directory.CreateDirectory(Path.Combine(root, folder));
        await files.GoAsync(root);
        await files.Tabs.First(tab => tab != files.Current).GoAsync(Path.GetFullPath(Path.Combine(root, open)));
        files.IsSplit = true;
        await Host.Until(() => files.Other is { IsLoading: false } other && other.Items.Count == 1);
        if (how == "move")
        {
            Assert.True(await files.TransferAsync([Path.Combine(root, "Cha")], Path.Combine(root, "Đích"), move: true));
            Assert.True(Directory.Exists(Path.Combine(root, "Đích", "Cha", "Con", "Cháu")));
            Assert.NotNull(files.Other!.Problem);
            return;
        }
        Assert.True(await files.RenameAsync(files.Current, files.Current.Items.First(item => item.Name == "Cha"), "Cha mới"));
        string now = Path.GetFullPath(Path.Combine(root, open.Replace("Cha", "Cha mới")));
        await Host.Until(() => files.Other is { IsLoading: false } other && other.Items.Count == 1);
        Assert.Equal((now, null), (files.Other!.Path, files.Other.Problem));
        // Vẫn theo dõi ổ đĩa ở tên mới.
        File.WriteAllText(Path.Combine(now, "mới.txt"), "");
        await Host.Until(() => files.Other.Items.Count == 2);
        // Quay lại cũng tới tên mới.
        await files.Other.GoAsync(Path.Combine(now, ".."));
        await files.Other.BackAsync();
        Assert.Equal((now, null), (files.Other.Path, files.Other.Problem));
    });

    [Fact]
    public Task Going_back_follows_a_renamed_folder() => Run(async (host, root) =>
    {
        var files = host.Model.Files;
        Directory.CreateDirectory(Path.Combine(root, "Cha", "Con"));
        await files.GoAsync(root);
        var beside = files.Tabs.First(tab => tab != files.Current);
        await beside.GoAsync(Path.Combine(root, "Cha"));
        await beside.GoAsync(Path.Combine(root, "Cha", "Con"));
        files.IsSplit = true;
        // Khung bên vừa hiện thì đọc lại thư mục. Đang đọc dở, Windows không cho đổi tên thư mục cha.
        await Host.Until(() => !beside.IsLoading);
        Assert.True(await files.RenameAsync(files.Current, files.Current.Items.First(item => item.Name == "Cha"), "Mới"));
        await beside.BackAsync();
        Assert.Equal((Path.Combine(root, "Mới"), null), (beside.Path, beside.Problem));
        await beside.ForwardAsync();
        Assert.Equal((Path.Combine(root, "Mới", "Con"), null), (beside.Path, beside.Problem));
    });

    [Fact]
    public Task A_new_folder_never_brings_back_a_folder_that_is_gone() => Run(async (host, root) =>
    {
        string gone = Directory.CreateDirectory(Path.Combine(root, "Tạm")).FullName;
        await host.Model.Files.GoAsync(gone);
        Directory.Move(gone, gone + " đã đổi");
        Assert.Null(await host.Model.Files.CreateFolderAsync());
        Assert.False(Directory.Exists(gone));
    });

    [Fact]
    public Task The_preview_button_makes_room_like_its_shortcut() => Run(async (host, _) =>
    {
        host.Model.IsSidebarOpen = false;
        await Split(host);
        Assert.Equal(("Trái", "Phải"), (Shown(host, "LeftPane"), Shown(host, "RightPane")));
        host.Model.Files.ShowPreview = true;
        Host.Settle();
        Assert.Equal(("Trái", null), (Shown(host, "LeftPane"), Shown(host, "RightPane")));
        host.Model.Files.ShowPreview = false;
        Host.Settle();
        Assert.Equal(("Trái", "Phải"), (Shown(host, "LeftPane"), Shown(host, "RightPane")));
    }, width: 700);

    [Fact]
    public Task A_small_window_gives_the_filter_box_its_room() => Run((host, _) =>
    {
        host.Model.IsSidebarOpen = false;
        Host.Settle();
        Assert.False(host.Window.GetVisualDescendants().OfType<TextBlock>().First(text => text.Text == "Ctrl+F").IsEffectivelyVisible);
        Assert.InRange(host.Find<TextBox>("FilterBox").Bounds.Width, 100, 176);
        return Task.CompletedTask;
    }, width: 640);
}
