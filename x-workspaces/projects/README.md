# Hồ sơ dự án

Mỗi mã có một thư mục trong `x-workspaces/projects/`. Lưu ghi chú ở `DU-AN.md`, lập [bảng tra](../../launcher/README.md) và sao lưu ngoài Git. Hồ sơ của bản cũ ở `projects/` hoặc `workspaces/projects/` chuyển thủ công theo [RUNBOOK](../../docs/ops/RUNBOOK.md#chọn-kho-và-chuyển-hồ-sơ-cũ), không ghi đè mã trùng.

## Chạy trên Windows

Từ gốc X-MCP, dùng đường dẫn ASCII, AutoCAD 2026, .NET 10, Python ≥ 3.13 và openpyxl (đã thử 3.1.5). Dựng lại khi đổi add-in.

```powershell
dotnet build addin/MepClean -o .build/mep
python tools/project.py init DA01 "D:\HoSo\Tang-01.dwg" "D:\HoSo\Don-hang.xlsx"
python tools/project.py run DA01 R01 Tang-01.dwg --floor "Tầng 1" --gap 5
python tools/project.py list
python tools/project.py check DA01 R01
```

- Mã dự án và lần chạy bắt đầu bằng chữ hoặc số, chỉ gồm chữ Latin không dấu, số, `-` và `_`. Có thể khởi tạo trống bằng `python tools/project.py init DA01` rồi chép vào `DA01/nguon/`. Chỉ mở DWG tin cậy đã bind Xref. Giữ nguồn, đặt tên mới cho bản sửa.
- Mỗi mã xử lý một DWG vào `DA01/lan-chay/R01/`. Tên tầng chỉ đặt tên báo cáo. Chọn gap theo tỷ lệ và đơn vị DWG.
- Cùng người phụ trách rà layer nền, thiết bị và block lồng trong `kiem-tra/du-kien-go.csv`. Nếu cần lọc nền, dùng mã mới.

```powershell
python tools/project.py run DA01 R02 Tang-01.dwg --floor "Tầng 1" --gap 5 --clean
python tools/project.py check DA01 R02
```

## Kiểm trước khi phát hành

1. Mở `ban-ve/Model.pdf` và DWG bản sao nếu có. PDF in toàn Model vừa trang A0, dùng để định vị. So riêng layout, vùng khuất, mặt cắt và cao độ trong DWG. Không suy kích thước từ pixel.
2. Xem [phạm vi MepClean](../../addin/MepClean/README.md), `kiem-tra/bao-cao.md`, `uu-tien.csv` và DIM. Khi lọc, so hai thư mục trước và sau, danh sách gỡ và `khung-bao.csv`. Chỉ tách riêng thay đổi khung bao của block nền chứa định nghĩa đã sửa. Kiểm cả các khung mất biên. Nếu không có đối tượng phù hợp, chỉ xuất báo cáo và bản in nguồn.
3. Trong `excel/`, xem Phân vùng, Trục ống, Từng đốt, So nhãn, Chồng trục, Nét rời và Chờ phân loại. Bảng Theo tầng đối chiếu ghi chú mẫu với nhãn bản tổng và bản hệ. Với vật tư phụ, dùng Cơ sở và Cặp treo đã lọc vùng. Không cộng thêm thống kê toàn Model. Để trống phần chưa đủ căn cứ.
4. Ghi bằng chứng, các điều chỉnh và người duyệt trong `nghiem-thu/`. Lưu bản chỉnh sửa Excel ở đây. Không sửa các tệp đã chốt dấu kiểm. Kiểm lại trước khi đặt hàng.
5. `check` so toàn bộ nguồn hiện tại và ba nhóm đầu ra với SHA-256 trong `manifest.json`. Thêm nguồn cũng khiến lần trước báo khác. Không có manifest là lần dở, không dùng tệp trong work. Chạy lại bằng mã mới. Kiểm toàn vẹn không thay thế xác nhận kỹ thuật.

## Đối soát nâng cao cho DWG mm

Biên dịch lại MepClean trước khi dùng. Chạy lần đầu không kèm đơn để lấy danh sách khung. Công cụ tìm đa tuyến kín bốn đỉnh gần chữ nhật, cạnh từ 2.500 mm và tỷ lệ tối đa 6. Tìm tiêu đề mặt bằng sát khung. Khi có bản tổng và bản hệ, chỉ dùng bản tổng theo tầng. Một khung lớn đơn lẻ thiếu tiêu đề là giả định cần xác nhận. Kiểm vùng giao và bản lặp trước khi dùng.

Lưu cấu hình riêng ở `x-workspaces/projects/DA01/quy-tac.json`. Ví dụ minh họa dưới đây cần thay theo hồ sơ. Bỏ các trường không dùng.

```json
{
  "frame": "AB12",
  "sheet": "DonHang",
  "scope": "Tầng 1",
  "columns": {"qty": "SL đặt", "scope": "Khu vực"},
  "systems": {"CAP": "SAD"},
  "layers": {"M-CAP": "SAD"},
  "blocks": {"PK-01": "Nhánh"},
  "ducts": {"ONG-A": ["Width1", "Length"]},
  "tolerance_mm": 5,
  "rates": []
}
```

```powershell
python tools/project.py run DA01 R03 Tang-01.dwg --floor "Tầng 1" --profile quy-tac.json --order Don-hang.xlsx --gap 5
python tools/project.py check DA01 R03
```

- Chọn đúng một khung cho mỗi lần đối chiếu đơn. Nếu khung chưa nhận dạng, thay `frame` bằng `"polygon": [[0,0],[8000,0],[8000,6000],[0,6000]]` theo tọa độ XY thực. Dùng đa giác lồi, không lặp đỉnh. `--floor` đặt tên file. Để lọc Xref thêm `--clean` sau khi rà phạm vi.
- `--order` chọn một bảng XLSX hoặc CSV UTF-8 trực tiếp trong nguồn. Tiêu đề một hàng trong 100 hàng đầu, SL đặt là số nguyên dương, dùng dấu chấm thập phân. Hỗ trợ tiếng Việt và Anh. Ánh xạ bổ sung theo tên cột cho `code, text, qty, width, height, length, system, scope, unit`. Dùng mô tả dạng “Ống thẳng 600x300 L1110” hoặc các cột rộng, cao, dài riêng (mm). Chọn đúng đơn vị, hệ và phạm vi, không dùng bảng tổng tiền. Tách riêng bảng nhiều tiêu đề hoặc ô gộp. Kiểm giá trị lưu của công thức và các dòng bị loại.
- `systems` ánh xạ mã đơn sang hệ DWG. `layers` chỉ định hệ cho tên layer chính xác. `blocks` gán nhãn ứng viên. `ducts` chỉ định tên block động và cặp tham số rộng, dài. Kích thước vẫn phải khớp cạnh thật. Xem [phương pháp và các mẫu hỗ trợ](../../docs/research/2026-12-20-doi-soat-hinh-hoc.md).
- Mỗi dòng `rates` cần `item` (vật tư), `unit`, `source` (bản chi tiết hoặc định mức được duyệt), `factor` (hệ số dương trên một đơn vị cơ sở) và `basis`. Chọn một trong `pairs`, `rod_points`, `rod_span_m`, `internal_joints`, `axis_m`, `joint_perimeter_m`. Khoảng tâm ty chưa tính phần dư thanh. Chu vi mối chỉ ước tính khi có căn cứ chiều cao từ đơn. Không áp hệ số chung cho các vùng khác cấu tạo.
- Dấu kiểm bao gồm bản cấu hình thực chạy ở `kiem-tra/quy-tac.json` và kết quả `doi-soat.json` với DWG mm. Sửa cấu hình ngoài dự án chạy không làm thay đổi bản lưu. Muốn áp thay đổi phải chạy mã mới. Nguồn CSV/XLSX, bản vẽ và tài liệu duyệt chỉ lưu cục bộ.
