"""Build the integrated Windows launcher from the vendored sources."""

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
            "/r:System.Web.Extensions.dll",
            "/win32icon:assets/app.ico",
            "/win32manifest:assets/app.manifest",
            f"/out:{target.resolve() / 'AI-Launch.exe'}",
            *sorted((ROOT / "backend").glob("*.cs")),
        ],
        cwd=ROOT,
        check=True,
    )
    shutil.copytree(ROOT / "ui", target / "ui", dirs_exist_ok=True)
    shutil.copy2(ROOT / "LICENSE.txt", target)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--output", type=Path, default=ROOT.parent / ".build/launcher")
    build(parser.parse_args().output)
