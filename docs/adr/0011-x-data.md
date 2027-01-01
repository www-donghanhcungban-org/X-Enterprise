---
status: accepted
implementation-status: not-started
date: 2027-01-01
---

# ADR-0011 · Chủ máy chọn nơi lưu, ứng dụng chỉ duyệt bên trong X-Data

D-072 · [Kế hoạch 90 ngày](../plans/2027-01-01-x-data.md) · [Việc triển khai](../autopilot/PLAN-x-data.md)

## Bối cảnh

Chủ dự án yêu cầu được chọn nơi lưu X-Data và chỉ duyệt các mục con của nó. Ở `aaad884`, [Tệp](../../desktop/XEnterprise/Services/Files.cs) liệt kê ổ đĩa và mở tệp qua Windows. [Hồ sơ](../../desktop/XEnterprise/Records/RecordsView.axaml.cs) gợi ý thư mục bắt đầu cho hộp chọn tệp. [RecordsViewModel](../../desktop/XEnterprise/Records/RecordsViewModel.cs) và [launcher](../../launcher/knowledge.py) còn ghép đường dẫn từ repo. [Bộ nhớ của hub](../../src/xmcp/memory.py) lưu thư mục theo phạm vi trong SQLite. Đổi một màn hình sẽ để lại các đường truy cập khác.

## Phương án và quyết định

| Phương án | Lợi ích | Hạn chế |
|---|---|---|
| Giữ nguyên, gợi ý X-Data | Ít thay đổi | Vẫn duyệt toàn máy |
| Ẩn ổ đĩa và nút Lên | Ít công sửa giao diện | Tìm kiếm, lệnh gọi trực tiếp, lịch sử và hộp lưu vẫn có thể vượt gốc |
| Một gốc đã xác minh, kiểm quyền tại mỗi nơi truy cập tệp | Chọn được vị trí, chặn ngoài gốc, thu hồi được phiên cũ | Phải sửa nhiều nơi, thử trên Windows và chuyển ánh xạ cũ |

Chọn phương án ba. Mỗi hồ sơ người dùng Windows có một X-Data hoạt động tại một thời điểm. Chỉ chủ cấu hình cục bộ được chọn hay chuyển gốc. Trong ứng dụng, X-Data là điểm bắt đầu ảo chỉ liệt kê những thư mục con được phép. Quyền thực tế là giao của phạm vi gốc, quyền dự án, vai trò và thao tác. Có tên tệp hoặc biết đường dẫn không cấp thêm quyền.

## Trách nhiệm và hợp đồng

- **Thiết lập cục bộ** ghi cấu hình có phiên bản, mã kho, định danh ổ và thư mục, đường dẫn vật lý cùng số thế hệ vào vùng cấu hình riêng có quyền Windows phù hợp. Tách khỏi nội dung khách hàng và gói cài. Chỉ một tiến trình được đổi cấu hình. Dữ liệu trong kho, biến do khách gửi và tham số khởi động không được thay gốc.
- **Desktop** chuyển yêu cầu từ giao diện thành mã kho, thế hệ, mã phạm vi, thao tác và danh sách thành phần tên tương đối. Phiên và danh tính lấy từ ngữ cảnh xác thực. Tệp đích mới có thư mục cha và một tên lá. Không cung cấp API duyệt ổ hoặc đổi gốc qua MCP. Mọi thao tác X-Data đều đi qua dịch vụ tệp nội bộ, kể cả khi mở riêng từng mô-đun.
- **Hub, CLI tra hồ sơ, Office và add-in** tự kiểm ở nơi thực hiện I/O, dùng chung bộ ca đúng/sai với desktop. Hub trên máy khác chỉ dùng cấu hình của máy phục vụ. Trong đợt đầu khóa truy cập kho từ xa. Các lệnh quản lý mã nguồn của X-Launch và công cụ quản trị không được dùng làm đường mở hồ sơ hoặc trả danh sách ngoài gốc.
- **Từ chối an toàn** nếu sai phiên, sai quyền, mất gốc hay không xác minh được. Hủy truy vấn cũ và kiểm lại trước khi trả tên, ảnh, nội dung, trích dẫn hoặc công bố tệp. Trả cùng lỗi cho mục không tồn tại và mục không có quyền. Chỉ ghi mã lý do và mã lượt, không lộ đường dẫn thật. Các chức năng chưa kiểm được phải giữ khóa.

## Quy tắc thao tác trên Windows

1. Đợt đầu dùng ổ cục bộ NTFS. Xác minh từ gốc ổ tới kho, kể cả lúc khởi động lại. Không chấp nhận thư mục qua liên kết, ổ mạng, thiết bị ảo ánh xạ đường dẫn hoặc điểm gắn thay đổi. Kiểm định danh trước khi dùng lại gốc cùng tên.
2. Chỉ nhận từng tên con hợp lệ. Chặn đường tuyệt đối, tương đối theo ổ, UNC, thiết bị, dấu phân cách trong tên, thành phần rỗng, `.`, `..`, luồng tên phụ, tên thiết bị dành riêng, khoảng trắng hoặc dấu chấm cuối. Từ chối biểu diễn mơ hồ sau giải mã. So theo ranh giới từng thành phần và định danh thực, không so tiền tố chuỗi.
3. Kiểm từng cấp trước khi đi tiếp, từ chối reparse point, liên kết tượng trưng, junction, tệp có nhiều hard link và lối tắt có thể chuyển hướng. Giữ handle thư mục đã xác minh suốt thao tác, ngăn tráo cha và kiểm đích thực. Đọc trên chính handle hợp lệ. Với tạo mới, chỉ tạo tên lá độc quyền dưới cha đã khóa. Với đổi tên, chép, chuyển, thay thế hoặc xóa, kiểm cả hai phía và mọi phần tử trong cây trước khi sửa. Không đưa lại đường dẫn thô cho shell sau khi kiểm.
4. Nếu API chỉ nhận đường dẫn và không bảo đảm giữ đúng đích, vô hiệu hóa thao tác cho đến khi có cách cô lập đã thử được. Áp dụng cả xem trước, liên kết trong tài liệu, tệp tham chiếu và chương trình ngoài. Không dựa vào việc mở xong rồi mới phát hiện ghi sai.

Ngày 01/01/2027 đã đối chiếu tài liệu Windows về [dạng đường dẫn](https://learn.microsoft.com/en-us/dotnet/standard/io/file-path-formats), [hard link và junction](https://learn.microsoft.com/en-us/windows/win32/fileio/hard-links-and-junctions), [reparse point](https://learn.microsoft.com/en-us/windows/win32/fileio/reparse-points-and-file-operations) và [đường dẫn cuối từ handle](https://learn.microsoft.com/en-us/windows/win32/api/fileapi/nf-fileapi-getfinalpathnamebyhandlew). Các giới hạn trên là lựa chọn thiết kế của dự án.

## Hệ quả, xác nhận và đường lùi

Giữ trải nghiệm nhiều tab của [ADR-0006](0006-explorer-trinh-duyet-tep.md). Các thao tác dựa vào shell của ADR đó cần được thay hoặc khóa trong X-Data. Phạm vi cam kết là các đường truy cập hồ sơ do X-Enterprise cung cấp. Không tuyên bố chặn người dùng dùng Windows Explorer, AutoCAD hay tiến trình khác độc lập với ứng dụng.

Chưa có hàng rào đầy đủ. T-137 đến T-149 phải chứng minh không đọc, ghi hay lộ tên ngoài phạm vi, kể cả khi tráo đích, rút ổ, đổi quyền, khởi động lại hoặc nâng cấp. T-150 đến T-154 kiểm lại trong nghiệp vụ và bàn giao. Chỉ dùng kho mẫu. Khi có lỗi khóa chức năng, giữ dữ liệu, khôi phục gốc và quyền đã xác minh với thế hệ mới. Không bật lại trình duyệt toàn máy để xử lý lỗi. Xem xét lại khi cần NAS, kho đồng bộ, nhiều gốc đồng thời hoặc cô lập cấp hệ điều hành.
