using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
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
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (model is not null || DataContext is not FilesViewModel next) return;
        model = next;
        model.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(FilesViewModel.Current)) Follow();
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

    IReadOnlyList<string> chosen = [];
    bool restoring;

    void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (model is null || restoring) return;
        model.Current.Selected = [.. List.SelectedItems!.OfType<FileItem>()];
        chosen = [.. model.Current.Selected.Select(item => item.Path)];
    }

    /// <summary>Danh sách đọc lại thì giữ nguyên các mục đang chọn, theo đường dẫn.</summary>
    void Restore() => Dispatcher.UIThread.Post(() =>
    {
        if (model is null || watched is null) return;
        var wanted = (watched.Reveal is { } reveal ? [reveal] : chosen).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var found = watched.Items.Where(item => wanted.Contains(item.Path)).ToArray();
        restoring = true;
        List.SelectedItems!.Clear();
        foreach (var item in found) List.SelectedItems.Add(item);
        restoring = false;
        watched.Selected = found;
        if (watched.Reveal is not null && found.Length > 0)
        {
            watched.Reveal = null;
            // Danh sách có thể đọc lại lần nữa ngay sau đó; phải nhớ mục này như thể người dùng tự chọn.
            chosen = [.. found.Select(item => item.Path)];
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
            case Key.H when control: model.ShowHidden = !model.ShowHidden; break;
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
            // Chưa chọn mục nào thì phím mũi tên bắt đầu từ đầu hoặc cuối danh sách.
            case Key.Down or Key.Up or Key.Home or Key.End or Key.PageDown or Key.PageUp when plain && List.IsFocused && model.Current.Items.Count > 0:
                if (List.SelectedIndex < 0) List.SelectedIndex = e.Key is Key.Up or Key.End ? model.Current.Items.Count - 1 : 0;
                List.ScrollIntoView(List.SelectedIndex);
                FocusList();
                break;
            default: return;
        }
        e.Handled = true;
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
    }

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
        if (model is null || TopLevel.GetTopLevel(this) is not { Clipboard: { } clipboard } top) return;
        string[] paths = model.Movable();
        if (paths.Length == 0) return;
        var data = new DataTransfer();
        foreach (string path in paths)
        {
            IStorageItem? item = Directory.Exists(path)
                ? await top.StorageProvider.TryGetFolderFromPathAsync(path) : await top.StorageProvider.TryGetFileFromPathAsync(path);
            if (item is not null) data.Add(DataTransferItem.CreateFile(item));
        }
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
        MenuPin.IsVisible = selected is [{ IsFolder: true }];
        if (selected is [var one]) MenuPin.Header = model.IsPinned(one.Path) ? "Bỏ ghim khỏi thanh bên" : "Ghim vào thanh bên";
        MenuCut.IsEnabled = MenuCopy.IsEnabled = MenuDelete.IsEnabled = movable;
        MenuRename.IsEnabled = movable && selected.Count == 1;
        MenuPaste.IsEnabled = MenuNew.IsEnabled = !home;
        MenuCopyPath.IsEnabled = any || !home;
    }

    void OnOpenClick(object? sender, RoutedEventArgs e) => Open();
    void OnOpenTabClick(object? sender, RoutedEventArgs e) => OpenInTabs();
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
        // Hẹp dần thì bỏ Loại, rồi Sửa lúc; Tên và Kích thước luôn còn.
        Classes.Set("medium", e.NewSize.Width < 760);
        Classes.Set("narrow", e.NewSize.Width < 560);
        FilterBar.Width = e.NewSize.Width < 760 ? 150 : 230;
    }
}
