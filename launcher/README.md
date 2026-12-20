# AI-Launch trong X-MCP

## Máy chủ VPS

Mở **Cài đặt → Máy chủ VPS**. Chọn **SSH** để mở terminal hoặc **Mở AI + SSH** để mở thêm trợ lý cục bộ. Kiểm tra đúng máy và dấu vân tay trong terminal. AI không tự đọc kết quả SSH, gửi lệnh hay tải hồ sơ lên VPS. Phiên SSH cần mạng và gửi những lệnh bạn nhập. Trạng thái có hồ sơ chỉ phản ánh tệp trên máy.

| Hồ sơ | Trình kết nối cục bộ |
|---|---|
| DHCB | `C:\VPS\Connect-Vps.ps1 dhcb` |
| VPS cũ | `C:\VPS\Connect-Vps.ps1 vps-cu` |
| Instabox | `C:\VPS\INSTABOX.SH\XAgent.ps1 Shell` |
| Bí danh khác | Mở cấu hình OpenSSH trong tab, lưu một tên cụ thể mỗi dòng Host rồi đọc lại. Không liệt kê wildcard hay Include. |

Chuẩn bị AI một lần trên Windows x64 bằng `python launcher/setup_ai.py`. Tải [llama.cpp b13527](https://github.com/ggml-org/llama.cpp/releases/tag/b13527) và [Qwen2.5 0.5B Q4_K_M](https://huggingface.co/Qwen/Qwen2.5-0.5B-Instruct-GGUF/tree/9217f5db79a29953eb74d5343926648285ec7e67) vào `%LOCALAPPDATA%\XMCP\offline-ai`, đối chiếu SHA-256. Mô hình nhỏ dành cho hỏi đáp, có thể trả lời sai. Bộ cài không chứa mô hình hay thông tin kết nối. Các lệnh AI tùy chỉnh trong tab dự án có thể dùng mạng theo cấu hình riêng.

Kiểm thử bằng `python launcher/smoke.py --browser` với Playwright và Edge. Kiểm thử chặn yêu cầu mở phiên trước khi kết nối.

Nguồn [AI-Launch 1.4.1](https://github.com/www-donghanhcungban-org/AI-Launch/tree/6e48eb36593ecaa12c104bd8b4a1231e4ff11bc1) theo [MIT](LICENSE.txt). Dùng backend C#, giao diện và biểu tượng gốc. X-MCP biên dịch trực tiếp bằng .NET Framework trên Windows, thay tiêu đề và áp dụng Double Folder khi clone cả ở form lẫn backend.

Chạy `python launcher/build.py` rồi `xmcp launcher open`. Bộ cài đóng gói thư mục launcher và tạo lối tắt Start. Nếu bản cũ đang mở, thoát từ giao diện trước khi dùng bản tích hợp vì hai bản dùng chung cấu hình và phiên.

AI-Launch lưu đường dẫn, distro và lựa chọn lệnh ở `%APPDATA%\AI-Launch\config.json`. Lệnh sync chỉ nhập thông tin định vị vào sổ hub. Mã và phụ thuộc của từng dự án ở nguyên trong repo riêng. Chỉ kiểm tra hoặc sửa repo theo yêu cầu người dùng. Việc mở terminal do người dùng chọn trong ứng dụng Windows. Hub MCP không cung cấp công cụ chạy shell.
