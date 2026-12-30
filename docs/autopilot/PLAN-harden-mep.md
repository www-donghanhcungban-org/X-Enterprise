# X-MEP · Bảo toàn báo cáo và quyền đọc

Ngày 30/12/2026 · [D-065](DECISIONS.md) · [T-128](PLAN.md#x-mep) · [M5 và M6](../plans/2026-12-28-x-enterprise.md)

Thử trên Windows với bản vẽ trống, dữ liệu tổng hợp và quyền thử trong thư mục tạm. Giữ mở T-128 đến khi đủ bằng chứng Revit, thử nâng cấp và quay lui từng mốc. Giữ nguyên VERSION, hồ sơ GO và vòng ký 0.7.0.

- Số vòng tối đa: 12.
- Ngân sách dịch vụ trả phí mới: 0 đồng.
- Timeout mỗi lệnh Gate: 1.200 giây.
- Ngày hết hạn dự kiến: 2027-01-31T16:59:59Z.

## Việc có thể kiểm độc lập

- [x] `T-129` M5 · Khi xuất Excel từ CAD, nếu trùng đích, lỗi ghi hoặc hủy giữa chừng thì giữ nguyên tệp có trước và không để báo cáo dở. Hai tiến trình cùng ghi một đích chỉ có một báo cáo hoàn chỉnh. Kiểm lại trên bản vẽ mẫu (files: addin/XMep/AutoCAD/Core/Xlsx.cs, addin/tests/XmcpPure.Tests/, docs/bang-chung/x-mep/) — Gate: `dotnet.exe test addin/tests/XmcpPure.Tests`
- [x] `T-130` M6 · Thu hồi quyền đọc dự án hoặc đổi token trước khi trả kết quả truy vấn. Loại nội dung, trích dẫn và tên tệp cũ, giữ tra cứu cục bộ còn quyền khi ngoại tuyến. Dùng dữ liệu giả và máy chủ MCP trong tiến trình (files: src/xmcp/server.py, src/xmcp/memory.py, tests/test_server.py, tests/test_xmep_catalog.py) — Gate: `.venv/Scripts/python.exe -m unittest tests.test_server tests.test_memory tests.test_project_search tests.test_xmep_catalog`

Mỗi lỗi cần bài tái hiện trên mã cũ, kết quả sau sửa và đường dẫn bằng chứng. Khi cần quay lui, giữ bản cũ, dừng xuất đồng thời và đóng phiên có thay đổi quyền trước khi mở lại.
