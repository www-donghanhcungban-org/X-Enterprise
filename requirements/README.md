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

Với giọng đọc, sửa `voice.in` rồi khóa lại ngay trên Windows x64 với Python 3.13. Cờ `--python-platform x86_64-pc-windows-msvc` của uv 0.12.17 bỏ sót các DLL có điều kiện `platform_machine == 'AMD64'`. `voice-excludes.txt` loại giao diện web Gradio nên `uv pip check` báo thiếu Gradio của VieNeu. Các phụ thuộc khác phải đủ.

```powershell
uv pip compile requirements/voice.in --excludes requirements/voice-excludes.txt --generate-hashes --python 3.13 --emit-index-annotation --index https://pypi.org/simple --default-index https://download.pytorch.org/whl/cu132 --index-strategy unsafe-first-match --only-binary :all: --custom-compile-command "xem requirements/README.md" -o requirements/voice.txt
python -m unittest tests.test_security_policy.SecurityPolicyTest.test_voice_lock_records_package_origins
uvx pip-audit -r requirements/voice.txt --require-hashes --disable-pip
```

Khi tạo khóa, uv ưu tiên PyPI rồi mới tìm phiên bản còn thiếu trên kho CUDA. Kiểm tra từng dòng `# from` trước khi duyệt. Chỉ `torch` và `torchaudio` được lấy từ kho CUDA. Khi cài, trình thiết lập chỉ bổ sung hai trang wheel tương ứng và kiểm SHA-256. Sau khi đổi khóa, chạy `python launcher/setup_voice.py --only runtime` để đồng bộ.

Ngày 26/12/2026, D-043 ghim [torch 2.16.0](https://download.pytorch.org/whl/cu132/torch/) và [torchaudio 2.11.1](https://pypi.org/project/torchaudio/2.11.1/) cho CUDA 13.2. CI quét thêm phiên bản công khai của hai gói vì pip-audit bỏ qua hậu tố CUDA. Đã thử đọc và nghe lại trên CPU và NVIDIA RTX A1000 (driver 596.71). Khi nâng, đổi cả `CUDA_INDEX` trong `launcher/setup_voice.py`.

[CVE-2026-137940](https://github.com/advisories/GHSA-rr9w-vmjp-9cg9) ảnh hưởng ImageMath của Pillow 13.0.0. [Bản sửa nguồn](https://github.com/python-pillow/Pillow/pull/10641) chưa có trong bản ổn định ngày 26/12/2026. Kiểm thử chặn tham chiếu trực tiếp đến ImageMath. Khi có bản vá, nâng Pillow, tạo lại khóa dev và gỡ ngoại lệ trước 22/01/2027.

Kiểm lại từ môi trường ảo mới theo [README](../README.md). Nếu pip báo thiếu wheel, sai hash hoặc bản kê xung đột, dừng dựng và rà nguồn gói. Với NuGet, kiểm tra thay đổi trong `addin/tests/XmcpPure.Tests/packages.lock.json`, chạy restore với `--locked-mode` rồi chạy test với `--no-restore`. Giữ bản kê và khóa trong cùng PR. Các DLL AutoCAD đến từ bản cài trên máy, ngoài phạm vi NuGet.
