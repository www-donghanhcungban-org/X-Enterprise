using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace XEnterprise.Typing;

/// <summary>
/// Phím chung của các ô tìm ở thanh bên: Enter hoặc ↓ sang kết quả đầu, ↑ ↓ đi giữa các kết quả, Enter là mở.
/// ↑ ở kết quả đầu thì quay lại ô tìm.
/// </summary>
static class SearchKeys
{
    public static void Link(TextBox box, ItemsControl results)
    {
        Button[] Rows() => [.. results.GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible && button.Classes.Contains("row"))];

        box.KeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Down)) return;
            e.Handled = true;
            // Từ gõ dở vừa được bộ gõ kết thúc và có thể đã lọc lại danh sách, nên chờ các dòng mới dựng xong.
            Dispatcher.UIThread.Post(() => Rows().FirstOrDefault()?.Focus(NavigationMethod.Directional), DispatcherPriority.Loaded);
        };
        results.KeyDown += (_, e) =>
        {
            // Ô đổi tên nằm trong dòng giữ phím mũi tên của nó. Các nút nhỏ thì tính theo dòng chứa chúng.
            if (e.Key is not (Key.Up or Key.Down) || e.KeyModifiers != KeyModifiers.None || e.Source is not Button { DataContext: { } item }) return;
            e.Handled = true;
            var rows = Rows();
            int to = Array.FindIndex(rows, row => row.DataContext == item) + (e.Key == Key.Down ? 1 : -1);
            if (to < 0) box.Focus();
            else if (to < rows.Length) rows[to].Focus(NavigationMethod.Directional);
        };
    }
}
