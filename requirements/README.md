# Phụ thuộc của bản dựng

`audit.txt` khóa riêng công cụ quét trên Linux Python 3.13. Tạo lại bằng lệnh sau.

```powershell
'pip-audit>=2.7,<3' | uv pip compile - --python-version 3.13 --python-platform x86_64-manylinux_2_28 --only-binary :all: --generate-hashes --no-header -o requirements/audit.txt
```

Ba tệp do uv pip compile sinh với SHA-256. `build.txt` dùng cho setuptools, `runtime.txt` dùng cho hub Windows, `dev.txt` bao gồm cả runtime và công cụ kiểm thử. Chỉ cài gói nhị phân đã có mã băm. Tập lệnh dựng cần được chạy bằng môi trường ảo dùng riêng cho dự án.

Khi thay đổi pyproject.toml, chạy từ thư mục gốc với uv 0.12.17. Đối chiếu cả thay đổi bắc cầu. Giữ phiên bản build khớp trường build-system.requires.

```powershell
'setuptools==84.2.1' | uv pip compile - --generate-hashes --no-header -o requirements/build.txt
uv pip compile pyproject.toml --universal --generate-hashes --no-header -o requirements/runtime.txt
uv pip compile pyproject.toml --extra dev --universal --generate-hashes --no-header -o requirements/dev.txt
dotnet restore addin/tests/XmcpPure.Tests --use-lock-file --force-evaluate
```

Kiểm lại từ môi trường ảo mới theo [README](../README.md). Nếu pip báo thiếu wheel, sai hash hoặc bản kê xung đột, dừng dựng và rà nguồn gói. Với NuGet, kiểm tra thay đổi trong `addin/tests/XmcpPure.Tests/packages.lock.json`, chạy restore với `--locked-mode` rồi chạy test với `--no-restore`. Giữ bản kê và khóa trong cùng PR. Các DLL AutoCAD đến từ bản cài trên máy, ngoài phạm vi NuGet.
