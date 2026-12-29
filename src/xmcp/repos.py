"""Sổ repo (T-012): thêm thủ công, nhập từ X-Launch, ánh xạ đường dẫn WSL ↔ Windows.

Chỉ đọc `config.json` của X-Launch và chỉ lấy `name`, `path`, `distro`; bỏ qua `commands` và mọi trường khác.
Hub không ghi vào repo nào: `has_xt` chỉ là phép dò sự tồn tại của thư mục `.xtemplates`.
"""

from __future__ import annotations

import json
import re
import sqlite3
from dataclasses import dataclass
from pathlib import Path, PurePosixPath

from . import inputs
from .store import Store

_MNT = re.compile(r"^/mnt/([a-zA-Z])(?:/(.*))?$")
_DRIVE = re.compile(
    r"^([a-zA-Z]):(?:[\\/]+(.*))?$"
)  # `a:b` (tương đối theo ổ) KHÔNG phải đường dẫn tuyệt đối
_UNC = re.compile(r"^\\\\(?:wsl\.localhost|wsl\$)\\([^\\]+)(?:\\(.*))?$", re.IGNORECASE)
_DISTRO = re.compile(r"[A-Za-z0-9._-]{1,128}")


def _valid_distro(distro: str) -> bool:
    return bool(_DISTRO.fullmatch(distro)) and distro not in (".", "..")


_SLUG_BAD = re.compile(r"[^a-z0-9._/-]+")
_MAX_IMPORT = 200  # X-Launch giới hạn 200 dự án; chặn file bất thường


class RepoError(ValueError):
    """Đầu vào sổ repo không hợp lệ."""


@dataclass(frozen=True)
class Repo:
    id: int
    slug: str
    path: str
    distro: str | None
    win_path: str | None
    default_branch: str | None
    has_xt: bool
    source: str


def _check_posix(path: str) -> str:
    if not inputs.is_line(path, inputs.MAX_PATH):
        raise RepoError(f"đường dẫn phải là một dòng, tối đa {inputs.MAX_PATH} ký tự")
    if not path.startswith("/"):
        raise RepoError(f"đường dẫn WSL phải tuyệt đối: {path!r}")
    if "\\" in path:  # `\` là dấu phân cách khi đổi sang Windows nên có thể giấu `..` qua phép kiểm ở dưới
        raise RepoError(f"đường dẫn WSL không được chứa '\\': {path!r}")
    if ".." in PurePosixPath(path).parts:
        raise RepoError(f"đường dẫn không được chứa '..': {path!r}")
    return path.rstrip("/") or "/"


def wsl_to_windows(path: str, distro: str | None) -> str | None:
    """`/mnt/c/a/b` → `C:\\a\\b`; đường dẫn trong distro → `\\\\wsl.localhost\\<distro>\\…`; không biết distro → None."""
    path = _check_posix(path)
    mnt = _MNT.match(path)
    if mnt:
        rest = (mnt.group(2) or "").replace("/", "\\")
        return f"{mnt.group(1).upper()}:\\{rest}"
    if not distro or not _valid_distro(distro):
        return None
    tail = path.strip("/").replace("/", "\\")
    return f"\\\\wsl.localhost\\{distro}" + (f"\\{tail}" if tail else "")


def windows_to_wsl(win_path: str) -> tuple[str, str | None]:
    """Ngược lại: trả `(đường dẫn WSL, distro hoặc None)`."""
    if not inputs.is_line(win_path, inputs.MAX_PATH):
        raise RepoError(f"đường dẫn phải là một dòng, tối đa {inputs.MAX_PATH} ký tự")
    unc = _UNC.fullmatch(win_path)
    if unc:
        if not _valid_distro(unc.group(1)):
            raise RepoError(f"tên distro không hợp lệ: {unc.group(1)!r}")
        return _check_posix("/" + (unc.group(2) or "").replace("\\", "/")), unc.group(1)
    drive = _DRIVE.fullmatch(win_path)
    if drive:
        rest = (drive.group(2) or "").replace("\\", "/")
        return _check_posix(f"/mnt/{drive.group(1).lower()}" + (f"/{rest}" if rest else "")), None
    raise RepoError(f"không phải đường dẫn Windows: {win_path!r}")


def make_slug(name: str) -> str:
    slug = re.sub(r"\.{2,}", ".", _SLUG_BAD.sub("-", name.strip().lower())).lstrip("_-/.").rstrip("-/.")
    if not slug:
        raise RepoError(f"không tạo được slug từ tên {name[:80]!r}")
    return slug


def detect_xt(path: Path) -> bool:
    try:
        return (path / ".xtemplates").is_dir()
    except OSError:
        return False


def _row(r: sqlite3.Row) -> Repo:
    return Repo(
        r["id"],
        r["slug"],
        r["path"],
        r["distro"],
        r["win_path"],
        r["default_branch"],
        bool(r["has_xt"]),
        r["source"],
    )


def add_repo(
    store: Store,
    slug: str,
    path: str,
    *,
    distro: str | None = None,
    source: str = "thu-cong",
    default_branch: str | None = None,
    has_xt: bool | None = None,
) -> Repo:
    """Thêm repo; trùng `slug` thì từ chối (dùng `update` nếu muốn đổi). `has_xt=None` thì dò thư mục `.xtemplates`."""
    slug = slug.strip()
    if not inputs.is_slug(slug) or slug != make_slug(slug):
        raise RepoError(f"slug không hợp lệ (chữ thường, số, . _ - /, tối đa 200 ký tự): {slug[:80]!r}")
    if distro is not None and not _valid_distro(distro):
        raise RepoError(f"tên distro không hợp lệ: {distro[:80]!r}")
    if _DRIVE.match(path) or _UNC.match(
        path
    ):  # hub chạy trên Windows: nhận thẳng `C:\...` hoặc `\\wsl.localhost\...`
        path, unc_distro = windows_to_wsl(path)
        distro = distro or unc_distro
    path = _check_posix(path)
    win = wsl_to_windows(path, distro)
    if has_xt is None:  # đường dẫn nào truy cập được từ máy chạy hub thì dò bằng đường đó
        has_xt = any(detect_xt(Path(p)) for p in (win, path) if p)
    try:
        cur = store.conn.execute(
            "INSERT INTO repo(slug, path, distro, win_path, default_branch, has_xt, source) VALUES (?, ?, ?, ?, ?, ?, ?)",
            (slug, path, distro, win, default_branch, int(has_xt), source),
        )
    except sqlite3.IntegrityError as exc:
        raise RepoError(f"repo {slug!r} đã có hoặc source sai") from exc
    return get_repo(store, int(cur.lastrowid or 0))


def get_repo(store: Store, repo_id: int) -> Repo:
    r = store.conn.execute("SELECT * FROM repo WHERE id = ?", (repo_id,)).fetchone()
    if r is None:
        raise RepoError(f"không có repo id {repo_id}")
    return _row(r)


def find_repo(store: Store, slug: str) -> Repo | None:
    r = store.conn.execute("SELECT * FROM repo WHERE slug = ?", (slug,)).fetchone()
    return _row(r) if r else None


def list_repos(store: Store) -> list[Repo]:
    return [_row(r) for r in store.conn.execute("SELECT * FROM repo ORDER BY slug")]


def _unique_slug(store: Store, base: str) -> str:
    base = base[: inputs.MAX_SLUG - 10].rstrip("-/.")  # chừa chỗ cho đuôi số
    slug, n = base, 1
    while find_repo(store, slug):
        n += 1
        slug = f"{base}-{n}"
    return slug


def launcher_checkout(path: str, distro: str | None) -> str:
    folder = PurePosixPath(path)
    if not folder.name:
        raise RepoError("Thiếu tên dự án")
    if folder.parent.name != folder.name:
        folder /= folder.name
    local = wsl_to_windows(str(folder), distro)
    if not local or not (Path(local) / ".git").is_dir():
        raise RepoError("Không tìm thấy clone chính Double Folder")
    return str(folder)


def import_ai_launch(
    store: Store, config_path: str | Path, *, homes: dict[str, str] | None = None
) -> dict[str, int]:
    """Nhập dự án từ `config.json` của X-Launch. Chạy lại an toàn: dự án đã nhập (cùng path+distro) bị bỏ qua.

    Trả `{"added": n, "skipped": n, "invalid": n}`, thêm `"cut": n` khi tệp có nhiều hơn 200 dự án và n mục cuối bị bỏ.
    """
    try:
        data = json.loads(Path(config_path).read_text(encoding="utf-8"))
    except (OSError, ValueError, RecursionError) as exc:  # ValueError: JSON hỏng hoặc không phải UTF-8
        raise RepoError(f"không đọc được {config_path}: {exc}") from exc
    projects = data.get("projects") if isinstance(data, dict) else None
    if not isinstance(projects, list):
        raise RepoError("config.json thiếu mảng `projects`")
    counts = {"added": 0, "skipped": 0, "invalid": 0}
    with store.transaction():
        for item in projects[:_MAX_IMPORT]:
            try:
                if not isinstance(item, dict):
                    raise RepoError("mục không phải object")
                name, path, distro = item.get("name"), item.get("path"), item.get("distro") or None
                if (
                    not isinstance(name, str)
                    or not isinstance(path, str)
                    or not (distro is None or isinstance(distro, str))
                ):
                    raise RepoError("thiếu name/path")
                if homes and distro and distro in homes and (path == "~" or path.startswith("~/")):
                    path = _check_posix(homes[distro]).rstrip("/") + path[1:] or "/"
                path = _check_posix(path)
                if homes is not None:
                    path = launcher_checkout(path, distro)
                dup = store.conn.execute(
                    "SELECT 1 FROM repo WHERE path = ? AND distro IS ?", (path, distro)
                ).fetchone()
                if dup:
                    counts["skipped"] += 1
                    continue
                add_repo(store, _unique_slug(store, make_slug(name)), path, distro=distro, source="ai-launch")
                counts["added"] += 1
            except RepoError:
                counts["invalid"] += 1
    if len(projects) > _MAX_IMPORT:
        counts["cut"] = len(projects) - _MAX_IMPORT
    return counts
