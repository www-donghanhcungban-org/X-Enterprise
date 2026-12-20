---
status: accepted
implementation-status: not-started
date: 2026-12-20
decision-makers: X-MCP
---

# ADR-0003 — Tách ứng dụng khỏi hạ tầng theo môi trường

## Bối cảnh và tiêu chí

D-008. Hub chạy cục bộ theo ADR-0001. Dự án có thể chỉ có hồ sơ, có nhiều ứng dụng hoặc dùng chung máy chủ với dự án khác. Cần giữ tương thích với CAD và phân biệt quyền xem ứng dụng với quyền vận hành cả máy.

## Phương án

- Lưu website dưới từng VPS giúp tra nhanh theo máy nhưng phải sao chép thông tin khi ứng dụng chạy nhiều nơi.
- Quản lý danh mục độc lập và liên kết theo lần triển khai cần kiểm toàn vẹn tham chiếu nhưng giữ được lịch sử khi chuyển máy.

## Quyết định

Chọn danh mục độc lập. Mỗi ứng dụng thuộc một dự án. Mỗi lần triển khai ghi ứng dụng, môi trường, phiên bản và tập đích được phép. Một máy có thể phục vụ nhiều dự án qua các liên kết tường minh. Website tĩnh có thể dùng đích lưu trữ ngoài VPS. Dùng ID ổn định khi đổi tên miền hoặc địa chỉ IP.

## Hệ quả và kiểm chứng

Khi gỡ liên kết, giữ lịch sử và thu hồi truy cập hiện tại. Kiểm quyền tại máy chủ cho từng thao tác. Quyền xem website không cho phép đọc log toàn máy hoặc khởi động lại VPS. Kiểm bằng hai dự án chung máy, một ứng dụng trên hai máy và trường hợp chuyển đích giữa xem trước và thực hiện.

Xem lại khi cần nhiều người cùng vận hành từ xa hoặc tác vụ dài ảnh hưởng hub. Có thể tắt từng tích hợp và giữ các tuyến cũ. Chưa triển khai kết nối từ xa.
