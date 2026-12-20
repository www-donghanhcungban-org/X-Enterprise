# Dự án MEP

Mỗi dự án dùng một thư mục riêng ngay tại đây. Git chỉ theo dõi hướng dẫn này. Sao lưu riêng toàn bộ thư mục dự án vào nơi lưu hồ sơ được phép.

## Chạy trên Windows

Dùng AutoCAD 2026, .NET 10 và Python 3.13 trở lên có openpyxl (đã thử 3.1.5). Chạy từ gốc X-MCP, đường dẫn cài đặt dùng ký tự ASCII cho script AutoCAD. Biên dịch lại khi thay đổi add-in.

```powershell
dotnet build addin/MepClean -o .build/mep
python tools/project.py init DA01 "D:\HoSo\Tang-01.dwg" "D:\HoSo\Don-hang.xlsx"
python tools/project.py run DA01 R01 Tang-01.dwg --floor "Tầng 1" --gap 5
python tools/project.py list
python tools/project.py check DA01 R01
```

- Mã dự án và lần chạy dùng chữ Latin không dấu, số, gạch ngang hoặc gạch dưới, bắt đầu bằng chữ hoặc số. Có thể khởi tạo trống rồi chép tài liệu vào `DA01/nguon/`. Chỉ mở DWG tin cậy, đã bind Xref. Giữ nguyên nguồn, thêm tên mới cho lần sửa đổi.
- Mỗi lần chạy xử lý một DWG và ghi vào `DA01/lan-chay/R01/`. Tên tầng đặt tên báo cáo, không cắt vùng bản vẽ. Tham số gap dùng đơn vị DWG. Chọn ngưỡng theo tỷ lệ thực.
- Đọc `kiem-tra/du-kien-go.csv`, kiểm từng layer nền, thiết bị và block lồng với người phụ trách. Khi cần lọc nền tích hợp, chạy lại với mã mới.

```powershell
python tools/project.py run DA01 R02 Tang-01.dwg --floor "Tầng 1" --gap 5 --clean
python tools/project.py check DA01 R02
```

## Kiểm trước khi phát hành

1. Mở `ban-ve/Model.pdf` và DWG bản sao nếu có. PDF in toàn Model vừa trang A0, dùng để định vị. So riêng layout, vùng khuất, mặt cắt và cao độ trong DWG. Không suy kích thước từ pixel.
2. Xem [phạm vi MepClean](../addin/MepClean/README.md), `kiem-tra/bao-cao.md`, `uu-tien.csv` và DIM. Khi lọc, so hai thư mục trước và sau, danh sách gỡ và `khung-bao.csv`. Chỉ tách riêng thay đổi khung bao của block nền chứa định nghĩa đã sửa. Kiểm cả các khung mất biên. Nếu không có đối tượng phù hợp, chỉ xuất báo cáo và bản in nguồn.
3. Trong `excel/`, bảng theo tầng đối chiếu ghi chú có dạng “Khối lượng ống tầng … đốt … m … m² … co” với nhãn bản tổng và bản hệ. Quy tắc phụ thuộc mẫu. Bảng vật tư phụ tập hợp dấu hiệu giá treo và chỉ dẫn. Để trống phần chưa đủ căn cứ. File đơn hàng trong nguồn được lưu và kiểm toàn vẹn, cần ánh xạ theo biểu mẫu riêng trước khi đối chiếu số lượng.
4. Ghi bằng chứng, các điều chỉnh và người duyệt trong `nghiem-thu/`. Lưu bản chỉnh sửa Excel ở đây. Không sửa các tệp đã chốt dấu kiểm. Kiểm lại trước khi đặt hàng.
5. `check` so toàn bộ nguồn hiện tại và ba nhóm đầu ra với SHA-256 trong `manifest.json`. Thêm nguồn cũng khiến lần trước báo khác. Không có manifest là lần dở, không dùng tệp trong work. Chạy lại bằng mã mới. Kiểm toàn vẹn không thay thế xác nhận kỹ thuật.
