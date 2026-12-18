# X-MCP

Máy chủ MCP cục bộ cho một máy làm việc: nối AI với AutoCAD và Revit, cho các AI CLI khác hãng nhắn cho nhau, và giữ ngữ cảnh khi AI này bàn giao việc cho AI kia giữa các repo.

**Trạng thái (2026-12-18): đang lập kế hoạch. Chưa có mã, chưa cài được gì.**

## Đọc gì trước

- [Kế hoạch phát triển](docs/plans/2026-12-18-ke-hoach-phat-trien.md): phạm vi, kiến trúc, bộ tool, lộ trình 5 giai đoạn, rủi ro và 7 câu hỏi cần chủ dự án trả lời. Đề xuất, chưa duyệt.
- [Nghiên cứu nền](docs/research/2026-12-18-nghien-cuu-x-mcp.md): những gì đã có trong các repo cùng chủ, các dự án ngoài, ràng buộc kỹ thuật, và phần chưa kiểm chứng.
- [PROGRESS.md](PROGRESS.md): chỗ đang dừng và việc kế tiếp.

## Ba việc X-MCP sẽ làm

| Việc | Cách làm |
|---|---|
| AI đọc và sửa bản vẽ, mô hình trong AutoCAD và Revit | Gọi HTTP bridge sẵn có của [Dhcb-Tools](https://github.com/www-donghanhcungban-org/Dhcb-Tools); ghi thật phải qua bước xem trước |
| Các AI nhắn cho nhau | Hộp thư trong SQLite; mỗi AI một token; tin là dữ liệu, không phải lệnh |
| Bàn giao không mất ngữ cảnh | Đọc `PROGRESS.md`, PLAN và git của từng repo; bản ghi bàn giao do máy điền phần sự thật |

X-MCP không viết add-in CAD mới, không tự khởi chạy AI và không thay `PROGRESS.md`.

## Lịch sử repo

Trước 2026-12-18 repo này chứa X-Orchestra 0.1 (điều phối nhiều CLI AI theo DAG). Mã đó đã được gỡ khỏi nhánh làm việc và vẫn nằm trong lịch sử git tại commit `2fd4801`.

## Giấy phép

[MIT](LICENSE).
