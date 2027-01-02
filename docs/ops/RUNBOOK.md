# Vận hành X-MCP trên máy làm việc

Chủ máy quản lý dịch vụ và quyền CAD. [Báo lỗi](https://github.com/www-donghanhcungban-org/X-Enterprise/issues) kèm phiên bản và cách tái hiện bằng dữ liệu giả. [Báo riêng lỗi bảo mật](../../SECURITY.md). Không gửi log thô, bản vẽ hay bản sao kho.

## Trước khi nâng cấp

Sau 0.6.0, mỗi bản ổn định còn hỗ trợ máy cũ cần `X-Enterprise-Setup-<phiên bản>.exe`, bản sao `XMCP-Setup-<phiên bản>.exe` và `X-Enterprise-Bridge-<phiên bản>.zip`. Đối chiếu từng tệp với SHA-256 đã duyệt. Hai EXE phải cùng số byte và cùng SHA-256. Chỉ chạy một bản. Giữ nguyên AppId, thư mục dữ liệu và lệnh `xmcp`. Máy 0.5.0 nâng cấp thủ công.

1. Ghi `xmcp --version`. Đóng AutoCAD, X-Enterprise, các mô-đun chạy riêng, client AI và stdio. Nếu tác vụ đang chạy, dùng `schtasks /End /TN XMCP-Hub`. Lưu ý tác vụ có thể tự bật lại sau 5 phút. Kiểm kho đã ngừng ghi.
2. Sao lưu toàn bộ thư mục dữ liệu, gồm `hub.db`, nhật ký SQLite, danh mục và kho con. Giữ riêng hồ sơ ngoài kho và cấu hình client. Chỉ tài khoản hiện tại được đọc bản sao. Thử đọc trên cùng máy và tài khoản Windows.
3. Nâng từ 0.5.0 hoặc 0.6.0 thì làm thêm bước này bằng **bản cũ, trước khi cài bản mới**, cho `office` và từng `projects/<mã>`: `xmcp memory history <phạm vi>` rồi lưu kết quả JSON, sau đó `xmcp memory backup <phạm vi> <thư mục>`. Bản mới chỉ sao lưu và phục hồi `global`, còn phạm vi có từ trước x-workspaces thì từ chối mở. Kết quả `history` là chữ không mã hóa nên chỉ tài khoản hiện tại được đọc. Bản sao chỉ phục hồi được bằng bản cũ, trên đúng kho, máy và tài khoản Windows đã tạo ra nó, khi kho chưa ghi thêm.
4. So `Get-FileHash .\XMCP-Setup-0.7.0.exe -Algorithm SHA256` với SHA-256 công bố cho đúng tệp trên trang phát hành đã duyệt. Dừng nếu thiếu mã đối chiếu hoặc mã không khớp. Cài đè bằng tài khoản thường, lỗi giữa chừng thì chạy lại cùng bộ cài. Tránh dùng trình gỡ 0.4.0 trên thư mục dữ liệu. Cài thử ở thư mục mới với `/SKIPSYSTEM=1` để bỏ qua dịch vụ và add-in.
5. Khởi động hub mới. Kiểm `xmcp doctor --json`, `xmcp repo list` và quyền client chỉ đọc. So `drawing_info` với bản vẽ đang mở trước khi cho ghi. Bản nhúng dùng `.\python\python.exe -m xmcp` từ thư mục cài thay `xmcp`.

## Chọn kho và chuyển hồ sơ cũ

Từ 0.7.0, trang Tệp, trợ lý tra hồ sơ và các phạm vi dự án chỉ đọc trong kho `x-workspaces`. Chưa chọn kho thì `python -m launcher.knowledge` báo không truy cập được kho.

1. Sao lưu thư mục hồ sơ cũ (`projects/`, `workspaces/projects/`, `workspaces/office/`).
2. Tạo thư mục `x-workspaces` ngoài clone Git rồi chép vào `x-workspaces\projects\<mã>` và `x-workspaces\office`. Đối chiếu từng mã, không ghi đè mã trùng.
3. Mở X-Enterprise, chọn thư mục đó ở **Cài đặt → Mở x-workspaces**. Thư mục đã có `projects` hoặc `office` được dùng nguyên trạng.
4. Kiểm lại bằng `python -m launcher.knowledge <mã> --search` với một câu hỏi đã biết đáp án. Giữ bản sao lưu tới khi đối chiếu xong.

Kho nằm trong một clone Git thì hub từ chối công cụ đọc repo của clone đó ([ADR-0013](../adr/0013-x-workspaces.md)). Khi đó thêm dòng `/x-workspaces/` vào `.git/info/exclude` của clone (`scripts/setup_windows.py` tự thêm). `.gitignore` đổi theo commit đang checkout, nên về commit cũ mà thiếu dòng này thì `git add -A` đưa hồ sơ vào git và `git clean -fd` xóa mất.

Khi nâng cấp máy đã dùng bản trước:

- Gỡ biến `XMCP_CAD_BRIDGE=dhcb` nếu có, vì hub từ chối khởi động với giá trị này.
- Sau khi `git pull` trong clone, chuyển tay phần còn lại trong `workspaces/` sang `x-workspaces/`, không ghi đè.
- Sao lưu `settings.json` trong thư mục dữ liệu của ứng dụng. Ghim và tab trỏ ra ngoài kho của bản 0.6.0 không còn được dùng. Ứng dụng giữ bản cũ ở `settings.truoc-x-workspaces.json` cạnh `settings.json` để tra lại.
- Kho đang tên `X-Data` thì giữ nguyên tên. Đổi tên rồi **Kết nối lại** làm các phạm vi nhớ bị khóa, hiện chưa có lệnh chuyển.

Kho ưu tiên `XMCP_HOME`, mặc định Windows ở `%LOCALAPPDATA%\xmcp`, Linux ở `$XDG_DATA_HOME/xmcp` hoặc `~/.local/share/xmcp`. Khi đổi lược đồ, chỉ `xmcp serve` nâng kho sau khi lưu `hub.db.v<số>.bak` bên cạnh. Lệnh khác yêu cầu khởi động hub mới.

## Chẩn đoán

| Dấu hiệu | Cách xử lý |
|---|---|
| `doctor --json` | Xem bản hub của tác vụ Windows. `schema=1`, mã 0 đạt, 1 lỗi chẩn đoán, 2 thường do đối số hoặc lệnh không chạy. Lọc dữ liệu riêng trong stderr. |
| Hub im lặng | Kiểm `schtasks /Query /TN XMCP-Hub` và loopback 8930. Nếu bridge `unreachable`, kiểm ứng dụng và add-in. |
| Lỗi xác thực | Kiểm quyền đọc `%APPDATA%\XMCP\autocad-bridge-token.txt`. Không in nội dung. Đổi token client lộ theo [hướng dẫn](../../SECURITY.md), cập nhật qua kênh riêng. |
| Ghi CAD quá hạn | Lệnh có thể đã chạy. Đọc lại bản vẽ bằng `cad_query`, không gửi lại khi chưa biết kết quả. |
| Phạm vi đăng ký từ trước khi có kho x-workspaces hoặc trước khi đổi kho | Chưa có lệnh chuyển. Giữ nguyên kho, không xóa danh mục. Đọc nội dung từ kết quả `history` đã lưu ở bước 3 của phần nâng cấp, hoặc chạy bản cũ trên bản sao thư mục dữ liệu lấy trước khi nâng cấp. |
| Sai thế hệ kho hoặc lỗi giải mã | Ngừng ghi, giữ nguyên tệp để chủ máy đối chiếu. |

## Quay lui

Nếu chỉ cần lùi kho sau một lần nâng lược đồ:

1. Chạy `schtasks /Change /TN XMCP-Hub /DISABLE` rồi `schtasks /End /TN XMCP-Hub`. Chỉ `/End` thì tác vụ tự bật lại trong 5 phút và nâng kho lần nữa. Đóng các phiên stdio.
2. Chuyển `hub.db`, `hub.db-wal`, `hub.db-shm` sang thư mục riêng và giữ lại. Kiểm không còn tệp nào trong ba tệp đó ở chỗ cũ.
3. Chép (không đổi tên) `hub.db.v<số>.bak` thành `hub.db`. Có nhiều bản `-2`, `-3` thì chọn theo ngày giờ và cỡ tệp.
4. Trỏ tác vụ về bản cũ, chạy lại `schtasks /Change /TN XMCP-Hub /ENABLE` và khởi động tác vụ.
5. Bản sao giữ nguyên token và quyền ở thời điểm trước khi nâng. Đổi lại mọi token đã thay sau đó bằng `xmcp token rotate <tên>` và rà `cad_write` trong `xmcp token list`. Tin nhắn và bàn giao phát sinh sau lần nâng không có trong bản sao.

**Lùi cả ứng dụng và kho** cũng cần dừng như bước 1 và giữ riêng trạng thái sau nâng. Cài bản cũ đã xác minh vào thư mục riêng, dùng bản sao đồng bộ trước nâng. Không trộn thế hệ hay mở kho mới bằng mã cũ. Rà quyền đã thu hồi, thay thông tin xác thực trước khi nối client và lặp kiểm tra chỉ đọc. Chủ máy đối chiếu phát sinh, không tự phát lại thao tác CAD.
