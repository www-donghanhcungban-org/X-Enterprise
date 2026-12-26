# Rà thay đổi X-Enterprise ngày 26/12/2026

So sánh `807ccf1..8e86817` và các thay đổi trong đợt này. Phát hiện mới gồm 0 đỏ, 2 cam và 1 xanh. Đã xử lý theo [D-042](../autopilot/DECISIONS.md). Xem mã commit trong [sổ audit](AUDIT-STATUS.md).

## Phát hiện và xử lý

1. **AUD-DATA-011**. Trên SQLite trong bộ nhớ, gửi cùng tin, AI và khóa vào ngày 0 rồi ngày 8, không thêm khóa khác. Trước sửa nhận hai ID bằng 1, chỉ có một tin. Đổi nội dung gây `IdempotencyError`. Rà độc lập tái hiện cùng kết quả. Bài cũ chỉ kiểm khi một khóa khác dọn kho. Nay ba thao tác kiểm hạn trong giao dịch, tính từ giây UTC đã lưu. Đúng 7 ngày được dùng lại khóa. Trước đó vẫn từ chối nội dung khác. Không đổi lược đồ.
2. **AUD-DOC-001**. Đăng ký tài khoản thử với quyền ghi CAD, chạy lại không cờ. Rà độc lập bằng `_register` trong bộ nhớ cho thấy cả hai lần đều giữ `cad_write=1`. README đã nêu cách kiểm và thu hồi riêng, cùng giới hạn của `create-all`.
3. **AUD-XFEAT-008**. Thử lại bàn giao hai lần với `cmd` trả cùng ID. Đổi sang `check_name` làm thay đổi yêu cầu gốc. Giữ tương thích với khóa đã lưu và ghi rõ điều kiện thử lại.

## Kiểm tra

- `python .xtemplates/scripts/xt.py audit plan` trả 0, 618 tệp. Rà bổ sung SQLite và Avalonia vì công cụ không nhận ra hai phần này. Chưa xác minh giao diện thật, toàn bộ hook, lịch sử bí mật hay phụ thuộc. Gitleaks và pip-audit không được phát hiện. Giữ mốc cũ cho các nhóm chưa rà đủ.
- Blueprint còn 0 MUST mở. Đối chiếu runbook với BASE-DOC-004 và PRF-CLI-001, test xác thực với BASE-ERR-010, giấy phép MIT với BASE-REPO-004. Chưa kiểm mọi mã thoát CLI.
- Hai ca hết hạn đỏ trước sửa. Chạy trong môi trường ảo từ gốc repo, bộ sau trả 0 với 52 bài. Coverage riêng `src/xmcp/idempotency.py` đạt 32/32 câu lệnh và 8/8 nhánh.

```powershell
python -m coverage run -m unittest tests.test_idempotency.RetentionTest tests.test_idempotency.IdempotencyTest.test_malformed_keys_are_rejected_not_ignored tests.test_messages tests.test_claim tests.test_auth tests.test_release.ReleaseTest.test_release_documents
python -m coverage report -m src/xmcp/idempotency.py
```

- Ruff check, format và mypy trả 0. Ba thao tác thiếu khóa trước đây mỗi thao tác gọi `fingerprint` một lần, nay tổng số lần gọi bằng 0 theo test. Chỉ 3 trong 13 bài của lớp IdempotencyTest cần khởi tạo Git. Chưa đo mức tăng tốc.
- Lần đầu Windows chặn thư mục tạm và signal pipe. Sau khi cấp quyền, `python scripts/check_project.py --framework doctor` trả 0. Còn cảnh báo SC-06 về cấu hình L3. Chưa xác nhận lại `release-check` để phát hành.
- Gate đầy đủ cho commit phát hiện hai cụm từ bị mất trong SECURITY.md. Đã khôi phục cảnh báo về sudo và issue công khai. Chạy lại `python scripts/check_project.py --framework gate-fast` trả 0 với 653 bài hub, 154 bài launcher, 21 bài Office, độ phủ hub 99% và hai truy vấn định tuyến đạt.
