"""Build the small X-Launch.exe that keeps old shortcuts working. The app itself is in desktop/."""

import argparse
import os
import shutil
import subprocess
from pathlib import Path

ROOT = Path(__file__).resolve().parent


def build(target: Path) -> None:
    compiler = Path(os.environ["SystemRoot"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
    target.mkdir(parents=True, exist_ok=True)
    subprocess.run(  # noqa: S603 - system compiler, fixed switches and local source files
        [
            str(compiler),
            "/nologo",
            "/target:winexe",
            "/optimize+",
            "/codepage:65001",
            "/win32icon:assets/app.ico",
            "/win32manifest:assets/app.manifest",
            f"/out:{target.resolve() / 'X-Launch.exe'}",
            "Forward.cs",
        ],
        cwd=ROOT,
        check=True,
        timeout=600,
    )
    # Lối tắt đã tạo và đã ghim trước khi đổi tên vẫn trỏ tới tệp này.
    shutil.copy2(target / "X-Launch.exe", target / "AI-Launch.exe")
    shutil.copy2(ROOT / "LICENSE.txt", target)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--output", type=Path, required=True)
    build(parser.parse_args().output)
