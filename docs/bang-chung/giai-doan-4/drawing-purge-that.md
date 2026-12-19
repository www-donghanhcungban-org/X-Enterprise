# Bằng chứng: `drawing_purge` chạy thật trên AutoCAD 2026 (2026-12-19)

Môi trường như `layer-import-that.md`: AutoCAD 2026 thật, bản sao `T053-ban-sao.dwg` (**không lưu**), qua `/mcp/cad`. Trạng thái đầu: 427 layer, 65.170 phần tử.

| Bước | Cấu hình | Kết quả |
|---|---|---|
| Không bật loại nào | `{}` | từ chối `E-PURGE-NONE` (mặc định không dọn gì) |
| Gõ nhầm cờ | `{"layer": true}` | từ chối `E-ARGS` kèm danh sách cờ hợp lệ |
| Chỉ layer, giữ theo tên | `layers` + `keepLayerNameContains: [VGP, TAG]` | xem trước 10 layer, không có layer nào chứa VGP/TAG |
| Xem trước đủ 5 loại | layers, blocks, linetypes, textStyles, dimStyles | 132 đối tượng (10 layer, 85 block, …); cấp token |
| Ghi lần 1 | `cad_commit` | "ĐÃ GHI … 132"; layer 427 → **417**, phần tử vẫn 65.170 |
| Xem trước lần 2 | cùng cấu hình | 917 đối tượng (18 layer, 881 block, 4 linetype, 11 text style): thứ vừa hết dùng sau lượt 1 |
| Ghi lần 2 | `cad_commit` | layer 417 → **399**, phần tử vẫn 65.170 |
| Xem trước lần 3 | cùng cấu hình | 68 đối tượng (35 layer, …): vẫn còn lớp lồng nhau, đúng như cảnh báo "một lượt" |

Điểm đáng chú ý:
- Lệnh dùng chính `Database.Purge` của AutoCAD để quyết đối tượng nào không dùng (không tự suy), nên không xoá thứ còn tham chiếu.
- Số phần tử trong không gian mô hình không đổi sau cả hai lượt ghi: không mất hình vẽ.
- Nhiều layer/block/linetype dọn được mang dấu `$0$` (xref đã bind): chúng không có `|` nên không bị coi là layer xref sống; chỉ bị dọn khi không còn được dùng.
- Cần chạy lại nhiều lần mới hết lớp lồng nhau (ở bản vẽ này ≥ 3 lượt). Lệnh chủ ý không tự lặp để mỗi lượt có xem trước và token riêng.

Khác bản Dhcb-Tools (chủ ý): các cờ mặc định TẮT (Dhcb mặc định bật xoá layer rỗng, block, linetype); AutoCAD quyết cái gì xoá được; chưa có dọn RegApp; layer
hệ thống/hiện hành/xref và block ẩn danh/layout/xref không bao giờ vào danh sách.

Chưa kiểm: UNDO sau dọn (rủi ro cao nhất của lệnh này: nên hỏi người dùng thử Ctrl+Z), dọn trên bản vẽ có đối tượng dựa vào block bị dọn bởi bản vẽ khác (xref sống), hiệu năng
trên bản vẽ lớn hơn (ở đây xem trước ~vài giây).
