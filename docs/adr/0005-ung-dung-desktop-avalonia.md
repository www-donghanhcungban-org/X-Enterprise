# ADR-0005 · Ứng dụng desktop bằng Avalonia, tích hợp lõi X-Typing

Ngày 22/12/2026 · D-024 đến D-027 · Áp dụng cho bản mẫu

## Bối cảnh

Chủ dự án cần ứng dụng giống LM Studio hoặc Claude Code, không dùng Electron hay nền web, gõ được tiếng Việt bằng X-Typing. Hub đang là Python, add-in AutoCAD và X-Typing là C#. Số liệu và nguồn ở [bản nghiên cứu](../research/2026-12-22-ung-dung-desktop.md).

## Quyết định

1. Viết giao diện bằng Avalonia 12 trên .NET 10. Avalonia tự vẽ bằng Skia, cho phép làm giao diện riêng mà không cần WebView. Dùng cùng ngôn ngữ với X-Typing và add-in.
2. Đặt trong `desktop/`, tách khỏi AI-Launch. Hub giữ Python. Hai bên nói chuyện qua HTTP nên không cần viết lại phía nào.
3. Chép nguyên văn các tệp lõi của X-Typing, ghim commit và mã băm. Ứng dụng sửa thẳng nội dung ô nhập, không giả lập phím Backspace như bộ gõ hệ thống.
4. Khi X-Typing của máy đang chạy, bản tích hợp tự nhường để dấu không bị ghép hai lần.

## Phương án đã loại

| Phương án | Lý do |
|---|---|
| WPF, WinUI 3 | Nhẹ hơn hoặc gần Windows hơn, nhưng khó làm giao diện riêng và chỉ chạy trên Windows |
| Rust với egui, Slint, iced, GPUI | Phải viết lại X-Typing hoặc nối qua FFI. Điều khiển Markdown và ô nhập dài còn ít lựa chọn |
| Electron, Tauri, WebView2 | Trái yêu cầu |
| Git submodule cho X-Typing | Clone và CI cần thêm bước, trong khi chỉ dùng phần lõi |

## Hệ quả

- Phần hiển thị Markdown dựa vào MarkView, một dự án nhỏ có một người bảo trì chính. Mọi lời gọi nằm trong `Controls/AnswerView.cs` để có thể thay.
- X-Typing chưa có tệp LICENSE. Chủ dự án sở hữu cả hai repo nên dùng nội bộ được. Cần thêm giấy phép trước khi người khác phân phối lại.
- Từ bản 1.5.0, lõi kèm bảng tần suất âm tiết theo CC BY-SA 4.0 và danh sách từ SCOWL. Phải ghi nguồn khi phân phối.
- Từ bản 1.6.0, chỉ lấy phần soát câu bằng thống kê trong máy. Phần hỏi AI bên ngoài, nhật ký và gửi báo cáo không được đưa vào.
- Ứng dụng chỉ nối tới máy chủ trên chính máy này.

Đường lùi là xóa `desktop/`, hai script `sync_xtyping.py` và `test_desktop.py`, cùng các bước CI tương ứng. AI-Launch không phụ thuộc phần này.

Xem xét lại sau khi thử trên Windows nếu bộ nhớ, thời gian mở hoặc cách gõ không đạt.
