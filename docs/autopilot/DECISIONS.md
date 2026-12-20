# Nhật ký quyết định tự duyệt

> Ghi bởi `xt.py loop decide`. Phiên chính tự duyệt điểm quyết định theo tiêu chí chất lượng cuối (`LOOP-STOP-018`, ADR-0008 của khung). Người xem lại bất cứ lúc nào; đổi ý → quyết định mới ghi "thay D-NNN", không sửa mục cũ. Chủ dự án quyết đề xuất "Khi chạy thật" bằng `xt.py loop decide-prod` (mục mới), không đổi nhãn dòng cũ.

### D-001 · 2026-12-20T01:15:15+00:00 · Kiểm bảo toàn phần tử khi dọn DWG ở đâu?

- Phương án: (1) Chỉ đếm tổng sau khi lưu · (2) So handle, layout và loại trong giao dịch trước khi commit
- Chọn: So handle, layout và loại trong giao dịch trước khi commit
- Lý do (tiêu chí chất lượng cuối): T053 mất Line và thêm Polyline. So định danh bắt cả thay thế bằng phần tử cùng loại, còn có thể huỷ giao dịch.
- Đường lùi: Revert PR và tạm dừng dọn hàng loạt
