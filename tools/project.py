"""Local project workspace. Run from the repository with python tools/project.py."""

import argparse
import hashlib
import json
import re
import shutil
import subprocess
import sys
from pathlib import Path

REPO = Path(__file__).resolve().parents[1]
ROOT = REPO / "x-workspaces" / "projects"


def directory(base, name):
    if not re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9_-]{0,63}", name) or re.fullmatch(
        r"CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9]", name, re.I
    ):
        raise ValueError(f"Mã không hợp lệ: {name}")
    path = base / name
    if path.resolve() != path.absolute():
        raise ValueError("Không dùng liên kết hoặc junction")
    return path


def digest(file):
    with file.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def inventory(folder):
    if folder.resolve() != folder.absolute() or not folder.is_dir():
        raise ValueError(f"Thư mục không hợp lệ: {folder}")
    result = {}
    for file in sorted(folder.rglob("*")):
        if file.resolve() != file.absolute() or file.is_symlink():
            raise ValueError(f"Liên kết không được phép: {file}")
        if file.is_file():
            result[file.relative_to(folder).as_posix()] = digest(file)
    return result


def init(project, sources):
    if project.exists():
        raise ValueError("Mã dự án đã tồn tại")
    names = set()
    for file in sources:
        if not file.is_file() or file.is_symlink() or file.name.casefold() in names:
            raise ValueError(f"Nguồn thiếu, liên kết hoặc trùng tên: {file}")
        names.add(file.name.casefold())
    project.mkdir(parents=True)
    for name in ("nguon", "lan-chay"):
        (project / name).mkdir()
    for file in sources:
        target = project / "nguon" / file.name
        shutil.copyfile(file, target)
        if digest(target) != digest(file):
            raise ValueError(f"Sao chép không khớp: {file}")


def start(project, revision, drawing):
    source = project / "nguon"
    files = inventory(source)
    if drawing not in files or Path(drawing).name != drawing or not drawing.lower().endswith(".dwg"):
        raise ValueError("Cần tên DWG trực tiếp trong nguon")
    folder = directory(project / "lan-chay", revision)
    folder.mkdir()
    for name in ("ban-ve", "excel", "nghiem-thu"):
        (folder / name).mkdir()
    return folder, files


def validate_books(folder):
    from zipfile import ZipFile

    books = list((folder / "excel").glob("*.xlsx"))
    if (
        len(books) != 2
        or not any(p.name.startswith("Bảng Khối Lượng - ") for p in books)
        or not any(p.name == "Bảng Khối Lượng Vật Tư Phụ.xlsx" for p in books)
    ):
        raise ValueError("Cần đúng hai bảng Excel")
    for book in books:
        with ZipFile(book) as archive:
            if "xl/workbook.xml" not in archive.namelist() or archive.testzip():
                raise ValueError(f"Tệp Excel lỗi: {book.name}")


def finalize(project, folder, drawing, files):
    report = folder / "kiem-tra"
    if digest(project / "nguon" / drawing) != files[drawing] or inventory(project / "nguon") != files:
        raise ValueError("Nguồn thay đổi khi đang chạy")
    if (report / "kiem-tra.txt").read_text(encoding="utf8").splitlines()[0] != "SHA256 nguồn " + files[
        drawing
    ]:
        raise ValueError("Sai nguồn báo cáo")
    summary = json.loads((report / "tong-quan.json").read_text(encoding="utf8"))
    if not summary["model"]:
        raise ValueError("Model trống")
    validate_books(folder)
    review = folder / "nghiem-thu" / "RA-SOAT.md"
    review.write_text(
        f"""# {project.name} · {folder.name}

Nguồn {drawing} · {summary["model"]} phần tử Model · {summary["dimensions"]} DIM.

- [ ] Kiểm phiên bản DWG, phạm vi, đơn vị và tỷ lệ theo từng vùng.
- [ ] So mặt bằng, mặt cắt, sơ đồ hệ và các vùng lặp.
- [ ] Xử lý DIM bất thường, trùng nét, khe hở và đối tượng chưa phân loại.
- [ ] Đối chiếu từng đốt, phụ kiện và lượng thiếu kích thước với BOQ.
- [ ] Xác nhận định mức giá treo, liên kết và vật tư trước khi mua.
- [ ] Ghi người duyệt, ngày và phiên bản phát hành.

Chỉ sửa bản rà soát này. Tạo lần chạy mới nếu thay đổi dữ liệu đã kiểm.
""",
        encoding="utf8",
    )
    outputs = {part: inventory(folder / part) for part in ("kiem-tra", "ban-ve", "excel")}
    manifest = dict(
        project=project.name, revision=folder.name, drawing=drawing, sources=files, outputs=outputs
    )
    with (folder / "manifest.json").open("x", encoding="utf8") as f:
        json.dump(manifest, f, ensure_ascii=False, indent=2)


def check(project, revision):
    folder = directory(project / "lan-chay", revision)
    file = folder / "manifest.json"
    if not file.is_file() or file.is_symlink():
        raise ValueError("Chưa hoàn tất lần chạy")
    manifest = json.loads(file.read_text(encoding="utf8"))
    if (manifest["project"], manifest["revision"]) != (project.name, revision):
        raise ValueError("Sai dự án hoặc phiên bản")
    if inventory(project / "nguon") != manifest["sources"]:
        raise ValueError("Nguồn đã thay đổi. Giữ bản cũ và tạo lần chạy mới.")
    for part in ("kiem-tra", "ban-ve", "excel"):
        if inventory(folder / part) != manifest["outputs"][part]:
            raise ValueError(f"Kết quả thay đổi: {part}")
    validate_books(folder)
    print(f"{project.name}/{revision} · Khớp dữ liệu · Xem nghiệm thu riêng")


def plot(source, folder):
    work = folder / "kiem-tra" / "plot"
    work.mkdir()
    copy = work / "model.dwg"
    shutil.copyfile(source, copy)
    target = folder / "ban-ve" / "Model.pdf"
    script = work / "plot.scr"
    script.write_text(
        """_.TILEMODE
1
_.BACKGROUNDPLOT
0
_.-PLOT
_Y
Model
DWG To PDF.pc3
ISO full bleed A0 (1189.00 x 841.00 MM)
_M
_L
_N
_E
_F
_C
_Y
monochrome.ctb
_N
_A
"""
        + target.as_posix()
        + """
_N
_Y
_.QUIT
_Y
""",
        encoding="ascii",
    )
    with (work / "plot.log").open("xb") as log:
        subprocess.run(
            [
                r"C:\Program Files\Autodesk\AutoCAD 2026\accoreconsole.exe",
                "/i",
                str(copy),
                "/s",
                str(script),
                "/l",
                "en-US",
            ],
            cwd=work,
            stdin=subprocess.DEVNULL,
            stdout=log,
            stderr=subprocess.STDOUT,
            timeout=180,
            check=True,
            creationflags=subprocess.CREATE_NO_WINDOW,
        )
    with target.open("rb") as pdf:
        if pdf.read(5) != b"%PDF-":
            raise ValueError("Bản in lỗi")


def run(project, revision, drawing, gap, clean, label, profile_name=None, order_name=None):
    if not label or len(label) > 64 or not re.fullmatch(r"[\w .()-]+", label) or label.endswith((" ", ".")):
        raise ValueError("Tên tầng không hợp lệ")
    from project_excel import export
    from mep_audit import configuration, process
    from mep_orders import load_order

    profile = {}
    if profile_name:
        if Path(profile_name).name != profile_name or not profile_name.lower().endswith(".json"):
            raise ValueError("Cần tên tệp JSON trực tiếp trong dự án")
        rules = project / profile_name
        if rules.resolve() != rules.absolute() or rules.is_symlink() or not rules.is_file():
            raise ValueError("Cấu hình không hợp lệ")
        profile = json.loads(rules.read_text(encoding="utf-8-sig"))
        configuration(profile)
    order = None
    if order_name:
        if (
            Path(order_name).name != order_name
            or order_name not in inventory(project / "nguon")
            or Path(order_name).suffix.lower() not in {".xlsx", ".csv"}
        ):
            raise ValueError("Chọn đơn XLSX hoặc CSV trong nguon")
        order = project / "nguon" / order_name
        # Đơn sai cột thì báo ngay, không để AutoCAD chạy vài phút rồi mới dừng.
        load_order(order, profile)

    sys.path.insert(0, str(REPO / "addin" / "MepClean"))
    from run import run as analyze

    if not (project / "lan-chay" / revision).resolve().as_posix().isascii():
        raise ValueError("Cần đường dẫn ASCII cho script AutoCAD. Chưa tạo lần chạy.")
    folder, files = start(project, revision, drawing)
    source = project / "nguon" / drawing
    report = folder / "kiem-tra"
    if clean:
        analyze(source, report / "truoc-loc", gap, audit_only=True)
        analyze(source, report / "sau-loc", gap, audit_only=False)
        for file in (report / "sau-loc").iterdir():
            if file.suffix.lower() == ".dwg":
                shutil.copyfile(file, folder / "ban-ve" / file.name)
            elif file.is_file():
                shutil.copyfile(file, report / file.name)
    else:
        analyze(source, report, gap, audit_only=True)
    plot(next((folder / "ban-ve").glob("*.dwg"), source), folder)
    (report / "quy-tac.json").write_text(json.dumps(profile, ensure_ascii=False, indent=2), encoding="utf8")
    evidence = process(report, profile, order)
    export(folder, project.name, label, drawing, evidence)
    finalize(project, folder, drawing, files)
    check(project, revision)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    sub = parser.add_subparsers(dest="action", required=True)
    sub.add_parser("list")
    for action in ("init", "run", "check"):
        cmd = sub.add_parser(action)
        cmd.add_argument("project")
        if action == "init":
            cmd.add_argument("sources", nargs="*", type=Path)
        else:
            cmd.add_argument("revision")
        if action == "run":
            cmd.add_argument("drawing")
            cmd.add_argument("--floor", required=True)
            cmd.add_argument("--profile", help="Tên JSON trong thư mục dự án")
            cmd.add_argument("--order", help="Tên đơn XLSX hoặc CSV trong nguon")
            cmd.add_argument("--gap", type=float)
            cmd.add_argument("--clean", action="store_true", help="Gỡ MEP nền đã bind trên bản sao")
    args = parser.parse_args()
    if args.action == "list":
        for project in sorted(ROOT.iterdir()):
            if project.is_dir() and project.absolute() == project.resolve():
                folder = directory(project, "lan-chay")
                if folder.is_dir() or (project / "DU-AN.md").is_file():
                    print(project.name)
                    if not folder.is_dir():
                        continue
                    for f in sorted(folder.iterdir()):
                        if f.is_dir() and f.resolve() == f.absolute():
                            state = "có manifest" if (f / "manifest.json").is_file() else "DỞ • không dùng"
                            print(f"  {f.name} · {state}")
        return
    project = directory(ROOT, args.project)
    if args.action == "init":
        init(project, args.sources)
        print(project)
    elif args.action == "check":
        check(project, args.revision)
    else:
        run(project, args.revision, args.drawing, args.gap, args.clean, args.floor, args.profile, args.order)


if __name__ == "__main__":
    main()
