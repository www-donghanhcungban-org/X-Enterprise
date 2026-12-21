"""Bộ đọc repo (T-013): 4 mục của `PROGRESS.md` và trạng thái git. Chỉ đọc, không ghi gì vào repo.

Quyết định thiết kế (hub không chạy mã của repo khác):
- Không chạy `xt.py loop status` hay bất kỳ script nào nằm trong repo được đọc; `loop_verdict` do tầng trên
  điền khi có nguồn tin cậy, ở đây luôn là `None`.
- Lệnh git dùng danh sách tham số cố định, tắt `core.fsmonitor` và khoá tuỳ chọn để cấu hình của repo lạ
  không chạy được lệnh và `git status` không ghi vào `.git`.
"""

from __future__ import annotations

import hashlib
import os
import re
import subprocess
import time
from dataclasses import dataclass, field
from pathlib import Path

from .config import child_environ
from .repos import Repo

SECTIONS = ("Đang làm", "Tiếp theo", "Quyết định", "Bàn giao phiên")
MAX_SECTION_CHARS = 4000
MAX_DIRTY = 200
_MAIN_CANDIDATES = ("origin/main", "main", "origin/master", "master")
_HEADING = re.compile(r"^##\s+(.*?)\s*$")
_SHA = re.compile(r"^[0-9a-f]{40}$")


@dataclass(frozen=True)
class ProgressInfo:
    exists: bool
    sha256: str | None = None
    sections: dict[str, str] = field(default_factory=dict)


@dataclass(frozen=True)
class GitState:
    is_repo: bool
    branch: str | None = None
    head_sha: str | None = None
    main_sha: str | None = None
    dirty: tuple[str, ...] = ()
    dirty_truncated: bool = False


@dataclass(frozen=True)
class RepoSnapshot:
    path: str
    progress: ProgressInfo
    git: GitState
    loop_verdict: str | None = None


def local_path(repo: Repo, *, windows: bool | None = None) -> Path:
    """Đường dẫn hub dùng để đọc: trên Windows ưu tiên `win_path` (UNC/ổ đĩa), nơi khác dùng `path`."""
    on_windows = os.name == "nt" if windows is None else windows
    if on_windows and repo.win_path:
        return Path(repo.win_path)
    return Path(repo.path)


def read_progress(root: Path) -> ProgressInfo:
    target = root / "PROGRESS.md"
    try:
        raw = target.read_bytes()
    except OSError:
        return ProgressInfo(exists=False)
    text = raw.decode("utf-8", errors="replace")
    found: dict[str, list[str]] = {}
    current: str | None = None
    for line in text.splitlines():
        match = _HEADING.match(line)
        if match:
            title = match.group(1)
            current = title if title in SECTIONS else None
            if current:
                found.setdefault(current, [])
            continue
        if current:
            found[current].append(line)
    sections: dict[str, str] = {}
    for name in SECTIONS:
        if name in found:
            body = "\n".join(found[name]).strip()
            if len(body) > MAX_SECTION_CHARS:
                body = body[:MAX_SECTION_CHARS] + "\n… (đã cắt)"
            sections[name] = body
    return ProgressInfo(exists=True, sha256=hashlib.sha256(raw).hexdigest(), sections=sections)


def _git(root: Path, *args: str, timeout: float = 5.0) -> str | None:
    env = child_environ(GIT_OPTIONAL_LOCKS="0", GIT_TERMINAL_PROMPT="0")
    cmd = ["git", "-c", "core.fsmonitor=false", "-c", "core.untrackedCache=false", "-C", str(root), *args]
    try:
        done = subprocess.run(  # noqa: S603 - tham số cố định, không qua shell
            cmd, capture_output=True, timeout=timeout, env=env, check=False
        )
    except (OSError, subprocess.TimeoutExpired):
        return None
    if done.returncode != 0:
        return None
    return done.stdout.decode("utf-8", errors="replace")


def read_git(root: Path) -> GitState:
    head = _git(root, "rev-parse", "HEAD")
    if head is None or not _SHA.match(head.strip()):
        # Repo mới chưa có commit vẫn là repo: phân biệt bằng rev-parse --git-dir.
        return GitState(is_repo=_git(root, "rev-parse", "--git-dir") is not None)
    branch = (_git(root, "rev-parse", "--abbrev-ref", "HEAD") or "").strip() or None
    main_sha = None
    for ref in _MAIN_CANDIDATES:
        out = _git(root, "rev-parse", "--verify", "--quiet", ref + "^{commit}")
        if out and _SHA.match(out.strip()):
            main_sha = out.strip()
            break
    status = _git(root, "status", "--porcelain=v1", "-z", "--untracked-files=normal") or ""
    paths: list[str] = []
    parts = iter(e for e in status.split("\0") if e)
    for entry in parts:
        paths.append(entry[3:])
        if entry[:1] in "RC" or entry[1:2] in "RC":
            next(parts, None)  # đường dẫn gốc của rename/copy nằm ở mục kế tiếp
    return GitState(True, branch, head.strip(), main_sha, tuple(paths[:MAX_DIRTY]), len(paths) > MAX_DIRTY)


def staged_paths(root: Path) -> list[str] | None:
    """Đường dẫn (posix, tương đối gốc repo) của các file đã `git add`, kể cả file bị xoá/đổi tên. None nếu không đọc được."""
    out = _git(root, "diff", "--cached", "--name-only", "-z", "--no-renames")
    return None if out is None else [p for p in out.split("\0") if p]


def commits_between(root: Path, old: str, new: str, limit: int = 20) -> list[str] | None:
    """Dòng tóm tắt (`sha7 tiêu đề`) các commit trong `old..new`, mới nhất trước. None nếu không tính được
    (SHA lạ, `old` không còn là tổ tiên, repo hỏng). `old`/`new` phải là SHA đầy đủ."""
    if not (_SHA.match(old) and _SHA.match(new)):
        return None
    if _git(root, "merge-base", "--is-ancestor", old, new) is None:
        return None  # không phải tổ tiên (lịch sử viết lại / nhánh khác): `old..new` sẽ liệt kê sai
    out = _git(root, "log", f"--max-count={max(1, min(limit, 100))}", "--format=%h %s", f"{old}..{new}")
    return None if out is None else [line for line in out.splitlines() if line]


_PREFETCH_SECONDS = 5.0
_prefetched: dict[str, tuple[float, RepoSnapshot]] = {}


def prefetch(root: Path) -> None:
    """Chụp trước ở luồng phụ (git chậm không được chặn vòng lặp sự kiện của hub); lần `snapshot(root)` kế tiếp dùng
    đúng một lần bản này nếu còn mới. Không chạm SQLite."""
    snap = RepoSnapshot(str(root), read_progress(root), read_git(root))
    _prefetched[str(root)] = (time.monotonic(), snap)


def snapshot(root: Path) -> RepoSnapshot:
    cached = _prefetched.pop(str(root), None)
    if cached is not None and time.monotonic() - cached[0] <= _PREFETCH_SECONDS:
        return cached[1]
    return RepoSnapshot(str(root), read_progress(root), read_git(root))
