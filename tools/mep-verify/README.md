# X-MCP Verify v3 | Chỉ cấm block lồng MEP

Bản thử `0.4.1-mep-preview` cho AutoCAD 2026 thay v2, áp dụng trên main `6fea0c6` nguyên bản. Chưa cài vào máy.

## Quy tắc

- Chặn chèn nội bộ nếu cha hoặc con là MEP, kể cả block ẩn danh, chưa dùng hay lồng sâu. Cho phép MEP phẳng có thuộc tính và quan hệ lồng ngoài MEP.
- Cho phép Xref Attach/Overlay. Không mở nguồn hay tính Xref vào kiểm kê cục bộ. Bóc Xref riêng ở nguồn. Sau Bind, áp dụng quy tắc nội bộ.
- Layer tên XREF không được miễn. DXF dựa vào định nghĩa và cờ phụ thuộc, DWG dựa vào thuộc tính cơ sở dữ liệu. Rà riêng proxy chưa rõ, dữ liệu hỏng và định nghĩa thiếu.
- `strict.py` và `FlatBlocks.cs` xét tên định nghĩa, layer chèn và hình học (M-HVAC, PCCC, E-LIGHT, VHT_M_, OG-PK). Rà tên chung, layer số, block động và quy ước riêng vì có thể sai hoặc sót. Kiểm kê gồm cả ngoài MEP, chưa đủ duyệt khối lượng.

## Quy trình

1. Giữ bản sao cố định. Ghi đơn vị, tầng, layer, phiên bản và `xref_audit`.
2. Nếu sai cấu trúc, dừng xuất bảng, rà cha, con và handle. Sửa bản sao rồi kiểm lại. Không tự phá block.
3. Đối chiếu tổng gồm tham chiếu trước khi tách Xref. So phần cục bộ với bảng độc lập của kỹ sư và rà hình trước duyệt.
4. [Dựng và cài thử](../../addin/README.md), giữ bản cũ để phục hồi. Không cài song song. Kiểm `cad_status` đúng `0.4.1-mep-preview`.
5. Phân trang `nested_block_audit` đến `hasMore=false`. `block_quantity` và `block_attributes` vẫn gồm Xref. `audit_live.py` tách theo `isXref` và kiểm trước/sau. `block_insert` kiểm cả nguồn kho. Chèn tay ngoài bridge không được kiểm soát.

## Chạy thử PowerShell từ gốc repo sau khi cài môi trường dev
```
$py = (Resolve-Path .venv/Scripts/python.exe).Path
& $py -m unittest tests.test_mep_verify
Set-Location tools/mep-verify
& $py -B tests_scope.py
& $py -B test_verify.py
& $py -B tests_live.py
& $py -B mep_verify.py xt-verify.dxf result3 --boq check.csv
& $py -B audit_live.py
```
Mỗi lần dùng thư mục kết quả mới. audit_live.py cần bridge mới và không ghi đè audit-live.json. BLOCK_COUNTS_MATCH chỉ là khớp số lượt tham chiếu. Nếu vi phạm, báo cáo live chỉ lưu trang đầu.
DXF dùng DxfBridge, đầu ra index.html, audit.json, SVG và CSV nếu qua kiểm tra cấu trúc. Mã 2 chặn, 3 chờ rà soát khi thiếu bảng đối chiếu hoặc còn sai lệch, 0 khớp trường. Mẫu xref.dxf mô phỏng cờ tham chiếu, không kèm tệp tham chiếu thật. Kiểm BOQ dùng CSV UTF-8 theo check.csv, không liệt kê Xref. Đơn vị chiều dài gốc, dung sai 1e-6. Handle @ thứ tự chỉ hợp lệ cùng phiên bản. Sơ đồ XY biểu diễn điểm chèn, LINE, ARC, LWPOLYLINE cơ bản và điểm đầu từ CSV. Không thay thế xác minh hình học đầy đủ trong AutoCAD.
