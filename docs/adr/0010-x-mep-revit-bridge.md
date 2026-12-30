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
| xmep:supports | như trên | family instance tên family bắt đầu XMEP_GD_ |

Không nhận tham số mở rộng. items chứa id, category, name, lengthMm (null khi không có đường trục). truncated=true khi còn phần tử. Không suy tổng từ trang đầu. Đổi tài liệu phải lấy lại mã phiên. Không truy vấn mô hình liên kết.

Hub gọi POST http://127.0.0.1:8775/query, Bearer riêng, application/json tối đa 2048 byte, tên query bỏ tiền tố, params.limit và documentId tùy lệnh. Chặn Origin, Sec-Fetch và Host lạ. Ví dụ nội dung yêu cầu đầu tiên

```json
{"query":"status","params":{"limit":1}}
```

HTTP 400 khi sai lệnh hoặc giới hạn, 403 khi không được phép, 409 khi tài liệu không khớp, 503 khi Revit bận. Chờ ExternalEvent tối đa 8 giây. Không tự gửi lại. Chỉ đọc qua luồng API Revit. Chưa có endpoint ghi. Mở rộng theo từng lệnh sau khi có xem trước, duyệt, kiểm lại tài liệu, chống ghi lặp và kiểm Undo theo T-128.
