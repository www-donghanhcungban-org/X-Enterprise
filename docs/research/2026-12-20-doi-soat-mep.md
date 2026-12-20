# Đối soát hình học trước khi bóc MEP

D-003 · Kiểm nguồn ngày 20/12/2026. Mục tiêu là nhận diện khả năng đếm trùng, bỏ sót và dùng nhầm số DIM trên bản vẽ DWG đã bind.

| Dữ liệu | Căn cứ Autodesk | Cách dùng trong MepClean |
|---|---|---|
| DIM | [Chữ thay thế và <>](https://help.autodesk.com/cloudhelp/2026/ENU/OARX-DevGuide-Managed/files/GUID-B33DE16E-8D69-4B6C-A214-F254E69F241E.htm), [DIMLFAC](https://help.autodesk.com/view/ACDLT/2026/ENU/?caas=caas%2Fdocumentation%2FACD%2F2014%2FENU%2Ffiles%2FGUID-B6063785-B199-4A9A-8BD7-2108EB0AB7ED-htm.html), [DIMRND](https://help.autodesk.com/cloudhelp/2025/ENU/AutoCAD-Core/files/GUID-215CF615-1AA7-45E5-9D0F-CF9693ABCCB9.htm) | Tách khoảng cách hình học, hệ số và chữ. Chỉ đối chiếu tự động giá trị thập phân đơn. |
| Đường cong | [Polyline.GetBulgeAt](https://help.autodesk.com/cloudhelp/2026/ENU/OARX-ManagedRefGuide/files/OARX-ManagedRefGuide-Autodesk_AutoCAD_DatabaseServices_Polyline_GetBulgeAt_int.html) | Dùng chiều dài API. Không coi dây cung là đoạn thẳng để tìm chồng nét. |
| Chồng nét | [OVERKILL](https://help.autodesk.com/view/ACD/2026/ENU/?caas=caas%2Fdocumentation%2FACDLT%2F2014%2FENU%2Ffiles%2FGUID-0916FE53-F816-4C40-AA5E-5E8CBFD7F73F-htm.html) | Nhóm các đoạn thẳng cùng layer theo đường đỡ 3D và so khoảng chiếu. Chỉ báo cặp đại diện. Không xoá tự động. |
| Tim tuyến | [Hiển thị cút ống gió](https://help.autodesk.com/cloudhelp/2025/ENU/AutoCAD-MEP/files/GUID-D6ABB64A-F890-40A3-A3C2-9103BE3BA5C0.htm) | Có nhiều cách biểu diễn cút. Giữ riêng các nét tim có tên layer rõ, không lấy tổng hai cạnh chia đôi. |
| Đơn vị | [INSUNITS](https://help.autodesk.com/cloudhelp/2026/ENU/AutoCAD-Core/files/GUID-A58A87BB-482B-4042-A00A-EEF55A2B4FD8.htm) | Đây là thông tin tỷ lệ khi chèn. Trước khi quy đổi cần kiểm DIM chuẩn theo từng vùng và bản vẽ có thể có nhiều tỷ lệ. |

## Phương án

Chọn API .NET của AutoCAD 2026 đã cài để đọc trực tiếp DWG và Python chuẩn để kiểm độc lập. Đọc DXF có thể dùng cho môi trường thiếu AutoCAD, nhưng phải kiểm lại thông tin đã mất khi xuất. So ảnh chỉ phù hợp cho bước rà trực quan vì thiếu handle, Z và dữ liệu block. Không thêm thư viện hoặc dịch vụ ngoài. Cần môi trường AutoCAD được cấp phép. Chưa xác minh phiên bản khác.

## Phạm vi chứng cứ

- DIM thẳng dùng khoảng cách XY hoặc hình chiếu lên trục DIM, áp hệ số dương trong Model. Cờ sai số chữ dùng biên bảo thủ bằng nửa bước DIMRND cộng nửa đơn vị ở chữ số cuối. Không suy ra rằng DIM đang bám đúng hai đối tượng, không ghép chú thích với tuyến bằng khoảng cách đơn thuần.
- Định nghĩa block, đường bao, hai cạnh tuyến và nhãn không tự động trở thành vật tư. Với ống gió cần phân đoạn theo kích thước, vật liệu, cao độ và cút, tê, chuyển tiết diện. Với ống nước cần DN, hệ, trục đứng và phạm vi tính phụ kiện. Với thiết bị cần mã và đối chiếu bảng thống kê. Phải loại mặt cắt, chi tiết phóng to và các khu vực lặp trước khi chốt.
- Không có bảng BOQ đã được xác nhận hoặc bộ mẫu gán nhãn độc lập. Chưa định lượng tỷ lệ phát hiện đúng, nhận nhầm hay sai số khối lượng. Giữ trạng thái REVIEW cho đến khi đối chiếu thủ công.
