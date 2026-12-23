using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using XEnterprise.Typing;
using XEnterprise.ViewModels;

namespace XEnterprise.Views;

/// <summary>Danh sách hội thoại ở thanh bên.</summary>
public sealed partial class ChatList : UserControl
{
    public ChatList() => InitializeComponent();

    /// <summary>Đã xong ở đây, tiêu điểm chuyển sang trang bên cạnh.</summary>
    public event EventHandler? Picked;

    MainViewModel? Model => DataContext as MainViewModel;
    static ChatViewModel? ChatOf(object? sender) => (sender as StyledElement)?.DataContext as ChatViewModel;

    public void FocusSearch() => Dispatcher.UIThread.Post(() => { SearchBox.Focus(); SearchBox.SelectAll(); });

    void OnSearchKey(object? sender, KeyEventArgs e) => SearchKeys.ToResults(e, SearchBox, Rows);

    void OnRenameClick(object? sender, RoutedEventArgs e)
    {
        if (ChatOf(sender) is { } chat) Model?.Rename(chat);
    }

    void OnDeleteClick(object? sender, RoutedEventArgs e)
    {
        if (ChatOf(sender) is { } chat) Model?.Delete(chat);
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
        Model?.FinishRename(chat, e.Key == Key.Enter ? (sender as TextBox)?.Text : null);
        Picked?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }

    void OnRenameLostFocus(object? sender, RoutedEventArgs e)
    {
        if (ChatOf(sender) is { } chat) Model?.FinishRename(chat, (sender as TextBox)?.Text);
    }
}
