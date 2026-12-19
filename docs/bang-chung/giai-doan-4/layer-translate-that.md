# Bằng chứng: `layer_translate` chạy thật trên AutoCAD 2026 (2026-12-19)

Môi trường như `layer-import-that.md` (bản sao `T053-ban-sao.dwg`, **không lưu**, qua `/mcp/cad`). Layer thử: `!VGP-ANNO-TEXT` (12 phần tử).

| Bước | Cấu hình (`map`) | Kết quả |
|---|---|---|
| Quy tắc tiền tố chồng nhau | `!VGP*`→`XT-A` và `!VGP-ANNO*`→`XT-B` | từ chối `E-MAP-AMBIGUOUS` (không chọn theo thứ tự dòng); đồng thời báo `!VGP-E-CABLE-TRAY` đang khoá |
| Nguồn là layer hệ thống | `0` → `XT-A` | từ chối `E-MAP-SOURCE` |
| Nguồn khoá | `!TAG_DAY` đã khoá (bằng `layer_import`) | từ chối: "layer nguồn đang khoá" |
| Đích khoá | `!VGP-ANNO-TEXT` → `XT-LK` (khoá) | từ chối: "layer đích đang khoá hoặc đóng băng" |
| Xem trước | `!VGP-ANNO-TEXT` → `XT-TR-ANNO` màu 6 | "12 phần tử từ 1 layer nguồn, 1 layer đích tạo mới"; cấp token |
| Ghi | `cad_commit` | "ĐÃ GHI … ảnh hưởng 12" |
| Kiểm độc lập | `cad_query stats` theo layer | `!VGP-ANNO-TEXT`: 12 → 0; `XT-TR-ANNO`: 0 → 12 |
| Lặp lại | cùng cấu hình | "0 phần tử từ 0 layer nguồn" |

Phát hiện: bản vẽ gốc có sẵn layer khoá (`!VGP-ANNO-TEXT`, `!VGP-E-CABLE-TRAY`), nên lệnh phải được mở khoá trước. Đây là hành vi chủ ý (Dhcb-Tools
bỏ qua phần tử ở layer khoá rồi báo; X-MCP từ chối cả lệnh để kết quả không phụ thuộc phần nào bị bỏ sót).

Khác bản Dhcb-Tools (chủ ý): mảng JSON thay CSV; chỉ tên chính xác hoặc tiền tố `*` (không wildcard giữa chuỗi); chưa có `deleteEmptySource` (layer
nguồn được giữ lại, rỗng); không nạp linetype từ `acad.lin`, không đặt linetype/lineWeight cho layer đích (dùng `layer_import` sau khi dịch);
đụng cả phần tử trong định nghĩa block thường và thuộc tính block, bỏ qua xref và block ẩn danh; trần 100.000 phần tử.

Chưa kiểm trên AutoCAD: phần tử bên trong định nghĩa block thật sự đổi layer (bản vẽ thử: 12 phần tử đều ở không gian mô hình/layout, chưa phân biệt),
thuộc tính block, quy tắc tiền tố khớp nhiều layer cùng đích, UNDO.
