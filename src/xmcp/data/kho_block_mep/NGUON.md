# Nguồn của kho block MEP

Chép nguyên từ `tools/kho-block-mep/` của repo Dhcb-Tools (https://github.com/seeker19110/Dhcb-Tools), commit `2b6ef74`,
ngày 2026-12-19, cùng tác giả. Giấy phép của Dhcb-Tools là Apache-2.0 (`LICENSE-Apache-2.0` cạnh file này); các file trong
thư mục này giữ giấy phép đó, phần còn lại của X-MCP theo `LICENSE` ở gốc repo.

Không chép `KHO-BLOCK-MEP.bak` (bản sao lưu của AutoCAD, bị `.gitignore` ở nguồn). Script `nhan_dien_phu_kien.py` nằm ở
`tools/kho-block-mep/` (ngoài `src/`, giữ nguyên mã gốc). Thư mục không chứa dữ liệu dự án.
Từ ngày 02/01/2027, bản trong repo này là bản duy nhất được duy trì. Hub chỉ đọc `danh-muc.json` và `quy-tac.json` (module `xmcp.kho_block`),
file DWG dành cho việc chèn block vào bản vẽ.

Ngày 2026-12-22 bổ sung tại đây 10 block ống gió (9 phụ kiện và `OG-ONG-TDC-KEO`), lấy hình từ bản vẽ DWG đang
dùng.

Ngày 2027-01-02 thêm thuộc tính `R` cho 4 block co ống gió, thêm block `OG-PK-LUON-W400` (`HXW`, `E`, `L`) và quy tắc
ghi co, lượn; thêm `VITRI`, `E` cho 3 block giảm và 3 block bịt đầu cùng quy tắc trái, phải, đáy, đỉnh.
Cùng ngày xóa tên người lưu và đường dẫn máy khỏi DWG, hình vẽ giữ nguyên. AutoCAD ghi lại hai thông tin này mỗi lần lưu,
nên sửa kho xong phải dọn trước khi commit (`LastSavedBy` và `ACAD_LAST_SAVED_VERSION_INFO`).
