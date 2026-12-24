# Vận hành X-MCP trên máy làm việc

Chủ máy quản lý dịch vụ và quyền CAD. Khi cần hỗ trợ, mở issue tại [X-MCP](https://github.com/www-donghanhcungban-org/X-MCP/issues) kèm phiên bản và bước tái hiện bằng dữ liệu giả. Lỗi bảo mật báo riêng theo [SECURITY.md](../../SECURITY.md). Không gửi nhật ký thô, bản vẽ hay bản sao kho.

## Trước khi nâng cấp

1. Ghi lại phiên bản bằng `xmcp --version`. Đóng AutoCAD và X-Launch. Dừng tác vụ Windows bằng `schtasks /End /TN XMCP-Hub` nếu đang chạy và dừng các phiên stdio. Kiểm tra không có tiến trình nào còn ghi vào kho.
2. Sao lưu trọn thư mục dữ liệu sang vị trí riêng chỉ tài khoản hiện tại đọc được. Mặc định là `%LOCALAPPDATA%\xmcp` trên Windows hoặc `$XDG_DATA_HOME/xmcp` trên Linux (nếu chưa đặt, dùng `~/.local/share/xmcp`). `XMCP_HOME` được ưu tiên. Giữ cùng nhau hub.db, các tệp nhật ký SQLite, danh mục và mọi kho con. Giữ riêng hồ sơ ngoài kho và cấu hình từng client. Xác nhận có thể đọc bản sao trên cùng máy và tài khoản Windows trước khi tiếp tục. Khi lược đồ kho đổi, `xmcp serve` tự giữ thêm bản sao `hub.db.v<số>.bak` cạnh kho rồi mới nâng. Các lệnh khác không nâng kho; chúng báo cần khởi động lại hub bằng bản mới. `xmcp doctor` cho biết tác vụ Windows đang chạy hub từ bản nào.
3. Đối chiếu `Get-FileHash .\XMCP-Setup-0.5.0.exe -Algorithm SHA256` với mã băm từ bản phát hành đã duyệt. Cài đè bằng tài khoản thường. Đóng các công cụ AI đang nối X-MCP trước. Cài đè hỏng giữa chừng thì chạy lại chính bộ cài đó. Tránh chạy trình gỡ 0.4.0 trên thư mục chứa dữ liệu. Cài thử trong thư mục mới dùng `/SKIPSYSTEM=1`, không đăng ký dịch vụ hoặc add-in.
4. Chạy `xmcp doctor --json`, `xmcp repo list` và kiểm tra lại quyền bằng client chỉ đọc. Trên bản cài nhúng, thay `xmcp` bằng `.\python\python.exe -m xmcp` từ thư mục cài. Trong AutoCAD, đọc `drawing_info` và so với bản vẽ đang mở trước khi cho phép ghi.

## Chẩn đoán

- `doctor --json` có trường `schema` bằng 1. Mã thoát 0 nghĩa là không có kiểm tra lỗi, 1 là có lỗi chẩn đoán. Mã 2 thường báo sai đối số hoặc không thực hiện được lệnh. Kiểm tra stderr đã loại thông tin riêng tư.
- Nếu hub không trả lời, kiểm tra `schtasks /Query /TN XMCP-Hub` và cổng loopback 8930. Nếu bridge báo `unreachable`, kiểm tra ứng dụng và add-in. Với lỗi xác thực, kiểm tra quyền đọc tệp và đúng loại bridge. Token của bridge riêng ở `%APPDATA%\XMCP\autocad-bridge-token.txt`, của Dhcb-Tools ở `%APPDATA%\DHCB\bridge-token.txt`. Không in nội dung. Token client được cấp riêng, thu hồi token lộ bằng `xmcp token rotate <tên>` rồi cập nhật client trên kênh riêng.
- Khi ghi CAD bị timeout, giữ nguyên mã job và tra `cad_job`. Không gửi lại thao tác khi chưa biết kết quả. Nếu kiểm tra kho báo sai thế hệ hoặc lỗi giải mã, ngừng ghi và giữ nguyên tệp để chủ máy đối chiếu.

## Quay lui

Nếu chỉ cần lùi kho sau một lần nâng lược đồ:

1. Chạy `schtasks /Change /TN XMCP-Hub /DISABLE` rồi `schtasks /End /TN XMCP-Hub`. Chỉ `/End` thì tác vụ tự bật lại trong 5 phút và nâng kho lần nữa. Đóng các phiên stdio.
2. Chuyển `hub.db`, `hub.db-wal`, `hub.db-shm` sang thư mục riêng và giữ lại. Kiểm không còn tệp nào trong ba tệp đó ở chỗ cũ.
3. Chép (không đổi tên) `hub.db.v<số>.bak` thành `hub.db`. Có nhiều bản `-2`, `-3` thì chọn theo ngày giờ và cỡ tệp.
4. Trỏ tác vụ về bản cũ, chạy lại `schtasks /Change /TN XMCP-Hub /ENABLE` và khởi động tác vụ.
5. Bản sao giữ nguyên token và quyền ở thời điểm trước khi nâng. Đổi lại mọi token đã thay sau đó bằng `xmcp token rotate <tên>` và rà `cad_write` trong `xmcp token list`. Tin nhắn và bàn giao phát sinh sau lần nâng không có trong bản sao.

Dừng các tiến trình như trên. Bảo toàn một bản riêng của trạng thái sau nâng cấp. Dùng bộ cài đã xác minh của phiên bản cũ trong thư mục riêng và bản sao dữ liệu đồng bộ từ trước khi nâng cấp. Không trộn hai thế hệ hoặc mở dữ liệu mới bằng mã cũ. Rà quyền đã thu hồi và thay thông tin xác thực trước khi nối lại client. Chạy lại các kiểm tra chỉ đọc ở bước 4. Chủ máy đối chiếu thay đổi phát sinh sau thời điểm sao lưu, không tự phát lại thao tác CAD.
