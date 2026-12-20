# X-MCP 0.5.0 · kiểm tra trước phát hành

> Duyệt: D-016 · Blueprint: BLUEPRINT.md

Giữ dữ liệu khi nâng cấp cho người dùng Windows. Đối chiếu các tệp phiên bản và kiểm tra gói bằng dữ liệu giả. Không triển khai vào hồ sơ đang dùng.

- [x] `T-090` Kiểm tra bản cài, phiên bản và lưu giữ dữ liệu (files: installer/, tests/, src/, addin/, scripts/, pyproject.toml) — Gate: `.venv/Scripts/python.exe -m unittest tests.test_release tests.test_memory`
- [x] `T-091` Kiểm tra launcher và Office (files: launcher/, office/) — Gate: `python scripts/check_project.py --extras-only`
- [x] `T-092` Kiểm tra trước công bố (sau: T-090, T-091; files: docs/ops/, BLUEPRINT.md) — Gate: `python .xtemplates/scripts/xt.py audit check docs/ops/AUDIT-STATUS.md --strict`
