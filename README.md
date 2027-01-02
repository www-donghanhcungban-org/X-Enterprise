# X-Enterprise

[Ứng dụng desktop](desktop/README.md) gồm Tệp, Trò chuyện, Studio và X-Launch. Chọn trang rồi bấm **↗** để chạy độc lập. Với [X-Typing](desktop/README.md#gõ-tiếng-việt), bấm **↗** cạnh bộ gõ trong ô chat.

X-MCP là hub cục bộ để tra hồ sơ Office, đọc và ghi CAD có kiểm soát, nhắn tin và bàn giao giữa các AI. Đã thử trên AutoCAD 2026. Revit chưa được kiểm chứng.

[Tiến độ](PROGRESS.md) · [CLI](docs/cli-reference.md) · [Tool MCP](docs/mcp-reference.md) · [Cấu hình](.env.example) · [Nâng cấp và phục hồi](docs/ops/RUNBOOK.md) · [Bảo mật](SECURITY.md)

## Cài một file (Windows + AutoCAD 2026)

Đóng AutoCAD và chạy bộ cài từ Releases bằng tài khoản thường. Đến 0.6.0 dùng `XMCP-Setup-<phiên bản>.exe`. Bản kế tiếp dùng `X-Enterprise-Setup-<phiên bản>.exe`. Bộ cài chưa ký nên SmartScreen có thể cảnh báo. Không cần cài riêng Python hoặc .NET.

- AutoCAD tự nạp tab **X-MCP** từ `ApplicationPlugins`.
- Hub và desktop ở `%LOCALAPPDATA%\XMCP`. Tác vụ `XMCP-Hub` tự chạy khi đăng nhập và khởi động lại khi lỗi.
- Dùng `.\python\python.exe -m xmcp` thay `xmcp` trong thư mục cài. Gỡ qua **Apps** của Windows. Dựng bộ cài bằng `scripts\build-installer.py` với Python 3.15.2.

## Bắt đầu nhanh (máy mới: clone là dùng được)

Cần Git và Python 3.13 trở lên. Trên Windows, đặt clone chính ở `Repo/Repo/` và worktree ở `Repo/Repo-nhanh/`.

```powershell
git clone https://github.com/www-donghanhcungban-org/X-Enterprise X-Enterprise/X-Enterprise
cd X-Enterprise/X-Enterprise
python -m venv .venv
.venv/Scripts/python.exe -m pip install -e .
.venv/Scripts/python.exe -m xmcp serve
```

Giữ cửa sổ mở. Hub mặc định nghe `127.0.0.1:8930`. Với [LAN](docs/specs/X-Enterprise.md), thay IP mẫu trong `xmcp serve --host 192.168.10.20` bằng IP máy chủ. **HTTP không mã hóa token. Chỉ dùng LAN tin cậy hoặc VPN.**

## Kết nối AI

Trong terminal khác, kích hoạt môi trường ảo. Chọn một cách cấp token cho mỗi AI. AI mới mặc định chỉ đọc CAD. Thêm `--cad-write` nếu cần ghi, luôn xem trước và duyệt trước khi ghi. **Chạy lại `setup` không kèm cờ vẫn giữ quyền ghi đã cấp.** Kiểm bằng `xmcp token list`. Thu hồi riêng bằng `xmcp token grant codex --revoke` (thay `codex` bằng tên AI).

- `xmcp setup codex` ghi hai máy chủ vào `~/.codex/config.toml` và đặt `XMCP_TOKEN_CODEX` ở mức người dùng Windows. Mở lại terminal. Codex cũng đọc `.codex/config.toml` trong repo tin cậy.
- `xmcp setup antigravity` lưu bí mật ở `~/.gemini/config/mcp_config.json` (đường dẫn Windows chưa xác minh). Cấu hình tay bằng `xmcp config antigravity`. Không commit token.
- Hai lệnh `setup` hỗ trợ `--dry-run`, sao lưu một lần vào `*.xmcp-bak` và không in token. **Chạy lại sẽ vô hiệu token cũ.**
- Để tự cấu hình, `xmcp token create-all` bỏ qua AI đã có và chỉ in token mới một lần. Lưu riêng vào `XMCP_TOKEN_CLAUDE_CODE`, `XMCP_TOKEN_CODEX` và `XMCP_TOKEN_ANTIGRAVITY`. Claude Code đọc `.mcp.json` và hỏi tin cậy lần đầu. Hook `prime` dùng token Claude cho `XMCP_TOKEN`, biến chung của `prime|precommit|stdio|branch-run`.

## Khởi động từ mã nguồn

Để phát triển, chạy từ gốc clone sạch. Cần .NET SDK 10 cho kiểm thử add-in. Trên Linux thay `.venv/Scripts/python.exe` bằng `.venv/bin/python`.

```powershell
python -m venv .venv
.venv/Scripts/python.exe -m pip install --only-binary=:all: --require-hashes -r requirements/build.txt -r requirements/dev.txt
.venv/Scripts/python.exe -m pip install --no-index --no-build-isolation -e ".[dev]"
.venv/Scripts/python.exe -m pip check
.venv/Scripts/python.exe -m xmcp doctor --json
.venv/Scripts/python.exe scripts/check_project.py
dotnet restore addin/tests/XmcpPure.Tests --locked-mode
dotnet test addin/tests/XmcpPure.Tests --no-restore --nologo
```

Trên Windows, `python scripts/setup_windows.py` thay bốn lệnh cài đầu tiên và tạo thêm `.venv/bin` cho cổng commit. Chạy một lần trong mỗi clone hoặc worktree mới.

Chạy `python -m xmcp serve` trong môi trường ảo. Xem ví dụ bằng `xmcp --help`, bỏ màu với `--no-color` hoặc `NO_COLOR=1`. `xmcp --version` kèm commit và ngày nếu có dữ liệu Git, bản cài nhúng ghi ngày dựng UTC.

## X-Launch trên Windows

Mở [desktop](desktop/README.md#trang-x-launch) từ Start hoặc `xmcp launcher open`. Nếu dùng mã nguồn, dựng desktop trước. Lấy HOME bằng `wsl.exe -d Ubuntu -- printenv HOME` rồi thay đường dẫn mẫu.

```powershell
xmcp launcher sync --home Ubuntu /home/user
xmcp repo list
```

Lặp `--home DISTRO HOME` cho mỗi distro dùng `~`. Chạy lại khi thêm dự án vào `%APPDATA%\AI-Launch\config.json`. Sync nhận cả hai cấp thư mục, giữ đường dẫn đã nhập, không chạy lệnh cấu hình hay xóa repo. Mã 2 báo có mục lỗi, các mục hợp lệ vẫn được nhập.

## Tra cứu và bàn giao

- [Hồ sơ MEP](x-workspaces/projects/README.md) · [Office](office/README.md) · [Bộ nhớ theo phạm vi](launcher/README.md#bộ-nhớ-dài-hạn) · [Giới hạn mã hóa](docs/adr/0004-bo-nho-dpapi.md).
- Đặt `XMCP_DXF_DIR` cho app `dxf` đọc ngoại tuyến. AutoCAD 2026 cần [add-in X-MCP](addin/README.md), Revit chỉ dùng qua [X-MEP](docs/adr/0010-x-mep-revit-bridge.md). Kiểm bằng `xmcp doctor`.
- `handoff_write` nhận `verification=[{"check_name":"Kiểm thử CLI","exit_code":0}]` và thời gian `at` tùy chọn. Hub chỉ lưu kết quả. `cmd` cũ dùng khi thiếu `check_name` và có thể kích hoạt hook. Khi thử lại với cùng `idempotency_key` trong 7 ngày, giữ nguyên cả tên trường và giá trị. `snapshot=true` ghi vào `.git` repo khác, mặc định tắt. Chủ máy bật bằng `XMCP_ALLOW_SNAPSHOTS=1` khi mở hub.

## Kho block MEP

`cad_block_catalog` trên `/mcp/cad` tra 42 phụ kiện và 12 ống OG, NN, OD khi AutoCAD đóng. Lọc bằng `he`, `nhom`, `search`, thêm `include_rules` để xem quy tắc. Xem [nguồn Apache-2.0](src/xmcp/data/kho_block_mep/NGUON.md), `tools/kho-block-mep/` và [lệnh chèn block](addin/README.md).

## Giữ độc quyền một nhánh (nhiều máy)

Một hub chung, mỗi phiên một token, hub nghe loopback hoặc IP LAN được chọn. Đây là lời hứa phối hợp, **không phải quyền ghi Git**: hub không đẩy gì lên GitHub.

```sh
xmcp branch-run --repo owner/repo --branch xmcp/handoff -- claude
```

Launcher lấy quyền rồi mới mở chương trình, tự gia hạn mỗi 30 giây (hạn 120 giây), thoát mã 0 thì nhả ngay. Gia hạn lỗi thì dừng tiến trình con và không nhả; thoát lỗi hay mất điện thì chờ hết hạn. Mã giữ nằm ở `XMCP_BRANCH_LEASE_ID` của tiến trình con, không in ra.

Tool `branch_work` ở `/mcp/branch` (`status`, `acquire`, `renew`, `checkpoint`, `release`): `checkpoint` lưu SHA và ghi chú do người giữ báo (hub không kiểm commit đã lên Git; phiên nhận phải fetch và kiểm). Lượt mới vô hiệu mã lượt cũ. Không đặt SQLite hay `.git` trên ổ chia sẻ.

## Đọc gì trước

- [Bóc khối lượng ống gió từ AutoCAD sang Excel](docs/ops/duct-takeoff.md)

[Kế hoạch đề xuất](docs/plans/2026-12-18-ke-hoach-phat-trien.md) · [Nghiên cứu nền](docs/research/2026-12-18-nghien-cuu-x-mcp.md) · [Báo lỗi](https://github.com/www-donghanhcungban-org/X-Enterprise/issues). Đóng góp qua PR kèm kiểm thử. Báo lỗ hổng qua [kênh riêng](SECURITY.md).

## Lịch sử repo

Công cụ điều phối CLI theo DAG trước 2026-12-18 còn ở commit `2fd4801`.

## Giấy phép

[MIT](LICENSE).
