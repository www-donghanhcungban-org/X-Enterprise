# ADR-0001: Hub chạy trên Windows (phương án C)

- Trạng thái: chấp nhận (2026-12-19), do chủ dự án đồng ý gợi ý của `xmcp doctor`.
- Liên quan: `T-003`, kế hoạch K-01…K-14, `docs/plans/2026-12-18-ke-hoach-phat-trien.md`.

## Bối cảnh

Kết quả `xmcp doctor --json` trên máy thật (2026-12-19, Windows 11, Python 3.15.2):

- AutoCAD 2022 và 2026 đã cài; Dhcb-Tools có bundle AutoCAD và file token bridge; chưa có add-in Revit 2027.
- Bridge Dhcb-Tools lắng nghe `127.0.0.1:8766` (AutoCAD) và `8765` (Revit) trên Windows; lúc đo chưa mở AutoCAD nên cả hai từ chối kết nối.
- AI CLI nằm trên Windows: `claude`, `codex`, `agy`, `gemini` (`hermes` chưa chạy được `--version`).
- Mọi nhánh đã chạy thật (hub, Codex CLI nói chuyện qua hub) đều ở Windows.

## Quyết định

Hub (`xmcp serve`) chạy **trên Windows**, nghe `127.0.0.1:8930`. Token hub và token bridge đọc từ file/biến môi trường của người dùng Windows lúc chạy (`%APPDATA%\DHCB\bridge-token.txt`), không ghi log, không commit.

## Lý do

1. Bridge chỉ nghe loopback của Windows; hub cùng máy chủ thì không cần cầu mạng.
2. Không thêm lớp WSL (mạng mirrored, đổi đường dẫn) vào đường đi của lệnh ghi CAD.
3. Kho SQLite một tiến trình ghi, ở `%LOCALAPPDATA%`.

## Hệ quả và đường lùi

- AI CLI chạy trong WSL chỉ nối được nếu bật chế độ mạng mirrored của WSL; nếu không, chạy lại `xmcp doctor` trong WSL và mở ADR mới (hub thứ hai hoặc cầu).
- `T-033`/`T-045` (CAD qua WSL) được hoãn tới khi có nhu cầu WSL thật.
- Đổi vị trí hub sau này không mất dữ liệu: kho là một file SQLite, sao chép được; client chỉ đổi URL (`xmcp config`).
