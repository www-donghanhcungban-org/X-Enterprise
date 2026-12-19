# Bằng chứng: add-in riêng sau rà độc lập lần 2 (0.3.1)

Ngày chạy: 2026-12-19. AutoCAD 2026, bản sao `Documents\xmcp-ban-sao\T053-ban-sao.dwg` (không lưu), gọi thẳng `/execute` của add-in (cổng 8776). Tổng phần tử trước và sau: 65170.

| Ca (từ rà soát) | Kết quả thật |
|---|---|
| Xem trước `text_replace`, rồi một lệnh khác đổi đúng tập đó, rồi ghi bằng token cũ | `E-PREVIEW-CHANGED … Chưa ghi gì` (trước đây ghi phần chênh mà chưa ai xem) |
| `maxChanges: 10.0`, `isOff: "true"`, `colorIndex: 3.5` | `E-ARGS` (trước đây âm thầm thành mặc định) |
| JSON có khoá trùng | HTTP 400 (trước đây 500) |
| `replace` chứa `\`, `{`, `}` với MText | bỏ qua 8 MText, ghi chú rõ trong kết quả |
| Handle `0x1A`, `-1`, `FFFFFFFFFFFFFFFF`, 17 chữ số, `0` | từ chối, chưa xoá gì |
| `entity_delete` handle của phần tử trong định nghĩa block (quét handle thấp, gặp `2F1`, `2F2`) | `không nằm trực tiếp trong không gian mô hình/layout` |
| Bơm xem trước liên tục | dừng ở 256 token: `E-PREVIEW-CAPACITY` |

Logic thuần (vân tay, bản tóm kế hoạch, handle, sửa MText không đụng mã định dạng, đọc tham số chặt) nằm ở `addin/autocad/Pure.cs` và có 38 test không cần AutoCAD: `dotnet test addin/tests/XmcpPure.Tests`.

Chưa kiểm được: MText có field; lệnh chạy khi người dùng đang giữa một lệnh khác (`E-BUSY` dựa trên `Editor.IsQuiescent`, chưa gặp ca thật); UNDO một bước sau ghi.
