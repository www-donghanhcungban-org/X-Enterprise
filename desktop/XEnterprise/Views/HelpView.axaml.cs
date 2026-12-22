using Avalonia.Controls;
using Avalonia.Input;
using XEnterprise.ViewModels;

namespace XEnterprise.Views;

public sealed record KeyHelp(string Action, string Keys);

public sealed partial class HelpView : UserControl
{
    public static IReadOnlyList<KeyHelp> Keys { get; } =
    [
        new("Gửi câu hỏi", "Enter"),
        new("Xuống dòng", "Shift+Enter"),
        new("Dừng trả lời, đóng cửa sổ con", "Esc"),
        new("Bật hoặc tắt gõ tiếng Việt", "Ctrl+Space"),
        new("Đổi từ vừa gõ về phím gốc và ngược lại", "F9"),
        new("Sửa câu hỏi cuối (khi ô soạn trống)", "↑"),
        new("Tạo lại câu trả lời cuối", "Ctrl+R"),
        new("Hội thoại mới", "Ctrl+N"),
        new("Tìm hội thoại", "Ctrl+K"),
        new("Chọn model", "Ctrl+M"),
        new("Ẩn hoặc hiện thanh bên", "Ctrl+B"),
        new("Cài đặt", "Ctrl+,"),
        new("Danh sách này", "F1"),
    ];

    public HelpView() => InitializeComponent();
    public void FocusFirst() => Close.Focus();
    void OnScrim(object? sender, PointerPressedEventArgs e) => (DataContext as MainViewModel)?.Escape();
}
