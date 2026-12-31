# ADR-0010 · Bridge riêng của X-MEP Revit

31/12/2026 · D-070 · Bổ sung [ADR-0009](0009-x-mep.md).

Dùng điểm cuối riêng trong XMEP.Pro.Single. Việc thêm lệnh vào Dhcb-Tools sẽ buộc máy cài cả hai add-in và khó xác định phiên bản nào đang trả lời. Giữ các lệnh cũ của Dhcb-Tools. Chỉ chuyển truy vấn Revit có tiền tố `xmep:` vào X-MEP, không tự đổi bridge khi lỗi.

## Bật và tắt

Với gói thử Revit 2024 và hub cùng phiên bản, tạo tệp rỗng `%LOCALAPPDATA%\X-Enterprise\MEP\Bridge\enabled` trong hồ sơ Windows cá nhân rồi mở Revit. Chạy một phiên Revit có bridge trên máy. Khóa phiên 32 byte ngẫu nhiên sinh sau khi chiếm cổng, lưu Base64 trong `session.key` cùng thư mục, đọc lại mỗi lần gọi. Không chia sẻ thư mục, không gửi khóa cho AI. Khi đóng bình thường add-in xóa khóa. Để quay lui, đóng Revit, bỏ tệp enabled rồi mở lại. Lỗi mở cổng không chặn các công cụ vẽ.

## Hợp đồng đọc v1

Qua /mcp/cad, dùng quyền đọc CAD hiện có. Tra danh sách tĩnh bằng cad_catalog với app=revit, search=xmep:. Dùng cad_query với app=revit và limit nguyên 1–500.

| query | document_id | Kết quả |
| --- | --- | --- |
| xmep:status | bỏ trống trường, không truyền chuỗi rỗng | version DLL, documentId, title, view. Khi chưa mở RVT ba trường cuối bằng null |
| xmep:selection | documentId từ status | vùng chọn hiện tại |
| xmep:routes | như trên | MEPCurve trong tài liệu chính |
| xmep:open_ducts | như trên | Ống gió chưa ghim, ngoài nhóm, có đầu nối trống |
| xmep:supports | như trên | family instance tên family bắt đầu XMEP_GD_ |

Không nhận tham số mở rộng. items chứa id, category, name, lengthMm (null khi không có đường trục). truncated=true khi còn phần tử. Không suy tổng từ trang đầu. Đổi tài liệu phải lấy lại mã phiên. Không truy vấn mô hình liên kết.

Hub gọi POST http://127.0.0.1:8775/query, Bearer riêng, application/json tối đa 2048 byte, tên query bỏ tiền tố, params.limit và documentId tùy lệnh. Chặn Origin, Sec-Fetch và Host lạ. Ví dụ nội dung yêu cầu đầu tiên

```json
{"query":"status","params":{"limit":1}}
```

HTTP 400 khi sai lệnh hoặc giới hạn, 403 khi không được phép, 409 khi tài liệu đọc không khớp, 503 khi Revit bận. Chờ ExternalEvent tối đa 25 giây. Không tự gửi lại. Chỉ truy cập mô hình qua luồng API Revit.

## D-071 · Ký và ghi có kiểm soát

Dựng từ gốc bằng `.venv/Scripts/python.exe addin/XMep/build_revit.py --output .build/revit-local --sign-thumbprint <40-hex>`. Bộ cài thử nhận cùng cặp tham số ký sau `--preview --revit`. Dùng chứng thư ký mã của tài khoản hiện tại đã được tin cậy và được phép sử dụng. Bước ký kiểm tra bảy DLL Revit trước khi tạo manifest. Không ký EXE, DLL AutoCAD hoặc đóng dấu thời gian. Không đưa khóa vào repo. Bản ký cục bộ chỉ dùng trên máy tin cậy chứng thư đó.

Bridge mặc định chỉ đọc khi có enabled. Thêm tệp rỗng `write-enabled` bên cạnh rồi khởi động lại Revit để bật ghi. Bỏ tệp và mở lại để trở về chỉ đọc. GET /tools trả các lệnh ghi được bật. POST /execute dùng cùng xác thực phiên. Khóa phiên cho phép gọi trực tiếp nên phải bảo vệ thư mục hồ sơ. X-MCP kiểm quyền cad_write và lưu sổ thao tác. Việc người dùng duyệt nội dung do bên gọi MCP thực hiện trước cad_commit.

1. Đọc xmep:status và xmep:open_ducts. Gọi cad_preview với app=revit, command=XMEP_ExtendDuct, document_id hiện hành và config chỉ gồm ductId nguyên dương. Xem trước tính số đầu nối hở, chưa chạy giao dịch.
2. Sau khi người dùng duyệt, gọi cad_commit bằng mã xem trước một lần trong 10 phút. Bridge chỉ giữ lần xem trước thành công gần nhất. Khi mô hình thay đổi, mã bị hủy. Kiểm lại phiên, UniqueId và số đầu hở. Một giao dịch Kéo tuyến thêm 300 mm theo mỗi đầu trống, kiểm kết nối trước khi commit.
3. Đối chiếu qua xmep:open_ducts và Undo trong Revit. Nếu kết quả chưa rõ, kiểm mô hình trước khi làm tiếp. Chưa có lệnh ghi giá đỡ hay phát hành qua bridge.

### Thử trên bản sao T128-

`XMEP_CheckDuct` dùng cad_preview và cad_commit riêng, không dùng lại mã của XMEP_ExtendDuct. Lấy ductId từ xmep:routes hoặc xmep:selection. Chỉ dùng bản sao được phép thử có tên bắt đầu T128-, không liên kết, không worksharing. Mã phiên và xác nhận của người dùng vẫn bắt buộc. Không dùng tiền tố tên tệp làm bằng chứng cấp quyền.

Từ ống tròn thẳng ngang, dựng một đoạn 7.162,8 mm cách ngang 1.500 mm, kéo hai đầu 300 mm, nạp family giá và đặt giá hai lần theo cấu hình mặc định. Kiểm liên kết HT_Ong, so tập ID giá và rollback cả nhóm giao dịch kể cả khi lỗi. Kiểm số ống và tập giá sau rollback. Lệnh không lưu RVT. Rollback nhóm không thay thế kiểm thử nút Undo. Chờ lệnh ghi tối đa 100 giây, quá hạn phải đối chiếu mô hình, không tự gửi lại.

## Kiểm Undo trên bản sao T-128

Chọn nhánh bằng hình dạng ống mẫu. Với ống chữ nhật ngang (`rectangularHorizontal` trong `xmep:routes`), mã xem trước gắn riêng với dạng chữ nhật. Dựng tuyến 406,4 × 254 mm không bảo ôn ở cao độ tăng 20 m và tạo sàn thử phẳng. Đo từ hai vị trí ty trên thanh tới mặt dưới sàn có biên, lấy khoảng ngắn hơn và làm tròn xuống theo bảng mặc định. Thiếu giao điểm hoặc ngoài giới hạn thì hủy nhóm. Nâng riêng ba đoạn 200 mm rồi hạ 100 mm. Kiểm trước khi đặt lại và đối chiếu ID sàn khi Undo. Ca này không xác nhận sàn liên kết, dầm nghiêng hay tải trọng.

`XMEP_CheckUndo` dùng hợp đồng xem trước riêng theo ductId. Chỉ thử trên bản sao độc lập như `XMEP_CheckDuct`. Để Revit rảnh trong lúc thử. Với mẫu tròn, lệnh tạo ba đoạn ống gió tròn ngang không bảo ôn và đặt giá hai lần. Hai giao dịch tiếp theo chỉ sửa ống. Giao dịch đầu tăng đường kính cả ba đoạn 50,8 mm. Giao dịch sau dời ngang 300 mm.

Đăng ký IUpdater trong tài liệu thử cho đúng đoạn giữa và gỡ trước khi đặt lại. Chỉ cập nhật đai mới có XMEP_Ong khớp, không ghim, không thuộc nhóm. Tính vị trí từ trục và tâm đai ban đầu để nhiều lượt gọi không cộng dồn độ dời. Sau mỗi giao dịch, kiểm Revit đã gọi bộ cập nhật, đường kính, vị trí, tập ID và liên kết. Kiểm lại sau lần đặt cuối. Không đăng ký tự động trên tài liệu khác. Chưa bao gồm cách nhiệt, đổi hướng, dời theo cao độ, thay đổi tải, tính lại chiều dài ty hay chọn lại khoảng cách giá.

Nếu kiểm tra thất bại trước khi gộp, hủy nhóm. Khi đạt, gộp thành một mục có tên riêng rồi gửi PostableCommand.Undo một lần ngay trong cùng lượt xử lý. Không cung cấp lệnh Undo tùy ý. Dùng `xmep:status` đọc undoCheck sau khi Revit xử lý. Chỉ công nhận khi DocumentChanged báo TransactionUndone đúng nhóm và cả hai tập ID ống, giá trở về ban đầu. Khi gửi lỗi hoặc kết quả chưa rõ, không gửi lại, không lưu bản sao và kiểm tra trạng thái trước khi tiếp tục.
