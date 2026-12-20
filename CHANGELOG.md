# Changelog

## [Unreleased]

### Added

- Tra cứu tệp và trích nguồn Office theo quyền dự án. Bộ nhớ theo phạm vi có bước duyệt.
- Kiểm thử hồi quy cho AI-Launch, Office và gói cài Windows. Hai gói phát hành có tệp SHA-256 đi kèm.

### Changed

- Tra cứu trực tiếp khi xác định được tệp hoặc ô duy nhất. Bộ chọn thử nghiệm chỉ chạy khi gọi `/lora`.
- Hồ sơ dùng `workspaces/projects/`. Sao lưu và đối chiếu trước khi chuyển thủ công từ `projects/`.

### Fixed

- Giữ dữ liệu khi gỡ bản mới. Trước khi nâng cấp, dừng hub và sao lưu toàn bộ thư mục dữ liệu. Tránh chạy trình gỡ 0.4.0 trên thư mục chứa dữ liệu.
- Giữ hiệu lực bản sao lưu khi phát lại yêu cầu không đổi. So khớp chủ đề Unicode và mã kỹ thuật đầy đủ.
- Xác minh SHA-256 của Python nhúng trước khi giải nén.

[Unreleased]: https://github.com/www-donghanhcungban-org/X-MCP/compare/v0.4.0...HEAD
