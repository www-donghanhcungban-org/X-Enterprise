# X-MCP 0.5.0 · kiểm lại trên ứng viên phát hành

> Duyệt: D-040 · Blueprint: BLUEPRINT.md

Chạy lại mọi Gate trên đúng commit định phát hành. Không sửa mã; đỏ thì mở PR sửa rồi kiểm lại từ đầu.

- [ ] `T-096` Hub (files: src/, tests/) — Gate: `.venv/Scripts/python.exe -m unittest discover -s tests -t .`
- [ ] `T-097` Launcher và Office (files: launcher/, office/) — Gate: `.venv/Scripts/python.exe scripts/check_project.py --extras-only`
- [ ] `T-098` Add-in (files: addin/) — Gate: `dotnet test addin/tests/XmcpPure.Tests --nologo`
- [ ] `T-099` Ứng dụng desktop (files: desktop/) — Gate: `.venv/Scripts/python.exe scripts/test_desktop.py`
- [ ] `T-100` Sổ rà (files: docs/ops/) — Gate: `python .xtemplates/scripts/xt.py audit check docs/ops/AUDIT-STATUS.md --strict`
