"""Thử drawing_save trong một phiên AutoCAD riêng: python chay_luu.py <nguồn.dwg>

Chép nguồn sang thư mục tạm (thu-luu.dwg), mở bằng acad.exe mới, vẽ một DIM, lưu, mở rồi đóng một bản sao nữa, thoát. Tệp nguồn không bị ghi.
"""

from __future__ import annotations

import os
import shutil
import subprocess
import sys
import tempfile
import time
from pathlib import Path

from chay import ACAD, DLL


def stamp(path: Path) -> str:
    return f"{path.read_bytes()[:6].decode('ascii')} {path.stat().st_size} byte"


def main() -> int:
    sys.stdout.reconfigure(encoding="utf-8")  # type: ignore[union-attr]
    source = Path(sys.argv[1]).resolve()
    with tempfile.TemporaryDirectory(prefix="xmcp-acad-", ignore_cleanup_errors=True) as tmp:
        copy, out, script = Path(tmp) / "thu-luu.dwg", Path(tmp) / "ket-qua.txt", Path(tmp) / "thu.scr"
        shutil.copyfile(source, copy)
        second = Path(tmp) / "thu-mo.dwg"
        shutil.copyfile(source, second)
        script.write_text(f'(command "_.NETLOAD" "{DLL.as_posix()}")\nXMCPTHULUU\n', encoding="ascii")
        # Cổng riêng để add-in đã cài không tranh cổng với phiên AutoCAD của người dùng.
        env = {**os.environ, "XMCP_THU_OUT": str(out), "XMCP_THU_MO": str(second), "XMCP_AUTOCAD_PORT": "8791"}
        print("trước:", stamp(copy))
        run = subprocess.Popen(
            [str(ACAD / "acad.exe"), str(copy), "/nologo", "/b", str(script)], env=env, stdin=subprocess.DEVNULL
        )
        try:
            code = run.wait(timeout=100)
        except subprocess.TimeoutExpired:
            run.terminate()  # chỉ phiên do bài thử này mở
            run.wait(timeout=10)
            code = None
        if not out.exists():
            print("không có kết quả, mã thoát", code)
            return 1
        text = out.read_text(encoding="utf-8")
        print(text)
        print("sau:  ", stamp(copy), "| .bak:", (Path(tmp) / "thu-luu.bak").exists(), "| mã thoát", code)
        time.sleep(1)
        # Mở lại tệp vừa lưu: đọc được và phá block được thì tệp còn nguyên vẹn.
        again = subprocess.run(
            [sys.executable, str(Path(__file__).with_name("chay.py")), str(copy)], capture_output=True, check=False
        )
        print("mở lại:", again.stdout.decode("utf-8", "replace").strip().splitlines()[-1:])
        ok = text.count("đạt  ") == 5 and "HỎNG" not in text and "LỖI" not in text
        return again.returncode if ok else 1


if __name__ == "__main__":
    raise SystemExit(main())
