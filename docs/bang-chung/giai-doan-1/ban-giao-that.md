# Bằng chứng: bàn giao thật giữa hai AI khác hãng qua hub (T-020)

Ngày: 2026-12-19 · hub X-MCP trên `127.0.0.1:8930` (Windows) · repo `x-mcp` trong sổ hub.

## Hai bên

| Vai | Client | Danh tính trong hub |
|---|---|---|
| Người giao | Claude Code (qua thư viện MCP client của tôi, token của `claude-code`) | `claude-code` |
| Người nhận | **Codex CLI 0.178.0 thật** (`codex exec`, mô hình tự khai `gpt-6.3-astra`) | `codex` |

## Diễn biến

1. `claude-code` gọi `handoff_write` (repo `x-mcp`, `task_ref` `T-020`, `to_agent` `codex`): hub trả "đã tạo bản bàn giao #1".
2. Codex CLI, chạy riêng với token của `codex`, nhận lời nhắc: đọc bằng `handoff_read`, tóm tắt một câu, rồi `handoff_accept`. Nhật ký của nó ghi `xmcp/handoff_read (completed)` và `xmcp/handoff_accept (completed)`, và câu tóm tắt nêu đúng mục tiêu, id 1 và câu hỏi mở về bridge DXF.
3. `claude-code` gọi lại `handoff_read`: bàn giao #1 `[accepted]`, từ `claude-code` cho `codex`.

## Sự thật do máy điền

Hub tự điền nhánh và HEAD từ git của repo (`nhánh=feat/doctor-exe-va-2022-2027 HEAD=58bed9f main=f1ae356`), không phải do AI người giao tự khai.

## Giới hạn

- Phía Claude là script dùng token `claude-code` qua thư viện MCP client, chưa phải một phiên Claude Code tương tác.
- Bàn giao chỉ kiểm quy trình (không có việc code dở thật), trên repo `x-mcp`.
- Codex chạy với `default_tools_approval_mode="approve"` vì `codex exec` không có người duyệt (xem `client-that.md`).
- Chưa thử claim chuyển từ người giao sang người nhận và ảnh chụp `snapshot=true` trong cùng phiên này (đã có test).
