# X-MEP từ bản vẽ đến hồ sơ bàn giao

T-128 · [Bridge Revit riêng, D-070](../adr/0010-x-mep-revit-bridge.md). Kiểm phiên, vùng chọn, đoạn tuyến và giá đỡ qua X-MCP trước và sau Undo. Bước ghi tiếp theo cần xem trước, duyệt và kiểm lại tài liệu cho từng lệnh Kéo tuyến, Đặt giá đỡ và Phát hành. Không lấy kết quả lệnh Dhcb-Tools thay cho X-MEP.

[Lộ trình X-Enterprise](2026-12-28-x-enterprise.md) · [Tiến độ T-122–T-128](../autopilot/PLAN.md#x-mep) · [Thiết kế D-063](../adr/0009-x-mep.md)

Tại `f370303`, T-122–T-127 đã được đánh dấu hoàn thành phần triển khai. **T-128 còn mở.** Bước tiếp theo là chạy cùng một bộ hồ sơ mẫu trên AutoCAD 2026 và Revit 2024, rồi đối chiếu báo cáo với đáp án độc lập. Giữ riêng hồ sơ ký 0.7.0 và kết quả thử nội bộ X-MEP.

## Trình tự thực hiện

| Mốc và công việc | Đầu vào và thao tác | Điều kiện chuyển bước |
|---|---|---|
| 0.8.0 · T-122–123 · AutoCAD | Dựng EXE và ZIP, so DLL, manifest và MIT. Tra đủ 72 lệnh. Chạy XE_XUATKL trên DWG mẫu có đoạn 1.000 mm, đổi đơn vị rồi chạy lại. | Đọc đủ năm sheet, đúng 1 m ở mẫu chuẩn. Báo sai đơn vị, giữ nguyên DWG. Giao XLSX cùng mã băm cho bước kiểm nguồn. |
| 0.9.0 · T-124–125 · Revit và Excel | Nạp hai manifest trên máy thử. Dùng bản sao RVT có family cũ, dựng tuyến và giá đỡ, thử thiếu tầng, chạy lại và Undo. Đối chiếu XLSX với từng đoạn theo T-108–113. | Cảnh báo tầng thiếu, không đặt trùng. Kiểm đơn vị, công thức và tổng. Chuyển dòng thiếu handle sang rà tay. Lưu sai khác M1–M4 cùng vị trí nguồn. |
| 0.10.0 · T-126 · Publish | Chọn hai sheet khác Rev. Xem trước rồi xuất PDF và DWG. Kiểm mặc định A3, nét in, Layer, tên trùng, hủy giữa chừng và đích bị khóa. | So thứ tự, số trang, khổ, Rev và tên tệp. Mở lại DWG đã xuất. Khi lỗi phải giữ kết quả cũ và mô hình nguồn. |
| 0.11.0 · T-127 · Tra cứu và quyền | Đóng AutoCAD, tìm lệnh cục bộ, thử tên ngoài danh mục. Thu hồi quyền giữa lúc đọc và trả kết quả. Thử lại khi tắt mạng. | M6 đạt khi nguồn còn quyền dùng được ngoại tuyến và nguồn mất quyền biến mất cả trong trích dẫn. Lệnh ghi qua bridge phải xem trước, được duyệt và kiểm lại bản vẽ. |
| 0.12.0 · T-128 · Bàn giao | Chạy M1–M6 trên cùng bộ mẫu. Giao gói và nguồn được phép cho người thứ hai. Thử bàn phím, hai cửa sổ, DPI 100/150/200% và dữ liệu rỗng. | Người nhận truy được từng dòng tới nguồn, không tự duyệt ghép sai. Lưu thời gian, kết quả phục hồi và các ca còn lỗi theo mục 5 của lộ trình. |

## Các ca phải thử lại trước khi đóng T-128

1. Kỹ sư MEP lập đáp án trước khi chạy [mẫu đối soát](demo-mep.md). Kiểm riêng dòng đơn có tổng lệch 0,001 m và bảng không có DIM thẳng nhưng tổng khác 0. Cả hai phải bị từ chối. Giữ ca nhiều dòng làm tròn độc lập để tránh báo sai.
2. Theo [T-129 và T-130](../autopilot/PLAN-harden-mep.md), chạy M5 khi hủy, mất kết nối và hai tiến trình cùng xuất. So mã băm đầu vào và tệp cũ, kiểm chỉ có một kết quả hoàn chỉnh. Chạy M6 với quyền dự án và token thử bị thu hồi riêng từng trường hợp.
3. Với mỗi cặp phiên bản liền kề trong [bảng nâng cấp](../bang-chung/x-mep/README.md#nghiệm-thu-từng-phiên-bản), sao lưu cấu hình và bundle, nâng cấp, mở lại mẫu rồi quay lui. Đóng Autodesk trước khi phục hồi. Chỉ gỡ manifest của lần thử, giữ thư mục Addins dùng chung.
4. Ghi vào [hồ sơ bằng chứng](../bang-chung/x-mep/README.md) phiên bản ứng dụng, commit, mã băm gói và nguồn, lệnh, đáp án, kết quả thực tế và đường dẫn tệp. Thiếu môi trường hoặc sai kết quả thì ghi rõ ca chưa đạt và giữ T-128 mở. Khi đủ bằng chứng, cập nhật PLAN và chạy G7 trên đúng commit ứng viên.
