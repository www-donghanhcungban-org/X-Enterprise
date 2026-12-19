# Bằng chứng: ghi bản vẽ bằng add-in riêng của X-MCP (2026-12-19)

Môi trường: AutoCAD 2026 thật, **bản sao** `Documents\xmcp-ban-sao\T053-ban-sao.dwg` (không lưu), add-in `0.2.0-xmcp`.
Không dùng Dhcb-Tools cho các lệnh dưới đây.

## Trực tiếp vào add-in (`POST /execute`, cổng 8776)

| Thử | Kết quả |
|---|---|
| `layer_create` dryRun | `success`, cấp `previewToken`, layer chưa có |
| ghi thật không token | `E-PREVIEW-REQUIRED` |
| ghi thật với token nhưng đổi `colorIndex` | `E-PREVIEW-MISMATCH` |
| ghi thật đúng token | `success`, `changedIds` có handle; `layers` thấy layer mới |
| dùng lại token | `E-PREVIEW-INVALID` |
| tạo trùng / tên `a<b` | `E-LAYER-EXISTS` / `E-LAYER-NAME` |
| `text_replace` `BOD=FFL+4125`→`BOD=FFL+9999` | preview 8, ghi 8; đếm qua `text`: 8→0 và 0→8; đảo lại: 0→8 → 8 |
| `maxChanges` nhỏ hơn số khớp | `E-TEXT-TOO-MANY`, không đổi gì |

## Qua hub `/mcp/cad` (token `claude-code`, có `cad_write`)

`cad_preview` → `previewToken` → `cad_commit` → "ĐÃ GHI" (`layer_create`); gọi `cad_commit` lần hai → hub từ chối vì token
đã dùng. `cad_status` báo "add-in X-MCP". Hub chọn bridge theo **tên lệnh** (xem trước và ghi cùng một bridge).

## Lỗi bắt được khi thử thật

`/tools` lần gọi thứ hai trả 500: `JsonNode` tĩnh chỉ có một cha. Sửa bằng `DeepClone()`. CI Python không bắt được lỗi này
(không có AutoCAD), nên bằng chứng phải là chạy thật.

## Chưa kiểm

UNDO của AutoCAD sau ghi (chưa gộp một bước); `text_replace` trên MText có mã định dạng chen giữa chuỗi tìm; file lớn hơn
65 000 phần tử đã thử, nhưng chưa đo thời gian ghi trên bản vẽ nặng hơn.
