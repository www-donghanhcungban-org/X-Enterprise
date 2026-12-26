# X-MCP

[Đặc tả X-Enterprise và hướng dẫn LAN](docs/specs/X-Enterprise.md) · Mặc định hub nghe trên máy này. Để dùng mạng riêng, chạy `xmcp serve --host 192.168.10.20` với IP thật của máy chủ. HTTP không mã hóa token, chỉ dùng trên LAN tin cậy hoặc VPN.

X-MCP giúp người làm việc với AutoCAD, Revit và hồ sơ Office tra cứu dữ liệu trên máy và bàn giao công việc giữa các công cụ AI.

## Khởi động từ mã nguồn

`xmcp --help` và các lệnh con đều có ví dụ. Dùng `--no-color` hoặc đặt `NO_COLOR=1` để bỏ màu. Khi chạy từ Git, `xmcp --version` in mã commit và ngày của commit. Bộ cài Windows ghi mã nguồn và ngày dựng UTC. Gói cài qua pip thiếu thông tin Git chỉ hiển thị phiên bản.

Cần Python 3.13 trở lên và Git. Trên Windows, dùng Python 3.15.2 khi dựng bộ cài nhúng. Kiểm thử phần logic add-in cần .NET SDK 10.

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

Trên Linux dùng `.venv/bin/python` thay cho `.venv/Scripts/python.exe`. Chạy `python -m xmcp serve` trong môi trường ảo để mở hub trên `127.0.0.1:8930`. Xem [biến cấu hình](.env.example), [cách nâng cấp và phục hồi](docs/ops/RUNBOOK.md) và [giấy phép MIT](LICENSE). Đóng góp qua PR có kiểm thử hoặc [báo lỗi](https://github.com/www-donghanhcungban-org/X-MCP/issues). Báo lỗ hổng qua [kênh riêng](SECURITY.md).

Tham chiếu đầy đủ các lệnh và tham số: [docs/cli-reference.md](docs/cli-reference.md), sinh từ parser bằng `scripts/gen_cli_docs.py`.
Tham chiếu các tool MCP (tên, tham số, kiểu, mặc định): [docs/mcp-reference.md](docs/mcp-reference.md), sinh từ `tools/list` đang chạy bằng `scripts/gen_mcp_docs.py`.

## X-Launch trên Windows

**Double Folder bắt buộc cho mọi dự án Git.** Clone chính ở `Repo/Repo/`, các worktree ở `Repo/Repo-nhanh/`. Lệnh sync kiểm thư mục Git của clone chính và nhận cả đường dẫn ngoài lẫn đường dẫn trong.

X-Launch là một trang của [ứng dụng desktop](desktop/README.md#trang-x-launch). Chạy `xmcp launcher open` hoặc chọn **X-Launch** trong Start sau khi cài đặt. Khi chạy từ mã nguồn, dựng ứng dụng trước theo [hướng dẫn](desktop/README.md). Lối tắt của bản X-Launch riêng trước đây vẫn chạy.

Để đưa dự án vào sổ chung của hub, lấy HOME của từng distro bằng `wsl.exe -d Ubuntu -- printenv HOME`. Thay đường dẫn mẫu bằng kết quả thực.

```powershell
xmcp launcher sync --home Ubuntu /home/user
xmcp repo list
```

Lặp lại `--home DISTRO HOME` cho từng distro dùng dấu ngã. Lệnh đọc tên, đường dẫn và distro từ `%APPDATA%\AI-Launch\config.json` (thư mục giữ tên cũ). Chạy lại sau khi thêm dự án. Đường dẫn đã nhập được giữ nguyên, mục lỗi trả mã 2 và các mục hợp lệ vẫn được nhập. Không chạy lệnh trong cấu hình hoặc xóa repo cũ.

[Quản lý dự án MEP](workspaces/projects/README.md) · Khởi tạo nguồn, rà DWG, lọc nền Xref đã bind, in PDF và xuất hai bảng Excel theo lần chạy.

[Bộ nhớ dài hạn](launcher/README.md#bộ-nhớ-dài-hạn) · Tra cứu, duyệt và thu hồi theo phạm vi. [Mã hóa và giới hạn](docs/adr/0004-bo-nho-dpapi.md).

Máy chủ MCP cục bộ cho một máy làm việc: nối AI với AutoCAD và Revit, cho các AI CLI khác hãng nhắn cho nhau, và giữ ngữ cảnh khi AI này bàn giao việc cho AI kia giữa các repo.

**Trạng thái (2026-12-19): hub chạy được (nhắn tin, bàn giao, claim, CAD đọc/ghi có kiểm soát). Chưa thử trên Revit.**

## Ứng dụng desktop (bản mẫu)

Trình duyệt tệp, trò chuyện với model của LM Studio, Studio giọng đọc và video, cùng danh sách dự án X-Launch trong một cửa sổ native, có sẵn bộ gõ X-Typing. Xem [cách chạy và dựng](desktop/README.md).

## Cài một file (Windows + AutoCAD 2026)

Tải `XMCP-Setup-<phiên bản>.exe` ở mục Releases, đóng AutoCAD rồi chạy. Không cần quyền quản trị, không cần cài Python hay .NET.
Bộ cài chép add-in vào `ApplicationPlugins` (AutoCAD tự nạp, có tab **X-MCP**), hub (Python nhúng) và ứng dụng desktop vào `%LOCALAPPDATA%\XMCP`,
đăng ký tác vụ `XMCP-Hub` chạy ngầm không cửa sổ, tự bật khi đăng nhập và tự dựng lại khi chết. Gỡ bằng "Apps" của Windows.
Bộ cài chưa ký số nên SmartScreen có thể cảnh báo lần đầu. Token cho từng AI vẫn tạo riêng:
`%LOCALAPPDATA%\XMCP\python\python.exe -m xmcp token create-all --cad-write`. Dựng bộ cài: `scripts\build-installer.py`.

## Kho block MEP (chép từ Dhcb-Tools)

Hub mang theo kho block phụ kiện và ống MEP (ống gió OG, nước ngưng NN, ống đồng OD; 42 phụ kiện + 12 ống) ở
`src/xmcp/data/kho_block_mep/` (giấy phép Apache-2.0, nguồn ở `NGUON.md`). Tool `cad_block_catalog` của `/mcp/cad` tra danh mục
(`he`, `nhom`, `search`, kèm quy tắc nhận diện khi `include_rules`), chỉ đọc, không cần AutoCAD mở. Chèn block từ
`KHO-BLOCK-MEP.dwg` vào bản vẽ chưa làm (cần lệnh ghi mới ở add-in). Script nhận diện nằm ở `tools/kho-block-mep/`.

## Bắt đầu nhanh (máy mới: clone là dùng được)

Cần Python 3.13 trở lên. Hub chạy trên chính máy bạn, chỉ nghe `127.0.0.1`; repo không chứa token nào.

```
git clone https://github.com/www-donghanhcungban-org/X-MCP
cd X-MCP
python -m venv .venv
.venv/Scripts/python -m pip install -e .      # Linux/macOS: .venv/bin/python -m pip install -e .
.venv/Scripts/python -m xmcp token create-all --cad-write   # in token một lần; lưu lại, bỏ --cad-write nếu chỉ cho đọc
.venv/Scripts/python -m xmcp serve            # giữ cửa sổ này mở
```

Mỗi AI một biến token riêng, tên `XMCP_TOKEN_<TÊN AI>` (AI này không mượn danh tính AI kia): `XMCP_TOKEN_CLAUDE_CODE`,
`XMCP_TOKEN_CODEX`, `XMCP_TOKEN_ANTIGRAVITY`. `XMCP_TOKEN` (không hậu tố) chỉ là biến chung của `xmcp prime|precommit|stdio|branch-run`;
hook `prime` của Claude Code tự trỏ nó sang `XMCP_TOKEN_CLAUDE_CODE`.
Cấp token cho Codex hoặc Antigravity bằng một lệnh, **không in token** (AI điều phối chạy được mà không thấy token):

```
.venv/Scripts/python -m xmcp setup codex --cad-write         # bỏ --cad-write nếu chỉ cho đọc; --dry-run để xem trước
.venv/Scripts/python -m xmcp setup antigravity --cad-write
```

`setup codex` đặt `XMCP_TOKEN_CODEX` ở mức người dùng (Windows, mở lại terminal để nhận) và ghi hai máy chủ vào `~/.codex/config.toml`.
`setup antigravity` ghi token vào `~/.gemini/config/mcp_config.json` (file chứa bí mật; chưa xác minh đường dẫn này trên Windows).
Cả hai sao lưu file cũ một lần (`*.xmcp-bak`); chạy lại = đổi token, token cũ hết hiệu lực. Client khác (Grok…) chưa hỗ trợ.

Mở client sau khi có token:

- Claude Code: đọc `.mcp.json` (hai máy chủ `xmcp` và `xmcp-cad`); lần đầu nó hỏi tin cậy máy chủ.
- Codex CLI: đọc `~/.codex/config.toml` do `setup` ghi, hoặc `.codex/config.toml` của repo (thư mục phải được Codex tin cậy).
- Antigravity: `setup antigravity` ghi sẵn; hoặc in mẫu bằng `python -m xmcp config antigravity` rồi dán token (đừng commit).

Khi gọi `handoff_write`, ghi kết quả bằng tên bài kiểm, ví dụ `verification=[{"check_name":"Kiểm thử CLI","exit_code":0}]`. Có thể thêm `at` dạng chuỗi thời gian. Hub chỉ lưu thông tin này. Trường `cmd` cũ vẫn được hỗ trợ nếu không gửi `check_name`. Một số hook kiểm tra `cmd` như lệnh sắp chạy.

Ảnh chụp việc dở khi bàn giao (`handoff_write(..., snapshot=true)`) ghi vào `.git` của repo khác nên **tắt mặc định**: chủ máy bật bằng `XMCP_ALLOW_SNAPSHOTS=1` lúc khởi động hub.

Đọc bản vẽ không cần AutoCAD: đặt `XMCP_DXF_DIR` trỏ tới thư mục chứa file `.dxf` rồi dùng app `dxf`. Với AutoCAD thật cần add-in X-MCP (`addin/README.md`) hoặc Dhcb-Tools bridge đang chạy; kiểm bằng `python -m xmcp doctor`.

## Giữ độc quyền một nhánh (nhiều máy)

Một hub chung, mỗi phiên một token, hub nghe loopback hoặc IP LAN được chọn. Đây là lời hứa phối hợp, **không phải quyền ghi Git**: hub không đẩy gì lên GitHub.

```sh
xmcp branch-run --repo owner/repo --branch xmcp/handoff -- claude
```

Launcher lấy quyền rồi mới mở chương trình, tự gia hạn mỗi 30 giây (hạn 120 giây), thoát mã 0 thì nhả ngay. Gia hạn lỗi thì dừng tiến trình con và không nhả; thoát lỗi hay mất điện thì chờ hết hạn. Mã giữ nằm ở `XMCP_BRANCH_LEASE_ID` của tiến trình con, không in ra.

Tool `branch_work` ở `/mcp/branch` (`status`, `acquire`, `renew`, `checkpoint`, `release`): `checkpoint` lưu SHA và ghi chú do người giữ báo (hub không kiểm commit đã lên Git; phiên nhận phải fetch và kiểm). Lượt mới vô hiệu mã lượt cũ. Không đặt SQLite hay `.git` trên ổ chia sẻ.

## Đọc gì trước

- [Kế hoạch phát triển](docs/plans/2026-12-18-ke-hoach-phat-trien.md): phạm vi, kiến trúc, bộ tool, lộ trình 5 giai đoạn, rủi ro và 7 câu hỏi cần chủ dự án trả lời. Đề xuất, chưa duyệt.
- [Nghiên cứu nền](docs/research/2026-12-18-nghien-cuu-x-mcp.md): những gì đã có trong các repo cùng chủ, các dự án ngoài, ràng buộc kỹ thuật, và phần chưa kiểm chứng.
- [PROGRESS.md](PROGRESS.md): chỗ đang dừng và việc kế tiếp.

## Ba việc X-MCP sẽ làm

| Việc | Cách làm |
|---|---|
| AI đọc và sửa bản vẽ, mô hình trong AutoCAD và Revit | Gọi HTTP bridge sẵn có của [Dhcb-Tools](https://github.com/www-donghanhcungban-org/Dhcb-Tools); ghi thật phải qua bước xem trước |
| Các AI nhắn cho nhau | Hộp thư trong SQLite; mỗi AI một token; tin là dữ liệu, không phải lệnh |
| Bàn giao không mất ngữ cảnh | Đọc `PROGRESS.md`, PLAN và git của từng repo; bản ghi bàn giao do máy điền phần sự thật |

X-MCP không viết add-in CAD mới, không tự khởi chạy AI và không thay `PROGRESS.md`. Ngoài bridge Dhcb-Tools, hub có bridge riêng đọc DXF (`dxf_bridge.py`).

## Lịch sử repo

Trước 2026-12-18 repo này chứa một công cụ điều phối CLI AI theo DAG, không thuộc phạm vi X-MCP. Mã đó đã được gỡ và vẫn nằm trong lịch sử git tại commit `2fd4801`.

## Giấy phép

[MIT](LICENSE).
