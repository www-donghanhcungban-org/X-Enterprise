"""Bộ đọc repo (T-013): 4 mục của `PROGRESS.md` và trạng thái git. Chỉ đọc, không ghi gì vào repo.

Quyết định thiết kế (hub không chạy mã của repo khác):
- Không chạy `xt.py loop status` hay bất kỳ script nào nằm trong repo được đọc; `loop_verdict` do tầng trên
  điền khi có nguồn tin cậy, ở đây luôn là `None`.
- Lệnh git dùng danh sách tham số cố định, tắt `core.fsmonitor` và khoá tuỳ chọn để cấu hình của repo lạ
  không chạy được lệnh và `git status` không ghi vào `.git`.
- Repo nằm trong WSL được đọc bằng git của chính distro đó qua `wsl.exe --exec` (không qua shell). Git của Windows
  từ chối đường `\\\\wsl.localhost` vì khác chủ sở hữu; thêm `safe.directory` thì hết báo lỗi nhưng đếm nhầm file bẩn.
"""

from __future__ import annotations

import hashlib
import os
import re
import subprocess
from dataclasses import dataclass, field
from pathlib import Path

from .config import child_environ, env
from .repos import Repo, RepoError, windows_to_wsl, wsl_to_windows
from .xdata import overlaps, plain

SECTIONS = ("Đang làm", "Tiếp theo", "Quyết định", "Bàn giao phiên")
MAX_SECTION_CHARS = 4000
MAX_DIRTY = 200
_MAIN_CANDIDATES = ("origin/main", "main", "origin/master", "master")
_HEADING = re.compile(r"^##\s+(.*?)\s*$")
_SHA = re.compile(r"^[0-9a-f]{40}$")
# LC_ALL=C giữ lỗi của git ở tiếng Anh để `_REASONS` nhận ra.
_GIT_ENV = {"GIT_OPTIONAL_LOCKS": "0", "GIT_TERMINAL_PROMPT": "0", "LC_ALL": "C"}
# Dấu hiệu trong lỗi của git/wsl.exe → lý do hiển thị. Không chép nguyên văn vì lỗi chứa đường dẫn trên máy.
_REASONS = (
    ("dubious ownership", "git từ chối vì thư mục thuộc tài khoản khác"),
    ("WSL_E_DISTRO_NOT_FOUND", "không có distro WSL này"),
    ("not a git repository", "thư mục không phải git repo"),
    ("cannot change to", "không có thư mục này"),
)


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
    behind_main: int | None = None  # số commit của main mà HEAD chưa có; None = không tính được
    # Lý do đọc hỏng. `is_repo=True` mà có `error` nghĩa là không đọc được file bẩn: `dirty` rỗng KHÔNG phải là sạch.
    error: str | None = field(default=None, compare=False)


@dataclass(frozen=True)
class RepoSnapshot:
    path: str
    progress: ProgressInfo
    git: GitState
    loop_verdict: str | None = None
    # Commit chen giữa một SHA cũ và HEAD, tính sẵn khi chụp (`None` = không tính được).
    since: dict[str, list[str] | None] = field(default_factory=dict, compare=False)


def local_path(repo: Repo, *, windows: bool | None = None) -> Path:
    """Đường dẫn hub dùng để đọc: trên Windows ưu tiên `win_path` (UNC/ổ đĩa), nơi khác dùng `path`."""
    on_windows = os.name == "nt" if windows is None else windows
    if on_windows and repo.win_path:
        return Path(repo.win_path)
    return Path(repo.path)


def read_progress(root: Path) -> ProgressInfo:
    target = root / "PROGRESS.md"
    if not plain(target):  # liên kết hoặc hard link có thể dẫn tới hồ sơ trong x-workspaces
        return ProgressInfo(exists=False)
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


def _command(root: Path, args: tuple[str, ...]) -> list[str]:
    """Lệnh git chỉ đọc cho `root`. Đường `\\\\wsl.localhost\\<distro>\\…` thì chạy git bên trong distro."""
    prefix, folder = ["git"], str(root)
    try:
        inside, distro = windows_to_wsl(folder)
    except RepoError:  # đường dẫn POSIX: hub không chạy trên Windows
        distro = None
    if distro:
        wsl = str(Path(env("SystemRoot"), "System32", "wsl.exe")) if env("SystemRoot") else "wsl.exe"
        # Biến môi trường của Windows không tự đi vào distro nên phải đặt bằng `env`.
        settings = [f"{name}={value}" for name, value in _GIT_ENV.items()]
        prefix, folder = [wsl, "-d", distro, "--exec", "/usr/bin/env", *settings, "git"], inside
    return [*prefix, "-c", "core.fsmonitor=false", "-c", "core.untrackedCache=false", "-C", folder, *args]


def _run(root: Path, *args: str, timeout: float = 5.0) -> tuple[str | None, str | None]:
    """Chạy một lệnh git chỉ đọc. Trả `(đầu ra, None)` khi được, `(None, lý do)` khi hỏng."""
    try:
        done = subprocess.run(  # noqa: S603 - tham số cố định, không qua shell
            _command(root, args),
            stdin=subprocess.DEVNULL,  # wsl.exe đọc stdin: ở `xmcp stdio` đó là luồng thông điệp MCP
            capture_output=True,
            timeout=timeout,
            env=child_environ(**_GIT_ENV, WSL_UTF8="1"),
            check=False,
            creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0),
        )
    except subprocess.TimeoutExpired:
        return None, f"git không trả lời sau {timeout:g} giây"
    except OSError:
        return None, "không chạy được git hoặc wsl.exe trên máy này"
    if done.returncode != 0:
        noise = (done.stderr + done.stdout).decode("utf-8", errors="replace")
        return None, next((why for sign, why in _REASONS if sign in noise), f"git thoát mã {done.returncode}")
    return done.stdout.decode("utf-8", errors="replace"), None


def _git(root: Path, *args: str) -> str | None:
    return _run(root, *args)[0]


def status_paths(status: str) -> list[str]:
    """Đường dẫn trong `git status --porcelain=v1 -z`, tính từ gốc cây làm việc chứ không từ thư mục đang đứng."""
    paths: list[str] = []
    parts = iter(e for e in status.split("\0") if e)
    for entry in parts:
        paths.append(entry[3:])
        if entry[:1] in "RC" or entry[1:2] in "RC":
            next(parts, None)  # đường dẫn gốc của rename/copy nằm ở mục kế tiếp
    return paths


def read_git(root: Path) -> GitState:
    head = _git(root, "rev-parse", "HEAD")
    if head is None or not _SHA.match(head.strip()):
        # Repo mới chưa có commit vẫn là repo: phân biệt bằng rev-parse --git-dir.
        found, why = _run(root, "rev-parse", "--git-dir")
        return GitState(is_repo=found is not None, error=why)
    head = head.strip()
    branch = (_git(root, "rev-parse", "--abbrev-ref", "HEAD") or "").strip() or None
    main_sha = None
    for ref in _MAIN_CANDIDATES:
        out = _git(root, "rev-parse", "--verify", "--quiet", ref + "^{commit}")
        if out and _SHA.match(out.strip()):
            main_sha = out.strip()
            break
    missing = (_git(root, "rev-list", "--count", f"{head}..{main_sha}") or "").strip() if main_sha else ""
    status, why = _run(root, "status", "--porcelain=v1", "-z", "--untracked-files=normal")
    paths = status_paths(status or "")
    return GitState(
        True,
        branch,
        head,
        main_sha,
        tuple(paths[:MAX_DIRTY]),
        len(paths) > MAX_DIRTY,
        behind_main=int(missing) if missing.isdigit() else None,
        error=why,
    )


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


def refuse_vault(root: Path) -> Path | None:
    """Từ chối repo giao với kho x-workspaces. Trả gốc cây làm việc, None khi git không cho biết nó nằm ở đâu.

    `core.worktree` đặt được cây làm việc ở nơi khác, nên hỏi chính git chứ không chỉ xét `root`."""
    refused = RepoError("Thư mục repo giao với kho x-workspaces nên không đọc qua công cụ mã nguồn.")
    if overlaps(root):
        raise refused
    top = (_git(root, "rev-parse", "--show-toplevel") or "").rstrip("\r\n")
    if not top:
        return None
    try:
        distro = windows_to_wsl(str(root))[1]
    except RepoError:  # đường dẫn POSIX
        distro = None
    if distro:  # git trong distro trả đường dẫn Linux
        try:
            top = wsl_to_windows(top, distro) or ""
        except RepoError:
            raise refused from None
    if overlaps(Path(top)):
        raise refused
    return Path(top)


def snapshot(root: Path, since: str | None = None) -> RepoSnapshot:
    """Chụp PROGRESS.md và git. `since` là HEAD của bản bàn giao sắp so: tính luôn các commit chen giữa.

    Không chạm SQLite. Hub gọi ở luồng phụ rồi truyền kết quả đi, vì git chậm không được chặn vòng lặp sự kiện."""
    top = refuse_vault(root)  # `git status` và PROGRESS.md ở đó sẽ lộ hồ sơ mà không hỏi quyền dự án
    git = read_git(root)
    if git.dirty and top is None:
        raise RepoError("Không xác minh được cây làm việc của repo. Thử lại.")
    if top and any(
        overlaps(top / path) for path in git.dirty
    ):  # junction trong repo dẫn tới tên tệp trong kho
        raise RepoError("Có liên kết trong repo trỏ vào kho x-workspaces nên không đọc qua công cụ mã nguồn.")
    commits = {}
    if since and git.head_sha and since != git.head_sha:
        commits[since] = commits_between(root, since, git.head_sha)
    return RepoSnapshot(str(root), read_progress(root), git, since=commits)
