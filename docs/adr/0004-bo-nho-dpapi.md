# ADR-0004 · Bộ nhớ theo phạm vi và DPAPI

Ngày 20/12/2026 · D-011 · Đang triển khai

## Bối cảnh và quyết định

AI cần tìm lại kết luận đã duyệt mà không áp quy cách riêng sang dự án khác. Tách kho SQLite theo UUID cho `global`, `office` và từng `projects/<mã>`. Từng kho chứa lịch sử và chỉ mục FTS5. Trên Windows, giải mã trong RAM và mã hóa lại toàn bộ nội dung bằng DPAPI CurrentUser trước khi ghi. Không hạ xuống bản rõ khi DPAPI lỗi.

Giữ nguyên cách đọc hồ sơ mỗi lần sẽ thiếu lịch sử duyệt và thu hồi. SQLite bản rõ để lộ cả chỉ mục khi sao chép. DPAPI LocalMachine mở rộng quyền giải mã sang tài khoản khác cùng máy. Chọn CurrentUser theo [CryptProtectData](https://learn.microsoft.com/en-us/windows/win32/api/dpapi/nf-dpapi-cryptprotectdata) và [CryptUnprotectData](https://learn.microsoft.com/en-us/windows/win32/api/dpapi/nf-dpapi-cryptunprotectdata) của Microsoft, đối chiếu ngày 20/12/2026.

## Ranh giới

Hub nghe trên loopback, kiểm tra Host, Origin nếu có, token và quyền theo kho. AI mới chưa có quyền. Quyền read chỉ cho tra cứu, propose cho phép thêm nháp. CLI chủ máy và Hỏi hồ sơ là giao diện quản trị. Tiến trình chạy cùng tài khoản Windows có thể dùng DPAPI và giao diện này. Cần tài khoản hệ điều hành riêng nếu phải cô lập các tiến trình cùng máy.

Mặc định kho ở `%LOCALAPPDATA%\xmcp\memory`. Danh mục ghi rõ tên kho, đường dẫn, quyền và thông tin kiểm tra bản sao. Tệp Office, bản vẽ, hub.db và dữ liệu đang xử lý nằm ngoài lớp mã hóa này. Ngoài Windows, kho mới lưu bản rõ. Không đưa kho lên Git.

## Vận hành và đường lùi

Chạy `python -m xmcp memory backup --help` và `restore --help` trong môi trường X-MCP. Sao lưu lại sau mỗi lần thay đổi. Chỉ phục hồi bản cùng phiên bản đã đăng ký, đúng phạm vi và băm, còn danh mục và tài khoản giải mã. Đây là biện pháp phục hồi tệp kho bị mất hoặc hỏng, không đủ để khôi phục sau mất toàn máy.

Khi cần dừng, thu hồi quyền bằng `grant <kho> <AI> none`, giữ kho và danh mục, dùng lại tài liệu nguồn. Xem xét lại thiết kế khi cần chia sẻ giữa tài khoản hoặc chi phí giải mã toàn kho ảnh hưởng tra cứu.

Kiểm bằng `python -m unittest tests.test_memory tests.test_server tests.test_auth tests.test_e2e_http` trên Windows và thử `/tim` trong AI-Launch.
