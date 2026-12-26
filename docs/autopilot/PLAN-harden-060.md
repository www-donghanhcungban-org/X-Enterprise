# X-Enterprise 0.6.0

> Duyệt D-047 · Blueprint BLUEPRINT.md

Giữ v0.5.0 để quay lại. Kiểm ứng viên sau merge, đối chiếu tệp cài và ZIP rồi xin chữ ký phát hành cho đúng ứng viên.

- [x] `T-102` Đồng bộ phiên bản và ghi chú phát hành (files: VERSION, pyproject.toml, src/xmcp/, addin/, CHANGELOG.md, docs/ops/) — Gate: `.venv/Scripts/python.exe -m unittest tests.test_release`
- [x] `T-103` Kiểm sổ audit (files: docs/ops/) — Gate: `.venv/Scripts/python.exe .xtemplates/scripts/xt.py audit check docs/ops/AUDIT-STATUS.md --strict`
