# Kiểm kê trước khi chuyển hồ sơ vào x-workspaces

`xmcp xdata inventory` chỉ đọc. Lệnh không sao chép, không đổi đăng ký phạm vi và không tạo thư mục. Đây là bước đầu của [đổi nơi lưu và chuyển từ dữ liệu cũ](../plans/2027-01-01-x-data.md#3-đổi-nơi-lưu-và-chuyển-từ-dữ-liệu-cũ). Chưa có lệnh chuyển.

## Chạy

Chỉ chủ máy chạy, trên Windows, khi kho x-workspaces đã được thiết lập trong ứng dụng. Đóng tài liệu đang sửa trước khi chạy.

```powershell
xmcp xdata inventory > kiem-ke.json
```

Tệp kết quả có tên tệp của mọi dự án và đường dẫn nguồn cũ. Lưu ở nơi chỉ tài khoản của bạn đọc được, không gửi cho AI và không đưa vào repo.

| Mã thoát | Nghĩa |
|---|---|
| 0 | Không thấy xung đột, `copy_allowed` là `true` |
| 1 | Có xung đột, xem `problems` |
| 2 | Không kiểm kê được: chưa có kho, kho không khớp hoặc bị đổi trong lúc chạy |

## Phạm vi kiểm kê

- **Nguồn cũ** chỉ là thư mục `office` và `projects/<mã>` mà hub đã ghi nhận khi đăng ký phạm vi. Lệnh không nhận đường dẫn gõ tay. Hồ sơ chưa từng đăng ký thì không xuất hiện.
- **Kho đang dùng** gồm `Projects`, `Office`, `Library` và `Exports`. `Models`, `Knowledge`, `Temp` và `Backups` không nằm trong bản kê.

## Đọc kết quả

| Trường | Nội dung |
|---|---|
| `scopes` | Từng phạm vi đã đăng ký: `current` đã ở trong kho, `legacy` cần chuyển, `missing` không thấy nguồn, `overlap` nguồn lồng với kho. Kèm quyền đã cấp và `bound` (đã gắn với kho hiện tại) |
| `unregistered_projects` | Thư mục dự án trong kho chưa đăng ký phạm vi |
| `vault_files`, `legacy_files` | Đường dẫn tương đối, số byte, SHA-256. `target` là `absent`, `same` hoặc `different` so với kho |
| `copy_bytes`, `required_bytes`, `free_bytes` | Dung lượng cần chép, cần có kèm 10% dự phòng, và còn trống |
| `problems` | Lý do không được chép |

Các trường hợp chặn việc chép: đích đã có nội dung khác, tài liệu Office đang mở, tệp đang được ghi, liên kết (kể cả liên kết cứng), tên không hợp lệ trong kho (gồm tên bắt đầu bằng dấu chấm), thư mục không đọc được, mã dự án sai, thiếu chỗ trống. Sửa ở nguồn rồi chạy lại.

Kết quả đúng tại thời điểm chạy. Bước chép phải khóa ghi và đối chiếu lại từng tệp.
