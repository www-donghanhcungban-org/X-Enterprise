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

Tool này thực thi độc quyền **tại hub**, không khóa editor hoặc GitHub. Muốn chặn đẩy trực tiếp cần ruleset và một dịch vụ ghi riêng: dịch vụ phải kiểm quyền và tuần tự hóa đổi quyền với thao tác đẩy để tránh một lệnh đang chạy chen qua lúc bàn giao. Bản này không bật ruleset, không cung cấp dịch vụ push, không chuyển phiên hay thông tin đăng nhập AI. `claim` vùng file và `handoff_accept` cũ không cấp quyền giữ nhánh này.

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
