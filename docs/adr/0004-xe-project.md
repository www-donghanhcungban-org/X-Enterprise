# ADR-0004 · Kho thử nghiệm X-Enterprise

D-022 · 2026-12-21 · Áp dụng cho thử nghiệm

Các công cụ tìm kiếm, nhắn tin, CAD và bàn giao của X-MCP giả định các bên tin cậy nhau. Thêm bộ lọc riêng cho từng công cụ có nguy cơ bỏ sót đường đọc dữ liệu. Bản thử nghiệm dùng SQLite riêng, tái sử dụng Store, xác thực Bearer và kiểm tra HTTP. Máy chủ có bảng xe_project chỉ đăng ký xe_task trên /mcp. Chỉ quản trị viên có quyền máy chủ được dùng CLI trực tiếp.

| Thành phần | X-MCP | X-Enterprise thử nghiệm |
|---|---|---|
| Khởi động | xmcp serve | python -m xmcp.xe serve |
| Cổng mặc định | 8930 | 8931 |
| Dữ liệu | hub.db | xe.db trong cùng thư mục dữ liệu |
| Danh tính | Token X-MCP | Token mới, sổ riêng |
| Cài đặt | Gói xmcp và AI-Launch | Chạy từ mã nguồn, dùng lại gói xmcp |

Không đổi tên gói hoặc chuyển dữ liệu cũ. Đường lùi là dừng máy chủ thử nghiệm, trả URL máy khách về hub cũ và dùng lại danh tính cũ. Giữ nguyên xe.db để đối chiếu. Cấm trỏ hai máy chủ vào cùng tệp hoặc chia sẻ tệp SQLite trên mạng.

Trước khi đổi tên chính thức cần kiểm tra xung đột tên phân phối và diễn tập nâng cấp, phục hồi trên bản sao. Trước khi mở rộng cần bổ sung tổ chức, kiểm chứng nguồn từ bản gốc, thu hồi theo từng vai trò và chính sách lưu trữ được duyệt.
