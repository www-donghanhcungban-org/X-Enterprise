"""Thử trên bản vẽ trống bằng AutoCAD 2026, không nạp bridge HTTP."""

import argparse
import os
import subprocess
import tempfile
from pathlib import Path

from openpyxl import load_workbook

ROOT = Path(__file__).resolve().parents[3]
ACAD = Path(os.environ.get("XMCP_ACAD_DIR", r"C:\Program Files\Autodesk\AutoCAD 2026"))


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--preview", action="store_true")
    output = ROOT / ".build/installer"
    if parser.parse_args().preview:
        output /= "with-launcher"
    dll = (output / "stage/addin/XmcpBridge.bundle/Contents/2026/XEnterprise.Mep.AutoCAD.dll").resolve(strict=True)
    folder = Path(tempfile.mkdtemp(dir=ROOT / ".build", prefix="mep-"))
    script = folder / "test.scr"
    drawing = folder / "DEMO.dwg"
    script.write_text(
        f'(command "_.NETLOAD" "{dll.as_posix()}")\n'
        '(command "_.LINE" "0,0" "1000,0" "")\n'
        f'(command "_.SAVEAS" "" "{drawing.as_posix()}")\n'
        "XE_THONGTIN\nXE_XUATKL\n\n_.QUIT\n_Y\n",
        encoding="ascii",
    )
    run = subprocess.run(
        [ACAD / "accoreconsole.exe", "/s", script, "/l", "en-US"],
        env=dict(os.environ, XMEP_DATADIR=str(folder)),
        capture_output=True,
        cwd=folder,
        stdin=subprocess.DEVNULL,
        timeout=110,
    )
    log = run.stdout.decode("utf-16-le", "replace")
    (folder / "console.log").write_text(log, encoding="utf8")
    print(folder)
    reports = list(folder.glob("*_XuatKL_*.xlsx"))
    if run.returncode or len(reports) != 1:
        raise RuntimeError(log[-1600:])
    version = (ROOT / "VERSION").read_text(encoding="ascii").strip()
    if f"X-MEP {version} - " not in log:
        raise ValueError(f"Không thấy X-MEP {version} trong nhật ký AutoCAD")
    book = load_workbook(reports[0], read_only=True)
    try:
        if book.sheetnames != ["Block", "ChieuDai", "DienTich", "Dim", "Chu"]:
            raise ValueError(book.sheetnames)
        rows = list(book["ChieuDai"].values)
        if len(rows) != 3 or rows[1][2:] != (1, 1):
            raise ValueError(rows)
        print("PASS", reports[0], rows)
    finally:
        book.close()


if __name__ == "__main__":
    main()
