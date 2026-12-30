"""`xt.py cleanup-merged` (ADR-0196): dọn ở máy những gì đã merge vào nhánh mặc định của CHÍNH dự án.

Xoá: nhánh cục bộ có PR đã merge vào nhánh mặc định và chứa trọn commit của nhánh, worktree sạch của nhánh đó, ref theo
dõi remote đã chết, mục thư mục tạm theo `tmp_prefix` (`xt_tmpclean`). Không xoá nhánh từ xa: đó là việc của cài đặt
`delete_branch_on_merge` phía GitHub (WF-GIT-005; hook `pre-push` của khung chặn xoá bằng push). Không đổi nhánh đang
checkout. Thiếu bằng chứng (không có `gh`, không đọc được PR) thì giữ. Mỗi nhánh bị xoá được ghi SHA vào
`<git-common-dir>/xt-cleanup.log` để dựng lại bằng `git branch <tên> <sha>`.

`auto()` là đường tự động (`merge-watch` thấy PR đã merge, hook SessionStart): tắt bằng `cleanup_after_merge: off`.
"""

from __future__ import annotations

import argparse
import json
import os
import re
import subprocess
import tempfile
from collections.abc import Callable, Iterator
from contextlib import ExitStack, contextmanager
from dataclasses import dataclass, field
from datetime import datetime, timezone
from pathlib import Path
from threading import Timer
from types import ModuleType
from typing import Any, Optional

import xt_tmpclean
from xt_merge_intent import RepoTarget

CONFIG_KEY = "cleanup_after_merge"
LOG_NAME = "xt-cleanup.log"
TIMEOUT = 60
OPEN_LIMIT = 200
PROTECTED = frozenset({"main", "master", "develop"})
# Thư mục bị ignore mà dựng lại được: worktree chỉ còn chúng thì gỡ được. Mọi thứ khác (`.env`, `.autopilot/`) → giữ.
DISPOSABLE = frozenset({"node_modules", ".venv", "__pycache__", ".pytest_cache", ".mypy_cache", ".ruff_cache"})


@dataclass
class Report:
    done: list[str] = field(default_factory=list)
    kept: list[str] = field(default_factory=list)
    notes: list[str] = field(default_factory=list)


def _process_env(git: bool) -> dict[str, str]:
    env = {k: v for k, v in os.environ.items() if k not in ("GIT_DIR", "GIT_WORK_TREE", "GIT_INDEX_FILE")}
    if git:
        env.update(GIT_NO_REPLACE_OBJECTS="1", GIT_GRAFT_FILE=os.devnull)
    return env


def _run(root: Path, *argv: str) -> tuple[int, str]:
    try:
        done = subprocess.run(
            list(argv),
            cwd=root,
            env=_process_env(argv[0] == "git"),
            capture_output=True,
            text=True,
            errors="replace",
            timeout=TIMEOUT,
        )
    except (OSError, subprocess.SubprocessError) as exc:
        return 127, str(exc)
    return done.returncode, done.stdout.strip() if done.returncode == 0 else done.stderr.strip()


def _git(root: Path, *args: str) -> tuple[int, str]:
    return _run(root, "git", *args)


GitRunner = Callable[..., tuple[int, str]]


def _origin(root: Path, git: Optional[GitRunner] = None) -> Optional[RepoTarget]:
    rc, raw = (git or _git)(root, "config", "--local", "--no-includes", "-z", "--get-all", "remote.origin.url")
    if rc != 0:
        return None
    try:
        return RepoTarget.from_origin(raw, ValueError)
    except ValueError:
        return None


def _gh_list(root: Path, target: RepoTarget, *args: str) -> Optional[list[dict[str, Any]]]:
    """`gh pr list … --json`; lỗi hay dạng lạ → None (bên gọi giữ nguyên mọi thứ)."""
    rc, out = _run(root, "gh", "pr", "list", "--repo", target.qualified, *args)
    if rc != 0:
        return None
    try:
        data = json.loads(out)
    except ValueError:
        return None
    return data if isinstance(data, list) and all(isinstance(p, dict) for p in data) else None


def default_branch(root: Path, git: Optional[GitRunner] = None) -> str:
    """Nhánh mặc định theo `origin/HEAD`, không có thì `main`/`master` còn ref theo dõi; không xác định được → rỗng."""
    rc, out = (git or _git)(root, "symbolic-ref", "--short", "refs/remotes/origin/HEAD")
    if rc == 0 and out.startswith("origin/"):
        return out.removeprefix("origin/")
    for name in ("main", "master"):
        if (git or _git)(root, "rev-parse", "--verify", "--quiet", f"refs/remotes/origin/{name}")[0] == 0:
            return name
    return ""


def _operation_in_progress(path: Path) -> bool:
    """Git có thể giữ tên nhánh trong trạng thái rebase hoặc bisect dù HEAD đã detach."""
    rc, out = _git(
        path,
        "rev-parse",
        "--path-format=absolute",
        "--git-path",
        "rebase-merge",
        "--git-path",
        "rebase-apply",
        "--git-path",
        "BISECT_START",
    )
    return rc != 0 or any(os.path.lexists(entry) for entry in out.splitlines())


def _worktree_rows(root: Path, git: Optional[GitRunner] = None) -> Optional[list[dict[str, str]]]:
    rc, out = (git or _git)(root, "worktree", "list", "--porcelain", "-z")
    if rc != 0 or not out:
        return None
    return [dict(x.partition(" ")[::2] for x in block.split("\0")) for block in out.rstrip("\0").split("\0\0")]


def _worktrees(root: Path) -> Optional[dict[str, tuple[Path, bool]]]:
    """{nhánh: (đường dẫn, được gỡ không)}; worktree chính, worktree đang đứng và worktree khoá → không gỡ."""
    rows = _worktree_rows(root)
    top_rc, top = _git(root, "rev-parse", "--show-toplevel")
    if rows is None or top_rc != 0:
        return None
    here, found = Path(top).resolve(), {}
    for index, keys in enumerate(rows):
        path = Path(keys.get("worktree", ""))
        if _operation_in_progress(path):
            return None
        branch = keys.get("branch", "").removeprefix("refs/heads/")
        if branch:
            removable = index > 0 and "locked" not in keys and path.resolve() != here
            found[branch] = (path, removable and branch not in found)
    return found


def _blocker(path: Path) -> str:
    """Lý do không gỡ worktree (rỗng = gỡ được): có thay đổi, tệp chưa theo dõi, hay tệp ignore không dựng lại được."""
    # Ép cờ: `status.showUntrackedFiles=no` hay `diff.ignoreSubmodules` ở máy làm lệnh trả rỗng (AUD-HAR-1105).
    flags = ("--porcelain", "--ignored", "--untracked-files=normal", "--ignore-submodules=none")
    rc, out = _git(path, "status", *flags)
    marked, listing = _git(path, "ls-files", "-v", "-z")
    # text=True chuẩn hoá CR thành LF, errors=replace có thể làm sai đường dẫn trước khi gọi lexists.
    if rc != 0 or marked != 0 or "\ufffd" in listing or "\n" in listing:
        return "không đọc được trạng thái"
    for entry in listing.split("\0"):
        # `skip-worktree` (S) và `assume-unchanged` (chữ thường): git không báo thay đổi của tệp đó.
        if (entry[:1] == "S" or entry[:1].islower()) and os.path.lexists(path / entry[2:]):
            return f"git đang bỏ qua thay đổi của {entry[2:]}"
    for line in out.splitlines():
        name = line[3:].strip('"').rstrip("/").rsplit("/", 1)[-1]
        if not line.startswith("!! ") or name not in DISPOSABLE:
            return f"còn {line[3:]}"
    return ""


def _merged_number(root: Path, target: RepoTarget, branch: str, tip: str, base: str) -> Optional[int]:
    """Số PR đã merge vào `base` chứa trọn `tip`; không có → None. Nhánh mới tạo lại cùng tên (tip nằm sẵn trên nhánh
    mặc định, khác head của PR) không tính."""
    args = ("--state", "merged", "--base", base, "--head", branch, "--json", "number,headRefOid,isCrossRepository")
    for pull in _gh_list(root, target, *args) or []:
        number, head = pull.get("number"), pull.get("headRefOid")
        if type(number) is not int or number <= 0 or pull.get("isCrossRepository") is not False:
            continue
        if not isinstance(head, str) or len(head) != len(tip) or not re.fullmatch(r"[a-f0-9]+", head):
            continue
        if tip == head:
            return number
        behind = (
            _git(root, "merge-base", "--is-ancestor", tip, head)[0] == 0
            and _git(root, "merge-base", "--is-ancestor", tip, f"refs/remotes/origin/{base}")[0] == 1
        )
        if behind:
            return number
    return None


def _log(root: Path, line: str) -> bool:
    rc, common = _git(root, "rev-parse", "--git-common-dir")
    if rc != 0:
        return False
    stamp = datetime.now(timezone.utc).isoformat(timespec="seconds")
    try:
        with open((root / common) / LOG_NAME, "a", encoding="utf-8") as handle:
            handle.write(f"{stamp} {line}\n")
    except OSError:
        return False
    return True


def _remove_worktree(root: Path, path: Path, ref: str, tip: str) -> str:
    if why := _blocker(path):
        return why
    if _git(path, "for-each-ref", "--format=%(HEAD) %(objectname) %(refname)", ref) != (0, f"* {tip} {ref}"):
        return "nhánh hoặc HEAD của worktree đã đổi hoặc không đọc được"
    rc, err = _git(root, "-c", "status.showUntrackedFiles=normal", "worktree", "remove", str(path))
    return "" if rc == 0 else err


def _drop(root: Path, branch: str, tip: str, number: int, trees: dict[str, tuple[Path, bool]], dry: bool) -> str:
    """Gỡ worktree (nếu có) rồi xoá nhánh; trả lý do giữ, rỗng khi xong."""
    path, removable = trees.get(branch, (None, False))
    if path is not None:
        why = (
            "đang checkout ở worktree chính, worktree đang đứng hoặc worktree khoá" if not removable else _blocker(path)
        )
        if why:
            return why
    if dry:
        return ""
    if not _log(root, f"branch {branch} {tip} PR#{number}"):
        return "không ghi được nhật ký dựng lại"
    current = _worktrees(root)
    if current is None or current.get(branch) != trees.get(branch):
        return "worktree đã đổi hoặc không đọc được"
    ref = f"refs/heads/{branch}"
    if path is not None:
        if why := _remove_worktree(root, path, ref, tip):
            return why
        current = _worktrees(root)
        if current is None or branch in current:
            return "worktree đã đổi hoặc không đọc được"
    # CAS: branch có thể vừa nhận commit mới. Giữ cấu hình branch để tránh chạm nhánh vừa được tạo lại.
    return _delete_tip(root, ref, tip)


def _verify_heads(rows: list[dict[str, str]]) -> Optional[list[tuple[Path, str]]]:
    checks = []
    for row in rows:
        if "bare" in row:  # kho bare không có HEAD đang checkout
            continue
        path, branch, oid = row.get("worktree"), row.get("branch"), row.get("HEAD")
        if not path or not oid:
            return None
        command = f"symref-verify HEAD\0{branch}" if branch else f"verify HEAD\0{oid}"
        checks.append((Path(path), command))
    return checks


@contextmanager
def _prepare_refs(root: Path, *commands: str) -> Iterator[subprocess.Popen[str]]:
    with subprocess.Popen(
        ["git", "update-ref", "--no-deref", "--stdin", "-z"],
        cwd=root,
        env=_process_env(True),
        stdin=subprocess.PIPE,
        stdout=subprocess.PIPE,
        stderr=subprocess.STDOUT,
        text=True,
        errors="replace",
    ) as process:
        assert process.stdin is not None and process.stdout is not None
        timeout = Timer(TIMEOUT, process.kill)
        timeout.start()
        try:
            process.stdin.write("\0".join(("start", *commands, "prepare", "")))
            process.stdin.flush()
            started = process.stdout.readline()
            prepared = process.stdout.readline()
            if (started, prepared) != ("start: ok\n", "prepare: ok\n"):
                raise OSError(
                    (started + prepared + process.stdout.read()).strip() or "không chuẩn bị được giao dịch ref"
                )
        finally:
            timeout.cancel()
        try:
            yield process
        finally:
            # Gửi EOF cho giao dịch chưa commit để Git tự hủy và giải phóng khóa.
            if process.returncode is None:
                cleanup = Timer(TIMEOUT, process.kill)
                cleanup.start()
                try:
                    process.communicate(timeout=TIMEOUT + 1)
                finally:
                    cleanup.cancel()


def _delete_transaction(root: Path, ref: str, tip: str, rows: list[dict[str, str]]) -> str:
    checks = _verify_heads(rows)
    top_rc, top = _git(root, "rev-parse", "--show-toplevel")  # gốc dự án có thể là thư mục con của kho
    if checks is None or top_rc != 0:
        return "không đọc được HEAD của worktree"
    try:
        with ExitStack() as locks:
            delete_command = f"delete {ref}\0{tip}"
            delete_process = None
            for path, check in checks:
                if path.resolve() == Path(top).resolve():
                    delete_process = locks.enter_context(_prepare_refs(path, check, delete_command))
                else:
                    locks.enter_context(_prepare_refs(path, check))
            if delete_process is None:
                return "không tìm thấy worktree đang chạy lệnh"
            # verify OID có thể nhận HEAD vừa chuyển sang symref cùng SHA.
            if _worktree_rows(root) != rows:
                return "worktree thay đổi hoặc không đọc được lúc Git giữ khóa"
            out, _ = delete_process.communicate("commit\0", timeout=TIMEOUT)
            return "" if delete_process.returncode == 0 else out.strip() or "không xóa được ref"
    except (OSError, subprocess.SubprocessError) as exc:
        return str(exc)


def _delete_tip(root: Path, ref: str, tip: str) -> str:
    rows = _worktree_rows(root)
    if rows is None or any(row.get("branch") == ref for row in rows):
        return "worktree thay đổi hoặc không đọc được"
    return _delete_transaction(root, ref, tip, rows)


def _busy_branches(pulls: Optional[list[dict[str, Any]]]) -> Optional[set[str]]:
    if pulls is None or len(pulls) >= OPEN_LIMIT:
        return None
    busy = set()
    for pull in pulls:
        for key in ("headRefName", "baseRefName"):
            name = pull.get(key)
            if not isinstance(name, str) or not name or name != name.strip():
                return None
            busy.add(name)
    return busy


def sweep_branches(root: Path, dry: bool) -> Report:
    report, base = Report(), default_branch(root)
    if not base:
        report.notes.append("không xác định được nhánh mặc định của origin — giữ mọi nhánh")
        return report
    target = _origin(root)
    if target is None:
        report.notes.append("không xác minh được host/repo của origin — giữ mọi nhánh")
        return report
    if not dry and _git(root, "fetch", "--prune", "--quiet", "origin")[0] != 0:
        report.notes.append("`git fetch --prune` lỗi — dùng ref hiện có")
    rc, out = _git(root, "for-each-ref", "--format=%(objectname) %(refname:strip=2)", "refs/heads")
    refs = [line.partition(" ") for line in out.splitlines()] if rc == 0 else []
    rows = [(tip, name) for tip, _, name in refs if name not in PROTECTED | {base}]
    if not rows:
        return report
    trees = _worktrees(root)
    pulls = _gh_list(root, target, "--state", "open", "--limit", str(OPEN_LIMIT), "--json", "headRefName,baseRefName")
    busy = _busy_branches(pulls)
    if trees is None or busy is None:
        report.notes.append("không đọc được worktree hoặc PR đang mở (`gh`) — giữ mọi nhánh")
        return report
    for tip, branch in rows:
        number = None if branch in busy else _merged_number(root, target, branch, tip, base)
        if number is None:
            continue
        why = _drop(root, branch, tip, number, trees, dry)
        if why:
            report.kept.append(f"{branch} (PR #{number}): {why}")
        else:
            report.done.append(f"nhánh {branch} {tip[:8]} (PR #{number})")
    return report


def _holds_git(path: Path) -> str:
    """Mục tạm chứa clone/worktree có thể còn việc chưa merge của phiên khác: đường tự dọn giữ lại."""
    if path.is_symlink() or not path.is_dir():
        return ""
    for _, dirs, files in os.walk(path):
        if ".git" in dirs or ".git" in files:
            return "chứa kho git"
    return ""


def reminders(core: ModuleType) -> list[str]:
    """Nhắc bật cả hai phía: ở máy (`cleanup_after_merge`) và ở GitHub (`delete_branch_on_merge`)."""
    root, found = Path(core.project_dir()), []
    if _off(core):
        found.append(f"ở máy đang tắt — bỏ `{CONFIG_KEY}: off` ở xt.yaml để tự dọn sau merge")
    target = _origin(root)
    if target is None:
        return found
    rc, out = _run(
        root, "gh", "repo", "view", target.qualified, "--json", "deleteBranchOnMerge", "--jq", ".deleteBranchOnMerge"
    )
    if rc == 0 and out == "false":
        found.append(
            "GitHub đang tắt tự xoá nhánh sau merge — bật: `gh api -X PATCH repos/{owner}/{repo} "
            "-F delete_branch_on_merge=true`"
        )
    return found


def sweep_tmp(core: ModuleType, bases: list[Path], dry: bool) -> Report:
    report, prefix = Report(), xt_tmpclean.project_prefix(core)
    if not prefix or xt_tmpclean.prefix_error(prefix):
        report.notes.append("thư mục tạm: chưa khai `tmp_prefix` hợp lệ ở xt.yaml — không dọn")
        return report
    for base in sorted({b.resolve() for b in bases if b.is_dir()}):
        found = xt_tmpclean.clean(base, prefix, xt_tmpclean.MIN_AGE_DEFAULT, dry, keep=_holds_git)
        report.done += [f"{base / name}" for name in found.removed]
        report.kept += [f"{base / name}: {why}" for name, why in found.errors]
    return report


def run(core: ModuleType, dry: bool, bases: Optional[list[Path]] = None) -> Report:
    root = Path(core.project_dir())
    branches = sweep_branches(root, dry)
    tmp = sweep_tmp(core, bases if bases is not None else [Path("/tmp"), Path(tempfile.gettempdir())], dry)
    return Report(branches.done + tmp.done, branches.kept + tmp.kept, branches.notes + tmp.notes + reminders(core))


def render(report: Report, dry: bool) -> str:
    verb = "sẽ xoá" if dry else "đã xoá"
    lines = [f"cleanup-merged: {verb} {len(report.done)} mục"]
    lines += [f"  - {item}" for item in report.done]
    lines += [f"  giữ {item}" for item in report.kept]
    lines += [f"  ghi chú: {item}" for item in report.notes]
    return xt_tmpclean._printable("\n".join(lines))


def _off(core: ModuleType) -> bool:
    return str(core._xt_keys(Path(core.project_dir())).get(CONFIG_KEY) or "").strip().lower() == "off"


def enabled(core: ModuleType) -> bool:
    """Đường tự động chỉ chạy khi công cụ nằm trong chính dự án, không tắt ở xt.yaml và có remote `origin`."""
    root = Path(core.project_dir())
    if not Path(core.SCRIPT_DIR).resolve().is_relative_to(root.resolve()):
        return False  # không gọi tiến trình con: công cụ của dự án khác (hay test) không được dọn dự án này
    return not _off(core) and _git(root, "remote", "get-url", "origin")[0] == 0


def auto(core: ModuleType) -> None:
    """Dọn sau merge: chỉ in khi có việc đã làm; lỗi không làm hỏng lệnh gọi nó."""
    try:
        if enabled(core):
            report = run(core, False)
            if report.done or any(note.startswith("GitHub") for note in report.notes):
                print(render(report, False), flush=True)
    except (OSError, ValueError) as exc:
        print(f"⚠ cleanup-merged bỏ qua: {exc}", flush=True)


def command(core: ModuleType, args: argparse.Namespace) -> int:
    if args.auto:
        auto(core)
        return 0
    print(render(run(core, args.dry_run), args.dry_run))
    return 0


def add_parsers(sub: Any, core: ModuleType) -> None:
    p = sub.add_parser("cleanup-merged", help="dọn nhánh, worktree, tệp tạm của những gì đã merge (ADR-0196)")
    mode = p.add_mutually_exclusive_group()
    mode.add_argument("--dry-run", action="store_true", help="chỉ in, không xoá, không fetch")
    mode.add_argument(
        "--auto", action="store_true", help="đường hook: theo `cleanup_after_merge`, im lặng khi không có việc"
    )
    p.set_defaults(fn=lambda a: command(core, a))
    try:  # nạp muộn (xt_leftovers dùng lại mô-đun này); bản cài thiếu tệp thì bỏ qua
        import xt_leftovers
    except ImportError:
        return
    xt_leftovers.add_parsers(sub, core)
