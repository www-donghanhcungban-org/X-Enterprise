# Bằng chứng: ghi thật vào AutoCAD qua hub, trên bản sao bản vẽ (T-053)

Ngày: 2026-12-19 · AutoCAD 2026 + bridge Dhcb-Tools `0.9.0-dev` · hub X-MCP trên `127.0.0.1:8930` · AI `codex` (có `cad_write`).

## An toàn

- Bản vẽ gốc **không được mở lại và không bị ghi**. Tôi sao file ra thư mục riêng ngoài dự án, rồi mở **bản sao** trong AutoCAD.
- Trước khi ghi, script kiểm `drawing_info.filename` đúng là bản sao; nếu khác thì dừng.
- Mọi lệnh ghi đi qua `/mcp/cad` của hub: `cad_preview` rồi `cad_commit` với `previewToken`, không gọi `/execute` trực tiếp.

## Ba lệnh ghi và kết quả đọc lại

Trạng thái gốc (`stats`): 65 170 phần tử, 8 622 `Line`, 1 658 `DBText`, chưa có layer `XMCP-T053`.

| # | Lệnh | Xem trước | Ghi | Đọc lại |
|---|---|---|---|---|
| 1 | `EntityEdit` (1 line + 1 text `XMCP-T053-A`, layer `0`) | "tạo 2 đối tượng" | "Đã chạy 2 thao tác" | 65 172 phần tử, `Line` 8 623, `DBText` 1 659 |
| 2 | `TextReplace` (`XMCP-T053-A` → `XMCP-T053-B`) | "thay 1 đối tượng văn bản" | "Đã thay 1 đối tượng" | truy vấn `text` đọc đủ các trang: đúng 1 chữ chứa `XMCP-T053`, nội dung `XMCP-T053-B` (handle `161C94`) |
| 3 | `LayerImport` (`createMissing`, 1 layer `XMCP-T053` từ CSV) | "tạo mới 1 layer" | "1 tạo mới" | truy vấn `layers` có `XMCP-T053` |

## Sổ kiểm toán của hub (`cad_op`)

Mỗi lệnh ghi có đúng một dòng `preview` rồi một dòng `commit`, cùng `app=autocad` và cùng lệnh. Hai dòng `preview` đầu (`EntityEdit`) là hai lần xem trước bị bridge từ chối vì cấu hình sai (`operations` gửi dạng chuỗi, rồi trường `at` không tồn tại); chúng không có `commit` và không ghi gì vào bản vẽ.

## Phát hiện khi thử

- `operations` của `EntityEdit` phải là mảng JSON, không phải chuỗi JSON. Thao tác `text` nhận vị trí ở trường `position` (không phải `at`); mô tả công cụ của bridge không nêu tên trường này.
- Để tìm tên trường tôi gọi trực tiếp bridge `/execute` với `dryRun: true` chín lần (không có ghi, không qua hub nên không vào sổ `cad_op`).

## Còn thiếu

- Chưa thử hoàn tác (`undo`) hay ghi lại cùng token (đã có test với bridge giả: token dùng một lần, mất kết nối là "chưa rõ").
- Chưa thử `cad_job` với job chạy lâu thật, chưa thử Revit.
- Bản sao vẫn đang mở trong AutoCAD với 3 thay đổi chưa lưu; không cần lưu.
