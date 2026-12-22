# ADR-0006 · Explorer và trình duyệt tệp nhiều tab

Ngày 23/12/2026 · D-028 · Áp dụng cho `desktop/`

## Bối cảnh

Chủ dự án cần một trình duyệt tệp mở nhiều tab như Explorer, đổi tên ứng dụng desktop thành Explorer, và muốn mọi tính năng chạy ngay trong ứng dụng của dự án thay vì thêm ứng dụng rời. Giao diện phải tận dụng khu vực trên cùng.

## Quyết định

1. Đặt trình duyệt tệp thành trang **Tệp** trong ứng dụng Avalonia có sẵn, cạnh trang **Trò chuyện**.
2. Tên hiển thị là Explorer, tệp chạy là `X-Explorer.exe`. Trùng tên `explorer.exe` làm người dùng nhầm tiến trình và dễ bị phần mềm diệt virus coi là giả mạo. Không gian tên mã và thư mục dữ liệu giữ nguyên để không mất hội thoại cũ.
3. Một thanh duy nhất trên cùng chứa nút thanh bên, chuyển trang, tab và nút cửa sổ. Thao tác theo mục đang chọn nằm ở thanh trạng thái phía dưới, nên danh sách không bị đẩy xuống khi chọn.
4. Chép, chuyển và xoá gọi `SHFileOperationW` của Windows. Tiến độ, hỏi trùng tên và Thùng rác do Windows lo.

## Phương án đã loại

| Phương án | Lý do |
|---|---|
| Thêm vào AI-Launch | AI-Launch chạy trong trình duyệt web, phải mở API đọc và xoá tệp qua HTTP cục bộ |
| Nhúng ứng dụng Files | Là ứng dụng WinUI riêng, trái yêu cầu không có ứng dụng rời |
| Thanh tab nằm dưới thanh tiêu đề | Mất thêm một hàng ở mọi trang mà không thêm thông tin |
| Tự viết chép và xoá tệp | Phải làm lại tiến độ, hủy giữa chừng, trùng tên và Thùng rác, sai là mất dữ liệu |

## Hệ quả

- Chép, chuyển và xoá chỉ chạy trên Windows. Phần duyệt, lọc và đổi tên chạy được trên Linux để CI kiểm.
- Bản phát hành được biên dịch sẵn và không nén. Trên máy phát triển, cửa sổ hiện sau 0,57 giây thay vì 1,5 giây, bộ nhớ giảm từ 375 MB xuống 331 MB, tệp tăng từ 53 MB lên 172 MB.

Đường lùi là hoàn nguyên PR này. Tệp cài đặt cũ vẫn đọc được vì trường mới bị bỏ qua.
