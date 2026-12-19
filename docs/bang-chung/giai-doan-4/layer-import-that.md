# Bằng chứng: `layer_import` chạy thật trên AutoCAD 2026 (2026-12-19)

Môi trường như `block-insert-that.md`: AutoCAD 2026 thật, bản sao `T053-ban-sao.dwg` (65.170 phần tử, **không lưu**), add-in từ nhánh
`feat/lenh-ghi-bac-3`, đi qua `/mcp/cad` bằng client MCP, token có `cad_write`.

| Bước | Cấu hình (`layers`) | Kết quả |
|---|---|---|
| Dòng trùng tên khác nhau | `XT-A` màu 1 và `xt-a` màu 2 | từ chối cả lệnh `E-LAYER-CONFLICT`, không cấp token |
| Linetype chưa nạp | `linetype: KHONG_CO_NET_NAY` | từ chối `E-LINETYPE-MISSING`, không cấp token |
| lineWeight ngoài bảng | `lineWeight: 7` | từ chối `E-LINEWEIGHT` |
| Trường lạ | `bogus: 1` | từ chối `E-ARGS` |
| Xem trước | `XT-IMP-1` (màu 1, mô tả, không in), `XT-IMP-2` (màu 3, lineWeight 25, Continuous), `xt-imp-1` lặp y hệt, `0` thêm mô tả | "2 tạo mới, 1 cập nhật"; ghi chú bỏ bản lặp; cấp `previewToken` |
| Ghi | `cad_commit` | "ĐÃ GHI … đã đổi 3 phần tử" |
| Lặp lại | cùng cấu hình (không có dòng `0`) | "0 tạo, 0 cập nhật, 2 giữ nguyên": layer đã nằm trong bản vẽ đúng giá trị |
| Cập nhật | `XT-IMP-1` màu 5, `isOff`, `isLocked` | xem trước "1 cập nhật", ghi xong, xem trước lại: "1 giữ nguyên" |

Khác bản Dhcb-Tools (chủ ý, chặt hơn): nhận mảng JSON thay vì đường dẫn CSV (add-in không đọc file của AI); xung đột, linetype thiếu và
lineWeight sai làm từ chối cả lệnh thay vì báo một phần; không đụng layer xref (tên có `|`); không đóng băng layer hiện hành.
Trần 500 dòng, nhưng cấu hình hub tối đa 64 KB nên thực tế cỡ vài trăm dòng.

Chưa kiểm: UNDO sau ghi; layer đang hiện hành bị đóng băng (đã có nhánh chặn, chưa chạy); `isFrozen` trên layer dùng bởi phần tử; REGEN sau đổi
đóng băng/tắt; bản vẽ có linetype khác `Continuous`. Bản vẽ thử đã bị ghi trong bộ nhớ AutoCAD, không lưu.
