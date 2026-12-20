"""Tạo bản nền mới cho DWG đã bind theo quy ước dự án, dùng AutoCAD 2026."""

import argparse
import csv
import hashlib
import json
import os
import subprocess
from pathlib import Path

import qa


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def run(source, output, gap=None, audit_only=False):
    source = source.resolve(strict=True)
    output = output.resolve()
    if not source.is_file() or source.suffix.lower() != ".dwg":
        raise ValueError("Cần tệp DWG")
    root = Path(__file__).resolve().parents[2]
    dll = (root / ".build/mep/MepClean.dll").resolve(strict=True)
    if not dll.as_posix().isascii():
        raise ValueError("AutoCAD NETLOAD cần đường dẫn DLL chỉ gồm ký tự ASCII.")
    original = digest(source)
    output.mkdir(exist_ok=False, parents=True)
    work = output / "work"
    work.mkdir()
    script = work / "run.scr"
    script.write_text(f'_.NETLOAD\n"{dll.as_posix()}"\nXMCPCLEANMEP\n_.QUIT\n_Y\n', encoding="ascii")
    # Fixed executable, locally generated script, no shell. DWG path is only passed via environment.
    with (work / "console.log").open("xb") as log:
        subprocess.run(
            [r"C:\Program Files\Autodesk\AutoCAD 2026\accoreconsole.exe", "/s", str(script), "/l", "en-US"],
            env=dict(
                os.environ,
                XMCP_SOURCE=str(source),
                XMCP_OUTPUT=str(work),
                XMCP_AUDIT_ONLY=str(int(audit_only)),
            ),
            stdin=subprocess.DEVNULL,
            stdout=log,
            stderr=subprocess.STDOUT,
            timeout=300,
            creationflags=subprocess.CREATE_NO_WINDOW,
            cwd=work,
            check=True,
        )
    if digest(source) != original or (work / "error.txt").exists():
        raise RuntimeError("Nguồn thay đổi hoặc đọc DWG lỗi. Xem work.")
    audit = json.loads((work / "audit.json").read_text(encoding="utf8"))
    before = json.loads((work / "before.json").read_text(encoding="utf8"))
    if audit_only or not audit:
        qa.report(before, output, gap)
        qa.write(
            output / "du-kien-go.csv",
            ["Owner", "Layer", "Name", "Type", "Handle", "Definition"],
            [row.values() for row in audit],
        )
        (output / "kiem-tra.txt").write_text(
            f"SHA256 nguồn {original}\nChỉ kiểm. Chưa gỡ phần tử nào.\n", encoding="utf8"
        )
        print("Chỉ kiểm bản gốc. Không tạo DWG.")
        return
    if not (work / "verified.txt").exists() or json.loads((work / "delta.json").read_text()) != []:
        raise RuntimeError("Đối chiếu không đạt. Không dùng bản nháp trong work.")
    after = json.loads((work / "after.json").read_text(encoding="utf8"))
    removed = {row["Handle"] for row in audit if row["Owner"].upper() == "*MODEL_SPACE"}
    parents = set(json.loads((work / "parents.json").read_text()))
    extents = []
    changed = qa.compare(before, after, removed, parents, extents)
    qa.write(output / "khung-bao.csv", ["Handle", "Layer", "Before", "After"], extents)
    if changed:
        (work / "changed.json").write_text(json.dumps(changed), encoding="utf8")
        raise RuntimeError("Hình học hoặc dữ liệu Model thay đổi. Xem work/changed.json.")
    qa.report(after, output, gap)
    with (output / "da-go.csv").open("x", encoding="utf-8-sig", newline="") as stream:
        writer = csv.writer(stream)
        writer.writerow(audit[0])
        for row in audit:
            writer.writerow(
                "'" + x if x.lstrip().startswith(("=", "+", "-", "@")) else x for x in row.values()
            )
    candidate = work / "candidate.dwg"
    target = output / (source.stem + "-nen-sach.dwg")
    summary = (
        f"SHA256 nguồn {original}\nSHA256 kết quả {digest(candidate)}\n"
        f"Model trực tiếp {sum(r['Owner'].upper() == '*MODEL_SPACE' for r in audit)}\n"
        f"Khung bao nền đổi sau gỡ lồng cần rà {len(extents)} (khung-bao.csv)\n"
        f"Toàn bộ phần tử đã kiểm {(work / 'verified.txt').read_text()}\n"
        "Đã đối chiếu hình học Model trong phạm vi hỗ trợ. Xem tong-quan.json trước khi bóc.\n"
    )
    (output / "kiem-tra.txt").write_text(summary, encoding="utf8")
    candidate.rename(target)
    print(target)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--gap", type=float, help="Khoảng hở cần rà theo đơn vị DWG")
    parser.add_argument("--audit-only", action="store_true", help="Chỉ kiểm và liệt kê dự kiến gỡ")
    args = parser.parse_args()
    run(args.source, args.output, args.gap, args.audit_only)
