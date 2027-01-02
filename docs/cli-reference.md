# Tham chiếu dòng lệnh `xmcp`

<!-- Tệp này được sinh bởi scripts/gen_cli_docs.py từ parser; không sửa tay. -->

Hub MCP cục bộ cho AI, AutoCAD và Revit.

## `xmcp`

Tham số chung, đặt trước tên lệnh con.

| Tham số | Mô tả |
|---|---|
| `--no-color` | tắt màu trong trợ giúp |
| `--version` | phiên bản và mốc bản dựng khi có |
| `--db` | file SQLite của hub (mặc định: thư mục dữ liệu của xmcp) |

## `xmcp memory`

Quản lý bộ nhớ trên máy

| Tham số | Mô tả |
|---|---|
| `--no-color` | tắt màu trong trợ giúp |

## `xmcp memory init`



| Tham số | Mô tả |
|---|---|
| `--no-color` | tắt màu trong trợ giúp |
| `scope` | global, office hoặc projects/<mã> |
| `--folder` |  |

## `xmcp memory grant`



| Tham số | Mô tả |
|---|---|
| `--no-color` | tắt màu trong trợ giúp |
| `scope` | global, office hoặc projects/<mã> |
| `agent` |  |
| `role` | giá trị: `read`, `propose`, `none` |

## `xmcp memory propose`



| Tham số | Mô tả |
|---|---|
| `--no-color` | tắt màu trong trợ giúp |
| `scope` | global, office hoặc projects/<mã> |
| `topic` |  |
| `body` |  |
| `source` |  |
| `--base` |  |
| `--expires` |  |

## `xmcp memory approve`



| Tham số | Mô tả |
|---|---|
| `--no-color` | tắt màu trong trợ giúp |
| `scope` | global, office hoặc projects/<mã> |
| `number` |  |

## `xmcp memory reject`



| Tham số | Mô tả |
|---|---|
| `--no-color` | tắt màu trong trợ giúp |
| `scope` | global, office hoặc projects/<mã> |
| `number` |  |

## `xmcp memory withdraw`



| Tham số | Mô tả |
|---|---|
| `--no-color` | tắt màu trong trợ giúp |
| `scope` | global, office hoặc projects/<mã> |
| `number` |  |

## `xmcp memory recall`



| Tham số | Mô tả |
|---|---|
| `--no-color` | tắt màu trong trợ giúp |
| `scope` | global, office hoặc projects/<mã> |
| `query` |  |

## `xmcp memory history`



| Tham số | Mô tả |
|---|---|
| `--no-color` | tắt màu trong trợ giúp |
| `scope` | global, office hoặc projects/<mã> |

## `xmcp memory backup`



| Tham số | Mô tả |
|---|---|
| `--no-color` | tắt màu trong trợ giúp |
| `scope` | chỉ nhận global |
| `path` |  |

## `xmcp memory restore`



| Tham số | Mô tả |
|---|---|
| `--no-color` | tắt màu trong trợ giúp |
| `scope` | chỉ nhận global |
| `path` |  |
| `--dry-run` | chỉ nêu sẽ làm gì, không đổi gì |
| `--yes` | xác nhận sẵn (bắt buộc khi chạy trong script) |

## `xmcp xdata`

kho hồ sơ x-workspaces

| Tham số | Mô tả |
|---|---|
| `--no-color` | tắt màu trong trợ giúp |

## `xmcp xdata inventory`

kiểm kê nguồn cũ và kho đang dùng (chỉ đọc)

| Tham số | Mô tả |
|---|---|
| `--no-color` | tắt màu trong trợ giúp |

## `xmcp launcher`

X-Launch trên Windows

| Tham số | Mô tả |
|---|---|
| `--no-color` | tắt màu trong trợ giúp |

## `xmcp launcher open`

mở giao diện X-Launch trên máy

| Tham số | Mô tả |
|---|---|
| `--no-color` | tắt màu trong trợ giúp |

## `xmcp launcher sync`

nhập dự án mới từ X-Launch

| Tham số | Mô tả |
|---|---|
| `--no-color` | tắt màu trong trợ giúp |
| `--config` |  |
| `--home` | mặc định `[]` |

## `xmcp doctor`

khảo sát máy để chọn vị trí đặt hub (chỉ đọc)

| Tham số | Mô tả |
|---|---|
| `--no-color` | tắt màu trong trợ giúp |
| `--json` | in JSON thay vì văn bản |
| `--timeout` | giây cho mỗi lệnh/kết nối con (mặc định 3) · mặc định `3.0` |

## `xmcp config`

IN cấu hình nối client vào hub (không ghi file, không in token)

| Tham số | Mô tả |
|---|---|
| `--no-color` | tắt màu trong trợ giúp |
| `client` | giá trị: `claude-code`, `codex`, `antigravity` |
| `--host` | mặc định `127.0.0.1` |
| `--port` | mặc định `8930` |
| `--name` | tên máy chủ trong cấu hình client · mặc định `xmcp` |

## `xmcp hook`

IN hook đầu phiên gọi `xmcp prime` (chỉ claude-code)

| Tham số | Mô tả |
|---|---|
| `--no-color` | tắt màu trong trợ giúp |
| `client` |  |
| `--repo` | slug repo trong sổ của hub · bắt buộc |

## `xmcp agents-snippet`

IN đoạn chỉ dẫn ngắn để dán vào AGENTS.md

| Tham số | Mô tả |
|---|---|
| `--no-color` | tắt màu trong trợ giúp |
| `--repo` | bắt buộc |

## `xmcp precommit`

cảnh báo file đã git add nằm trong vùng AI khác đang giữ

| Tham số | Mô tả |
|---|---|
| `--no-color` | tắt màu trong trợ giúp |
| `--repo` | slug repo trong sổ của hub · bắt buộc |
| `--root` | thư mục repo (mặc định: thư mục hiện tại) |
| `--strict` | thoát mã 1 khi có xung đột (mặc định chỉ cảnh báo) |

## `xmcp precommit-hook`

IN nội dung .git/hooks/pre-commit (không ghi file)

| Tham số | Mô tả |
|---|---|
| `--no-color` | tắt màu trong trợ giúp |
| `--repo` | bắt buộc |
| `--strict` |  |

## `xmcp prime`

nạp ngữ cảnh đầu phiên cho một repo (AI xác định bằng $XMCP_TOKEN)

| Tham số | Mô tả |
|---|---|
| `--no-color` | tắt màu trong trợ giúp |
| `repo` |  |
| `--max-chars` | mặc định `6000` |

## `xmcp serve`

chạy hub qua Streamable HTTP (mặc định loopback, --host nhận IP LAN)

| Tham số | Mô tả |
|---|---|
| `--no-color` | tắt màu trong trợ giúp |
| `--host` | mặc định `127.0.0.1` |
| `--port` | mặc định `8930` |

## `xmcp branch-run`

mở chương trình và tự gia hạn quyền giữ nhánh

| Tham số | Mô tả |
|---|---|
| `--no-color` | tắt màu trong trợ giúp |
| `--repo` | bắt buộc |
| `--branch` | bắt buộc |
| `--port` | mặc định `8930` |
| `argv` | -- chương trình [đối số ...] |

## `xmcp stdio`

chạy hub qua stdio cho client chỉ nói stdio (đọc token từ $XMCP_TOKEN)

| Tham số | Mô tả |
|---|---|
| `--no-color` | tắt màu trong trợ giúp |

## `xmcp token`

quản lý AI và token

| Tham số | Mô tả |
|---|---|
| `--no-color` | tắt màu trong trợ giúp |

## `xmcp token create`

tạo AI mới; token chỉ hiện một lần

| Tham số | Mô tả |
|---|---|
| `--no-color` | tắt màu trong trợ giúp |
| `name` |  |
| `--program` | claude-code, codex, antigravity… · bắt buộc |
| `--cad-write` | cho phép ghi CAD (mặc định: chỉ đọc) |

## `xmcp token rotate`

cấp token mới, token cũ hết hiệu lực

| Tham số | Mô tả |
|---|---|
| `--no-color` | tắt màu trong trợ giúp |
| `name` |  |
| `--dry-run` | chỉ nêu sẽ làm gì, không đổi gì |
| `--yes` | xác nhận sẵn (bắt buộc khi chạy trong script) |

## `xmcp token list`

liệt kê AI (không có token)

| Tham số | Mô tả |
|---|---|
| `--no-color` | tắt màu trong trợ giúp |

## `xmcp token create-all`

tạo AI cho mọi client hỗ trợ (claude-code, codex, antigravity); bỏ qua AI đã có

| Tham số | Mô tả |
|---|---|
| `--no-color` | tắt màu trong trợ giúp |
| `--cad-write` | cho phép ghi CAD (mặc định: chỉ đọc) |

## `xmcp token grant`

cấp quyền ghi CAD (cad_write) cho AI đã có; --revoke để thu hồi

| Tham số | Mô tả |
|---|---|
| `--no-color` | tắt màu trong trợ giúp |
| `names` | tên AI; bỏ trống thì phải dùng --all |
| `--all` | mọi AI đang đăng ký (vẫn cần token) |
| `--revoke` | thu hồi thay vì cấp (cần --yes khi không có terminal) |
| `--dry-run` | chỉ nêu sẽ làm gì, không đổi gì |
| `--yes` | xác nhận sẵn (bắt buộc khi chạy trong script) |

## `xmcp setup`

cấp token cho AI rồi lưu thẳng vào cấu hình client của nó (không in token); codex, antigravity

| Tham số | Mô tả |
|---|---|
| `--no-color` | tắt màu trong trợ giúp |
| `client` | giá trị: `codex`, `antigravity` |
| `--cad-write` | cho phép ghi CAD (mặc định: chỉ đọc) |
| `--dry-run` | chỉ nêu sẽ làm gì, không đổi gì |
| `--yes` | xác nhận sẵn (bắt buộc khi chạy trong script) |
| `--host` | mặc định `127.0.0.1` |
| `--port` | mặc định `8930` |

## `xmcp repo`

sổ repo

| Tham số | Mô tả |
|---|---|
| `--no-color` | tắt màu trong trợ giúp |

## `xmcp repo add`



| Tham số | Mô tả |
|---|---|
| `--no-color` | tắt màu trong trợ giúp |
| `slug` |  |
| `path` | đường dẫn tuyệt đối: Windows (C:\...), WSL/Linux hoặc \\wsl.localhost\... |
| `--distro` |  |

## `xmcp repo list`



| Tham số | Mô tả |
|---|---|
| `--no-color` | tắt màu trong trợ giúp |

## `xmcp repo import`

nhập dự án từ config.json của X-Launch

| Tham số | Mô tả |
|---|---|
| `--no-color` | tắt màu trong trợ giúp |
| `--config` |  |

## `xmcp inbox`

xem tin chưa xác nhận của một AI (không đánh dấu đã đọc)

| Tham số | Mô tả |
|---|---|
| `--no-color` | tắt màu trong trợ giúp |
| `agent` |  |
| `--repo` |  |

## `xmcp handoff`

bàn giao

| Tham số | Mô tả |
|---|---|
| `--no-color` | tắt màu trong trợ giúp |

## `xmcp handoff show`

xem bản bàn giao mới nhất của repo

| Tham số | Mô tả |
|---|---|
| `--no-color` | tắt màu trong trợ giúp |
| `repo` |  |
| `--task` |  |
