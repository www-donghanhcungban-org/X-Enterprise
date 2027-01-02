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


def git_common_dir(root: Path) -> Path | None:
    """Thư mục git chung của clone, kể cả khi root là worktree. None khi root không nằm trong git.
    Dừng khi có repo mà git không đọc được."""
    found = subprocess.run(  # noqa: S603 - đối số cố định
        ["git", "rev-parse", "--git-common-dir"],  # noqa: S607 - git lấy theo PATH của máy dựng
        cwd=root,
        capture_output=True,
        text=True,
        encoding="utf-8",  # git in đường dẫn bằng UTF-8, mã mặc định của Windows đọc sai tên có dấu
        check=False,
    )
    if found.returncode == 0:
        return (root / found.stdout.strip()).resolve()
    if any((folder / ".git").exists() for folder in (root, *root.parents)):
        # Có repo mà git không đọc, ví dụ repo thuộc tài khoản khác. Bỏ qua thì kho hồ sơ không được che.
        raise SystemExit(
            f"Git từ chối repo chứa {root}, chưa che được kho hồ sơ khỏi git.\n{found.stderr.strip()}"
        )
    return None


def keep_vault_out_of_git(git_dir: Path) -> None:
    """`.gitignore` đổi theo commit đang checkout, `info/exclude` thì không. Commit cũ không còn che kho thì
    `git add -A` đưa hồ sơ vào repo công khai và `git clean -fd` xoá mất. Tệp đã theo dõi không bị ảnh hưởng."""
    if not (git_dir / "HEAD").is_file():
        raise SystemExit(f"Không thấy thư mục git ở {git_dir}, chưa che được kho hồ sơ khỏi git.")
    exclude = git_dir / "info" / "exclude"
    old = exclude.read_text("utf-8") if exclude.is_file() else ""
    if "/x-workspaces/" in old.splitlines():
        return
    exclude.parent.mkdir(exist_ok=True)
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
    if git_dir := git_common_dir(ROOT):
        keep_vault_out_of_git(git_dir)
    print("Đã dựng", folder)


if __name__ == "__main__":
    main()
