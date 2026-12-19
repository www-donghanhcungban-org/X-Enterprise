# Bằng chứng: `entity_layer_assign` chạy thật trên AutoCAD 2026 (2026-12-19)

Môi trường như `layer-import-that.md`: AutoCAD 2026 thật, bản sao `T053-ban-sao.dwg` (**không lưu**), qua `/mcp/cad`, token có `cad_write`.
Phần tử thử: handle `1187` (block quạt trục, layer ban đầu `M-EQPM-1`).

| Bước | Cấu hình | Kết quả |
|---|---|---|
| Handle không có | `FFFFFFF` → `XT-ASG` | từ chối `E-ASSIGN-REJECTED: không có phần tử này`, không cấp token |
| Một handle hai layer | `1187` → `XT-ASG` và `01187` → `XT-KHAC` | từ chối `E-ASSIGN-CONFLICT` (khác cách viết handle vẫn nhận ra là một) |
| Cấm tạo layer | `createMissingLayers=false`, layer chưa có | từ chối: layer đích chưa có |
| Layer đích khoá | `layer_import` tạo `XT-LK` khoá (ghi thật), rồi gán `1187` → `XT-LK` | từ chối: layer đích đang khoá hoặc đóng băng |
| Xem trước | `1187` → `XT-ASG` màu 4, dòng lặp `xt-asg` | "1 phần tử, 1 layer tạo mới"; ghi chú bỏ bản lặp; cấp token |
| Ghi | `cad_commit` | "ĐÃ GHI … đã đổi 1 phần tử" |
| Kiểm độc lập | `cad_query block_attributes` | layer của `1187` = `XT-ASG` (trước: `M-EQPM-1`) |
| Lặp lại | cùng cấu hình | "0 phần tử, giữ nguyên: đã ở đúng layer đích" |

Khác bản Dhcb-Tools (chủ ý): mảng JSON thay cho CSV; từ chối cả lệnh khi có bất kỳ dòng không áp được (Dhcb báo "chưa hoàn tất" rồi vẫn
ghi phần áp được); không nhận thuộc tính (ATTRIB) của block; từ chối layer đích khoá hoặc đóng băng; cùng layer đích mà khác màu là lỗi.

Chưa kiểm trên AutoCAD: phần tử đang ở layer khoá (nhánh có code, chưa chạy), phần tử nằm trong định nghĩa block, UNDO sau ghi.
