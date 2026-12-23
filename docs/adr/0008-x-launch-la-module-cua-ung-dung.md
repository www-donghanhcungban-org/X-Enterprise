# ADR-0008 · X-Launch là một module của ứng dụng desktop

Ngày 23/12/2026 · D-033 · Áp dụng cho `desktop/` và `launcher/`

## Bối cảnh

X-Launch là ứng dụng riêng, viết bằng .NET Framework với giao diện web trong Edge. Ứng dụng desktop Avalonia có sẵn trang Tệp, Trò chuyện và Studio. Chủ dự án muốn X-Launch là một module của X-Enterprise và hiện thành một tab, thay vì hai cửa sổ làm việc gần giống nhau.

## Quyết định

1. **Một thư mục mã riêng** ở `desktop/XEnterprise/Launch/`, gồm cấu hình, cách mở và giao diện. Phần còn lại của ứng dụng chỉ biết trang này qua `LaunchViewModel`.
2. **Dùng chung `%APPDATA%\AI-Launch\config.json`** với bản riêng. Trang mới chỉ ghi trường người dùng vừa đổi và giữ nguyên phần còn lại. Hai bản cùng sửa một trường thì trang mới dừng lại và báo.
3. **Không ghi khi bản riêng đang mở.** Bản đó giữ cấu hình trong bộ nhớ và ghi đè cả tệp. Trang mới nhận ra nó qua đúng tên khoá (mutex) nó đang giữ. Lúc ấy vẫn mở được dự án, chỉ không lưu thay đổi.
4. **Đường dẫn lưu theo kiểu Linux.** `C:\Du an` được lưu thành `/mnt/c/Du an`, vì bản riêng từ chối cả tệp cấu hình nếu gặp đường dẫn Windows. Trên màn hình vẫn hiện kiểu Windows.
5. **Thư mục dự án mở trong trang Tệp**, không mở File Explorer.
6. **Chuyển dần từng phần.** Đã chuyển: danh sách dự án, bốn cách mở, thêm, sửa, bỏ dự án, tải kho mã từ Git, kiểm tra lệnh, lối tắt, tuỳ chọn terminal, máy chủ, Qwen trong terminal, trợ lý hồ sơ, nhập và xuất danh sách, sao chép lệnh, thư mục mặc định cho kho mã mới. Bộ cài đã mang bản Avalonia. Bản riêng đã gỡ khỏi kho và bộ cài (D-036), chỉ còn một tệp nhỏ `launcher/Forward.cs` chuyển lối tắt cũ sang ứng dụng.

Khác bản riêng: nhập danh sách thì thêm và cập nhật chứ không thay cả danh sách, và hoàn tác được. Không chuyển: 12 giao diện màu, trò chuyện bằng Qwen 4B, vì ứng dụng mới đã có chủ đề và trang Trò chuyện riêng.

Cập nhật 24/12/2026 (D-037): đã chuyển thêm hai phần.

- **Máy chủ có trang riêng**, kèm nút mở SSH cùng Qwen, vốn nằm trong danh sách không chuyển. Chỉ dùng Qwen 9B. Ba máy chủ ở `C:\VPS` thiếu tệp thì vẫn hiện và nói rõ thiếu gì.
- **Trợ lý hồ sơ là một trang**, không mở terminal nữa. Mã ở `desktop/XEnterprise/Records/`, gọi `launcher.records` qua JSON. Luật tra cứu và kiểm quyền vẫn ở Python, không viết lại bằng C#. Câu hỏi và câu trả lời không ghi ra đĩa.

## Phương án đã loại

| Phương án | Lý do |
|---|---|
| Nhúng giao diện web cũ vào một tab | Phải thêm WebView và giữ máy chủ cục bộ, hai kiểu giao diện trong một cửa sổ |
| Nút mở bản X-Launch riêng | Vẫn là hai ứng dụng |
| Tệp cấu hình mới, chuyển dữ liệu một lần | Hai danh sách dự án lệch nhau trong lúc chuyển dần |
| Project .NET riêng cho module | Thêm một tệp dự án và một lớp giao tiếp mà chưa ai khác dùng |

## Hệ quả

- Luật kiểm cấu hình nằm ở `ProjectBook.cs`. Bài kiểm vẫn ghi cứng các giới hạn và tên khoá của bản riêng, vì máy chưa cài bộ mới còn dùng chung tệp với nó.
- Đường lùi là lấy lại `launcher/backend` và `launcher/ui` từ commit `fd0af0c`, rồi xoá thư mục `Launch/` cùng phần nối trong `MainWindow`, `MainViewModel`. Danh sách dự án không đổi định dạng nên không cần chuyển ngược. Trước khi lùi, chuyển sang trang khác rồi mới đóng ứng dụng: bản cũ gặp tên trang lạ thì đưa mọi cài đặt về mặc định.
