"""Thử XE_THUVIEN trên accoreconsole với thư viện giả dùng chung block con: python thu_vien.py <XEnterprise.Mep.AutoCAD.dll>

Thư viện, bản vẽ và cài đặt X-MEP đều nằm trong thư mục tạm. Bản vẽ thử không được lưu.
"""

from __future__ import annotations

import os
import subprocess
import sys
import tempfile
from pathlib import Path

ACAD = Path(os.environ.get("XMCP_ACAD_DIR", r"C:\Program Files\Autodesk\AutoCAD 2026"))


def block(name: str, *items: str, attributes: bool = False) -> str:
    head = f'(entmake (list (cons 0 "BLOCK") (cons 2 "{name}") (cons 70 {2 if attributes else 0}) (list 10 0.0 0.0 0.0)))'
    return "\n".join([head, *(f"(entmake '({item}))" for item in items), "(entmake '((0 . \"ENDBLK\")))"])


def insert(name: str, *extra: str) -> str:
    return " ".join([f'(0 . "INSERT") (2 . "{name}") (10 5.0 5.0 0.0) (41 . 2.0) (50 . 0.3)', *extra])


def tag(width: float) -> str:
    """Block con dùng chung, gồm mọi loại đối tượng mà lệnh tự so được."""
    return block(
        "TAG_CHUNG",
        f'(0 . "LINE") (62 . 3) (10 0.0 0.0 0.0) (11 {width} 0.0 0.0)',
        '(0 . "CIRCLE") (10 1.0 2.0 0.0) (40 . 3.3333333333)',
        '(0 . "ARC") (10 1.0 2.0 0.0) (40 . 4.0) (50 . 0.1) (51 . 2.0)',
        '(0 . "LWPOLYLINE") (100 . "AcDbEntity") (100 . "AcDbPolyline") (90 . 3) (70 . 1)'
        " (10 0.0 0.0) (42 . 0.5) (10 9.0 0.0) (10 9.0 7.0)",
        '(0 . "TEXT") (10 0.0 0.0 0.0) (11 4.0 4.0 0.0) (72 . 1) (73 . 2) (40 . 2.5) (1 . "ONG GIO")',
        '(0 . "MTEXT") (100 . "AcDbEntity") (100 . "AcDbMText") (10 0.0 9.0 0.0) (40 . 2.5) (41 . 50.0) (1 . "A\\\\PB")',
        '(0 . "SOLID") (10 0.0 0.0 0.0) (11 1.0 0.0 0.0) (12 0.0 1.0 0.0) (13 1.0 1.0 0.0)',
        '(0 . "ATTDEF") (10 0.0 0.0 0.0) (40 . 2.5) (1 . "-") (3 . "Ma") (2 . "MA") (70 . 1)',
        attributes=True,
    )


NGOAI = (
    '(entmake (list (cons 0 "BLOCK") (cons 2 "TAG_NGOAI") (cons 70 0) (list 10 0.0 0.0 0.0)))\n'
    f"(entmake '({insert('TAG_CHUNG', '(66 . 1)')}))\n"
    '(entmake \'((0 . "ATTRIB") (10 5.0 5.0 0.0) (40 . 2.5) (1 . "OG-01") (2 . "MA") (70 . 1)))\n'
    "(entmake '((0 . \"SEQEND\")))\n(entmake '((0 . \"ENDBLK\")))"
)
MAT = block("TAG_MAT", '(0 . "3DFACE") (10 0.0 0.0 0.0) (11 1.0 0.0 0.0) (12 1.0 1.0 0.0) (13 0.0 1.0 0.0)')
VONG = '(0 . "CIRCLE") (10 0.0 0.0 0.0) (40 . 8.0)'
THUVIEN = [
    tag(10.0),
    NGOAI,
    MAT,
    *(block(name, VONG, insert("TAG_NGOAI")) for name in ("VAN_A", "VAN_B")),
    *(block(name, VONG, insert("TAG_MAT")) for name in ("VAN_D", "VAN_E")),
    f"(entmake '({insert('TAG_CHUNG')}))",
]
KHAC = [tag(11.0), block("VAN_C", VONG, insert("TAG_CHUNG"))]


def run(folder: Path, name: str, lines: list[str]) -> str:
    script = folder / f"{name}.scr"
    script.write_text("\n".join([*lines, "_.QUIT", "_Y", ""]), encoding="ascii")
    done = subprocess.run(
        [str(ACAD / "accoreconsole.exe"), "/s", str(script), "/l", "en-US"],
        env={**os.environ, "XMEP_DATADIR": str(folder / "cai-dat")},
        stdin=subprocess.DEVNULL,
        capture_output=True,
        timeout=110,
        check=False,
    )
    return done.stdout.decode("utf-16-le", "replace")


def main() -> int:
    sys.stdout.reconfigure(encoding="utf-8")  # type: ignore[union-attr]
    dll = Path(sys.argv[1]).resolve(strict=True)
    with tempfile.TemporaryDirectory(prefix="xmep-thu-vien-") as tmp:
        folder, kho = Path(tmp).resolve(), Path(tmp).resolve() / "kho"
        kho.mkdir()
        for name, items in (("THUVIEN", THUVIEN), ("KHAC", KHAC)):
            log = run(folder, name, [*items, f'(command "_.SAVEAS" "" "{(kho / name).as_posix()}.dwg")'])
            if not (kho / f"{name}.dwg").is_file():
                print(log[-3000:])
                return 1
        # Tệp: 1 KHAC, 2 THUVIEN. Block của THUVIEN: TAG_CHUNG, TAG_MAT, TAG_NGOAI, VAN_A, VAN_B, VAN_D, VAN_E. Của KHAC: TAG_CHUNG, VAN_C.
        dat = ["0,0", "1", "0", ""]
        out = folder / "ket-qua.txt"
        names = ["VAN_A", "VAN_B", "VAN_C", "VAN_D", "VAN_E", "THUVIEN"]
        ghi = " ".join(f'(princ (if (tblsearch "BLOCK" "{name}") "{name} " "") f)' for name in names)
        dem = f'(progn (setq f (open "{out.as_posix()}" "a")) {ghi} (princ "\\n" f) (close f) (princ))'
        log = run(
            folder,
            "thu",
            [
                f'(command "_.NETLOAD" "{dll.as_posix()}")',
                *["XE_THUVIEN", str(kho), "2", "ChonBlock", "4", *dat],
                *["XE_THUVIEN", "2", "ChonBlock", "5", *dat, dem],  # chung TAG_NGOAI, TAG_CHUNG giống hệt
                *["XE_THUVIEN", "1", "ChonBlock", "2", dem],  # TAG_CHUNG khác hình
                *["XE_THUVIEN", "2", "ChonBlock", "6", *dat],
                *["XE_THUVIEN", "2", "ChonBlock", "7", "", dem],  # 3DFACE không so được, Enter = Không
                *["XE_THUVIEN", "2", "ChonBlock", "7", "Co", *dat, dem],
                *["XE_THUVIEN", "2", "CaFile", *dat, dem],
            ],
        )
        got = [line.split() for line in out.read_text("ascii").splitlines()] if out.is_file() else []
    want = [
        ["VAN_A", "VAN_B"],
        ["VAN_A", "VAN_B"],
        ["VAN_A", "VAN_B", "VAN_D"],
        ["VAN_A", "VAN_B", "VAN_D", "VAN_E"],
        ["VAN_A", "VAN_B", "VAN_D", "VAN_E", "THUVIEN"],
    ]
    for line in log.splitlines():
        if "block con" in line or "Đã nạp" in line or "Lỗi" in line:
            print(line.strip())
    print("KẾT QUẢ: ĐẠT" if got == want else f"KẾT QUẢ: LỖI\ncần {want}\ncó  {got}\n{log[-3000:]}")
    return 0 if got == want else 1


if __name__ == "__main__":
    raise SystemExit(main())
