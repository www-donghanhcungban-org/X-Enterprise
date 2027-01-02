# Đề xuất thay đổi cho bridge Dhcb-Tools (T-052)

Trạng thái: **đã đóng ngày 02/01/2027**, không thực hiện vì X-MCP bỏ bridge này ([ADR-0012](../adr/0012-bo-dhcb-tools.md)). Nội dung dưới đây giữ làm hồ sơ. Căn cứ: đọc mã nguồn `HttpBridgeServer.cs`,
`BridgeCommitGuard.cs`, `BridgeRequest.cs` (2026-12-19). X-MCP chạy được **không cần** các thay đổi này; chúng chỉ làm
việc đối soát và truy vết tốt hơn. Mỗi mục độc lập, nhỏ, có thể nhận riêng.

| # | Đề xuất | Vì sao X-MCP cần | Rủi ro / ghi chú |
|---|---|---|---|
| 1 | `GET /health` trả thêm `pid`, phiên bản host, `documentId` hiện hành, tên tài liệu | `cad_status` hiện chỉ biết "đang chạy"; không biết bridge nào ứng với cửa sổ nào khi mở nhiều AutoCAD, và không biết sẽ ghi vào bản vẽ nào trước khi xem trước | `/health` không cần token nên **không** đưa đường dẫn file đầy đủ, chỉ tên file; hoặc chuyển phần nhạy cảm sang `/tools` (có token) |
| 2 | File khám phá theo PID (ví dụ `%LOCALAPPDATA%\DHCB\bridges\<pid>.json`: cổng, app, phiên bản) | Cổng hiện cố định 8765/8766, hai AutoCAD cùng lúc là va chạm | Chỉ ghi cổng/PID, không ghi token |
| 3 | Header tuỳ chọn `X-DHCB-Client: <tên AI>` ghi vào nhật ký bridge | Nhật ký bridge không biết lệnh đến từ AI nào; hiện chỉ sổ `cad_op` của hub có thông tin này | Chỉ để truy vết, không dùng để cấp quyền |
| 4 | `GET /jobs` liệt kê job nền còn giữ (id, lệnh, trạng thái, tuổi) | Sau 504 hub chỉ biết `id` từ lần gọi đó; mất id (hub khởi động lại) thì không đối soát được lệnh ghi "chưa rõ" | Không trả `result` đầy đủ trong danh sách; vẫn xem qua `/progress/<id>` |
| 5 | Tài liệu hoá `limit` của `/query` (hoặc thêm trường chuẩn `limit`/`offset` cho mọi truy vấn trả danh sách) | `BridgeQuery` chỉ có `query`, `params`, `documentId`; tên tham số cắt kết quả **chưa xác minh**, hub phải tự cắt sau khi nhận đủ dữ liệu | Truy vấn lớn vẫn tốn thời gian ở phía host |
| 6 | Trường `commit` bền vững: `GET /commits/<previewToken>` trả claim/kết quả đã lưu | Hiện kết quả đã xong chỉ xem lại bằng cách gửi lại cùng token (replay); nếu `cad_commit` không chắc đã gửi chưa thì chỉ có replay | Replay đã an toàn (cùng vân tay → trả kết quả cũ); đây chỉ là đường đọc, không thêm quyền ghi |

## Không đề xuất (đã cân nhắc)

- Thêm cổng nghe ngoài loopback hoặc bỏ yêu cầu `Origin` trống: bridge đang đúng; X-MCP chỉ nối từ `127.0.0.1`.
- Cho `/execute` nhận `dryRun:false` mà không có `previewToken`: sẽ phá rào chắn mà X-MCP dựa vào.
- Chuyển luật phân quyền theo AI vào bridge: quyền `cad_write` ở hub, bridge vẫn là rào cuối (preview, tài liệu, token một lần).

## Cách nhận

Mở PR riêng ở Dhcb-Tools cho từng mục (mục 1, 3, 4 nhỏ nhất). X-MCP sẽ dùng khi có: `cad_status` hiện tài liệu (mục 1), `cad_job`
liệt kê job chưa rõ (mục 4).
