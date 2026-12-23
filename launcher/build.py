"""Build the integrated Windows launcher from the vendored sources."""

import argparse
import os
import shutil
import subprocess
import sys
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent


def build(target: Path) -> None:
    compiler = Path(os.environ["SystemRoot"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
    target.mkdir(parents=True, exist_ok=True)
    local = []
    if target.resolve() == ROOT.parent / ".build/launcher":
        # Only local builds can locate this workspace's project records and interpreter.
        runtime = target / "local-python.txt"
        runtime.write_text(sys.executable, encoding="utf-8")
        local.append(f"/resource:{runtime.resolve()},local-python")
        with zipfile.ZipFile(target / "assistant.pyz", "w") as app:
            app.writestr("src/__init__.py", "")
            app.writestr("src/xmcp/__init__.py", "")
            for name in ("config.py", "memory.py", "protection.py"):
                app.write(ROOT.parent / "src/xmcp" / name, "src/xmcp/" + name)
            app.writestr("launcher/__init__.py", "")
            app.writestr("office/__init__.py", "")
            app.write(ROOT.parent / "office/extract.py", "office/extract.py")
            for name in ("knowledge.py", "delegate.py", "reader.py", "media.py"):
                app.write(ROOT / name, "launcher/" + name)
            app.writestr(
                "__main__.py",
                (
                    "import sys\nfrom pathlib import Path\nfrom launcher.knowledge import main\n"
                    "main(Path(sys.argv[0]).resolve().parents[2] / 'workspaces/projects')\n"
                ),
            )
    subprocess.run(  # noqa: S603 - system compiler, fixed switches and local source files
        [
            str(compiler),
            "/nologo",
            "/target:winexe",
            "/optimize+",
            "/codepage:65001",
            "/r:System.Web.Extensions.dll",
            *local,
            "/win32icon:assets/app.ico",
            "/win32manifest:assets/app.manifest",
            f"/out:{target.resolve() / 'X-Launch.exe'}",
            *sorted((ROOT / "backend").glob("*.cs")),
        ],
        cwd=ROOT,
        check=True,
        timeout=600,
    )
    # Lối tắt đã tạo và đã ghim trước khi đổi tên vẫn trỏ tới tệp này.
    shutil.copy2(target / "X-Launch.exe", target / "AI-Launch.exe")
    shutil.copytree(ROOT / "ui", target / "ui", dirs_exist_ok=True)
    shutil.copy2(ROOT / "LICENSE.txt", target)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--output", type=Path, default=ROOT.parent / ".build/launcher")
    build(parser.parse_args().output)
