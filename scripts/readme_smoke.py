"""Chạy thật các lệnh "cài → chạy → test" trong README từ clone sạch (BASE-DOC-005).

Lấy khối ```powershell đầu tiên dưới mục "Khởi động từ mã nguồn", đổi đường dẫn Windows sang Linux
(`.venv/Scripts/python.exe` → `.venv/bin/python`) rồi chạy từng dòng; dòng nào thoát ≠ 0 thì dừng và báo.
"""

from __future__ import annotations

import re
import shlex
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
HEADING = "## Khởi động từ mã nguồn"


def readme_commands(text: str) -> list[str]:
    start = text.find(HEADING)
    if start < 0:
        raise ValueError(f"README thiếu mục {HEADING!r}")
    following = text[start + len(HEADING) :]
    end = re.search(r"^## ", following, re.MULTILINE)  # chỉ lấy khối trong chính mục này
    block = re.search(r"```powershell\n(.*?)```", following[: end.start()] if end else following, re.DOTALL)
    if not block:
        raise ValueError("mục khởi động không có khối ```powershell")
    commands = [
        line.strip() for line in block.group(1).splitlines() if line.strip() and not line.startswith("#")
    ]
    translated = []
    for line in commands:
        line = line.replace(".venv/Scripts/python.exe", ".venv/bin/python")
        translated.append(re.sub(r"^python -m venv\b", "python3 -m venv", line))
    return translated


def main() -> int:
    for command in readme_commands((ROOT / "README.md").read_text(encoding="utf-8")):
        print(f"$ {command}", flush=True)
        done = subprocess.run(shlex.split(command), cwd=ROOT, check=False, timeout=1800)  # noqa: S603 - lệnh lấy từ README của repo
        if done.returncode:
            print(f"README lệch mã: lệnh thoát {done.returncode}: {command}", file=sys.stderr)
            return done.returncode
    return 0


if __name__ == "__main__":
    sys.exit(main())
