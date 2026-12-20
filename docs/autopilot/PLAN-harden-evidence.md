# Phát hành sau PR #88

> Duyệt D-020. Phạm vi theo BLUEPRINT.md của hồ sơ cli-tool S.

- [x] `T-093` Quét mỗi PR và cập nhật phụ thuộc định kỳ (files: .github/, tests/test_security_policy.py) — Gate: `.venv/Scripts/python.exe -m unittest tests.test_security_policy`
- [x] `T-094` Rà lại phạm vi cấu hình, tài liệu vận hành và các lệnh CLI (files: tests/test_release.py, docs/ops/, README.md, .env.example, .gitignore, CHANGELOG.md, PROGRESS.md) — Gate: `.venv/Scripts/python.exe -m unittest tests.test_release tests.test_cli tests.test_auth tests.test_doctor`
- [ ] `T-095` Kiểm tra toàn bộ điều kiện bắt buộc trước khi ký (sau: T-093, T-094; files: BLUEPRINT.md) — Gate: `.venv/Scripts/python.exe .xtemplates/scripts/xt.py blueprint-status BLUEPRINT.md --strict --run`
