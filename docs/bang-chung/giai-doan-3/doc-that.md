# Bằng chứng: đọc AutoCAD thật qua bridge Dhcb-Tools (T-034, một phần)

Ngày: 2026-12-19 · Máy: Windows 11 · AutoCAD đang mở một bản vẽ thật, bridge `127.0.0.1:8766`, phiên bản bridge `0.9.0-dev`.
Chỉ đọc: `/health`, `/tools`, `/query`. Không gọi `/execute`, không ghi gì vào bản vẽ. Token đọc từ file lúc chạy, không in.

## Kết quả

| Kiểm | Kết quả |
|---|---|
| `xmcp doctor` | `bridge-autocad` ✓ (`app=AutoCAD version=0.9.0-dev status=ok`); `bridge-revit` ⚠ (chưa có add-in Revit) |
| `BridgeClient.health()` | `{"status":"ok","app":"AutoCAD",...}` |
| `BridgeClient.tools()` | 23 lệnh (8 chỉ đọc, 15 `writesModel: true`); mỗi mục có `name`, `aliases`, `description`, `writesModel`, `inputSchema` — **khớp hợp đồng** mà `cad_catalog` và `require_writing_command` dựa vào |
| `query("drawing_info")` | trả tên file, đơn vị (Millimeters), giới hạn, extents |
| `query("layers")` | trả 427 layer, kèm `count`, `limit` (mặc định 2000), `offset`, `hasMore`, `nextOffset` |
| `query("layers", params={"limit": 3})` | `count 3`, `hasMore true`, `nextOffset 3` → **`limit` là tên tham số thật** |
| `query("layers", params={"limit": 3, "offset": 3})` | `offset 3`, 3 mục → có phân trang bằng `offset` |

Truy vấn hợp lệ do bridge báo: `drawing_info, layers, blocks, inserts, entities, text, xrefs, layouts, stats,
entity_geometry, attributes_of, block_contents, snapshot`.

## Còn thiếu

- Chạy qua chính hub (`/mcp/cad` với một AI thật): mới đi thẳng bằng `BridgeClient`, cùng mã mà `cad_*` gọi.
- `/execute` thật (xem trước → ghi) trên **bản sao** bản vẽ: `T-053`, cần chủ dự án cho phép.
- Revit (`T-035`): chưa cài add-in Revit 2027.
