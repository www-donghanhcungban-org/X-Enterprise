# Phụ thuộc của bản dựng

Dùng môi trường ảo riêng. `uv pip compile` khóa SHA-256 cho năm tệp. Chỉ cài gói nhị phân có mã băm.

| Tệp | Môi trường |
|---|---|
| `build.txt` | setuptools, khớp `build-system.requires` |
| `runtime.txt` | Hub Windows |
| `dev.txt` | Runtime và công cụ kiểm thử |
| `voice.txt` | Giọng đọc riêng, ngoài hub. `voice-models.json` ghim commit và mã băm từng tệp model |
| `audit.txt` | Quét lỗ hổng trên CI, tách khỏi môi trường dự án |

Khi đổi `pyproject.toml`, chạy uv 0.12.17 từ gốc repo và rà cả phụ thuộc bắc cầu.

```powershell
'setuptools==84.2.1' | uv pip compile - --generate-hashes --no-header -o requirements/build.txt
uv pip compile pyproject.toml --universal --generate-hashes --no-header -o requirements/runtime.txt
uv pip compile pyproject.toml --extra dev --universal --generate-hashes --no-header -o requirements/dev.txt
dotnet restore addin/tests/XmcpPure.Tests --use-lock-file --force-evaluate
```

`pypdf` đọc PDF cho trang Trợ lý hồ sơ qua `office/extract.py`, nằm trong extra `dev` cùng openpyxl và Pillow. Bản 7.4.2 là bản ổn định mới nhất trên PyPI ngày 2026-12-24, giấy phép BSD-3-Clause, không kéo thêm gói nào.

Nâng công cụ quét thì sửa `audit.in` rồi khoá lại. Bản 2.10.1 là bản mới nhất trên PyPI ngày 2026-12-24.

```powershell
uv pip compile requirements/audit.in --python-version 3.13 --universal --generate-hashes --no-header -o requirements/audit.txt
```

Với giọng đọc, sửa `voice.in` rồi khoá lại. `voice-excludes.txt` bỏ Gradio, giao diện web mà dự án không dùng, cùng các gói chỉ nó cần.

```powershell
uv pip compile requirements/voice.in --excludes requirements/voice-excludes.txt --generate-hashes --python-version 3.13 --python-platform x86_64-pc-windows-msvc --index https://download.pytorch.org/whl/cu128 --index-strategy unsafe-best-match --only-binary :all: --custom-compile-command "xem requirements/README.md" -o requirements/voice.txt
uvx pip-audit -r requirements/voice.txt --require-hashes --disable-pip
```

Kiểm lại từ môi trường ảo mới theo [README](../README.md). Nếu pip báo thiếu wheel, sai hash hoặc bản kê xung đột, dừng dựng và rà nguồn gói. Với NuGet, kiểm tra thay đổi trong `addin/tests/XmcpPure.Tests/packages.lock.json`, chạy restore với `--locked-mode` rồi chạy test với `--no-restore`. Giữ bản kê và khóa trong cùng PR. Các DLL AutoCAD đến từ bản cài trên máy, ngoài phạm vi NuGet.
