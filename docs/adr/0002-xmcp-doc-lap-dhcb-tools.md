# ADR-0002: X-MCP độc lập với Dhcb-Tools — add-in riêng chạy trong AutoCAD

Ngày: 2026-12-19 · Trạng thái: chấp nhận (lát 1: chỉ đọc, AutoCAD 2026) · Thay thế một phần: đề xuất "dùng lại bridge Dhcb-Tools" trong kế hoạch gốc.

## Bối cảnh

Kế hoạch gốc dùng lại HTTP bridge của Dhcb-Tools. Chủ dự án yêu cầu X-MCP độc lập: nối CAD thật mà không cần cài Dhcb-Tools.

## Phương án

1. **COM từ ngoài tiến trình** — loại: mỗi lần đọc là một lần gọi qua ranh giới tiến trình nên chậm với bản vẽ lớn, thêm `pywin32`, không test được trên CI.
2. **Đọc DXF** (`dxf_bridge.py`) — giữ, nhưng không phải bản vẽ đang mở.
3. **Add-in riêng chạy trong AutoCAD** (`addin/autocad`) — chọn. Cùng hợp đồng HTTP với bridge hiện có nên hub gần như không đổi.

## Quyết định

- Add-in riêng, cổng `8776`, token riêng (`%APPDATA%\XMCP\autocad-bridge-token.txt`), bundle riêng `XmcpBridge.bundle`; không đụng `DhcbTools.bundle`.
- Hub chọn bridge theo `XMCP_CAD_BRIDGE`: `auto` (mặc định) ưu tiên add-in riêng, dự phòng Dhcb-Tools. Với việc ghi, `auto` chỉ chọn add-in riêng khi nó khai lệnh ghi.
- Lát 1 chỉ đọc (5 truy vấn). Lát 2 (0.2.0, 2026-12-19): lệnh ghi `layer_create`, `text_replace`; 0.3.0 thêm `layer_set`, `entity_delete`, đều với xem trước → token một lần (hợp đồng của hub, sổ `cad_op` ở hub). Lệnh khác (import layer từ CSV, sửa thuộc tính phần tử, vẽ…) vẫn ở Dhcb-Tools; `pick_bridge` đưa việc ghi sang bridge nào có đúng lệnh đó.

## Bằng chứng

Chạy thật trên AutoCAD 2026: `stats` trả 65 170 phần tử với số liệu theo loại trùng bridge Dhcb-Tools; thiếu token 401, `Origin` 403, `Host` lạ 421; qua hub `cad_status` báo "add-in X-MCP".

## Hệ quả

Đã biết: chưa có Revit và các năm AutoCAD khác; build cần AutoCAD cài sẵn nên không chạy trong CI Python hiện tại; hai bridge cùng chạy trong một AutoCAD không xung đột (khác cổng, khác token).
