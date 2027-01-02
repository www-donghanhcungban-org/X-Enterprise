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
using XEnterprise.ViewModels;

namespace XEnterprise.Views;

public sealed partial class MainWindow : Window
{
    const double NarrowWidth = 860;
    readonly DispatcherTimer pulse = new() { Interval = TimeSpan.FromSeconds(3) };
    MainViewModel? model;

    public MainWindow()
    {
        InitializeComponent();
        // Nghe ở cả dải: giữa hai tab có khe hở, chỉ nghe ở tab thì dải ngừng cuộn khi điểm kéo rơi vào khe.
        Tabs.AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            if (Tabs.ItemsPanelRoot is TabPanel strip) strip.ScrollNearEdge(e.GetPosition(strip).X);
        }, handledEventsToo: true);
        PlaceList.AddHandler(PointerReleasedEvent, (_, e) => placeKeys = e.KeyModifiers, RoutingStrategies.Tunnel);
        PlaceList.AddHandler(KeyDownEvent, (_, _) => placeKeys = KeyModifiers.None, RoutingStrategies.Tunnel);
        // Windows vẽ ba nút cửa sổ đè lên góc phải của thanh trên.
        if (OperatingSystem.IsWindows()) TopBar.Margin = new Thickness(8, 0, 142, 0);
        AddHandler(KeyDownEvent, OnShortcut, RoutingStrategies.Tunnel);
        // Lần bấm sau của cú bấm đúp không được chạy nút của thông báo mới vừa hiện đúng chỗ đó.
        ToastButton.AddHandler(PointerPressedEvent, (_, e) => e.Handled = e.ClickCount > 1, RoutingStrategies.Tunnel);
        Activated += (_, _) =>
        {
            Check();
            // Có thể vừa tải hoặc nạp model bên LM Studio. Lúc đang mở thì không hỏi định kỳ.
            if (model is { IsChat: true, IsOnline: true }) model.CheckModels();
            if (model is { IsLaunch: true }) model.Launch.Reload();
            pulse.Start();
        };
        // Cửa sổ khuất không hỏi LM Studio và không đọc trạng thái X-Typing.
        Deactivated += (_, _) => pulse.Stop();
        Closed += (_, _) => pulse.Stop();
        pulse.Tick += (_, _) => Check();
    }

    void Check()
    {
        if (model is null) return;
        model.Typing.Refresh();
        if (model.IsChat && !model.IsOnline) model.CheckModels();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (model is not null || DataContext is not MainViewModel next) return;
        model = next;
        // Chọn chương trình để chạy, không phải mở hồ sơ, nên dùng hộp chọn của Windows cả khi đã có x-workspaces.
        model.PickTyping = async () =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new()
            {
                Title = "Chọn và chạy X-Typing.exe từ nguồn tin cậy",
                FileTypeFilter = [new FilePickerFileType("X-Typing") { Patterns = ["X-Typing.exe"] }],
            });
            return files.SingleOrDefault()?.TryGetLocalPath();
        };
        model.CopyRequested += text => _ = CopyAsync(text);
        model.FocusComposer += FocusPage;
        model.Models.CollectionChanged += (_, _) => { if (model.IsModelMenuOpen) MarkModels(); };
        model.Files.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName != nameof(FilesViewModel.IsWorking) || warned is null) return;
            // Việc vừa xong hoặc vừa thêm việc: lời cảnh báo cũ không còn đúng, lần đóng sau phải hỏi lại.
            if (model.Toast == warned) model.Toast = null;
            warned = null;
        };
        model.Studio.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName != nameof(StudioViewModel.IsSaving) || warned is null) return;
            if (model.Toast == warned) model.Toast = null;
            warned = null;
        };
        model.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(MainViewModel.IsSettingsOpen) && model.IsSettingsOpen)
                Dispatcher.UIThread.Post(SettingsLayer.FocusFirst);
            if (change.PropertyName == nameof(MainViewModel.IsHelpOpen) && model.IsHelpOpen)
                Dispatcher.UIThread.Post(HelpLayer.FocusFirst);
            // Thanh bên khuất rồi thì chữ gõ tiếp không được rơi vào ô tìm của nó.
            if (change.PropertyName == nameof(MainViewModel.IsSidebarOpen) && !model.IsSidebarOpen && SidePane.IsKeyboardFocusWithin) FocusPage();
            if (change.PropertyName == nameof(MainViewModel.Page))
            {
                FocusPage();
                Check();
            }
        };
    }

    void FocusPage()
    {
        // Hoàn tác khi đang mở Cài đặt không được kéo tiêu điểm xuống trang bên dưới.
        if (model!.IsSettingsOpen || model.IsHelpOpen) return;
        if (model.IsFiles) FilesPage.FocusList();
        else if (model.IsStudio)
        {
            _ = model.Studio.LoadAsync();
            StudioPage.FocusFirst();
        }
        else if (model.IsLaunch)
        {
            model.Launch.Reload();
            LaunchPage.FocusFirst();
        }
        else Dispatcher.UIThread.Post(Chat.FocusComposer);
    }

    async Task CopyAsync(string text)
    {
        try { if (Clipboard is { } clipboard) await clipboard.SetTextAsync(text); }
        // Ứng dụng khác đang giữ clipboard; người dùng bấm lại là được.
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or TimeoutException)
        { model?.ShowToast("Chưa sao chép được, clipboard đang bận. Thử lại."); }
    }

    /// <summary>Lời cảnh báo gần nhất khi đóng. Việc đang chạy khác đi thì phải cảnh báo lại.</summary>
    string? warned;

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        // Git chạy trong Linux vẫn tải tiếp sau khi ứng dụng đóng, nhưng kho sẽ không tự vào danh sách.
        if (e.CloseReason != WindowCloseReason.OSShutdown && model is { Launch: { } launch, Files: { } files, Studio: { } studio } && (launch.IsDownloading || launch.Cleanup.IsDeleting || files.IsWorking || studio.IsSaving))
        {
            string warning = (launch.Cleanup.IsDeleting ? "Đang xoá nhánh, thoát lúc này thì có thể xoá dở dang."
                : files.IsWorking ? "Đang chép, chuyển hoặc xoá tệp, thoát lúc này thì có thể dở dang."
                : studio.IsSaving ? "Đang lưu vào x-workspaces, thoát lúc này thì bản lưu bị bỏ." : "Đang tải kho mã.") + " Đóng lần nữa nếu vẫn muốn thoát.";
            if (warned != warning)
            {
                e.Cancel = true;
                model.HoldToast(warned = warning);
            }
        }
        base.OnClosing(e);
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        if (model is null) return;
        model.Files.Owner = model.Studio.Owner = TryGetPlatformHandle()?.Handle ?? 0;
        FocusPage();
        _ = model.RefreshModelsAsync();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (model is null) return;
        bool narrow = e.NewSize.Width < NarrowWidth;
        Split.DisplayMode = narrow ? SplitViewDisplayMode.Overlay : SplitViewDisplayMode.Inline;
        model.IsNarrow = narrow;
    }

    void OnShortcut(object? sender, KeyEventArgs e)
    {
        if (model is null) return;
        // Danh sách của một ô chọn đang mở thì Esc thuộc về nó, ở trang nào hay trong Cài đặt cũng vậy.
        if (e.Key == Key.Escape && this.GetVisualDescendants().OfType<ComboBox>().Any(box => box.IsDropDownOpen)) return;
        bool control = e.KeyModifiers == KeyModifiers.Control, controlShift = e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift);
        if (controlShift && e.Key is Key.E or Key.A or Key.G or Key.L)
        {
            model.ShowPage(e.Key switch { Key.E => AppPage.Files, Key.A => AppPage.Chat, Key.L => AppPage.Launch, _ => AppPage.Studio });
            e.Handled = true;
            return;
        }
        // Ô đang gõ có chữ để hoàn tác thì Ctrl+Z là của ô đó.
        if (control && e.Key == Key.Z && model.CanTakeBack && FocusManager?.GetFocusedElement() is not TextBox { CanUndo: true })
        {
            model.RunToast();
            e.Handled = true;
            return;
        }
        bool covered = model.IsSettingsOpen || model.IsHelpOpen;
        if (model.IsFiles && !covered)
        {
            if (e.Key == Key.Escape && !model.IsNarrowPaneOpen && FilesPage.Escape() || FilesPage.Shortcut(e)) { e.Handled = true; return; }
        }
        if (model.IsLaunch && !covered)
        {
            if (control && e.Key == Key.K) { model.IsSidebarOpen = true; Projects.FocusSearch(); e.Handled = true; return; }
            if (control && e.Key == Key.N) { model.Launch.Add(); e.Handled = true; return; }
            if (e.Key == Key.Escape && !model.IsNarrowPaneOpen && model.Launch is { IsCleaning: true, Cleanup.IsAsking: true }) { model.Launch.Cleanup.Forget(); e.Handled = true; return; }
            if (e.Key == Key.Escape && !model.IsNarrowPaneOpen && model.Launch.IsRecords && model.Launch.Records.Escape()) { e.Handled = true; return; }
            if (e.Key == Key.Escape && !model.IsNarrowPaneOpen && model.Launch.IsEditing) { model.Launch.Cancel(); e.Handled = true; return; }
        }
        // Phím của trang Trò chuyện không được chạy ngầm khi đang ở trang khác hay bị Cài đặt, Phím tắt che.
        if ((!model.IsChat || covered) && control && e.Key is Key.M or Key.K or Key.R) return;
        switch (e.Key)
        {
            case Key.Escape when model.IsRenaming: return;
            case Key.Escape: e.Handled = model.Escape(); return;
            case Key.F1: model.ToggleHelp(); break;
            case Key.N when control: model.NewChat(); break;
            case Key.B when control: model.ToggleSidebar(); break;
            case Key.M when control: model.IsModelMenuOpen = !model.IsModelMenuOpen; break;
            case Key.R when control: _ = model.RegenerateAsync(); break;
            case Key.OemComma when control: model.ToggleSettings(); break;
            case Key.K when control:
                model.IsSidebarOpen = true;
                Chats.FocusSearch();
                break;
            default: return;
        }
        e.Handled = true;
    }

    // ---- Tab: bấm để chọn, bấm giữa để đóng, kéo ngang để đổi chỗ ----

    FolderTab? dragged;

    static FolderTab? TabOf(object? sender) => (sender as StyledElement)?.DataContext as FolderTab;

    void OnTabPressed(object? sender, PointerPressedEventArgs e)
    {
        if (model is null || TabOf(sender) is not { } tab) return;
        var properties = e.GetCurrentPoint(this).Properties;
        if (properties.IsMiddleButtonPressed) model.Files.CloseTab(tab);
        else if (properties.IsLeftButtonPressed)
        {
            model.Files.Activate(tab);
            dragged = tab;
            // Giữ con trỏ ở dải tab, vì khung của tab được dựng lại mỗi lần đổi chỗ.
            e.Pointer.Capture(Tabs);
            FilesPage.FocusList();
        }
        e.Handled = true;
    }

    void OnTabMoved(object? sender, PointerEventArgs e)
    {
        if (dragged is null || model is null) return;
        double x = e.GetPosition(Tabs).X;
        int from = model.Files.Tabs.IndexOf(dragged);
        double Middle(int index) => Tabs.ContainerFromIndex(index)?.Bounds.Center.X ?? x;
        // Chỉ đổi chỗ khi con trỏ đã qua giữa tab bên cạnh, nên rung tay lúc bấm không làm tab nhảy.
        if (from > 0 && x < Middle(from - 1)) model.Files.MoveTab(dragged, from - 1);
        else if (from >= 0 && from < model.Files.Tabs.Count - 1 && x > Middle(from + 1)) model.Files.MoveTab(dragged, from + 1);
    }

    void OnTabReleased(object? sender, PointerReleasedEventArgs e)
    {
        dragged = null;
        e.Pointer.Capture(null);
    }

    void OnCloseTabClick(object? sender, RoutedEventArgs e)
    {
        if (TabOf(sender) is { } tab) model?.Files.CloseTab(tab);
        FilesPage.FocusList();
    }

    // ---- Thanh bên của trang Tệp ----

    /// <summary>Phím đang giữ lúc nhả chuột trên thanh bên. Sự kiện Click không mang theo.</summary>
    KeyModifiers placeKeys;

    static Place? PlaceOf(object? sender) => (sender as StyledElement)?.DataContext as Place;

    void OnPlaceClick(object? sender, RoutedEventArgs e)
    {
        if (model is null || PlaceOf(sender) is not { } place) return;
        // Ctrl+bấm luôn mở thêm tab nền, lặp bao nhiêu lần cũng được.
        if (placeKeys == KeyModifiers.Control) { model.Files.OpenTab(place.Path, activate: false); return; }
        _ = model.Files.OpenPlaceAsync(place);
        if (model.IsNarrow) model.IsSidebarOpen = false;
        FilesPage.FocusList();
    }

    void OnPlacePressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsMiddleButtonPressed && PlaceOf(sender) is { } place) model?.Files.OpenTab(place.Path, activate: false);
    }

    // ---- Thả tệp vào thanh bên hoặc tab ----

    FolderTab? hovered;
    DispatcherTimer? spring;

    void OnPlaceDragOver(object? sender, DragEventArgs e)
    {
        if (model?.Files.VaultOnly == true) { e.DragEffects = DragDropEffects.None; e.Handled = true; return; }
        if (PlaceOf(sender) is { } place) ((StyledElement)sender!).Classes.Set("drop", FileDrop.Over(e, place.Path));
    }

    void OnPlaceDrop(object? sender, DragEventArgs e)
    {
        ((StyledElement)sender!).Classes.Remove("drop");
        if (model is not null && PlaceOf(sender) is { } place) FileDrop.Drop(e, place.Path, model.Files);
    }

    void OnTabDragOver(object? sender, DragEventArgs e)
    {
        if (model?.Files.VaultOnly == true) { e.DragEffects = DragDropEffects.None; e.Handled = true; return; }
        if (TabOf(sender) is not { } tab) return;
        ((StyledElement)sender!).Classes.Set("drop", FileDrop.Over(e, tab.Path));
        if (hovered == tab) return;
        hovered = tab;
        // Dừng trên tab một chút thì mở tab đó, để thả tiếp vào thư mục bên trong.
        spring?.Stop();
        spring = new DispatcherTimer(TimeSpan.FromMilliseconds(650), DispatcherPriority.Input, (_, _) =>
        {
            spring?.Stop();
            if (hovered is not { } open) return;
            model?.Files.Activate(open);
            FilesPage.FocusList();
        });
        spring.Start();
    }

    void OnTabDrop(object? sender, DragEventArgs e)
    {
        OnDragLeft(sender, e);
        if (model is not null && TabOf(sender) is { } tab) FileDrop.Drop(e, tab.Path, model.Files);
    }

    void OnDragLeft(object? sender, DragEventArgs e)
    {
        ((StyledElement)sender!).Classes.Remove("drop");
        hovered = null;
        spring?.Stop();
    }

    void OnPlaceTabClick(object? sender, RoutedEventArgs e) { if (PlaceOf(sender) is { } place) model?.Files.OpenTab(place.Path); }
    void OnUnpinClick(object? sender, RoutedEventArgs e) { if (PlaceOf(sender) is { } place) model?.Files.TogglePin(place.Path); }

    // ---- Thanh bên và dải mục của X-Launch ----

    void OnProjectPicked(object? sender, EventArgs e)
    {
        if (model is { IsNarrow: true }) model.IsSidebarOpen = false;
        LaunchPage.FocusFirst();
    }

    void OnLaunchPartClick(object? sender, RoutedEventArgs e) => OnProjectPicked(sender, e);

    // ---- Thanh bên và âm thanh của Studio ----

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        // Đứng sau cùng: danh sách thả xuống, câu hỏi hoặc lớp phủ đang mở thì Esc đóng chúng trước.
        if (e.Handled || e.Key != Key.Escape || model is not { IsStudio: true, Studio.IsPlaying: true }) return;
        model.Studio.StopSound();
        e.Handled = true;
    }

    static StudioOutput? OutputOf(object? sender) => (sender as StyledElement)?.DataContext as StudioOutput;
    void OnOutputOpen(object? sender, RoutedEventArgs e) { if (OutputOf(sender) is { } output) model?.Studio.Open(output); }
    void OnOutputReveal(object? sender, RoutedEventArgs e) { if (OutputOf(sender) is { } output) model?.Studio.Reveal(output); }
    void OnOutputSave(object? sender, RoutedEventArgs e) { if (OutputOf(sender) is { } output) _ = StudioPage.SaveOutputAsync(output.Path); }
    void OnOutputRemove(object? sender, RoutedEventArgs e) { if (OutputOf(sender) is { } output) _ = model?.Studio.RemoveAsync(output); }

    // ---- Trò chuyện ----

    void OnChatPicked(object? sender, EventArgs e) => Chat.FocusComposer();

    void OnModelButtonClick(object? sender, RoutedEventArgs e)
    {
        if (model is not null) model.IsModelMenuOpen = !model.IsModelMenuOpen;
    }

    // Dòng đang có tiêu điểm trong danh sách model.
    ModelInfo? pointed;

    void OnModelFocus(object? sender, RoutedEventArgs e) => pointed = (e.Source as StyledElement)?.DataContext as ModelInfo;

    void OnModelMenuOpened(object? sender, EventArgs e)
    {
        pointed = model?.Model;
        MarkModels();
    }

    /// <summary>Đánh dấu model đang chọn. Danh sách đổi trong lúc mở thì các dòng bị dựng lại, nên đưa tiêu điểm về đúng dòng cũ.</summary>
    void MarkModels() => Dispatcher.UIThread.Post(() =>
    {
        var buttons = ModelList.GetVisualDescendants().OfType<Button>().ToArray();
        foreach (var button in buttons) button.Classes.Set("current", Equals(button.DataContext, model?.Model));
        if (model is null || buttons.Any(button => button.IsFocused)) return;
        var row = MainViewModel.Same(model.Models, pointed) ?? model.Model;
        (buttons.FirstOrDefault(button => Equals(button.DataContext, row)) ?? buttons.FirstOrDefault())?.Focus();
    }, DispatcherPriority.Loaded);

    void OnModelClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as StyledElement)?.DataContext is ModelInfo chosen) model?.PickModel(chosen);
    }
}
