# X-MCP

Máy chủ MCP cục bộ cho một máy làm việc: nối AI với AutoCAD và Revit, cho các AI CLI khác hãng nhắn cho nhau, và giữ ngữ cảnh khi AI này bàn giao việc cho AI kia giữa các repo.

**Trạng thái (2026-12-19): hub chạy được (nhắn tin, bàn giao, claim, CAD đọc/ghi có kiểm soát). Chưa thử trên Revit.**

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

Mở client **trong thư mục repo** sau khi đặt token của đúng client đó vào biến `XMCP_TOKEN`:

- Claude Code: đọc `.mcp.json` (hai máy chủ `xmcp` và `xmcp-cad`); lần đầu nó hỏi tin cậy máy chủ.
- Codex CLI: đọc `.codex/config.toml` (thư mục phải được Codex tin cậy).
- Antigravity: chưa xác minh đọc token từ biến môi trường; in mẫu bằng `python -m xmcp config antigravity` rồi dán token vào file cấu hình riêng (đừng commit).

Đọc bản vẽ không cần AutoCAD: đặt `XMCP_DXF_DIR` trỏ tới thư mục chứa file `.dxf` rồi dùng app `dxf`. Với AutoCAD thật cần Dhcb-Tools bridge đang chạy; kiểm bằng `python -m xmcp doctor`.

## Bàn giao độc quyền một nhánh (nhiều máy)

Dùng **một hub X-MCP chung**, các máy dùng checkout Git riêng và cùng một slug repo trên hub. Mỗi phiên dùng token XMCP riêng. Không đặt SQLite hoặc thư mục `.git` trên ổ chia sẻ. Máy khác có thể nối tới hub qua đường hầm riêng được quản trị viên thiết lập; hub vẫn chỉ nghe loopback. Không mở cổng hub ra Internet.

Nối thêm MCP HTTP `http://127.0.0.1:8930/mcp/branch` (hoặc cổng loopback của đường hầm), cùng cơ chế Bearer token với `/mcp`. Tool `branch_work` nhận `repo`, `branch` (tên ngắn), và `action`:

1. `status` xem ai đang giữ, thời điểm hết hạn (Unix giây) và checkpoint gần nhất; không trả mã quyền giữ. `acquire` lấy quyền khi nhánh chưa có người giữ, đã nhả hoặc hết hạn. Cất riêng `lease_id` trả về cho đúng phiên. Đừng commit hoặc gửi mã này trong bản bàn giao.
2. Phiên giữ dùng `renew` với `lease_id` mỗi 30 giây khi chạy với TTL mặc định 120 giây (TTL cho phép 30–600 giây; nếu chọn giá trị khác, gia hạn sớm hơn). Client tự lập nhịp; hub không tự chạy agent. Mất gia hạn hoặc `check` bị từ chối thì dừng ghi/chuyển sang chỉ đọc.
3. Sau khi đã lưu commit trên kho Git chung, gọi `checkpoint` với `lease_id`, `checkpoint_sha` đầy đủ và `checkpoint_note` (việc còn lại, test đã chạy). Hub lưu SHA do người giữ báo, **không xác minh commit đã lên Git**; phiên nhận phải fetch và kiểm tra trước khi tiếp tục. Không ghi token, mật khẩu hoặc nội dung `.env` trong ghi chú.
4. Thoát bình thường: lưu checkpoint, gọi `release`, rồi phiên mới chủ động gọi `acquire`. Nếu máy mất kết nối, chờ hết TTL rồi mới nhận. Mã cũ không dùng lại được, kể cả khi cùng tài khoản nối lại. Chỉ phần đã đồng bộ mới chuyển được; file chưa đồng bộ vẫn nằm ở máy cũ.

### Tự báo còn sống theo vòng đời tiến trình

Khi hub đã chạy và máy này có token XMCP riêng, mở Claude Code từ đúng checkout bằng:

```sh
xmcp branch-run --repo owner/repo --branch xmcp/handoff -- claude
```

Dùng `--port` nếu nối qua cổng khác trên loopback, chẳng hạn đường hầm riêng. Launcher chỉ khởi động chương trình sau khi lấy được quyền. Khi tiến trình còn chạy, launcher tự gia hạn mỗi 30 giây với hạn 120 giây. Thoát mã 0 thì nhả ngay nếu không còn lần ghi chờ. Nếu gia hạn lỗi, launcher dừng tiến trình con mà nó mở và không nhả sớm; mất điện, ngắt và thoát lỗi cũng chờ hub hết hạn. Launcher không bảo đảm dừng mọi tiến trình con tách rời; cổng ghi GitHub vẫn kiểm mã giữ nhánh tại hub.

Launcher không tự mở tài khoản khác, không tự đẩy commit và không lưu phiên Claude. Trước khi thoát sạch, phiên phải tự đồng bộ commit và ghi checkpoint nếu muốn bàn giao. Nếu dùng tool trong tiến trình con, lấy mã giữ từ `XMCP_BRANCH_LEASE_ID` mà không in ra. Tiến trình giữ token XMCP của chính nó, không nhận token cài đặt GitHub App qua launcher.

### Ghi lên GitHub có kiểm quyền (tùy chọn, mặc định tắt)

Dùng một nhánh thử nghiệm cố định, ví dụ `xmcp/handoff`, **không dùng nhánh chính**. Chủ repo tạo nhánh trước, cấu hình [ruleset hạn chế cập nhật](https://docs.github.com/en/repositories/configuring-branches-and-merges-in-your-repository/managing-rulesets/available-rules-for-rulesets#restrict-updates) đúng nhánh và chỉ cho **một GitHub App** ghi. Không cấp đường ghi trực tiếp cho các phiên, CI khác hay quản trị viên trong thử nghiệm. Một hub duy nhất giữ DB trên đĩa cục bộ; quyền hệ điều hành của tài khoản chạy hub bảo vệ DB và thông tin đăng nhập (không cùng tài khoản hệ điều hành với các agent). Không phục hồi DB cũ trong khi App còn khả năng ghi.

Đặt `XMCP_BRANCH_PUBLISH_TARGET=owner/repo:xmcp/handoff`, `XMCP_BRANCH_PUBLISH_AGENTS=agent-a,agent-b` (tên trong sổ XMCP), và cấp `XMCP_GITHUB_INSTALLATION_TOKEN` **trong tiến trình hub**, từ [GitHub App installation](https://docs.github.com/en/apps/creating-github-apps/authenticating-with-a-github-app/authenticating-as-a-github-app-installation) giới hạn đúng repo. Hub không tự gia hạn token. Agent đưa commit lên nhánh tạm của mình, rồi gọi `branch_publish_commit` với `lease_id`, `expected_sha` và `target_sha`. Hub đọc HEAD, đòi đúng `expected_sha`, rồi cập nhật ref [fast-forward, không force](https://docs.github.com/en/rest/git/refs#update-a-reference). GitHub không cung cấp trường CAS SHA cũ cho PATCH này: **ruleset và chỉ một đầu ghi là điều kiện bắt buộc**, không chỉ là khuyến nghị. GitHub cũng phải chặn tác nhân khác thay đổi/xóa nhánh trước khi thử.

Hub ghi sổ trước khi gửi yêu cầu. Chừng nào còn lần ghi chưa rõ kết quả thì không cấp lượt khác, kể cả lượt cũ hết hạn. Không tự thử lại. Quản trị viên có thể chạy `xmcp branch-reconcile MÃ_LẦN_GHI` ngay trên máy hub; lệnh chỉ mở khóa nếu API xác nhận HEAD đúng SHA đích. Nếu chưa thấy SHA đích, giữ nguyên khóa, đối soát qua GitHub hoặc chuyển sang nhánh thử nghiệm mới theo quyết định của quản trị viên; không xóa dòng đang chờ để tiếp tục ghi. Tool không đổi quyền GitHub hay dịch chuyển tài khoản Claude; `claim` vùng file và `handoff_accept` cũ không cấp quyền giữ nhánh này.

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
