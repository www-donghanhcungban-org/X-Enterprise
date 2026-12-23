using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace XEnterprise.Typing;

/// <summary>Phím chung của các ô tìm ở thanh bên: Enter hoặc ↓ sang kết quả đầu, Enter lần nữa là mở.</summary>
static class SearchKeys
{
    public static void ToResults(KeyEventArgs e, TextBox box, ItemsControl results)
    {
        if (e.Key is not (Key.Enter or Key.Down)) return;
        e.Handled = true;
        // Từ đang gõ dở có thể đổi khi kết thúc và lọc lại danh sách, nên chờ các dòng mới dựng xong.
        TelexInput.Settle(box);
        Dispatcher.UIThread.Post(() => results.GetVisualDescendants().OfType<Button>().FirstOrDefault(button => button.Classes.Contains("row"))
            ?.Focus(NavigationMethod.Directional), DispatcherPriority.Loaded);
    }
}
