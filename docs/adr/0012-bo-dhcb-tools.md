# ADR-0012 · Bỏ hẳn bridge Dhcb-Tools

02/01/2027 · Chấp nhận · Thay phần dự phòng của [ADR-0002](0002-xmcp-doc-lap-dhcb-tools.md) và câu "giữ các lệnh cũ của Dhcb-Tools" trong [ADR-0010](0010-x-mep-revit-bridge.md).

## Bối cảnh

Chủ dự án yêu cầu không dùng MCP hay bridge nào ngoài dự án này. Phần còn dùng được của Dhcb-Tools đã chép vào repo: [kho block MEP](../../src/xmcp/data/kho_block_mep/NGUON.md), [script nhận diện phụ kiện](../../tools/kho-block-mep/NGUON.md) và [quy ước MEP](../../tools/quy-uoc-mep/README.md).

## Quyết định

- AutoCAD chỉ đi qua add-in X-MCP, cổng 8776, token `%APPDATA%\XMCP\autocad-bridge-token.txt` hoặc `XMCP_AUTOCAD_BRIDGE_TOKEN`. Add-in không chạy thì báo `unreachable`, không tự chuyển sang nơi khác.
- Revit chỉ còn bridge riêng của X-MEP, gọi bằng tiền tố `xmep:` và ba lệnh ghi `XMEP_*`. Các lời gọi `app=revit` khác trả lỗi `unsupported` kèm cách gọi X-MEP.
- `XMCP_CAD_BRIDGE` không còn tác dụng. Giá trị `auto` và `xmcp` vẫn hợp lệ để máy đã đặt sẵn không lỗi. Giá trị `dhcb` bị từ chối lúc khởi động.

## Mất gì

- Đọc và ghi Revit qua bridge chung, gồm cả phiên bản Revit mà X-MEP chưa hỗ trợ.
- Tool `cad_job` (tiến độ, huỷ, đối soát job nền). Add-in X-MCP và X-MEP đều không có job. Khi kết quả ghi chưa rõ, đọc lại bản vẽ bằng `cad_query`. Cột `cad_op.job_id` giữ nguyên để đọc sổ cũ, không ghi thêm.
- Các lệnh AutoCAD mà add-in X-MCP chưa có, và AutoCAD khác bản 2026.

## Đường lùi

`git revert` commit này. Lược đồ kho không đổi nên không cần khôi phục dữ liệu.
