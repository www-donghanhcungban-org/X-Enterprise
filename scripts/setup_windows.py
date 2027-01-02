"""Dựng .venv cho một clone hoặc worktree trên Windows. Chạy bằng Python của máy: python scripts/setup_windows.py

Lệnh trong xt.yaml gọi .venv/bin/*, còn venv trên Windows đặt chương trình ở .venv/Scripts. Script cài phụ thuộc đã
khóa rồi tạo tệp chuyển tiếp trong .venv/bin cho Git Bash, để cổng commit chạy được ngay.
"""

from __future__ import annotations

import subprocess
import sys
import venv
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
TOOLS = ("python", "ruff", "mypy", "coverage")


def write_shims(folder: Path) -> None:
    (folder / "bin").mkdir(exist_ok=True)
    for tool in TOOLS:
        shim = folder / "bin" / tool
        shim.write_text(
            f'#!/usr/bin/env bash\nexec .venv/Scripts/{tool}.exe "$@"\n', encoding="ascii", newline="\n"
        )
        shim.chmod(0o755)


def keep_vault_out_of_git(git_dir: Path) -> None:
    """`.gitignore` đổi theo commit đang checkout, `info/exclude` thì không. Commit cũ không còn che kho thì
    `git add -A` đưa hồ sơ vào repo công khai và `git clean -fd` xoá mất. Tệp đã theo dõi không bị ảnh hưởng."""
    exclude = git_dir / "info" / "exclude"
    old = exclude.read_text("utf-8") if exclude.is_file() else ""
    if "/x-workspaces/" in old.splitlines():
        return
    exclude.parent.mkdir(parents=True, exist_ok=True)
    gap = "" if old == "" or old.endswith("\n") else "\n"
    exclude.write_text(f"{old}{gap}/x-workspaces/\n", encoding="utf-8", newline="\n")


def main() -> None:
    if sys.platform != "win32":
        raise SystemExit("Chỉ dành cho Windows. Nơi khác dùng khóa setup trong xt.yaml.")
    folder = ROOT / ".venv"
    python = folder / "Scripts" / "python.exe"
    if not python.is_file():
        venv.create(folder, with_pip=True)
    pip = [str(python), "-m", "pip", "install", "--disable-pip-version-check"]
    locks = ["-r", "requirements/build.txt", "-r", "requirements/dev.txt"]
    for command in (
        [*pip, "--only-binary=:all:", "--require-hashes", *locks],
        [*pip, "--no-index", "--no-build-isolation", "-e", ".[dev]"],
        [str(python), "-m", "pip", "check"],
    ):
        subprocess.run(command, cwd=ROOT, check=True)  # noqa: S603 - Python của venv, đối số cố định
    write_shims(folder)
    found = subprocess.run(  # noqa: S603 - đối số cố định
        ["git", "rev-parse", "--git-common-dir"],  # noqa: S607 - git lấy theo PATH của máy dựng
        cwd=ROOT,
        capture_output=True,
        text=True,
        check=False,
    )
    if found.returncode == 0:
        keep_vault_out_of_git((ROOT / found.stdout.strip()).resolve())
    print("Đã dựng", folder)


if __name__ == "__main__":
    main()
