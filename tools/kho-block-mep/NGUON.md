# Script nhận diện phụ kiện (chép từ Dhcb-Tools)

`nhan_dien_phu_kien.py` chép nguyên từ `tools/kho-block-mep/` của Dhcb-Tools (https://github.com/seeker19110/Dhcb-Tools),
commit `2b6ef74`, 2026-12-19, cùng tác giả, giấy phép Apache-2.0 (`LICENSE-Apache-2.0` cạnh file này). Giữ nguyên mã gốc,
nên nằm ngoài `src/` để không bị `ruff` của X-MCP sửa hay chặn. Hub không chạy script này; nó nhận diện và chuyển phụ kiện
lên layer chuẩn trong bản vẽ đang mở (xem `src/xmcp/data/kho_block_mep/README.md`). Dữ liệu kho (DWG, JSON) nằm ở
`src/xmcp/data/kho_block_mep/` để đi theo gói và bộ cài.
