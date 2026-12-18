"""Ảnh chụp việc dở vào `refs/xmcp/handoff/<id>` (T-043). Ngoại lệ DUY NHẤT hub ghi vào repo khác (K-09).

Chỉ chạy khi được bật tường minh (hub khởi động với `XMCP_ALLOW_SNAPSHOTS=1` và lời gọi `snapshot=true`).
Cách làm không đụng cây làm việc, index hay nhánh hiện tại: dùng một index tạm ngoài repo (`GIT_INDEX_FILE`),
`git add -A` vào index tạm (gồm file chưa theo dõi, tôn trọng `.gitignore`), `write-tree`, `commit-tree` với cha là
HEAD, rồi `update-ref` tạo ref mới (không ghi đè ref đã có). Ref nằm ngoài `refs/heads` và `refs/tags` nên không bị
`git push`/`gc` mặc định đẩy đi hay dọn nhầm; khôi phục: `git diff HEAD <ref>` hoặc `git checkout <ref> -- <file>`.
Lưu ý: file chưa theo dõi và không bị ignore sẽ vào ảnh chụp (kể cả nếu chứa bí mật), ảnh chụp chỉ nằm trong `.git` cục bộ.
Giới hạn đã biết: `git add` chạy bộ lọc (clean filter) do `.gitattributes`/cấu hình của chính repo đó khai báo, nên chỉ
dùng với repo bạn đã đăng ký vào sổ của hub.
"""

from __future__ import annotations

import os
import subprocess
import tempfile
from pathlib import Path

REF_PREFIX = "refs/xmcp/handoff/"
MAX_PATHS = 2000
_TIMEOUT = 60.0


class SnapshotError(Exception):
    """Không chụp được (không phải repo, quá nhiều file, ref đã có, git lỗi)."""


def ref_for(handoff_id: int) -> str:
    if handoff_id <= 0:
        raise SnapshotError("handoff_id phải dương")
    return f"{REF_PREFIX}{handoff_id}"


def _git(root: Path, *args: str, env: dict[str, str] | None = None, check: bool = True) -> str:
    base = {**os.environ, "GIT_OPTIONAL_LOCKS": "0", "GIT_TERMINAL_PROMPT": "0"}
    cmd = ["git", "-c", "core.fsmonitor=false", "-C", str(root), *args]
    try:
        done = subprocess.run(  # noqa: S603 - tham số cố định, không qua shell
            cmd, capture_output=True, timeout=_TIMEOUT, env={**base, **(env or {})}, check=False
        )
    except (OSError, subprocess.TimeoutExpired) as exc:
        raise SnapshotError(f"không chạy được git: {exc}") from exc
    if check and done.returncode != 0:
        detail = done.stderr.decode("utf-8", errors="replace").strip().splitlines()[:1]
        raise SnapshotError(f"git {args[0]} lỗi: {detail[0] if detail else done.returncode}")
    return done.stdout.decode("utf-8", errors="replace")


def exists(root: Path, ref: str) -> bool:
    if not ref.startswith(REF_PREFIX):
        return False
    return bool(_git(root, "rev-parse", "--verify", "--quiet", ref, check=False).strip())


def create(root: Path, handoff_id: int, *, label: str = "") -> tuple[str, str]:
    """Chụp trạng thái làm việc hiện tại. Trả `(ref, sha)`. Không đổi cây làm việc, index, nhánh."""
    ref = ref_for(handoff_id)
    if _git(root, "rev-parse", "--git-dir", check=False).strip() == "":
        raise SnapshotError("không phải git repo")
    status = _git(root, "status", "--porcelain=v1", "-z", "--untracked-files=all")
    changed = [e for e in status.split("\0") if e]
    if len(changed) > MAX_PATHS:
        raise SnapshotError(
            f"quá nhiều file thay đổi ({len(changed)} > {MAX_PATHS}); hãy commit hoặc dọn bớt"
        )
    head = _git(root, "rev-parse", "--verify", "--quiet", "HEAD^{commit}", check=False).strip()
    with tempfile.TemporaryDirectory(prefix="xmcp-snap-") as tmp:
        env = {"GIT_INDEX_FILE": str(Path(tmp) / "index")}
        if head:
            _git(root, "read-tree", head, env=env)
        _git(root, "add", "-A", "--", ".", env=env)
        tree = _git(root, "write-tree", env=env).strip()
        identity = {
            "GIT_AUTHOR_NAME": "xmcp", "GIT_AUTHOR_EMAIL": "xmcp@localhost",
            "GIT_COMMITTER_NAME": "xmcp", "GIT_COMMITTER_EMAIL": "xmcp@localhost",
        }  # fmt: skip
        message = f"xmcp handoff #{handoff_id}: {label.strip()[:200] or 'ảnh chụp việc dở'}"
        args = ["commit-tree", tree, "-m", message] + (["-p", head] if head else [])
        sha = _git(root, *args, env={**env, **identity}).strip()
    # Giá trị cũ rỗng = chỉ tạo mới; ref đã có thì update-ref báo lỗi chứ không ghi đè.
    _git(root, "update-ref", ref, sha, "")
    return ref, sha


def delete(root: Path, ref: str) -> bool:
    """Xoá ref ảnh chụp (đối tượng git sẽ được `git gc` dọn sau). Chỉ xoá được ref dưới `refs/xmcp/handoff/`."""
    if not ref.startswith(REF_PREFIX) or ".." in ref or not ref[len(REF_PREFIX) :].isdigit():
        raise SnapshotError("chỉ xoá được refs/xmcp/handoff/<số>")
    if not exists(root, ref):
        return False
    _git(root, "update-ref", "-d", ref)
    return True
