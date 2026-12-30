"""`xt.py leftovers` (ADR-0200): việc còn dở của dự án, để phiên mới nối vào kế hoạch. Chỉ đọc, không fetch, không xoá.

Quét: PR đang mở, nhánh (ở máy và ref theo dõi `origin`) còn commit chưa vào nhánh mặc định, worktree khác còn thay đổi,
stash và phiên Claude Code khác đang chạy trong dự án. "Đã merge" xét theo nội dung chứ không theo tên nhánh: commit nằm
trong nhánh mặc định hoặc head của PR đã merge, hoặc gộp vào nhánh mặc định không đổi gì (`git merge-tree`).

Hook SessionStart gọi `--hook`; tắt bằng `session_leftovers: off` ở xt.yaml. Nguồn nào không đọc được thì ghi rõ, không
coi là "không còn gì".
"""

from __future__ import annotations

import argparse
import json
import math
import os
import subprocess
import sys
import time
from concurrent.futures import ThreadPoolExecutor
from dataclasses import asdict, dataclass, field
from pathlib import Path
from types import ModuleType
from typing import Any, NamedTuple, Optional

import xt_postmerge as pm

CONFIG_KEY = "session_leftovers"
CALL_LIMIT = 6  # giây cho mỗi lời gọi
HOOK_LIMIT = 8  # giây cho cả lượt quét ở hook: hook SessionStart có 20 giây và chỉ in một lần ở cuối
WORKERS = min(8, os.cpu_count() or 1)
MAX_REFS = 60  # nhánh mới nhất được xét; phần còn lại chỉ đếm
STALE_DAYS = 30  # nhánh chỉ có trên origin và cũ hơn chừng này ngày: hook gộp thành một dòng
HOOK_MAX = 1400  # ký tự của khối ở hook
HEAD = "===== Việc còn dở từ trước (xt.py leftovers) ====="
RULE = (
    "Khi nhận yêu cầu đầu tiên: lập kế hoạch cho yêu cầu đó trước rồi nối các mục dưới vào sau; mục chạm cùng tệp hoặc "
    "đang chặn thì xếp trước. Báo người dùng một câu. Không đụng việc của phiên đang chạy; xem nội dung trước khi xoá."
)
PARTIAL = "Chưa thấy việc còn dở, nhưng có nguồn không đọc được nên chưa kết luận là hết:"
Rows = list[dict[str, Any]]


class Ref(NamedTuple):
    name: str
    tip: str
    when: int  # giờ commit
    remote: bool
    local: str = ""  # SHA của nhánh cùng tên ở máy, khi bản trên origin khác nó


class Clock:
    """Hạn chung của lượt quét: quá hạn thì lời gọi sau trả lỗi ngay, nguồn đó thành ghi chú."""

    due = math.inf


@dataclass
class Found:
    pulls: list[str] = field(default_factory=list)
    branches: list[str] = field(default_factory=list)
    worktrees: list[str] = field(default_factory=list)
    stale: list[str] = field(default_factory=list)
    stashes: list[str] = field(default_factory=list)
    sessions: list[str] = field(default_factory=list)
    notes: list[str] = field(default_factory=list)

    def items(self) -> list[str]:
        return self.sessions + self.pulls + self.worktrees + self.branches + self.stashes + self.stale

    def brief(self) -> list[str]:
        old = len(self.stale)
        tail = [f"{old} nhánh cũ hơn {STALE_DAYS} ngày chỉ còn trên origin, chưa merge"] if old else []
        return self.sessions + self.pulls + self.worktrees + self.branches + self.stashes + tail


def _run(root: Path, *argv: str) -> tuple[int, str]:
    left = min(CALL_LIMIT, Clock.due - time.monotonic())
    if left <= 0:
        return 127, ""
    try:
        done = subprocess.run(
            list(argv),
            cwd=root,
            env={**pm._process_env(argv[0] == "git"), "GIT_OPTIONAL_LOCKS": "0"},  # `status` không ghi lại index
            stdin=subprocess.DEVNULL,
            capture_output=True,
            text=True,
            errors="replace",
            timeout=left,
        )
    except (OSError, subprocess.SubprocessError):
        return 127, ""
    return done.returncode, done.stdout.rstrip("\n")


def _git(root: Path, *args: str) -> tuple[int, str]:
    return _run(root, "git", *args)


def _rows(root: Path, *argv: str) -> Optional[Rows]:
    """Mảng JSON các object; lỗi hay dạng lạ → None."""
    rc, out = _run(root, *argv)
    try:
        data = json.loads(out) if rc == 0 else None
    except ValueError:
        return None
    return data if isinstance(data, list) and all(isinstance(row, dict) for row in data) else None


def _selector(char: str) -> bool:
    """Bộ chọn biến thể: không hiện ra, nên giấu được chữ trong tên nhánh hay tiêu đề."""
    return "\ufe00" <= char <= "\ufe0f" or "\U000e0100" <= char <= "\U000e01ef"


def _short(value: object, limit: int) -> str:
    """Một dòng, bỏ ký tự điều khiển: tên nhánh, tiêu đề PR đi thẳng vào ngữ cảnh."""
    text = " ".join("".join(c if c.isprintable() and not _selector(c) else " " for c in str(value or "")).split())
    return text if len(text) <= limit else text[: limit - 1] + "…"


def _count(root: Path, *revs: str) -> int:
    rc, out = _git(root, "rev-list", "--count", "--ignore-missing", *revs)
    return int(out) if rc == 0 and out.isdigit() else -1


def _pending(root: Path, base: str, tip: str, heads: list[str]) -> tuple[int, bool]:
    """(số commit chưa merge và chưa nằm trong PR nào, có xung đột với nhánh mặc định không); 0 = không còn gì,
    -1 = không đọc được. `heads`: head của PR đã merge hoặc đang mở."""
    count = _count(root, tip, "--not", base, *heads)
    if count == 0:
        return 0, False
    rc, out = _git(root, "merge-tree", "--write-tree", base, tip)
    if rc == 0 and out == _git(root, "rev-parse", f"{base}^{{tree}}")[1]:
        return 0, False
    return count, rc == 1


def _pull_lines(root: Path, pulls: Rows, tips: dict[str, str]) -> list[str]:
    lines = []
    for pull in sorted(pulls, key=lambda p: int(p.get("number") or 0)):
        fork = pull.get("isCrossRepository") is not False
        branch, head = str(pull.get("headRefName") or ""), str(pull.get("headRefOid") or "")
        # Tiêu đề PR từ fork là chữ của người ngoài: không đưa vào ngữ cảnh của agent.
        title = "từ fork, tự mở xem" if fork else f"{_short(pull.get('title'), 90)} · nhánh {_short(branch, 60)}"
        line = f"PR #{pull.get('number')}{' (nháp)' if pull.get('isDraft') else ''}: {title}"
        tip = "" if fork else tips.get(branch, "")
        if tip and tip != head and _git(root, "cat-file", "-e", head)[0] == 0:
            ahead = _count(root, tip, "--not", head)
            line += f" · {ahead} commit ở máy chưa đẩy" if ahead > 0 else ""
        lines.append(line)
    return lines


def _refs(root: Path) -> Optional[list[Ref]]:
    """Mới nhất trước; bản trên origin trùng SHA với bản ở máy thì bỏ. Không đọc được → None."""
    form = "--format=%(objectname) %(committerdate:unix) %(refname)"
    rc, out = _git(root, "for-each-ref", "--sort=-committerdate", form, "refs/heads", "refs/remotes/origin")
    if rc != 0:
        return None
    found: list[Ref] = []
    for line in filter(None, out.split("\n")):
        tip, when, ref = line.split(" ", 2)
        remote = ref.startswith("refs/remotes/origin/")
        name = ref.removeprefix("refs/remotes/origin/" if remote else "refs/heads/")
        if name != "HEAD":
            found.append(Ref(name, tip, int(when), remote))
    local = {ref.name: ref.tip for ref in found if not ref.remote}
    paired = [ref._replace(local=local.get(ref.name, "")) if ref.remote else ref for ref in found]
    return [ref for ref in paired if ref.local != ref.tip]


def _where(ref: Ref, current: str) -> str:
    if ref.local:
        return "bản trên origin có phần máy chưa có, "
    return "chỉ trên origin, " if ref.remote else "đang đứng, " if ref.name == current else ""


def _branch_lines(root: Path, base: str, refs: list[Ref], heads: list[str]) -> tuple[list[str], list[str]]:
    """(nhánh cần xem, nhánh cũ chỉ còn trên origin)."""
    fresh: list[str] = []
    stale: list[str] = []
    current = _git(root, "branch", "--show-current")[1]
    # `merge-tree` của nhánh cũ mất khoảng 0,1 giây mỗi lần nên chạy song song.
    trunk = f"refs/remotes/origin/{base}"
    with ThreadPoolExecutor(max_workers=WORKERS) as pool:
        states = list(
            pool.map(lambda ref: _pending(root, trunk, ref.tip, [*heads, ref.local] if ref.local else heads), refs)
        )
    for ref, (count, conflict) in zip(refs, states, strict=True):
        if count == 0:
            continue
        days = max(0, int(time.time()) - ref.when) // 86400
        size = f"{count} commit chưa merge" if count > 0 else "không đếm được commit"
        (stale if ref.remote and not ref.local and days > STALE_DAYS else fresh).append(
            f"Nhánh {_short(ref.name, 60)}: {_where(ref, current)}{size}, chưa có PR, {days} ngày{', xung đột' if conflict else ''}"
        )
    return fresh, stale


def _worktree_line(root: Path, row: dict[str, str]) -> str:
    path = Path(row.get("worktree", ""))
    rc, out = _git(path, "status", "--porcelain", "--untracked-files=normal")
    dirty = len(out.splitlines())
    orphan = 0 if row.get("branch") else _count(root, row.get("HEAD", ""), "--not", "--branches", "--remotes")
    parts = ["không đọc được trạng thái"] if rc != 0 else [f"{dirty} tệp chưa commit"] if dirty else []
    parts += [f"{orphan} commit không thuộc nhánh nào"] if orphan > 0 else []
    return f"Worktree {_short(path, 90)}: {', '.join(parts)}" if parts else ""


def _worktree_lines(root: Path, rows: list[dict[str, str]], here: Path) -> list[str]:
    others = [(r, Path(r.get("worktree", ""))) for r in rows if "bare" not in r]
    seen = [row for row, path in others if path.resolve() != here and path.is_dir()]
    with ThreadPoolExecutor(max_workers=WORKERS) as pool:
        return [line for line in pool.map(lambda row: _worktree_line(root, row), seen) if line]


def _session_lines(rows: Rows, roots: list[Path], current: str) -> list[str]:
    lines = []
    for row in rows:
        cwd = row.get("cwd")
        if not isinstance(cwd, str) or (current and row.get("sessionId") == current):
            continue
        if any(Path(cwd).resolve().is_relative_to(root) for root in roots):
            label = _short(row.get("name") or row.get("sessionId"), 60)
            state = _short(row.get("status") or row.get("state"), 20) or "không rõ"
            lines.append(f"Phiên đang chạy {label} ({state}) ở {_short(cwd, 90)}")
    return lines


def _pull_query(root: Path, state: str, *extra: str) -> Optional[Rows]:
    target = pm._origin(root, _git)
    if target is None:
        return None
    fields = "number,title,headRefName,headRefOid,isDraft,isCrossRepository" if state == "open" else "headRefOid"
    limit = str(pm.OPEN_LIMIT)
    command = ("gh", "pr", "list", "--repo", target.qualified, "--state", state, "--limit", limit, "--json", fields)
    return _rows(root, *command, *extra)


def scan(root: Path, current: str = "") -> Found:
    found, base = Found(), pm.default_branch(root, _git)
    with ThreadPoolExecutor(max_workers=3) as pool:
        open_job = pool.submit(_pull_query, root, "open")
        merged_job = pool.submit(_pull_query, root, "merged", "--base", base or "main")
        session_job = pool.submit(_rows, root, "claude", "agents", "--json")
        pulls, merged, sessions = open_job.result(), merged_job.result(), session_job.result()
    listed = _refs(root)
    refs = listed or []
    if listed is None:
        found.notes.append("không đọc được danh sách nhánh")
    if pulls is None or merged is None:
        found.notes.append("không đọc được PR (`gh`): nhánh đã có PR hoặc đã merge có thể vẫn hiện ở đây")
    found.pulls = _pull_lines(root, pulls or [], {ref.name: ref.tip for ref in refs if not ref.remote})
    busy = {str(p.get("headRefName")) for p in pulls or [] if p.get("isCrossRepository") is False}
    heads = [str(p.get("headRefOid")) for p in [*(merged or []), *(pulls or [])] if p.get("headRefOid")]
    if base:
        # Nhánh mặc định ở máy có commit chưa đẩy thì vẫn là việc còn dở; nhánh trùng đỉnh của origin thì không.
        trunk = _git(root, "rev-parse", f"refs/remotes/origin/{base}")[1]
        left = [r for r in refs if r.name not in busy and r.tip != trunk and not (r.remote and r.name == base)]
        found.branches, found.stale = _branch_lines(root, base, left[:MAX_REFS], heads)
        if len(left) > MAX_REFS:
            found.notes.append(f"còn {len(left) - MAX_REFS} nhánh cũ hơn chưa xét")
    else:
        found.notes.append("không xác định được nhánh mặc định của origin: chưa xét nhánh")
    rows = pm._worktree_rows(root, _git)
    trees = rows or []
    if rows is None:
        found.notes.append("không đọc được danh sách worktree")
    here = Path(_git(root, "rev-parse", "--show-toplevel")[1] or root).resolve()
    found.worktrees = _worktree_lines(root, trees, here)
    stash_rc, stash_out = _git(root, "stash", "list", "--format=%gd %cs %gs")
    if stash_rc != 0:
        found.notes.append("không đọc được stash")
    if stashes := stash_out.splitlines():
        found.stashes = [f"Stash: {len(stashes)} mục, mới nhất {_short(stashes[0], 90)}"]
    if sessions is None:
        found.notes.append("không đọc được danh sách phiên (`claude agents --json`)")
    roots = [here, *(Path(row["worktree"]).resolve() for row in trees if row.get("worktree"))]
    found.sessions = _session_lines(sessions or [], roots, current)
    return found


def render(found: Found) -> str:
    items = found.items()
    lines = [f"leftovers: {len(items)} việc còn dở"] + [f"- {item}" for item in items]
    return "\n".join(lines + [f"ghi chú: {note}" for note in found.notes])


def hook_text(found: Found, tool: str) -> str:
    """Khối ≤ `HOOK_MAX` ký tự theo dòng nguyên vẹn; không còn gì dở và mọi nguồn đọc được → rỗng. Ghi chú đứng trước
    để không bị cắt: nguồn không đọc được không phải là "hết việc"."""
    items = found.brief()
    if not items and not found.notes:
        return ""
    lines, more = [HEAD, RULE if items else PARTIAL], f"… còn {{}} mục: `{tool} leftovers`"
    room = HOOK_MAX - sum(len(line) + 1 for line in lines) - len(more) - 4
    for index, item in enumerate([*(f"({note})" for note in found.notes), *(f"- {i}" for i in items)]):
        if len(item) + 1 > room:
            lines.append(more.format(len(items) + len(found.notes) - index))
            break
        lines.append(item)
        room -= len(item) + 1
    return "\n".join(lines)


def _payload() -> dict[str, Any]:
    try:
        data = json.loads(sys.stdin.read())
    except ValueError:
        return {}
    return data if isinstance(data, dict) else {}


def _hook(core: ModuleType, root: Path) -> str:
    """Chỉ chạy khi công cụ nằm trong chính dự án; sau compaction bỏ qua vì phiên đang giữa việc."""
    payload = _payload()
    off = str(core._xt_keys(root).get(CONFIG_KEY) or "").strip().lower() == "off"
    if off or payload.get("source") == "compact" or not Path(core.SCRIPT_DIR).resolve().is_relative_to(root.resolve()):
        return ""
    tool = Path(core.SCRIPT_DIR).resolve().relative_to(root.resolve()) / "xt.py"
    Clock.due = time.monotonic() + HOOK_LIMIT
    try:
        return hook_text(scan(root, str(payload.get("session_id") or "")), f"python3 {tool}")
    finally:
        Clock.due = math.inf


def command(core: ModuleType, args: argparse.Namespace) -> int:
    root = Path(core.project_dir())
    if args.hook:
        text = _hook(core, root)
    elif args.json:
        text = json.dumps(asdict(scan(root)), ensure_ascii=False, indent=2)
    else:
        text = render(scan(root))
    if text:
        print(text)
    return 0


def add_parsers(sub: Any, core: ModuleType) -> None:
    p = sub.add_parser("leftovers", help="việc còn dở: PR mở, nhánh chưa merge, worktree, stash, phiên khác (ADR-0200)")
    mode = p.add_mutually_exclusive_group()
    mode.add_argument("--json", action="store_true", help="in JSON")
    mode.add_argument("--hook", action="store_true", help="khối cho hook SessionStart (đọc payload ở stdin)")
    p.set_defaults(fn=lambda a: command(core, a))
