# Bằng chứng: nối client thật vào hub (T-004, một phần)

Ngày chạy: 2026-12-18. Máy: Windows 11, Python 3.15, `mcp` 2.3.0, hub `xmcp serve` (cổng 8931, kho thử trong thư mục tạm).

## Kết quả

| Client | Nối bằng | Kết quả |
|---|---|---|
| Codex CLI 0.178.0 (mô hình tự khai là GPT-6) | `codex exec` với cấu hình tạm qua `-c` (không sửa `~/.codex/config.toml`), token qua biến môi trường `XMCP_TOKEN` | **Đạt**: gọi `msg_inbox`, `msg_send`, `msg_ack` đều `completed` |
| Claude Code | Chưa nối bằng `.mcp.json`/`claude mcp add`; phía `claude` trong phép thử là script dùng client SDK `mcp` qua HTTP thật | **Chưa đạt** phần client thật. Cần chạy `xmcp config claude-code` rồi nối trong một phiên Claude Code |

## Luồng đã chạy

1. Hai AI `claude` (chương trình `claude-code`) và `codex` được tạo trong kho thử; token ghi ra file cục bộ, không in.
2. `claude` gửi tin #1 cho `codex` (HTTP, `Authorization: Bearer`).
3. Codex đọc tin #1, trả lời bằng tin #2 ("Tôi là Codex của OpenAI, chạy mô hình GPT-6 trong phiên Codex này."), rồi xác nhận tin #1.
4. `claude` đọc được tin #2; hộp thư của `codex` rỗng sau khi xác nhận.

Danh tính người gửi do hub lấy từ token, không do client tự khai.

## Điều học được (ghi để sửa tài liệu/cấu hình)

- `codex exec` không có người duyệt: tool MCP bị hủy (`interactive approval is unavailable in exec mode`) cho tới khi đặt `mcp_servers.<tên>.default_tools_approval_mode="approve"` cho đúng máy chủ đó. Không cần hạ `approval_policy` hay sandbox (giữ `read-only`).
- `-c` được Codex ghi là "deprecated"; cấu hình lâu dài nên nằm trong `config.toml`. `xmcp config codex` hiện in `url` và `bearer_token_env_var` nhưng **chưa** in `default_tools_approval_mode`: cần thêm (việc theo dõi).
- Khoá `default_tools_approval_mode` chỉ được xác minh bằng chạy thật trên bản 0.178.0, chưa đối chiếu tài liệu chính thức.

## Chưa kiểm

Claude Code là client thật; hai client thật cùng lúc trên một hub; nhiều lượt trao đổi liên tục; hub chạy trong WSL.
