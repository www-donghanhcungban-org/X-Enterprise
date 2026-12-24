# Lệnh vẽ của add-in chạy trên AutoCAD 2026 thật (2026-12-24)

Phạm vi: `entity_move`, `entity_copy`, `block_explode`, `block_place`, `dimension_create`, `drawing_save`, `entity_geometry` và trần mới 5000 của
`entity_delete`. Mọi lần thử chạy trên bản vẽ trống hoặc bản sao DWG trong thư mục tạm.

## Dữ liệu mẫu (accoreconsole)

`python addin/tests/AcadConsole/chay.py` → `KẾT QUẢ: ĐẠT`. Các điều đã kiểm:

- Chép đúng chỗ, handle mới đúng thứ tự yêu cầu, bản gốc không đổi. Dời đúng chỗ.
- Bản xem trước cũ bị `E-PREVIEW-CHANGED` khi phần tử đã dời, và không ghi gì. Layer khoá thì từ chối cả lệnh.
- Phá block xoay 90°, tỉ lệ 2: số mảnh đúng như xem trước, khung bao không đổi, layer 0 và ByBlock nhận theo block, giá trị thuộc tính thành chữ,
  block con giữ thuộc tính của nó, block gốc đã xoá. Xem trước không làm đổi bảng block.
- DIM đo đúng 1110 và 1180, đúng layer và DimStyle. DimStyle không có thì từ chối.
- Đọc hình học theo handle, báo handle không có, lọc layer và loại, phân trang. Xoá 700 phần tử trong một lần.

## Block thật (bản sao một bản vẽ MEP 24 MB)

`chay.py <bản sao> <handle>`: hai block gộp lớn phá thành 560 mảnh (386 ms) và 273 mảnh (124 ms); một trong hai từng bị bridge cũ từ chối vì
`E-PREVIEW-CHANGED`. Không truyền handle: 16 loại block động khác nhau, mỗi loại một cái, số mảnh đều khớp xem trước, khung bao lệch tối đa 0,001.

## Lưu (acad.exe, phiên riêng)

`python addin/tests/AcadConsole/chay_luu.py <nguồn>`: vẽ một DIM, lưu, thoát, mở lại bằng accoreconsole.

| Định dạng trước | Sau khi lưu | DBMOD sau lưu | `.bak` | Mở lại |
|---|---|---|---|---|
| AC1032 (2018) | AC1032 | 0 | có | đạt |
| AC1021 (2007) | AC1021 | 0 | có | đạt |

Bản đầu dùng `Save()` của AutoCAD và làm tệp 2018 bị hạ xuống 2007, vì lệnh đó lưu theo định dạng mặc định trong Options của máy. Bản này ấn định
định dạng của chính tệp khi lưu. Token dùng lại bị `E-PREVIEW-INVALID`.

## Chưa kiểm

- Chạy qua đủ đường hub → HTTP → add-in: cần cài add-in mới vào AutoCAD.
- UNDO sau khi ghi; block bị XCLIP; layout có nhiều khung nhìn; tệp mở từ ổ mạng; định dạng 2000, 2004, 2010, 2013.
