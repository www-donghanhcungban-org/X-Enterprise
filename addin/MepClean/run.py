"""Tạo bản nền mới cho DWG đã bind theo quy ước dự án, dùng AutoCAD 2026."""
import argparse
import csv
import hashlib
import json
import os
from pathlib import Path
import subprocess


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def run(source, output):
    source = source.resolve(strict=True)
    output = output.resolve()
    if not source.is_file() or source.suffix.lower() != ".dwg":
        raise ValueError("Cần tệp DWG")
    root = Path(__file__).resolve().parents[2]
    dll = (root / ".build/mep/MepClean.dll").resolve(strict=True)
    original = digest(source)
    output.mkdir(exist_ok=False, parents=True)
    work = output / "work"
    work.mkdir()
    script = work / "run.scr"
    script.write_text(f'_.NETLOAD\n"{dll.as_posix()}"\nXMCPCLEANMEP\n_.QUIT\n_Y\n', encoding="ascii")
    with (work / "console.log").open("xb") as log:
        subprocess.run(
            [r"C:\Program Files\Autodesk\AutoCAD 2026\accoreconsole.exe", "/s", str(script), "/l", "en-US"],
            env=dict(os.environ, XMCP_SOURCE=str(source), XMCP_OUTPUT=str(work)),
            stdin=subprocess.DEVNULL, stdout=log, stderr=subprocess.STDOUT, timeout=300,
            creationflags=subprocess.CREATE_NO_WINDOW, cwd=work, check=True,
        )
    if digest(source) != original or (work / "error.txt").exists():
        raise RuntimeError("Nguồn thay đổi hoặc đọc DWG lỗi. Xem work.")
    audit = json.loads((work / "audit.json").read_text(encoding="utf8"))
    if not audit:
        print("Không có phần tử khớp. Không tạo DWG.")
        return
    if not (work / "verified.txt").exists() or json.loads((work / "delta.json").read_text()) != []:
        raise RuntimeError("Đối chiếu không đạt. Không dùng bản nháp trong work.")
    with (output / "da-go.csv").open("x", encoding="utf-8-sig", newline="") as stream:
        writer = csv.writer(stream)
        writer.writerow(audit[0])
        for row in audit:
            writer.writerow("'" + x if x.lstrip().startswith(("=", "+", "-", "@")) else x for x in row.values())
    candidate = work / "candidate.dwg"
    target = output / (source.stem + "-nen-sach.dwg")
    summary = (
        f"SHA256 nguồn {original}\nSHA256 kết quả {digest(candidate)}\n"
        f"Model trực tiếp {sum(r['Owner'].upper() == '*MODEL_SPACE' for r in audit)}\n"
        f"Toàn bộ phần tử đã kiểm { (work / 'verified.txt').read_text() }\n"
        "Không còn phần tử khớp quy tắc trong phạm vi lọc. Không so hình học.\n"
    )
    (output / "kiem-tra.txt").write_text(summary, encoding="utf8")
    candidate.rename(target)
    print(target)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    run(args.source, args.output)
