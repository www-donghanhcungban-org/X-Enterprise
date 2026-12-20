# X-MCP Verify v3 | Chỉ cấm block lồng MEP
Bản thử nghiệm 0.4.1-mep-preview cho AutoCAD 2026, thay v2. Bản vá áp dụng từ main 6fea0c6 nguyên bản. Chưa cài vào máy.

## Quy tắc
- Cho phép block MEP phẳng, kể cả có thuộc tính. Chặn quan hệ chèn nội bộ khi cha hoặc con nhận diện là MEP, kể cả block chưa sử dụng, ẩn danh, hoặc nằm sâu trong block nền.
- Cho phép quan hệ lồng ngoài MEP. Xref Attach và Overlay được phép. Không mở tệp nguồn, không quét block thuộc Xref, không tính lượt gắn Xref vào danh sách cục bộ. Nếu cần bóc hệ MEP trong Xref, chạy riêng trên file nguồn đó. Sau Bind, block nội bộ chịu quy tắc như bình thường.
- Tên layer XREF không tự miễn kiểm tra. DXF nhận diện theo định nghĩa tham chiếu ngoài và cờ phụ thuộc. DWG theo thuộc tính cơ sở dữ liệu. Xref không phải lỗi. Dữ liệu hỏng, proxy chưa xác định hoặc thiếu định nghĩa vẫn cần kiểm tra riêng.
- Dùng tên định nghĩa, layer chèn và layer hình học. Xem pattern trong strict.py và FlatBlocks.cs của bản vá. Ví dụ M-HVAC, PCCC, E-LIGHT, VHT_M_ và OG-PK. Với tên chung như A1, layer số, block động hoặc quy ước riêng, cần rà soát thêm. Có thể nhận diện nhầm hoặc bỏ sót. Chưa phải bộ phân loại tự động hoàn chỉnh.
- Phạm vi MEP áp dụng cho luật lồng. Kiểm kê cục bộ vẫn có các đối tượng ngoài MEP. Không coi số block là khối lượng thiết bị đã nghiệm thu.

## Quy trình
1. Lưu bản sao, ghi lại đơn vị, phạm vi tầng, layer, phiên bản và xref_audit. Giữ nguyên tệp trong suốt thời gian kiểm tra.
2. Kiểm tra cấu trúc. Nếu vi phạm, dừng xuất bảng kiểm, xem tên cha, con và handle. Chỉnh bản sao rồi kiểm lại. Không tự phá block.
3. Đối chiếu số lượng tổng kể cả tham chiếu trước khi tách Xref. So sánh dữ liệu cục bộ với bảng kỹ sư lập độc lập. Rà hình và kiểm lại trước khi duyệt.
4. Nếu cần thay v2 thì dùng nhánh sạch từ mã gốc. Chạy git apply --check rồi git apply với flat.patch. Build và triển khai thử theo addin/README.md của X-MCP. Giữ bản cũ để khôi phục. build/ chứa kết quả biên dịch, không cài song song hai phiên bản. Kiểm cad_status đúng 0.4.1-mep-preview.
5. Trong bridge dùng nested_block_audit và phân trang đến khi hasMore=false. Truy vấn block_quantity và block_attributes vẫn là số liệu thô, gồm Xref để kiểm kê. Script audit_live.py tách Xref bằng isXref và kiểm trước, sau. block_insert kiểm cả nguồn kho. Không kiểm soát chèn thủ công ngoài bridge.

## Chạy thử PowerShell trong thư mục giải nén
```
$py = "C:\Users\liend\X-MCP\.venv\Scripts\python.exe"
& $py -B tests_scope.py
& $py -B test_verify.py
& $py -B tests_live.py
& $py -B mep_verify.py nested.dxf result1
& $py -B mep_verify.py xref.dxf result2
& $py -B mep_verify.py xt-verify.dxf result3 --boq check.csv
& $py -B audit_live.py
```
Mỗi lần dùng thư mục kết quả mới. audit_live.py cần bridge mới và không ghi đè audit-live.json. BLOCK_COUNTS_MATCH chỉ là khớp số lượt tham chiếu. Nếu vi phạm, báo cáo live chỉ lưu trang đầu.
DXF dùng DxfBridge, đầu ra index.html, audit.json, SVG và CSV nếu qua kiểm tra cấu trúc. Mã 2 chặn, 3 chờ rà soát khi thiếu bảng đối chiếu hoặc còn sai lệch, 0 khớp trường. Mẫu xref.dxf mô phỏng cờ tham chiếu, không kèm tệp tham chiếu thật. Kiểm BOQ dùng CSV UTF-8 theo check.csv, không liệt kê Xref. Đơn vị chiều dài gốc, dung sai 1e-6. Handle @ thứ tự chỉ hợp lệ cùng phiên bản. Sơ đồ XY biểu diễn điểm chèn, LINE, ARC, LWPOLYLINE cơ bản và điểm đầu từ CSV. Không thay thế xác minh hình học đầy đủ trong AutoCAD.
