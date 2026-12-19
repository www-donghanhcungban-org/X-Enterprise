# Bằng chứng: `block_quantity` và `block_attributes` chạy thật trên AutoCAD 2026 (2026-12-19)

Môi trường: AutoCAD 2026 thật, bản sao `T053-ban-sao.dwg` (65.170 phần tử, chỉ đọc, không lưu), add-in từ nhánh `feat/block-quantity`,
gọi qua `/mcp/cad` bằng `cad_query`.

| Truy vấn | Kết quả |
|---|---|
| `block_quantity` (không lọc) | `totalBlocks` 15.720 (khớp `BlockReference` của `stats`), 536 nhóm; block ẩn danh `*U…` xếp đầu |
| `block_quantity excludeAnonymous=true` | `totalBlocks` 15.558 (bỏ 162 tham chiếu ẩn danh); danh sách bắt đầu bằng tên thật |
| `block_quantity nameContains=fan` | 17 block, 5 nhóm; lọc không phân biệt hoa thường |
| `block_quantity nameContains=khong-co-block-nay` | `count` 0, `hasMore` false |
| `block_attributes nameContains=Fan limit=1` | handle, tên block, layer `M-EQPM-1`, vị trí, `attributes: {}` ; còn trang sau |

Phân trang theo `limit`/`offset` (cùng cơ chế với `layers`, `blocks`). Thứ tự nhóm ổn định (tên rồi giá trị, không phân biệt hoa thường, rồi so
từng ký tự).

Chưa kiểm trên dữ liệu thật: `groupByAttribute` và `attributes` có giá trị, vì bản vẽ thử không có block nào mang thuộc tính
(tất cả `attributes` rỗng). Block động chưa có trong bản vẽ thử nên nhánh lấy tên định nghĩa gốc chưa chạy.
