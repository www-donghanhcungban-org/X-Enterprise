using Avalonia.Controls;
using Avalonia.Input;
using XEnterprise.ViewModels;

namespace XEnterprise.Views;

public sealed record KeyHelp(string Action, string Keys);

public sealed partial class HelpView : UserControl
{
    public static IReadOnlyList<KeyHelp> Keys { get; } =
    [
        new("Trang Tệp, Trò chuyện, Studio, X-Launch", "Ctrl+Shift+E, A, G, L"),
        new("Tab mới, đóng tab, mở lại tab vừa đóng", "Ctrl+T, Ctrl+W, Ctrl+Shift+T"),
        new("Tab kế, tab trước, tab thứ 1 đến 9", "Ctrl+Tab, Ctrl+Shift+Tab, Ctrl+1…9"),
        new("Đổi chỗ tab", "Ctrl+Shift+PgUp, PgDn"),
        new("Quay lại, tiến tới, lên một cấp", "Alt+←, Alt+→, Alt+↑"),
        new("Nhập đường dẫn, lọc trong thư mục", "Ctrl+L, Ctrl+F"),
        new("Tìm cả trong thư mục con", "Ctrl+Shift+F"),
        new("Bật hoặc tắt xem trước", "Alt+P"),
        new("Lưới ảnh, danh sách", "Ctrl+Shift+2, Ctrl+Shift+6"),
        new("Hai khung cạnh nhau, sang khung kia", "Ctrl+\\, F6"),
        new("Mở, mở trong tab mới", "Enter, Ctrl+Enter"),
        new("Cắt, sao chép, dán, sao chép đường dẫn", "Ctrl+X, C, V, Ctrl+Shift+C"),
        new("Đổi tên, Thùng rác, thư mục mới", "F2, Delete, Ctrl+Shift+N"),
        new("Làm mới, hiện tệp ẩn", "F5, Ctrl+H"),
        new("Gửi câu hỏi", "Enter"),
        new("Xuống dòng", "Shift+Enter"),
        new("Dừng trả lời, đóng cửa sổ con", "Esc"),
        new("Đọc thành tiếng, dừng tiếng (trong Studio)", "Ctrl+Enter, Esc"),
        new("Thêm dự án, tìm dự án (trong X-Launch)", "Ctrl+N, Ctrl+K"),
        new("Đóng phần đang sửa, huỷ câu hỏi xoá (trong X-Launch)", "Esc"),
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
