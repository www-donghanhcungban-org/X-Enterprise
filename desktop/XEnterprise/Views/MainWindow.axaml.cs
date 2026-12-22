using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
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
        // Windows vẽ ba nút cửa sổ đè lên góc phải của thanh trên.
        if (OperatingSystem.IsWindows()) TopBar.Margin = new Thickness(8, 0, 146, 0);
        AddHandler(KeyDownEvent, OnShortcut, RoutingStrategies.Tunnel);
        Activated += (_, _) => { Check(); pulse.Start(); };
        // Cửa sổ khuất không hỏi LM Studio và không đọc trạng thái X-Typing.
        Deactivated += (_, _) => pulse.Stop();
        Closed += (_, _) => pulse.Stop();
        pulse.Tick += (_, _) => Check();
    }

    void Check()
    {
        if (model is null) return;
        model.Typing.Refresh();
        if (model.Link != Link.Online && !model.Current.IsBusy) _ = model.RefreshModelsAsync();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (model is not null || DataContext is not MainViewModel next) return;
        model = next;
        model.CopyRequested += text => _ = CopyAsync(text);
        model.FocusComposer += () => Dispatcher.UIThread.Post(Chat.FocusComposer);
        model.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(MainViewModel.IsSettingsOpen) && model.IsSettingsOpen)
                Dispatcher.UIThread.Post(SettingsLayer.FocusFirst);
            if (change.PropertyName == nameof(MainViewModel.IsHelpOpen) && model.IsHelpOpen)
                Dispatcher.UIThread.Post(HelpLayer.FocusFirst);
        };
    }

    async Task CopyAsync(string text)
    {
        try { if (Clipboard is { } clipboard) await clipboard.SetTextAsync(text); }
        // Ứng dụng khác đang giữ clipboard; người dùng bấm lại là được.
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or TimeoutException)
        { if (model is not null) model.Toast = "Chưa sao chép được, clipboard đang bận. Thử lại."; }
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        Chat.FocusComposer();
        if (model is not null) _ = model.RefreshModelsAsync();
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
        bool control = e.KeyModifiers == KeyModifiers.Control;
        switch (e.Key)
        {
            case Key.Escape when model.Current.IsRenaming || Renaming() is not null: return;
            case Key.Escape: e.Handled = model.Escape(); return;
            case Key.F1: model.ToggleHelp(); break;
            case Key.N when control: model.NewChat(); break;
            case Key.B when control: model.ToggleSidebar(); break;
            case Key.M when control: model.IsModelMenuOpen = !model.IsModelMenuOpen; break;
            case Key.R when control: _ = model.RegenerateAsync(); break;
            case Key.OemComma when control: model.ToggleSettings(); break;
            case Key.K when control:
                model.IsSidebarOpen = true;
                Dispatcher.UIThread.Post(() => { SearchBox.Focus(); SearchBox.SelectAll(); });
                break;
            default: return;
        }
        e.Handled = true;
    }

    ChatViewModel? Renaming() => model?.Sidebar.OfType<ChatViewModel>().FirstOrDefault(chat => chat.IsRenaming);

    static ChatViewModel? ChatOf(object? sender) => (sender as StyledElement)?.DataContext as ChatViewModel;

    void OnModelButtonClick(object? sender, RoutedEventArgs e)
    {
        if (model is not null) model.IsModelMenuOpen = !model.IsModelMenuOpen;
    }

    void OnModelMenuOpened(object? sender, EventArgs e) => Dispatcher.UIThread.Post(() =>
    {
        var buttons = ModelList.GetVisualDescendants().OfType<Button>().ToArray();
        foreach (var button in buttons) button.Classes.Set("current", Equals(button.DataContext, model?.Model));
        (buttons.FirstOrDefault(b => b.Classes.Contains("current")) ?? buttons.FirstOrDefault())?.Focus();
    });

    void OnModelClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as StyledElement)?.DataContext is ModelInfo chosen) model?.PickModel(chosen);
    }

    void OnRenameClick(object? sender, RoutedEventArgs e)
    {
        if (ChatOf(sender) is { } chat) model?.Rename(chat);
    }

    void OnDeleteClick(object? sender, RoutedEventArgs e)
    {
        if (ChatOf(sender) is { } chat) model?.Delete(chat);
    }

    void OnRenameBoxChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != IsVisibleProperty || sender is not TextBox { IsVisible: true } box) return;
        box.Text = ChatOf(box)?.Title;
        Dispatcher.UIThread.Post(() => { box.Focus(); box.SelectAll(); });
    }

    void OnRenameKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Escape) || ChatOf(sender) is not { } chat) return;
        model?.FinishRename(chat, e.Key == Key.Enter ? (sender as TextBox)?.Text : null);
        Chat.FocusComposer();
        e.Handled = true;
    }

    void OnRenameLostFocus(object? sender, RoutedEventArgs e)
    {
        if (ChatOf(sender) is { } chat) model?.FinishRename(chat, (sender as TextBox)?.Text);
    }
}
