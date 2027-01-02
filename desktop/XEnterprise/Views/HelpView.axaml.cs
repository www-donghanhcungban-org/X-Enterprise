using Avalonia.Controls;
using Avalonia.Input;
using XEnterprise.Services;
using XEnterprise.ViewModels;

namespace XEnterprise.Views;

public sealed record KeyHelp(string Action, string Keys);

/// <summary>Phím của một trang. <c>Page</c> là null khi dùng được ở mọi trang.</summary>
public sealed record KeyGroup(string Title, AppPage? Page, KeyHelp[] Keys);

public sealed partial class HelpView : UserControl
{
    static readonly KeyGroup[] Groups =
    [
        new("Mọi trang", null,
        [
            new("Trang Tệp, Trò chuyện, Studio, X-Launch", "Ctrl+Shift+E, A, G, L"),
            new("Hoàn tác, khi thông báo có nút Hoàn tác", "Ctrl+Z"),
            new("Từ ô tìm sang kết quả đầu", "Enter hoặc ↓"),
            new("Đi giữa các kết quả tìm", "↑, ↓"),
            new("Đóng lớp đang mở", "Esc"),
            new("Bật hoặc tắt gõ tiếng Việt", "Ctrl+Space"),
            new("Đổi từ vừa gõ về phím gốc và ngược lại", "F9"),
            new("Ẩn hoặc hiện thanh bên", "Ctrl+B"),
            new("Cài đặt", "Ctrl+,"),
            new("Danh sách này", "F1"),
        ]),
        new("Tệp", AppPage.Files,
        [
            new("Tab mới, đóng tab, mở lại tab vừa đóng", "Ctrl+T, Ctrl+W, Ctrl+Shift+T"),
            new("Tab kế, tab trước, tab thứ 1 đến 9", "Ctrl+Tab, Ctrl+Shift+Tab, Ctrl+1…9"),
            new("Đổi chỗ tab", "Ctrl+Shift+PgUp, PgDn"),
            new("Quay lại, tiến tới, lên một cấp", "Alt+←, Alt+→, Alt+↑"),
            new("Nhập đường dẫn, lọc trong thư mục", "Ctrl+L, Ctrl+F"),
            new("Tìm cả trong thư mục con", "Ctrl+Shift+F"),
            new("Bật hoặc tắt xem trước", "Alt+P"),
            new("Lưới ảnh, danh sách", "Ctrl+Shift+2, Ctrl+Shift+6"),
            new("Hai khung cạnh nhau, sang khung kia", "Ctrl+\\, F6"),
            new("Mở các mục đang chọn, mở thư mục trong tab mới", "Enter, Ctrl+Enter"),
            new("Ghim hoặc bỏ ghim thư mục vào thanh bên", "Ctrl+D"),
            new("Cắt, sao chép, dán, sao chép đường dẫn", "Ctrl+X, C, V, Ctrl+Shift+C"),
            new("Đổi tên, Thùng rác, thư mục mới", "F2, Delete, Ctrl+Shift+N"),
            new("Làm mới, hiện tệp ẩn", "F5, Ctrl+H"),
        ]),
        new("Trò chuyện", AppPage.Chat,
        [
            new("Gửi câu hỏi, xuống dòng", "Enter, Shift+Enter"),
            new("Xem lệnh (khi ô soạn trống)", "/"),
            new("Sửa câu hỏi cuối (khi ô soạn trống)", "↑"),
            new("Tạo lại câu trả lời cuối", "Ctrl+R"),
            new("Dừng trả lời", "Esc"),
            new("Hội thoại mới, tìm hội thoại", "Ctrl+N, Ctrl+K"),
            new("Chọn model", "Ctrl+M"),
        ]),
        new("Studio", AppPage.Studio,
        [
            new("Đọc thành tiếng, dừng tiếng", "Ctrl+Enter, Esc"),
        ]),
        new("X-Launch", AppPage.Launch,
        [
            new("Mở dự án hoặc máy chủ đang chọn", "Enter"),
            new("Thêm dự án, tìm dự án", "Ctrl+N, Ctrl+K"),
            new("Đóng phần đang sửa, huỷ câu hỏi xoá", "Esc"),
            new("Trợ lý hồ sơ: gửi câu hỏi, dừng tra", "Enter, Esc"),
        ]),
    ];

    public HelpView() => InitializeComponent();

    /// <summary>Phím của trang đang đứng nằm trên cùng, các nhóm khác giữ nguyên thứ tự.</summary>
    public void FocusFirst()
    {
        var page = (DataContext as MainViewModel)?.Page;
        Rows.ItemsSource = Groups.OrderBy(group => group.Page == page ? 0 : 1).SelectMany(group => group.Keys.Prepend<object>(new GroupHeader(group.Title))).ToArray();
        Scroller.Offset = default;
        Scroller.Focus();
    }

    void OnScrollKey(object? sender, KeyEventArgs e) => ScrollByKey(Scroller, e);

    /// <summary>ScrollViewer chỉ tự xử lý PageUp và PageDown.</summary>
    internal static void ScrollByKey(ScrollViewer view, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down: view.LineDown(); break;
            case Key.Up: view.LineUp(); break;
            case Key.Home: view.ScrollToHome(); break;
            case Key.End: view.ScrollToEnd(); break;
            default: return;
        }
        e.Handled = true;
    }

    void OnScrim(object? sender, PointerPressedEventArgs e) => (DataContext as MainViewModel)?.Escape();
}
