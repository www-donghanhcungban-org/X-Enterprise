# Kiểm tra ứng viên 0.7.0

D-060. Dùng dữ liệu giả. Giữ bản 0.6.0 để quay lui. Chỉ phát hành sau khi có biên bản T-112, T-113 và G7 cho đúng nguồn.

- [x] `T-120` Kiểm chuyển tiêu điểm sau khi cảnh báo thay đổi (files: desktop/XEnterprise.Tests/LessonTests.cs, docs/autopilot/) — Gate: `.venv/Scripts/python.exe scripts/test_desktop.py`
- [ ] `T-121` Chuẩn bị nguồn và bộ cài ứng viên để thử T-112 (files: VERSION, pyproject.toml, src/xmcp/, addin/, CHANGELOG.md, docs/ops/) — Gate: `.venv/Scripts/python.exe -m unittest tests.test_release tests.test_release_assets tests.test_security_policy`
