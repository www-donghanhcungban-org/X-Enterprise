# Bằng chứng: `attribute_set` chạy thật trên AutoCAD 2026 (2026-12-19)

Bản vẽ T053 (xuất từ Revit) không có block nào mang thuộc tính, nên dùng DXF dựng tay `xt-thuoc-tinh.dxf` (cùng thư mục; R12, block `XT-TAG` có hai thuộc tính
`NO` và `NOTE`, ba lần chèn, lần thứ ba ở layer `XT-ATT2`). AutoCAD 2026 thật mở DXF, đi qua `/mcp/cad`, token có `cad_write`, **không lưu**.

| Bước | Cấu hình (`edits`) | Kết quả |
|---|---|---|
| Trước | `block_attributes nameContains=XT-TAG` | `7C` {NO: A-01, NOTE: ong gio}, `80` {A-02, ong nuoc}, `84` {A-03, khoa} |
| Thẻ không có | `7C` / `KHONG_CO` | từ chối, liệt kê thẻ có thật: "(có: NO, NOTE)" |
| Handle không phải block | `FFFFF` | từ chối: không phải tham chiếu block |
| Một (handle, tag) hai giá trị | `7C` NO=1 và `7C` no=2 | từ chối `E-ATTR-CONFLICT` (khác hoa thường vẫn nhận ra) |
| Layer của block khoá | khoá `XT-ATT2` bằng `layer_import`, sửa `84` | từ chối: layer đang khoá |
| Xem trước | đánh số `TB-001..003` + sửa NOTE của `80` | "4 thuộc tính" (hiện cũ → mới), 1 giữ nguyên, cấp token |
| Ghi | `cad_commit` | "ĐÃ GHI … đã sửa 4 thuộc tính" |
| Kiểm độc lập | `block_attributes` | `7C` NO=TB-001; `80` NO=TB-002, NOTE=Ong nuoc ngung; `84` NO=TB-003 |
| Lặp lại | cùng cấu hình | "0 thuộc tính, 5 giữ nguyên" |
| Nhóm theo thuộc tính | `block_quantity groupByAttribute=NO` | 3 nhóm TB-001, TB-002, TB-003, mỗi nhóm 1 |

Kiểm được luôn các phần còn nợ của `block-quantity-that.md`: `attributes` có giá trị và `groupByAttribute` chạy đúng trên dữ liệu thật.

Khác Dhcb-Tools (chủ ý): một lệnh `attribute_set` thay cho `AttributeImport`, `AttributeIncrement` và `AutoNumbering`. AI tự tính dãy số
(vị trí lấy từ `block_attributes`) rồi gửi giá trị tường minh, nên xem trước cho thấy đúng từng giá trị cũ → mới; không đọc CSV; từ chối cả lệnh
khi có dòng không áp được; không đụng tham chiếu block nằm trong định nghĩa block.

Chưa kiểm: thuộc tính MText nhiều dòng, thuộc tính căn lề không phải trái (đã gọi `AdjustAlignment`, chưa nhìn trên màn hình), thẻ trùng trong một block, UNDO.
