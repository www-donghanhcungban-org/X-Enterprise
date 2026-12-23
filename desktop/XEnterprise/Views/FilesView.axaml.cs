using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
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

public sealed partial class FilesView : UserControl
{
    // Định dạng của Windows cho biết clipboard là Cắt (2) hay Sao chép (5).
    static readonly DataFormat<byte[]> DropEffect = DataFormat.CreateBytesPlatformFormat("Preferred DropEffect");
    const byte MoveEffect = 2, CopyEffect = 5;

    FilesViewModel? model;
    FolderTab? watched;
    FileItem? renaming;

    public FilesView()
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
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (model is not null || DataContext is not FilesViewModel next) return;
        model = next;
        model.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(FilesViewModel.Current)) Follow();
            // Đổi giữa lưới và danh sách thì vẫn thấy mục đang chọn.
            if (change.PropertyName == nameof(FilesViewModel.ShowsTiles))
                Dispatcher.UIThread.Post(() => { if (List.SelectedIndex >= 0) { List.ScrollIntoView(List.SelectedIndex); FocusList(); } }, DispatcherPriority.Loaded);
            if (change.PropertyName == nameof(FilesViewModel.IsEditingPath) && model.IsEditingPath)
            {
                PathBox.Text = model.Current.Path;
                Dispatcher.UIThread.Post(() => { PathBox.Focus(); PathBox.SelectAll(); });
            }
        };
        Follow();
    }

    void Follow()
    {
        if (watched is not null) watched.PropertyChanged -= OnTabChanged;
        watched = model!.Current;
        watched.PropertyChanged += OnTabChanged;
        MarkSort();
        Restore();
    }

    void OnTabChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(FolderTab.Items): Restore(); break;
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

    HashSet<string> chosen = [];
    /// <summary>Danh sách mà lựa chọn hiện tại thuộc về.</summary>
    object? restored;
    bool restoring;

    void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (model is null || restoring) return;
        // Danh sách vừa được thay, ví dụ ứng dụng khác vừa ghi vào tệp: ListBox bỏ cả nhóm rồi chỉ chọn lại những dòng y như cũ.
        // Đây không phải người dùng bỏ chọn; Restore sẽ chọn lại theo đường dẫn. Coi là bỏ chọn thì lệnh chép
        // hoặc xoá sau đó âm thầm thiếu tệp.
        if (!ReferenceEquals(model.Current.Items, restored) && e.AddedItems.OfType<FileItem>().All(item => chosen.Contains(item.Path))) return;
        model.Current.Selected = [.. List.SelectedItems!.OfType<FileItem>()];
        chosen = Paths(model.Current.Selected);
    }

    static HashSet<string> Paths(IEnumerable<FileItem> items) => items.Select(item => item.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Danh sách đọc lại thì giữ nguyên các mục đang chọn, theo đường dẫn.</summary>
    void Restore() => Dispatcher.UIThread.Post(() =>
    {
        if (model is null || watched is null) return;
        var found = watched.Items.Where(item => watched.Reveal is { } reveal
            ? string.Equals(item.Path, reveal, StringComparison.OrdinalIgnoreCase) : chosen.Contains(item.Path)).ToArray();
        restored = watched.Items;
        restoring = true;
        List.SelectedItems!.Clear();
        foreach (var item in found) List.SelectedItems.Add(item);
        restoring = false;
        watched.Selected = found;
        chosen = Paths(found);
        if (watched.Reveal is not null && found.Length > 0)
        {
            watched.Reveal = null;
            List.ScrollIntoView(found[0]);
        }
        // Dòng đang giữ tiêu điểm bị thay khi đọc lại; không trả về danh sách thì bàn phím mất tác dụng.
        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
        if (IsEffectivelyVisible && (focused is null or TopLevel || List.IsKeyboardFocusWithin)) FocusList();
    }, DispatcherPriority.Loaded);

    public void FocusList() => Dispatcher.UIThread.Post(() =>
    {
        var target = List.SelectedItem is { } item ? List.ContainerFromItem(item) : null;
        ((Control?)target ?? List).Focus();
    }, DispatcherPriority.Loaded);

    // ---- Phím và chuột ----

    /// <summary>Phím dùng được ở bất cứ đâu trong trang Tệp, kể cả khi con trỏ đang ở ô nhập.</summary>
    public bool Shortcut(KeyEventArgs e)
    {
        if (model is null) return false;
        bool control = e.KeyModifiers == KeyModifiers.Control, alt = e.KeyModifiers == KeyModifiers.Alt;
        bool controlShift = e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift);
        switch (e.Key)
        {
            case Key.T when control: model.NewTab(); FocusList(); break;
            case Key.W or Key.F4 when control: model.CloseTab(null); FocusList(); break;
            case Key.T when controlShift: model.ReopenTab(); FocusList(); break;
            case Key.Tab when control: model.StepTab(1); FocusList(); break;
            case Key.Tab when controlShift: model.StepTab(-1); FocusList(); break;
            case Key.PageUp when controlShift: model.MoveTab(model.Current, model.Tabs.IndexOf(model.Current) - 1); break;
            case Key.PageDown when controlShift: model.MoveTab(model.Current, model.Tabs.IndexOf(model.Current) + 1); break;
            case >= Key.D1 and <= Key.D9 when control: model.PickTab(e.Key - Key.D0); FocusList(); break;
            case Key.Left when alt: _ = model.BackAsync(); break;
            case Key.Right when alt: _ = model.ForwardAsync(); break;
            case Key.Up when alt: _ = model.UpAsync(); break;
            case Key.F5: _ = model.RefreshAsync(); break;
            case Key.R when control: _ = model.RefreshAsync(); break;
            case Key.L when control: model.IsEditingPath = true; break;
            case Key.D when alt: model.IsEditingPath = true; break;
            case Key.F or Key.K when control: FilterBox.Focus(); FilterBox.SelectAll(); break;
            case Key.F when controlShift:
                if (model.Current.IsHome) return true;
                model.Current.Deep = !model.Current.Deep || !FilterBox.IsFocused;
                FilterBox.Focus();
                FilterBox.SelectAll();
                break;
            case Key.P when alt: model.ShowPreview = !model.ShowPreview; break;
            case Key.H when control: model.ShowHidden = !model.ShowHidden; break;
            // Hai phím quen thuộc của Windows: biểu tượng lớn và danh sách chi tiết.
            case Key.D2 when controlShift: model.Tiles = !model.Tiles; break;
            case Key.D6 when controlShift: model.Tiles = false; break;
            case Key.N when controlShift: _ = NewFolderAsync(); break;
            default: return false;
        }
        return true;
    }

    /// <summary>Esc: đóng ô đường dẫn, rồi xoá bộ lọc, rồi bỏ chọn.</summary>
    public bool Escape()
    {
        if (model is null) return false;
        if (RenamePopup.IsOpen) RenamePopup.IsOpen = false;
        else if (model.IsEditingPath) model.IsEditingPath = false;
        else if (model.Current.Filter.Length > 0) model.Current.Filter = "";
        else if (model.Current.Selected.Count > 0) List.SelectedItems!.Clear();
        else return false;
        FocusList();
        return true;
    }

    void OnListKey(object? sender, KeyEventArgs e)
    {
        if (model is null) return;
        bool plain = e.KeyModifiers == KeyModifiers.None, control = e.KeyModifiers == KeyModifiers.Control;
        switch (e.Key)
        {
            case Key.Enter when plain: Open(); break;
            case Key.Enter when control: OpenInTabs(); break;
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
            case Key.Down or Key.Up or Key.Left or Key.Right or Key.Home or Key.End or Key.PageDown or Key.PageUp when plain && List.IsFocused && model.Current.Items.Count > 0:
                if (List.SelectedIndex < 0) List.SelectedIndex = e.Key is Key.Up or Key.Left or Key.End ? model.Current.Items.Count - 1 : 0;
                List.ScrollIntoView(List.SelectedIndex);
                FocusList();
                break;
            default: return;
        }
        e.Handled = true;
    }

    const double RowHeight = 34;

    void Turn(bool down)
    {
        int at = List.SelectedIndex, rows = Math.Max(1, (int)((List.Scroll?.Viewport.Height ?? 0) / RowHeight) - 1);
        List.SelectedIndex = List.ItemsPanelRoot is TilePanel tiles
            ? tiles.Next(down ? NavigationDirection.PageDown : NavigationDirection.PageUp, at)
            : Math.Clamp(at + (down ? rows : -rows), 0, List.ItemCount - 1);
        List.ScrollIntoView(List.SelectedIndex);
        FocusList();
    }

    /// <summary>Gõ chữ khi đang ở danh sách thì lọc ngay, không cần Ctrl+F.</summary>
    void OnListText(object? sender, TextInputEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(e.Text) || e.Text.Any(char.IsControl)) return;
        e.Handled = true;
        FilterBox.Focus();
        FilterBox.CaretIndex = FilterBox.Text?.Length ?? 0;
        FilterBox.RaiseEvent(new TextInputEventArgs { RoutedEvent = TextInputEvent, Source = FilterBox, Text = e.Text });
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
        if (press is null || model?.Current.Selected.Contains(item!) != true) return;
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

    async Task<DataTransfer?> PackAsync(string[] paths)
    {
        if (TopLevel.GetTopLevel(this) is not { } top) return null;
        var data = new DataTransfer();
        foreach (string path in paths)
        {
            IStorageItem? item = Directory.Exists(path)
                ? await top.StorageProvider.TryGetFolderFromPathAsync(path) : await top.StorageProvider.TryGetFileFromPathAsync(path);
            if (item is not null) data.Add(DataTransferItem.CreateFile(item));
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
        return row?.DataContext is FileItem { IsFolder: true } into ? (into.Path, row) : (model!.Current.Searches ? "" : model.Current.Path, null);
    }

    void OnDragOver(object? sender, DragEventArgs e)
    {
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

    // ---- Khung xem trước ----

    double? edge;

    void OnEdgePressed(object? sender, PointerPressedEventArgs e) => edge = e.GetPosition(this).X + PreviewPane.Bounds.Width;

    void OnEdgeMoved(object? sender, PointerEventArgs e)
    {
        // Luôn chừa chỗ cho cột Tên.
        if (edge is { } from && model is not null) model.PreviewWidth = Math.Min(from - e.GetPosition(this).X, Bounds.Width - 320);
    }

    void OnEdgeReleased(object? sender, PointerReleasedEventArgs e) { edge = null; model?.KeepPreviewWidth(); }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var kind = e.GetCurrentPoint(this).Properties.PointerUpdateKind;
        if (kind == PointerUpdateKind.XButton1Pressed) _ = model?.BackAsync();
        else if (kind == PointerUpdateKind.XButton2Pressed) _ = model?.ForwardAsync();
    }

    void OnDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (ItemAt(e.Source) is { } item) _ = model?.OpenAsync(item);
    }

    void Open()
    {
        if (model!.Current.Selected is [var only]) _ = model.OpenAsync(only);
        else OpenInTabs();
    }

    void OpenInTabs()
    {
        foreach (var item in model!.Current.Selected.Where(item => item.IsFolder).ToArray()) model.OpenTab(item.Path, activate: false);
    }

    // ---- Ô đường dẫn và lọc ----

    void OnPathBarPressed(object? sender, PointerPressedEventArgs e)
    {
        if (model is not null && !model.IsEditingPath && e.Source is not Button) model.IsEditingPath = true;
    }

    async void OnPathKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || model is null) return;
        e.Handled = true;
        if (await model.GoToTextAsync(PathBox.Text)) FocusList();
    }

    void OnPathLostFocus(object? sender, RoutedEventArgs e) { if (model is not null) model.IsEditingPath = false; }

    void OnFilterKey(object? sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Down) || model is null) return;
        e.Handled = true;
        TelexInput.Settle(FilterBox);
        if (List.SelectedItem is null && model.Current.Items.Count > 0) List.SelectedIndex = 0;
        FocusList();
    }

    // ---- Đổi tên ----

    void BeginRename()
    {
        if (model?.Current.Selected is not [{ Kind: not FileKind.Drive } item]) return;
        List.ScrollIntoView(item);
        renaming = item;
        RenamePopup.PlacementTarget = List.ContainerFromItem(item) ?? List;
        // Trong lưới, tên nằm dưới ảnh.
        RenamePopup.VerticalOffset = model.ShowsTiles ? TilePanel.NameTop : 0;
        RenamePopup.IsOpen = true;
        RenameBox.Text = item.Name;
        // Bôi đen phần tên, chừa đuôi tệp để không đổi nhầm loại.
        int end = item.IsFolder ? item.Name.Length : Path.GetFileNameWithoutExtension(item.Name).Length;
        Dispatcher.UIThread.Post(() => { RenameBox.Focus(); RenameBox.SelectionStart = 0; RenameBox.SelectionEnd = end > 0 ? end : item.Name.Length; });
    }

    async void OnRenameKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { e.Handled = true; RenamePopup.IsOpen = false; FocusList(); return; }
        if (e.Key != Key.Enter || model is null || renaming is not { } item) return;
        e.Handled = true;
        TelexInput.Settle(RenameBox);
        // Tên chưa hợp lệ thì để ô mở cho người dùng sửa tiếp.
        if (!await model.RenameAsync(item, RenameBox.Text)) return;
        RenamePopup.IsOpen = false;
        FocusList();
    }

    async Task NewFolderAsync()
    {
        if (model is null || await model.CreateFolderAsync() is not { } made) return;
        Dispatcher.UIThread.Post(() => { if (model.Current.Selected is [var only] && only.Path == made) BeginRename(); }, DispatcherPriority.Background);
    }

    // ---- Clipboard ----

    async Task CopyAsync(bool move)
    {
        if (model is null || TopLevel.GetTopLevel(this) is not { Clipboard: { } clipboard }) return;
        string[] paths = model.Movable();
        if (paths.Length == 0 || await PackAsync(paths) is not { } data) return;
        data.Add(DataTransferItem.Create(DropEffect, [move ? MoveEffect : CopyEffect, 0, 0, 0]));
        await Guard(() => clipboard.SetDataAsync(data));
        model.Say((move ? "Đã cắt " : "Đã sao chép ") + paths.Length + " mục. Mở thư mục đích rồi nhấn Ctrl+V.");
    }

    async Task PasteAsync()
    {
        if (model is null || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
        await Guard(async () =>
        {
            var files = await clipboard.TryGetFilesAsync();
            string[] paths = [.. (files ?? []).Select(file => file.TryGetLocalPath()).OfType<string>()];
            if (paths.Length == 0) { model.Say("Clipboard chưa có tệp nào."); return; }
            bool move = await clipboard.TryGetValueAsync(DropEffect) is [MoveEffect, ..];
            if (await model.PasteAsync(paths, move) && move) await clipboard.ClearAsync();
        });
    }

    async Task CopyPathAsync()
    {
        if (model is null || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
        var selected = model.Current.Selected;
        string text = selected.Count == 0 ? model.Current.Path : string.Join(Environment.NewLine, selected.Select(item => item.Path));
        if (text.Length == 0) return;
        await Guard(() => clipboard.SetTextAsync(text));
        model.Say("Đã sao chép đường dẫn.");
    }

    async Task Guard(Func<Task> action)
    {
        try { await action(); }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or TimeoutException)
        { model?.Say("Clipboard đang bận. Thử lại."); }
    }

    // ---- Menu ----

    void OnMenuOpening(object? sender, CancelEventArgs e)
    {
        if (model is null) return;
        var selected = model.Current.Selected;
        bool any = selected.Count > 0, movable = any && selected.All(item => item.Kind != FileKind.Drive), home = model.Current.IsHome;
        MenuOpen.IsVisible = selected.Count == 1;
        MenuOpenTab.IsVisible = any && selected.Any(item => item.IsFolder);
        MenuPlace.IsVisible = selected is [{ Place.Length: > 0 }];
        MenuPin.IsVisible = selected is [{ IsFolder: true }];
        if (selected is [var one]) MenuPin.Header = model.IsPinned(one.Path) ? "Bỏ ghim khỏi thanh bên" : "Ghim vào thanh bên";
        MenuCut.IsEnabled = MenuCopy.IsEnabled = MenuDelete.IsEnabled = movable;
        MenuRename.IsEnabled = movable && selected.Count == 1;
        MenuPaste.IsEnabled = MenuNew.IsEnabled = !home;
        MenuCopyPath.IsEnabled = any || !home;
    }

    void OnOpenClick(object? sender, RoutedEventArgs e) => Open();
    void OnOpenTabClick(object? sender, RoutedEventArgs e) => OpenInTabs();
    void OnPlaceClick(object? sender, RoutedEventArgs e) { if (model?.Current.Selected is [var item]) _ = model.ShowPlaceAsync(item); }
    void OnPinClick(object? sender, RoutedEventArgs e) { if (model?.Current.Selected is [var item]) model.TogglePin(item.Path); }
    void OnCopyPathClick(object? sender, RoutedEventArgs e) => _ = CopyPathAsync();
    void OnCutClick(object? sender, RoutedEventArgs e) => _ = CopyAsync(move: true);
    void OnCopyClick(object? sender, RoutedEventArgs e) => _ = CopyAsync(move: false);
    void OnPasteClick(object? sender, RoutedEventArgs e) => _ = PasteAsync();
    void OnNewFolderClick(object? sender, RoutedEventArgs e) => _ = NewFolderAsync();
    void OnRenameClick(object? sender, RoutedEventArgs e) => BeginRename();
    void OnDeleteClick(object? sender, RoutedEventArgs e) => _ = model?.RecycleAsync();

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        FilterBar.Width = e.NewSize.Width < 760 ? 176 : 280;
        // Cửa sổ quá hẹp thì danh sách được ưu tiên, khung xem trước tạm ẩn.
        PreviewPane.MaxWidth = e.NewSize.Width < 620 ? 0 : Math.Max(240, e.NewSize.Width - 320);
    }

    /// <summary>Hẹp dần thì bỏ Loại, rồi Sửa lúc; Tên và Kích thước luôn còn.</summary>
    void Fit(double width)
    {
        Classes.Set("medium", width < 760);
        Classes.Set("narrow", width < 560);
    }
}
