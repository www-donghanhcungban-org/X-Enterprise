# Bằng chứng: client thật dùng `/mcp/cad` (2026-12-19)

Hub chạy thật trên `127.0.0.1:8930`, AutoCAD 2026 thật mở **bản sao** bản vẽ (không lưu), add-in riêng `0.3.0-xmcp`.
Mỗi client dùng token của chính nó (không in ra, không ghi vào tệp này).

## Codex CLI 0.178.0 (`codex exec`, chạy không tương tác)

- Đọc: `cad_status` → "autocad: đang chạy (add-in X-MCP), phiên bản 0.3.0-xmcp, có token"; `cad_query stats` →
  `totalEntities` 65170, khớp bridge Dhcb-Tools và đọc thẳng add-in.
- Ghi: `cad_preview layer_create` thành công → `cad_commit` thành công (layer mới) → `cad_commit` lần hai với cùng token
  bị hub từ chối ("token đã được sử dụng").
- Khi AutoCAD đóng: `cad_status` báo "không nối được" (không treo).

## Claude Code (`claude mcp list`, có `XMCP_TOKEN`)

`xmcp` (`/mcp`) và `xmcp-cad` (`/mcp/cad`) đều "Connected". Không có `XMCP_TOKEN` thì HTTP 401 — đúng thiết kế.

## Lưu ý cấu hình Codex

`.codex/config.toml` của repo chỉ có hiệu lực khi thư mục được Codex tin cậy; chạy `codex exec` không tương tác ở thư mục chưa
tin cậy thì phải khai máy chủ bằng `-c 'mcp_servers.<tên>={url=…,bearer_token_env_var="XMCP_TOKEN",default_tools_approval_mode="approve"}'`.
Tên có dấu gạch ngang (`xmcp-cad`) làm `-c` kiểu `mcp_servers.xmcp-cad.khoa=…` báo "invalid transport": dùng tên không gạch hoặc khai cả bảng.

## Chưa kiểm

Phiên Claude Code tương tác gọi tool CAD (mới kiểm kết nối); Antigravity (chưa xác minh đọc `serverUrl`/`headers`).
