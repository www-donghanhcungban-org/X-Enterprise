"""Chạy trong phiên acad.exe riêng, không ghi DWG. Giữ bằng chứng trong .build."""

import hashlib
import os
import subprocess
import tempfile
import time
from pathlib import Path


def main():
    here = Path(__file__).resolve().parent
    acad = Path("C:/Program Files/Autodesk/AutoCAD 2026")
    source = acad / "Sample/ActiveX/SheetSetVBA/Label Block.dwg"
    build = here.parents[3] / ".build"
    build.mkdir(exist_ok=True)
    root = Path(tempfile.mkdtemp(prefix="idle119-bản thử-", dir=build))
    print(root, flush=True)
    subprocess.run(  # noqa: S603 - SDK cố định, chỉ dùng đường dẫn cục bộ do bài thử tạo.
        [
            "C:/Program Files/dotnet/dotnet.exe",
            "build",
            str(here / "Idle.csproj"),
            "--artifacts-path",
            str(root / "artifacts"),
            "-o",
            str(root),
        ],
        check=True,
    )
    copy = root / "sample119.dwg"
    script = root / "test119.scr"
    log = root / "result.txt"
    data = source.read_bytes()
    with copy.open("xb") as out:
        out.write(data)
    with script.open("x", encoding="ascii") as out:
        out.write('(command "_.NETLOAD" (getenv "XE_IDLE119_DLL"))\nXEIDLE119\n')
    proc = subprocess.Popen(  # noqa: S603 - AutoCAD cố định, DWG và script riêng của bài thử.
        [str(acad / "acad.exe"), str(copy), "/nologo", "/b", str(script)],
        env={
            **os.environ,
            "XMCP_AUTOCAD_PORT": "8791",
            "XE_IDLE119_ROOT": str(root),
            "XE_IDLE119_DLL": (root / "Idle.dll").as_posix(),
        },
    )
    print("CAD test PID", proc.pid, flush=True)
    for _ in range(90):
        if log.exists() or proc.poll() is not None:
            break
        time.sleep(1)
    if not log.exists():
        raise SystemExit("Không có kết quả Idle. Kiểm tra cửa sổ thử.")
    if proc.wait(timeout=30) != 0:
        raise SystemExit("AutoCAD thoát lỗi")
    result = log.read_text(encoding="utf-8")
    print(result)
    if "pass=True" not in result or copy.read_bytes() != data or source.read_bytes() != data:
        raise SystemExit("Không đạt")
    print("DWG unchanged", hashlib.sha256(data).hexdigest())


if __name__ == "__main__":
    main()
