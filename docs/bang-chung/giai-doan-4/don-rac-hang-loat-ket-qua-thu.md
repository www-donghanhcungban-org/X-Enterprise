# Kết quả thử: dọn rác hàng loạt bằng `accoreconsole` KHÔNG bảo toàn nội dung (2026-12-19)

Yêu cầu: tự động tối ưu và dọn rác mọi bản vẽ trong các thư mục được cho phép, không giành tài nguyên máy khi tải cao.

## Đã thử

Khung `xmcp tidy` (nhánh `wip/tidy-accore`, KHÔNG vào `main`): danh sách thư mục cho phép (từ chối ổ gốc và thư mục cá nhân), mỗi lần một file,
đợi CPU/RAM dưới ngưỡng trước mỗi file (bỏ cuộc nếu máy bận quá lâu), tiến trình con ưu tiên thấp không cửa sổ, sao lưu trước, khôi phục nếu hỏng
hoặc định dạng DWG đổi. 31 test đạt. Chạy `accoreconsole` với `-PURGE` nhiều lượt rồi `QSAVE` trên bản sao `T053`:

| Bản | Kích thước | Tổng phần tử | Polyline | Line |
|---|---|---|---|---|
| Gốc, mở bằng AutoCAD đầy đủ | 23,7 MB | 65.170 | 29.665 | 8.622 |
| Chỉ mở và lưu bằng `accoreconsole` (không purge) | 23,7 MB | **65.730** | **30.225** | 8.622 |
| `tidy` (3 lượt purge + lưu) | **17,2 MB** | 65.488 | 30.225 | **8.380** |

## Kết luận

- Chỉ riêng mở rồi lưu bằng `accoreconsole` đã THÊM 560 Polyline vào bản vẽ này (nguyên nhân chưa rõ; nghi do đối tượng tuỳ biến/proxy nạp khác nhau giữa
  AutoCAD đầy đủ và bản không giao diện). Bản vẽ đã đổi vĩnh viễn trong file.
- Lượt purge của `tidy` còn làm mất 242 Line trong không gian mô hình, điều `drawing_purge` chạy trong AutoCAD đầy đủ KHÔNG làm (65.170 giữ nguyên qua 3 lượt).
- Kiểm tra "định dạng DWG không đổi" của `tidy` không bắt được lỗi này. Kiểm tra số phần tử bằng chính `accoreconsole` cũng không bắt được phần thêm lúc nạp.
- Giảm 27% dung lượng là thật, nhưng đánh đổi bằng nội dung bản vẽ là không chấp nhận được với file dự án.
- Phụ: `accoreconsole` tự tạo `<tên>.bak` cạnh file; lần chạy tay đầu treo vì stdin mở (chạy qua `subprocess` với stdin rỗng thì thoát, ~10 giây cho lượt QSAVE).

## Hướng an toàn (chưa làm)

Dọn trong AutoCAD đầy đủ bằng `drawing_purge` (đã kiểm bảo toàn phần tử) và để add-in mở, dọn, lưu từng file:
1. Lệnh mới của add-in mở một DWG trong phiên AutoCAD đang chạy (chỉ đường dẫn nằm trong thư mục được cho phép, do hub xác nhận, không nhận đường dẫn của AI).
2. Vòng lặp "dọn tới khi sạch" (tối đa vài lượt; mỗi lượt đã có xem trước + token).
3. Kiểm trước/sau bằng chính add-in (số phần tử theo loại phải bằng nhau), lệch thì không lưu và đóng không lưu.
4. Lưu, sao lưu trước, đóng. Giữ phần nhường tải CPU/RAM và danh sách thư mục cho phép của khung `tidy` (dùng lại từ nhánh `wip/tidy-accore`).
Rủi ro mở: mở và lưu file bằng giao diện có thể làm AutoCAD của người dùng giật khi đang làm việc; cần chạy lúc máy rảnh (đúng yêu cầu nhường tải).
