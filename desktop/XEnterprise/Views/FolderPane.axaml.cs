using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Selection;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using XEnterprise.Controls;
using XEnterprise.Services;
using XEnterprise.Typing;
using XEnterprise.ViewModels;

namespace XEnterprise.Views;

/// <summary>Danh sách của một thư mục. Trang Tệp có một hoặc hai khung như thế này.</summary>
public sealed partial class FolderPane : UserControl
{
    // Định dạng của Windows cho biết clipboard là Cắt (2) hay Sao chép (5).
    static readonly DataFormat<byte[]> DropEffect = DataFormat.CreateBytesPlatformFormat("Preferred DropEffect");
    const byte MoveEffect = 2, CopyEffect = 5;

    public static readonly StyledProperty<FolderTab?> TabProperty = AvaloniaProperty.Register<FolderPane, FolderTab?>(nameof(Tab));
    public FolderTab? Tab { get => GetValue(TabProperty); set => SetValue(TabProperty, value); }

    /// <summary>Người dùng gõ chữ khi đang ở danh sách.</summary>
    public event Action<string>? Typed;

    FilesViewModel? model;
    FolderTab? watched;
    /// <summary>Mục đang gõ tên mới. Null khi ô đổi tên đóng.</summary>
    FileItem? renaming;

    static FolderPane() => TabProperty.Changed.AddClassHandler<FolderPane>((pane, _) => pane.Follow());

    public FolderPane()
    {
        InitializeComponent();
        // Chạy trước ListBox: Enter, Backspace và Ctrl+C là của trình duyệt tệp.
        List.AddHandler(KeyDownEvent, OnListKey, RoutingStrategies.Tunnel);
        List.AddHandler(PointerPressedEvent, OnListPressed, RoutingStrategies.Tunnel);
        List.AddHandler(TextInputEvent, OnListText, RoutingStrategies.Tunnel);
        // Danh sách tự xử lý di chuột, nên phải nghe cả sự kiện đã xử lý.
        List.AddHandler(PointerMovedEvent, OnListMoved, RoutingStrategies.Bubble, handledEventsToo: true);
        List.AddHandler(PointerReleasedEvent, OnListReleased, RoutingStrategies.Bubble, handledEventsToo: true);
        DragDrop.AddDragOverHandler(Body, OnDragOver);
        DragDrop.AddDragLeaveHandler(Body, (_, _) => MarkDrop(null));
        DragDrop.AddDropHandler(Body, OnDrop);
        Body.SizeChanged += (_, change) => Fit(change.NewSize.Width);
        List.LayoutUpdated += (_, _) => PlaceRename();
        // Bấm hoặc đi phím tới khung nào thì khung đó thành khung đang dùng, trước khi nút hay phím làm việc của nó.
        AddHandler(PointerPressedEvent, (_, _) => Take(), RoutingStrategies.Tunnel);
        AddHandler(GotFocusEvent, (_, _) => Take(), RoutingStrategies.Bubble, handledEventsToo: true);
    }

    void Take() { if (Tab is { } tab && model?.Other == tab) model.Activate(tab); }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (model is not null || DataContext is not FilesViewModel next) return;
        model = next;
        model.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(FilesViewModel.Tiles)) MarkTiles();
            if (change.PropertyName is nameof(FilesViewModel.Current) or nameof(FilesViewModel.IsSplit)) MarkActive();
        };
        MarkTiles();
        MarkActive();
    }

    void MarkActive()
    {
        bool active = Tab is not null && model?.Current == Tab;
        Heading.Classes.Set("active", active);
        // Cả hai khung cùng có tệp được chọn. Nhìn phải biết ngay Delete sẽ xoá bên nào.
        Classes.Set("idle", !active && model?.IsSplit == true);
        // Phím Tab đi qua khung kia thì khung đó thành khung đang dùng, và nút Xoá ở thanh trạng thái sẽ xoá nhầm bên. F6 mới là phím đổi khung.
        KeyboardNavigation.SetTabNavigation(this, active ? KeyboardNavigationMode.Continue : KeyboardNavigationMode.None);
    }

    /// <summary>Bàn phím đang ở khung này, kể cả trong ô đổi tên hoặc menu, là hai cửa sổ riêng trên Windows.</summary>
    internal bool HasKeyboard => IsKeyboardFocusWithin || RenamePopup.IsOpen || Menu.IsOpen;

    /// <summary>
    /// Nhận bàn phím từ khung kia ngay lập tức. Để sót lại thì menu vừa đóng trả bàn phím về khung cũ, và Delete xoá nhầm tệp ở đó.
    /// Ô đổi tên và menu của khung kia đóng sau, vì lúc đóng chúng trả bàn phím về khung của mình nếu còn đang giữ.
    /// </summary>
    internal void TakeKeyboardFrom(FolderPane other)
    {
        List.Focus();
        other.DropRename();
        other.Menu.Close();
    }

    /// <summary>Trang “Máy này” luôn là danh sách, vì ổ đĩa cần thấy dung lượng còn trống.</summary>
    void MarkTiles()
    {
        bool tiles = model is { Tiles: true } && Tab is { IsHome: false };
        if (List.Classes.Contains("tiles") == tiles) return;
        List.Classes.Set("tiles", tiles);
        // Đổi giữa lưới và danh sách thì vẫn thấy mục đang chọn.
        Dispatcher.UIThread.Post(() =>
        {
            if (List.SelectedIndex < 0) return;
            List.ScrollIntoView(List.SelectedIndex);
            if (model?.Current == Tab) FocusList();
        }, DispatcherPriority.Loaded);
    }

    void Follow()
    {
        if (watched is not null) watched.PropertyChanged -= OnTabChanged;
        watched = Tab;
        DropRename();
        MarkActive();
        if (watched is null) return;
        watched.PropertyChanged += OnTabChanged;
        MarkTiles();
        MarkSort();
        Restore();
    }

    void OnTabChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Người dùng đã chuyển sang lọc hoặc xếp lại, kể cả khi tệp vẫn còn trong danh sách.
        if (e.PropertyName is nameof(FolderTab.Filter) or nameof(FolderTab.Sort) or nameof(FolderTab.Descending)) DropRename();
        // Tệp không còn thì đóng ngay. Còn trong danh sách mà ra khỏi khung nhìn thì PlaceRename cuộn tới nó.
        if (e.PropertyName == nameof(FolderTab.Items) && RenamingIndex < 0) DropRename();
        switch (e.PropertyName)
        {
            case nameof(FolderTab.Items): Restore(); break;
            case nameof(FolderTab.Path): MarkTiles(); break;
            case nameof(FolderTab.Sort) or nameof(FolderTab.Descending): MarkSort(); break;
        }
    }

    void MarkSort()
    {
        foreach (var button in Header.Children.OfType<Button>())
        {
            bool sorted = Equals(button.CommandParameter, watched!.Sort);
            button.Content = button.Tag + (sorted ? watched.Descending ? "  ↓" : "  ↑" : "");
            button.Classes.Set("sorted", sorted);
        }
    }

    // ---- Lựa chọn ----

    /// <summary>Mục đầu của dải chọn bằng Shift.</summary>
    string? anchor;
    /// <summary>Danh sách mà lựa chọn hiện tại thuộc về.</summary>
    object? restored;
    bool restoring;

    void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (Tab is null || restoring) return;
        // Danh sách vừa được thay, ví dụ ứng dụng khác vừa ghi vào tệp: ListBox bỏ cả nhóm rồi chỉ chọn lại những dòng y như cũ.
        // Đây không phải người dùng bỏ chọn; Restore sẽ chọn lại theo đường dẫn. Coi là bỏ chọn thì lệnh chép
        // hoặc xoá sau đó âm thầm thiếu tệp.
        if (!ReferenceEquals(Tab.Items, restored) && Paths(e.AddedItems.OfType<FileItem>()).IsSubsetOf(Paths(Tab.Selected))) return;
        // Người dùng đã tự chọn thì thôi nhảy tới mục đang chờ, nếu không Delete xoá nhầm tệp khi thư mục đọc xong.
        Tab.Reveal = null;
        Tab.Selected = [.. List.SelectedItems!.OfType<FileItem>()];
        anchor = List.Selection.AnchorIndex is >= 0 and var at && at < Tab.Items.Count ? Tab.Items[at].Path : null;
    }

    static HashSet<string> Paths(IEnumerable<FileItem> items) => items.Select(item => item.Path).ToHashSet(StringComparer.Ordinal);

    /// <summary>Danh sách đọc lại, hoặc chuyển sang tab khác, thì giữ các mục tab đó đang chọn, theo đường dẫn.</summary>
    void Restore() => Dispatcher.UIThread.Post(() =>
    {
        if (watched is null) return;
        var chosen = Paths(watched.Selected);
        // Đường dẫn gõ tay có thể khác hoa thường. Có đúng tên đó thì chỉ chọn nó, vì trong Linux tên kia là tệp khác.
        var how = watched.Items.Any(item => item.Path == watched.Reveal) ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var at = Enumerable.Range(0, watched.Items.Count).Where(i => watched.Reveal is { } reveal
            ? string.Equals(watched.Items[i].Path, reveal, how) : chosen.Contains(watched.Items[i].Path)).ToArray();
        FileItem[] found = [.. at.Select(i => watched.Items[i])];
        restored = watched.Items;
        restoring = true;
        // Chọn cả lô. Thêm từng mục thì nghìn tệp đang chọn làm cửa sổ đứng hàng chục giây.
        using (List.Selection.BatchUpdate())
        {
            List.Selection.Clear();
            foreach (int i in at) List.Selection.Select(i);
            // Giữ mục đầu, để Shift chọn tiếp đúng dải đang dở.
            if (at.FirstOrDefault(i => watched.Items[i].Path == anchor, -1) is >= 0 and var first) List.Selection.AnchorIndex = first;
        }
        restoring = false;
        watched.Selected = found;
        if (watched.Reveal is not null && found.Length > 0)
        {
            watched.Reveal = null;
            List.ScrollIntoView(found[0]);
        }
        // Ô đổi tên là cửa sổ riêng trên Windows, nên cửa sổ này báo không có gì đang giữ tiêu điểm.
        if (RenamePopup.IsOpen) return;
        // Dòng đang giữ tiêu điểm bị thay khi đọc lại; không trả về danh sách thì bàn phím mất tác dụng.
        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
        if (IsEffectivelyVisible && (List.IsKeyboardFocusWithin || focused is null or TopLevel && model?.Current == Tab)) FocusList();
    }, DispatcherPriority.Loaded);

    public void FocusList() => Dispatcher.UIThread.Post(() =>
    {
        var target = List.SelectedItem is { } item ? List.ContainerFromItem(item) : null;
        ((Control?)target ?? List).Focus();
    }, DispatcherPriority.Loaded);

    public void Unselect() => List.SelectedItems!.Clear();

    /// <summary>Vào danh sách từ ô lọc: chưa chọn gì thì chọn mục đầu.</summary>
    public void Begin()
    {
        if (List.SelectedItem is null && Tab?.Items.Count > 0) { List.SelectedIndex = 0; List.ScrollIntoView(0); }
        FocusList();
    }

    // ---- Phím và chuột ----

    void OnListKey(object? sender, KeyEventArgs e)
    {
        if (model is null || Tab is null) return;
        bool plain = e.KeyModifiers == KeyModifiers.None, control = e.KeyModifiers == KeyModifiers.Control;
        switch (e.Key)
        {
            case Key.Enter when plain: _ = model.OpenSelectedAsync(); break;
            case Key.Enter when control: model.OpenSelectedInTabs(); break;
            case Key.Back when plain: _ = model.BackAsync(); break;
            case Key.F2 when plain: BeginRename(); break;
            case Key.Delete when plain: _ = model.RecycleAsync(); break;
            case Key.C when control: _ = CopyAsync(move: false); break;
            case Key.X when control: _ = CopyAsync(move: true); break;
            case Key.V when control: _ = PasteAsync(); break;
            case Key.C when e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift): _ = CopyPathAsync(); break;
            // Khung cuộn của Avalonia nhận hai phím này trước danh sách, nên chỉ cuộn mà không chuyển mục chọn.
            case Key.PageDown or Key.PageUp when plain && List.SelectedIndex >= 0: Turn(e.Key == Key.PageDown); break;
            // Chưa chọn mục nào thì phím mũi tên bắt đầu từ đầu hoặc cuối danh sách.
            case Key.Down or Key.Up or Key.Left or Key.Right or Key.Home or Key.End or Key.PageDown or Key.PageUp when plain && List.IsFocused && Tab.Items.Count > 0:
                if (List.SelectedIndex < 0) List.SelectedIndex = e.Key is Key.Up or Key.Left or Key.End ? Tab.Items.Count - 1 : 0;
                List.ScrollIntoView(List.SelectedIndex);
                FocusList();
                break;
            default: return;
        }
        e.Handled = true;
    }

    /// <summary>NameLeft là mép trái của ô đổi tên trong một dòng, để chữ trong ô trùng chỗ với tên tệp.</summary>
    const double RowHeight = 34, NameLeft = 31;

    void Turn(bool down)
    {
        int at = List.SelectedIndex, rows = Math.Max(1, (int)((List.Scroll?.Viewport.Height ?? 0) / RowHeight) - 1);
        List.SelectedIndex = List.ItemsPanelRoot is TilePanel tiles
            ? tiles.Next(down ? NavigationDirection.PageDown : NavigationDirection.PageUp, at)
            : Math.Clamp(at + (down ? rows : -rows), 0, List.ItemCount - 1);
        List.ScrollIntoView(List.SelectedIndex);
        FocusList();
    }

    void OnListText(object? sender, TextInputEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(e.Text) || e.Text.Any(char.IsControl)) return;
        e.Handled = true;
        Typed?.Invoke(e.Text);
    }

    static FileItem? ItemAt(object? source) => (source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext as FileItem;

    void OnListPressed(object? sender, PointerPressedEventArgs e)
    {
        var properties = e.GetCurrentPoint(List).Properties;
        var item = ItemAt(e.Source);
        if (properties.IsMiddleButtonPressed && item is { IsFolder: true }) { model?.OpenTab(item.Path, activate: false); e.Handled = true; }
        // Bấm vào khoảng trống thì bỏ chọn, để thao tác sau áp cho cả thư mục.
        else if (item is null && (e.Source as Visual)?.FindAncestorOfType<Avalonia.Controls.Primitives.ScrollBar>() is null) List.SelectedItems!.Clear();
        // Bút và ngón tay kéo là để cuộn danh sách.
        press = properties.IsLeftButtonPressed && e.Pointer.Type == PointerType.Mouse && item is { Kind: not FileKind.Drive } ? e : null;
        keep = null;
        // Bấm vào mục đang chọn có thể là bắt đầu kéo cả nhóm, kể cả khi giữ Ctrl để chép. Vì vậy chờ nhả chuột mới đổi lựa chọn.
        if (press is null || Tab?.Selected.Contains(item!) != true) return;
        keep = item;
        e.Handled = true;
    }

    // ---- Kéo thả ----

    const double DragDistance = 6;
    PointerPressedEventArgs? press;
    FileItem? keep;
    ListBoxItem? marked;

    void OnListReleased(object? sender, PointerReleasedEventArgs e)
    {
        press = null;
        if (keep is not { } item) return;
        keep = null;
        int at = List.Items.IndexOf(item);
        if (at < 0) return;
        var chosen = List.Selection;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            int from = Math.Max(chosen.AnchorIndex, 0);
            chosen.BeginBatchUpdate();
            if (!e.KeyModifiers.HasFlag(KeyModifiers.Control)) chosen.Clear();
            chosen.SelectRange(Math.Min(from, at), Math.Max(from, at));
            chosen.AnchorIndex = from;
            chosen.EndBatchUpdate();
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Control)) chosen.Deselect(at);
        else List.SelectedIndex = at;
        // Phím mũi tên đi tiếp từ dòng vừa bấm.
        List.ContainerFromIndex(at)?.Focus();
    }

    /// <summary>Những tệp sẽ mang đi nếu bắt đầu kéo ngay lúc này.</summary>
    internal string[] Cargo => press is null || model is null ? [] : model.Movable();

    async void OnListMoved(object? sender, PointerEventArgs e)
    {
        if (press is not { } start || model is null) return;
        if (!e.GetCurrentPoint(List).Properties.IsLeftButtonPressed) { press = null; return; }
        var moved = e.GetPosition(List) - start.GetPosition(List);
        if (Math.Abs(moved.X) < DragDistance && Math.Abs(moved.Y) < DragDistance) return;
        string[] paths = Cargo;
        press = null;
        keep = null;
        if (paths.Length == 0 || await PackAsync(paths) is not { } data) return;
        await DragDrop.DoDragDropAsync(start, data, DragDropEffects.Copy | DragDropEffects.Move);
        MarkDrop(null);
    }

    /// <summary>Null khi không gói đủ và người dùng đã được báo. Gói thiếu thì lần dán chỉ mang đi một phần.</summary>
    async Task<DataTransfer?> PackAsync(string[] paths)
    {
        if (model?.VaultOnly == true) return null;
        if (TopLevel.GetTopLevel(this) is not { } top) return null;
        // Kiểm ở đây, vì gói rồi thì tên đã bị cắt đuôi và trông như tệp nằm cạnh.
        try { LocalFiles.Exact(paths); }
        catch (FileProblem ex) { model?.Say(ex.Message); return null; }
        var data = new DataTransfer();
        foreach (string path in paths)
        {
            IStorageItem? item = Directory.Exists(path)
                ? await top.StorageProvider.TryGetFolderFromPathAsync(path) : await top.StorageProvider.TryGetFileFromPathAsync(path);
            if (item is null) { model?.Say("Không còn thấy “" + Path.GetFileName(path) + "”. Có thể đã bị đổi tên hoặc xoá."); return null; }
            data.Add(DataTransferItem.CreateFile(item));
        }
        return data;
    }

    /// <summary>
    /// Thả lên một thư mục trong danh sách thì vào thư mục đó, còn lại vào thư mục đang mở.
    /// Kết quả tìm nằm ở nhiều thư mục con, nên lúc đó chỉ nhận thả lên một thư mục.
    /// </summary>
    (string Folder, ListBoxItem? Row) Target(DragEventArgs e)
    {
        var row = (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true);
        return row?.DataContext is FileItem { IsFolder: true } into ? (into.Path, row) : (Tab!.Searches ? "" : Tab.Path, null);
    }

    void OnDragOver(object? sender, DragEventArgs e)
    {
        if (model?.VaultOnly == true) { e.DragEffects = DragDropEffects.None; e.Handled = true; return; }
        if (model is null) return;
        var (folder, row) = Target(e);
        MarkDrop(FileDrop.Over(e, folder) ? row : null);
        // Kéo tới mép thì danh sách tự cuộn.
        if (List.Scroll is not { } scroll) return;
        double y = e.GetPosition(Body).Y, step = y < 28 ? -18 : y > Body.Bounds.Height - 28 ? 18 : 0;
        if (step != 0) scroll.Offset = scroll.Offset.WithY(Math.Clamp(scroll.Offset.Y + step, 0, Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height)));
    }

    void OnDrop(object? sender, DragEventArgs e)
    {
        if (model?.VaultOnly == true) { e.Handled = true; return; }
        MarkDrop(null);
        if (model is not null) FileDrop.Drop(e, Target(e).Folder, model);
    }

    void MarkDrop(ListBoxItem? row)
    {
        if (marked == row) return;
        marked?.Classes.Remove("drop");
        marked = row;
        row?.Classes.Add("drop");
    }

    void OnDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (ItemAt(e.Source) is { } item) _ = model?.OpenAsync(item);
    }

    // ---- Đổi tên ----

    public void BeginRename()
    {
        if (Tab is not { CanRename: true, Selected: [var item] }) return;
        List.ScrollIntoView(item);
        renaming = item;
        // Bám vào danh sách chứ không bám vào dòng. Dòng bị thay khi ổ đĩa đổi, ô sẽ tự đóng và mất chữ đang gõ.
        RenamePopup.PlacementTarget = List;
        RenamePopup.IsOpen = true;
        PlaceRename();
        RenameBox.Text = item.Name;
        // Bôi đen phần tên, chừa đuôi tệp để không đổi nhầm loại.
        int end = item.IsFolder ? item.Name.Length : Path.GetFileNameWithoutExtension(item.Name).Length;
        Dispatcher.UIThread.Post(() => { RenameBox.Focus(); RenameBox.SelectionStart = 0; RenameBox.SelectionEnd = end > 0 ? end : item.Name.Length; });
    }

    /// <summary>Vị trí của tệp đang đổi tên. -1 khi tệp không còn trong danh sách hoặc ô không mở.</summary>
    int RenamingIndex => renaming is { } item && Tab is { } tab ? tab.Items.Select(other => other.Path).ToList().IndexOf(item.Path) : -1;

    /// <summary>
    /// Đặt ô lên đúng tệp sau mỗi lần các dòng dịch chỗ: cuộn, đổi cỡ, danh sách thêm bớt tệp.
    /// Tệp ra khỏi khung nhìn thì cuộn tới nó. Đóng ô lúc này thì phím đang gõ rơi vào danh sách, và Delete xoá chính tệp đó.
    /// </summary>
    void PlaceRename()
    {
        if (renaming is not { } item) return;
        var row = List.GetRealizedContainers().FirstOrDefault(row => row.DataContext is FileItem other && other.Path == item.Path);
        // Trong lưới, tên nằm dưới ảnh và ô rộng bằng thẻ.
        bool tiles = List.Classes.Contains("tiles");
        if (row?.TranslatePoint(tiles ? new Point(0, TilePanel.NameTop) : new Point(NameLeft, 0), List) is { } corner &&
            corner.Y >= -RowHeight / 2 && corner.Y <= List.Bounds.Height - RowHeight / 2)
        {
            RenameBox.Classes.Set("tile", tiles);
            RenameBox.Width = tiles ? row.Bounds.Width : Math.Min(340, row.Bounds.Width - NameLeft);
            RenamePopup.PlacementRect = new Rect(corner, new Size(RenameBox.Width, RowHeight));
            return;
        }
        // Không cuộn được ngay giữa lượt xếp chỗ.
        Dispatcher.UIThread.Post(() => { if (RenamingIndex is >= 0 and var at) List.ScrollIntoView(at); }, DispatcherPriority.Background);
    }

    /// <summary>True nếu ô đổi tên đang mở và vừa được đóng.</summary>
    public bool StopRename()
    {
        if (!RenamePopup.IsOpen) return false;
        DropRename();
        FocusList();
        return true;
    }

    /// <summary>Đóng ô đổi tên mà không ghi tên.</summary>
    internal void DropRename() => RenamePopup.IsOpen = false;

    void OnRenameKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { e.Handled = true; StopRename(); return; }
        if (e.Key != Key.Enter || model is null || Tab is null || renaming is not { } item) return;
        e.Handled = true;
        TelexInput.Settle(RenameBox);
        // Tên được ghi ngay trong lời gọi, phần còn chờ là đọc lại thư mục. Tên bị từ chối thì để ô mở cho người dùng sửa tiếp.
        if (model.RenameAsync(Tab, item, RenameBox.Text) is not { IsCompletedSuccessfully: true, Result: false }) { DropRename(); FocusList(); }
    }

    // Chỉ có hai cách ghi tên: Enter, và bấm chuột ra ngoài ô. Ô đóng vì bất cứ lý do nào khác đều bỏ chữ.
    void OnRenameClosed(object? sender, EventArgs e) => renaming = null;

    /// <summary>Bấm ra ngoài thì ghi tên, như File Explorer. Hàm này chạy trước khi ô tự đóng vì cú bấm đó.</summary>
    void OnWindowPressed(object? sender, PointerPressedEventArgs e)
    {
        if (model is null || Tab is null || renaming is not { } item || InPopup(e.Source)) return;
        // Phải chốt từ đang gõ trước khi ô mất tiêu điểm, vì bộ gõ quên từ đó ngay sau.
        TelexInput.Settle(RenameBox);
        DropRename();
        // Không thì bàn phím nằm lại ở nút đã mở ô. Chuyển ngay, để chỗ được bấm mà nhận bàn phím thì vẫn lấy được sau đó.
        // Vào đúng dòng đang chọn: đưa cho cả danh sách thì phím mũi tên đầu tiên bị nuốt.
        ((List.SelectedItem is { } chosen ? List.ContainerFromItem(chosen) : null) ?? List).Focus();
        _ = model.RenameAsync(Tab, item, RenameBox.Text);
    }

    /// <summary>Phím tắt đưa bàn phím đi nơi khác thì đóng ô, để ô không nằm lại trên trang khác.</summary>
    void OnRenameLostFocus(object? sender, FocusChangedEventArgs e)
    {
        if (e.NewFocusedElement is null) return;
        if (!InPopup(e.NewFocusedElement)) DropRename();
        // Đang mở menu Cắt, Dán của chính ô.
        else if (RenameBox.ContextFlyout is { } menu) menu.Closed += OnRenameMenuClosed;
    }

    /// <summary>Menu đóng thì Avalonia trả bàn phím về danh sách ở dưới, và chữ gõ tiếp chạy vào ô lọc.</summary>
    void OnRenameMenuClosed(object? sender, EventArgs e)
    {
        ((FlyoutBase)sender!).Closed -= OnRenameMenuClosed;
        if (RenamePopup.IsOpen) RenameBox.Focus();
    }

    /// <summary>Ô đổi tên và menu là cửa sổ riêng trên Windows, còn bản không màn hình vẽ chúng ở một lớp trên cửa sổ.</summary>
    static bool InPopup(object? source) => source is Visual visual &&
        (TopLevel.GetTopLevel(visual) is PopupRoot || visual.FindAncestorOfType<OverlayPopupHost>(includeSelf: true) is not null);

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        TopLevel.GetTopLevel(this)!.AddHandler(PointerPressedEvent, OnWindowPressed, RoutingStrategies.Tunnel);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        (e.RootVisual as TopLevel)?.RemoveHandler(PointerPressedEvent, OnWindowPressed);
    }

    public async Task NewFolderAsync()
    {
        if (model is null || await model.CreateFolderAsync() is not { } made) return;
        Dispatcher.UIThread.Post(() => { if (model.Current == Tab && Tab.Selected is [var only] && only.Path == made) BeginRename(); }, DispatcherPriority.Background);
    }

    // ---- Clipboard ----

    public async Task CopyAsync(bool move)
    {
        if (model?.VaultOnly == true) { model.Say("x-workspaces chưa hỗ trợ đưa tệp vào bảng tạm."); return; }
        if (model is null || TopLevel.GetTopLevel(this) is not { Clipboard: { } clipboard }) return;
        string[] paths = model.Movable();
        if (paths.Length == 0 || await PackAsync(paths) is not { } data) return;
        data.Add(DataTransferItem.Create(DropEffect, [move ? MoveEffect : CopyEffect, 0, 0, 0]));
        // Clipboard bận thì bên trong vẫn là lần cắt trước. Báo đã cắt thì lần dán sau chuyển nhầm tệp cũ.
        if (await Guard(() => clipboard.SetDataAsync(data))) model.Say((move ? "Đã cắt " : "Đã sao chép ") + paths.Length + " mục. Mở thư mục đích rồi nhấn Ctrl+V.");
    }

    public async Task PasteAsync()
    {
        if (model?.VaultOnly == true) { model.Say("x-workspaces không nhận tệp từ bảng tạm."); return; }
        if (model is null || Tab is null || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
        // Clipboard bận thì phải chờ. Đổi khung hay đổi thư mục trong lúc đó, tệp vẫn vào nơi vừa nhấn Dán.
        string folder = Tab.Path;
        string[] moved = [];
        await Guard(async () =>
        {
            string[] paths = await FilesIn(clipboard);
            if (paths.Length == 0) { model.Say("Clipboard chưa có tệp nào."); return; }
            bool move = await IsCut(clipboard);
            if (await model.PasteAsync(paths, folder, move) && move) moved = paths;
        });
        if (moved.Length == 0) return;
        // Tệp đã chuyển xong. Clipboard bận lúc dọn thì bỏ qua, không để lời báo bận che mất “Đã chuyển… Hoàn tác”.
        await ClipboardGuard.RunAsync(async () =>
        {
            // Tệp lớn chuyển lâu. Trong lúc đó người dùng có thể đã sao chép thứ khác, nên chỉ xoá khi vẫn là lần cắt vừa dán.
            // Tệp đã chuyển đi rồi thì clipboard có thể không đọc ra tên nào nữa.
            if (await IsCut(clipboard) && !(await FilesIn(clipboard)).Except(moved).Any()) await clipboard.ClearAsync();
        }, null);
    }

    static async Task<string[]> FilesIn(IClipboard clipboard) =>
        [.. (await clipboard.TryGetFilesAsync() ?? []).Select(file => file.TryGetLocalPath()).OfType<string>()];
    static async Task<bool> IsCut(IClipboard clipboard) => await clipboard.TryGetValueAsync(DropEffect) is [MoveEffect, ..];

    async Task CopyPathAsync()
    {
        if (model is null || Tab is null || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
        var selected = Tab.Selected;
        string text = selected.Count == 0 ? Tab.Path : string.Join(Environment.NewLine, selected.Select(item => item.Path));
        if (text.Length == 0) return;
        if (await Guard(() => clipboard.SetTextAsync(text))) model.Say("Đã sao chép đường dẫn.");
    }

    Task<bool> Guard(Func<Task> action) => ClipboardGuard.RunAsync(action, text => model?.Say(text));

    // ---- Menu ----

    void OnMenuOpening(object? sender, CancelEventArgs e)
    {
        if (model is null || Tab is null) return;
        var selected = Tab.Selected;
        bool any = selected.Count > 0, home = Tab.IsHome;
        MenuOpen.IsVisible = any;
        MenuOpenTab.IsVisible = any && selected.Any(item => item.IsFolder);
        MenuPlace.IsVisible = selected is [{ Place.Length: > 0 }];
        // Chưa chọn gì thì ghim chính thư mục đang xem.
        string? pin = selected is [{ IsFolder: true } one] ? one.Path : !any && !home ? Tab.Path : null;
        MenuPin.IsVisible = pin is not null;
        if (pin is not null) MenuPin.Header = model.IsPinned(pin) ? "Bỏ ghim khỏi thanh bên" : "Ghim vào thanh bên";
        MenuCut.IsEnabled = MenuCopy.IsEnabled = MenuDelete.IsEnabled = Tab.CanMove;
        MenuDelete.Header = Tab.DeleteLabel;
        MenuRename.IsEnabled = Tab.CanRename;
        MenuPaste.IsEnabled = MenuNew.IsEnabled = !home;
        MenuCopyPath.IsEnabled = any || !home;
    }

    void OnOpenClick(object? sender, RoutedEventArgs e) => _ = model?.OpenSelectedAsync();
    void OnOpenTabClick(object? sender, RoutedEventArgs e) => model?.OpenSelectedInTabs();
    void OnPlaceClick(object? sender, RoutedEventArgs e) { if (Tab?.Selected is [var item]) _ = model?.ShowPlaceAsync(item); }
    void OnPinClick(object? sender, RoutedEventArgs e) => model?.PinHere();
    void OnCopyPathClick(object? sender, RoutedEventArgs e) => _ = CopyPathAsync();
    void OnCutClick(object? sender, RoutedEventArgs e) => _ = CopyAsync(move: true);
    void OnCopyClick(object? sender, RoutedEventArgs e) => _ = CopyAsync(move: false);
    void OnPasteClick(object? sender, RoutedEventArgs e) => _ = PasteAsync();
    void OnNewFolderClick(object? sender, RoutedEventArgs e) => _ = NewFolderAsync();
    void OnRenameClick(object? sender, RoutedEventArgs e) => BeginRename();
    void OnDeleteClick(object? sender, RoutedEventArgs e) => _ = model?.RecycleAsync();

    // ---- Lối đi tiếp khi không có gì để hiện ----

    // Nút vừa bấm tự ẩn, nên phải trả bàn phím về danh sách.
    void OnDeeperClick(object? sender, RoutedEventArgs e) { if (Tab is not null) Tab.Deep = true; FocusList(); }
    void OnShowHiddenClick(object? sender, RoutedEventArgs e) { if (model is not null) model.ShowHidden = true; FocusList(); }

    /// <summary>
    /// Hẹp dần thì bỏ Loại, rồi Kích thước, vì đối chiếu hai thư mục cần ngày sửa. Hẹp nữa thì cột ngày không chừa đủ chỗ
    /// cho tên, nên đổi lại Kích thước.
    /// </summary>
    void Fit(double width)
    {
        Classes.Set("medium", width < 760);
        Classes.Set("narrow", width is < 560 and >= 400);
        Classes.Set("tiny", width < 400);
    }
}
