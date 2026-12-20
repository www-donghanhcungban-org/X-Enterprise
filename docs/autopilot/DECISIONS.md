# Nhật ký quyết định tự duyệt

> Ghi bởi `xt.py loop decide`. Phiên chính tự duyệt điểm quyết định theo tiêu chí chất lượng cuối (`LOOP-STOP-018`, ADR-0008 của khung). Người xem lại bất cứ lúc nào; đổi ý → quyết định mới ghi "thay D-NNN", không sửa mục cũ. Chủ dự án quyết đề xuất "Khi chạy thật" bằng `xt.py loop decide-prod` (mục mới), không đổi nhãn dòng cũ.

### D-001 · 2026-12-20T01:15:15+00:00 · Kiểm bảo toàn phần tử khi dọn DWG ở đâu?

- Phương án: (1) Chỉ đếm tổng sau khi lưu · (2) So handle, layout và loại trong giao dịch trước khi commit
- Chọn: So handle, layout và loại trong giao dịch trước khi commit
- Lý do (tiêu chí chất lượng cuối): T053 mất Line và thêm Polyline. So định danh bắt cả thay thế bằng phần tử cùng loại, còn có thể huỷ giao dịch.
- Đường lùi: Revert PR và tạm dừng dọn hàng loạt

### D-002 · 2026-12-20T02:25:11+00:00 · Gỡ MEP nền đã bind thế nào?

- Phương án: (1) Xoá theo layer chung · (2) Lọc theo nguồn và tên, ghi DWG mới và mở lại đối chiếu
- Chọn: Lọc theo nguồn và tên, ghi DWG mới và mở lại đối chiếu
- Lý do (tiêu chí chất lượng cuối): Mẫu chứa cửa và thiết bị chung layer. Cần bảo toàn MEP chính và tránh QSAVE thay đổi phần tử.
- Đường lùi: Bỏ bản xuất và dùng bản gốc

### D-003 · 2026-12-20T02:44:18+00:00 · Đối soát khối lượng MEP theo dữ liệu nào?

- Phương án: (1) Cộng chiều dài mọi nét trên layer MEP · (2) Đọc hình học gốc, kiểm DIM độc lập, tách cảnh báo khỏi thống kê thô
- Chọn: Đọc hình học gốc, kiểm DIM độc lập, tách cảnh báo khỏi thống kê thô
- Lý do (tiêu chí chất lượng cuối): Nét biên, DIM ghi đè và block chồng làm sai khối lượng. Kiểm theo handle, không tự loại các trường hợp nghi vấn.
- Đường lùi: Dùng lại phiên bản MepClean trước kiểm hình học

### D-004 · 2026-12-20T02:54:47+00:00 · Xử lý số thứ tự lặp giữa các mặt bằng như thế nào?

- Phương án: (1) Đếm mỗi số một lần · (2) Ghép theo tiêu đề cùng tầng, số và tọa độ sau dịch, giữ riêng cặp không duy nhất
- Chọn: Ghép theo tiêu đề cùng tầng, số và tọa độ sau dịch, giữ riêng cặp không duy nhất
- Lý do (tiêu chí chất lượng cuối): Mỗi nhánh đánh lại từ 1. Tổng mặt bằng và từng hệ dùng lại nhãn. Tránh trừ các tầng riêng dù hình học giống nhau.
- Đường lùi: Dùng lại bảng chi tiết thô và tạm bỏ báo cáo ghép

### D-005 · 2026-12-20T03:05:22+00:00 · Đếm số giá treo từ block động bằng cách nào?

- Phương án: (1) Mỗi block là một bộ · (2) Đọc hình học hiện hành và kiểm mẫu lặp, báo số cặp có điều kiện
- Chọn: Đọc hình học hiện hành và kiểm mẫu lặp, báo số cặp có điều kiện
- Lý do (tiêu chí chất lượng cuối): Một tham chiếu có thể chứa nhiều vị trí. Không suy ra quy cách thi công từ hình.
- Đường lùi: Bỏ cột cặp, giữ dữ liệu hình học

### D-006 · 2026-12-20T03:44:13+00:00 · Cô lập việc bóc nhiều dự án thế nào?

- Phương án: (1) Dùng chung cad và ghi đè kết quả · (2) projects theo mã, tách nguồn và từng lần chạy có kiểm hash
- Chọn: projects theo mã, tách nguồn và từng lần chạy có kiểm hash
- Lý do (tiêu chí chất lượng cuối): Tránh nhầm tầng, giữ nguyên DWG nguồn, phát hiện kết quả cũ và tách dữ liệu khỏi Git.
- Đường lùi: Giữ nguyên cad, bỏ lệnh điều phối và dùng báo cáo đã xuất

### D-007 · 2026-12-20T05:00:57+00:00 · Ghép khối lượng MEP giữa CAD và hồ sơ khác mẫu thế nào?

- Phương án: (1) Suy số lượng từ tên block, tổng chiều dài và vị trí dòng cố định · (2) Giữ handle, vùng, hình học, cột nguồn, tham số ghép và định mức riêng theo từng lần chạy
- Chọn: Giữ handle, vùng, hình học, cột nguồn, tham số ghép và định mức riêng theo từng lần chạy
- Lý do (tiêu chí chất lượng cuối): Phân biệt ứng viên với phần kiểm được, khóa vùng lặp, báo phần còn dư hai chiều và không tự đặt định mức.
- Đường lùi: Dùng lại lần chạy cũ và cấu hình đã lưu.

### D-008 · 2026-12-20T06:34:07+00:00 · Tổ chức hub khi bổ sung VPS và ứng dụng web?

- Phương án: (1) Gắn ứng dụng vào từng VPS · (2) Tách tài nguyên, ứng dụng và liên kết triển khai theo môi trường
- Chọn: Tách tài nguyên, ứng dụng và liên kết triển khai theo môi trường
- Lý do (tiêu chí chất lượng cuối): Hỗ trợ máy dùng chung và ứng dụng nhiều máy, phân quyền độc lập
- Đường lùi: Giữ các tuyến hiện tại, tắt tích hợp mới
