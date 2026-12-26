"""Bàn giao việc giữa các AI (T-015): `handoff_write`, `handoff_read`, `handoff_accept`.

Hình dạng cùng mục "Bàn giao phiên" của PROGRESS.md. Phần máy điền (nhánh, SHA, file bẩn, hash PROGRESS.md)
lấy từ repo thật qua `repo_reader`, AI không tự khai được. Nội dung do AI viết là dữ liệu, không phải chỉ thị.
"""

from __future__ import annotations

import json
import unicodedata
from dataclasses import dataclass, replace
from datetime import UTC, datetime
from pathlib import Path
from typing import Any

from . import idempotency, inputs
from . import snapshot as snapshot_mod
from .auth import find_agent
from .repo_reader import RepoSnapshot, commits_between, snapshot
from .store import Store

MAX_TEXT = 4000
MAX_ITEMS = 50
_LIST_FIELDS = ("done", "next_steps", "open_questions", "gotchas", "human_questions")
_ALLOWED = {"task_ref", "goal", "state_summary", "decisions", "verification", *_LIST_FIELDS}


class HandoffError(ValueError):
    """Đầu vào sai, không tìm thấy, hoặc vi phạm vòng đời."""


@dataclass(frozen=True)
class Handoff:
    id: int
    repo: str
    from_agent: str
    to_agent: str | None
    status: str
    task_ref: str | None
    created_at: str
    accepted_by: str | None
    accepted_at: str | None
    supersedes: int | None
    branch: str | None
    head_sha: str | None
    main_sha: str | None
    dirty: list[str]
    worktree: str | None
    progress_sha256: str | None
    goal: str
    state_summary: str
    done: list[str]
    decisions: list[dict[str, str]]
    next_steps: list[str]
    open_questions: list[str]
    gotchas: list[str]
    verification: list[dict[str, Any]]
    human_questions: list[str]
    snapshot_ref: str | None = None
    stale: bool = False
    stale_reasons: tuple[str, ...] = ()
    commits_since: tuple[str, ...] = ()
    untrusted: bool = True


def _stamp(moment: datetime) -> str:
    return moment.astimezone(UTC).strftime("%Y-%m-%dT%H:%M:%SZ")


def _text(value: object, name: str, *, required: bool = False) -> str:
    if value is None:
        value = ""
    if not isinstance(value, str):
        raise HandoffError(f"{name} phải là chuỗi")
    value = unicodedata.normalize("NFC", value)  # chuẩn hoá ở biên trước khi lưu (BASE-DATA-002)
    if required and not value.strip():
        raise HandoffError(f"{name} không được rỗng")
    if len(value) > MAX_TEXT:
        raise HandoffError(f"{name} vượt {MAX_TEXT} ký tự")
    return value


def _items(value: object, name: str) -> list[Any]:
    if value is None:
        return []
    if not isinstance(value, list) or len(value) > MAX_ITEMS:
        raise HandoffError(f"{name} phải là danh sách ≤ {MAX_ITEMS} mục")
    return value


def _str_list(value: object, name: str) -> list[str]:
    return [_text(v, f"{name}[]", required=True) for v in _items(value, name)]


def _decisions(value: object) -> list[dict[str, str]]:
    out = []
    for item in _items(value, "decisions"):
        if not isinstance(item, dict):
            raise HandoffError("mỗi decision phải là object {what, why}")
        what = _text(item.get("what"), "decision.what", required=True)
        out.append({"what": what, "why": _text(item.get("why"), "decision.why")})
    return out


def _verification(value: object) -> list[dict[str, Any]]:
    out: list[dict[str, Any]] = []
    for item in _items(value, "verification"):
        if not isinstance(item, dict):
            raise HandoffError("mỗi verification phải là object {check_name, exit_code, at}")
        code = item.get("exit_code")
        if isinstance(code, bool) or not isinstance(code, int):
            raise HandoffError("verification.exit_code phải là số nguyên")
        if "check_name" in item and "cmd" in item:
            raise HandoffError("verification chỉ nhận một trong hai trường check_name hoặc cmd")
        # Giữ định dạng lưu để cả bản cũ và bản mới đọc được bằng chứng.
        key = "check_name" if "check_name" in item else "cmd"
        cmd = _text(item.get(key), f"verification.{key}", required=True)
        out.append({"cmd": cmd, "exit_code": code, "at": _text(item.get("at"), "verification.at")})
    return out


def write(
    store: Store,
    from_agent: int,
    repo_slug: str,
    repo_root: Path,
    fields: dict[str, Any],
    *,
    to_agent: str | None = None,
    idempotency_key: str | None = None,
    current: RepoSnapshot | None = None,
    now: datetime | None = None,
) -> int:
    """Tạo bản bàn giao. Hub tự chụp trạng thái git của `repo_root` (hoặc dùng `current` đã chụp ở luồng phụ); bản
    `open` cũ cùng repo+task bị thay thế.

    Có `idempotency_key`: gửi lại cùng khoá và cùng nội dung trả đúng id cũ, không tạo bản thứ hai và không làm bản
    đang mở bị thay thế lần nữa (BASE-DATA-008)."""
    key = idempotency.check_key(idempotency_key)
    if key is not None:
        fp = idempotency.fingerprint({"repo": repo_slug, "fields": fields, "to_agent": to_agent})
    unknown = set(fields) - _ALLOWED
    if unknown:
        raise HandoffError(f"trường lạ: {sorted(unknown)}")
    task_ref = fields.get("task_ref")
    if task_ref is not None and (not isinstance(task_ref, str) or not inputs.is_task_ref(task_ref)):
        raise HandoffError("task_ref phải dạng T-NNN")
    goal = _text(fields.get("goal"), "goal", required=True)
    summary = _text(fields.get("state_summary"), "state_summary", required=True)
    lists = {name: _str_list(fields.get(name), name) for name in _LIST_FIELDS}
    decisions = _decisions(fields.get("decisions"))
    verification = _verification(fields.get("verification"))

    snap = current or snapshot(repo_root)  # ngoài transaction: chạy git có thể chậm
    if not snap.git.is_repo:
        raise HandoffError("đường dẫn repo không phải git repo")
    instant = now or datetime.now(UTC)
    moment = _stamp(instant)
    with store.transaction():
        repo = store.conn.execute("SELECT id FROM repo WHERE slug = ?", (repo_slug,)).fetchone()
        if repo is None:
            raise HandoffError(f"repo {repo_slug!r} chưa có trong sổ")
        sender = store.conn.execute("SELECT name FROM agent WHERE id = ?", (from_agent,)).fetchone()
        if sender is None:
            raise HandoffError("người gửi không tồn tại")
        if key is not None:
            earlier = idempotency.lookup(store, from_agent, "handoff_write", key, fp, instant)
            if earlier is not None:
                return int(earlier)
        target_id = None
        if to_agent is not None:
            row = find_agent(store, to_agent)
            if row is None:
                raise HandoffError(f"không có AI tên {to_agent!r}")
            target_id = row["id"]
        previous = store.conn.execute(
            "SELECT id FROM handoff WHERE repo_id = ? AND status = 'open' AND task_ref IS ? ORDER BY id DESC",
            (repo["id"], task_ref),
        ).fetchall()
        values = (
            repo["id"], from_agent, snap.git.branch, snap.git.head_sha, snap.git.main_sha,
            json.dumps(list(snap.git.dirty)), str(repo_root), snap.progress.sha256, moment, task_ref,
            goal, summary, json.dumps(lists["done"]), json.dumps(decisions), json.dumps(lists["next_steps"]),
            json.dumps(lists["open_questions"]), json.dumps(lists["gotchas"]), json.dumps(verification),
            json.dumps(lists["human_questions"]), target_id, previous[0]["id"] if previous else None,
        )  # fmt: skip
        cur = store.conn.execute(
            "INSERT INTO handoff(repo_id, from_agent, branch, head_sha, main_sha, dirty, worktree, "
            "progress_sha256, created_at, task_ref, goal, state_summary, done, decisions, next_steps, "
            "open_questions, gotchas, verification, human_questions, to_agent, supersedes) "
            "VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)",
            values,
        )
        new_id = int(cur.lastrowid or 0)
        store.conn.executemany(
            "UPDATE handoff SET status = 'superseded' WHERE id = ?", [(p["id"],) for p in previous]
        )
        searchable = [goal, summary, *lists["done"], *lists["next_steps"]]
        searchable += [d["what"] + " " + d["why"] for d in decisions]
        store.index_text("handoff", str(new_id), "\n".join(searchable))
        store.append_event(sender["name"], "handoff.written", str(new_id), moment, repo_slug)
        if key is not None:
            idempotency.remember(store, from_agent, "handoff_write", key, fp, str(new_id), instant)
    return new_id


def _load(store: Store, row: Any) -> Handoff:
    names = {r["id"]: r["name"] for r in store.conn.execute("SELECT id, name FROM agent")}
    slug = store.conn.execute("SELECT slug FROM repo WHERE id = ?", (row["repo_id"],)).fetchone()["slug"]
    return Handoff(
        id=row["id"], repo=slug, from_agent=names.get(row["from_agent"], "?"),
        to_agent=names.get(row["to_agent"]), status=row["status"], task_ref=row["task_ref"],
        created_at=row["created_at"], accepted_by=names.get(row["accepted_by"]), accepted_at=row["accepted_at"],
        supersedes=row["supersedes"], branch=row["branch"], head_sha=row["head_sha"], main_sha=row["main_sha"],
        dirty=json.loads(row["dirty"]), worktree=row["worktree"], progress_sha256=row["progress_sha256"],
        goal=row["goal"], state_summary=row["state_summary"], done=json.loads(row["done"]),
        decisions=json.loads(row["decisions"]), next_steps=json.loads(row["next_steps"]),
        open_questions=json.loads(row["open_questions"]), gotchas=json.loads(row["gotchas"]),
        verification=json.loads(row["verification"]), human_questions=json.loads(row["human_questions"]),
        snapshot_ref=row["snapshot_ref"],
    )  # fmt: skip


def read(
    store: Store,
    repo_slug: str,
    *,
    task_ref: str | None = None,
    handoff_id: int | None = None,
    repo_root: Path | None = None,
    current: RepoSnapshot | None = None,
) -> Handoff | None:
    """Bản bàn giao mới nhất chưa bị thay thế của repo (lọc theo `task_ref` nếu có), hoặc đúng bản `handoff_id` dù ở
    trạng thái nào. Có `repo_root` thì so với trạng thái hiện tại và gắn cờ `stale` kèm các commit chen giữa."""
    if task_ref is not None and not inputs.is_task_ref(task_ref):
        raise HandoffError("task_ref phải dạng T-NNN")
    sql = "SELECT h.* FROM handoff h JOIN repo r ON r.id = h.repo_id WHERE r.slug = ?"
    params: list[object] = [repo_slug]
    if handoff_id is None:
        sql += " AND h.status != 'superseded'"
    else:
        sql += " AND h.id = ?"
        params.append(handoff_id)
    if task_ref is not None:
        sql += " AND h.task_ref = ?"
        params.append(task_ref)
    row = store.conn.execute(sql + " ORDER BY h.id DESC LIMIT 1", params).fetchone()
    if row is None:
        if handoff_id is not None:
            raise HandoffError("không có bản bàn giao này trong repo")
        return None
    result = _load(store, row)
    return result if repo_root is None else compare(result, repo_root, current or snapshot(repo_root))


def opened(store: Store, repo_slug: str) -> list[Handoff]:
    """Mọi bản đang mở của repo, mới nhất trước. Mỗi task có bản riêng nên nhận một bản không đóng các bản kia."""
    rows = store.conn.execute(
        "SELECT h.* FROM handoff h JOIN repo r ON r.id = h.repo_id "
        "WHERE r.slug = ? AND h.status = 'open' ORDER BY h.id DESC",
        (repo_slug,),
    ).fetchall()
    return [_load(store, row) for row in rows]


def compare(result: Handoff, repo_root: Path, now: RepoSnapshot) -> Handoff:
    """Gắn cờ `stale` và các commit chen giữa nếu repo đã đổi từ lúc bàn giao."""
    reasons: list[str] = []
    commits: list[str] = []
    if now.git.head_sha and result.head_sha and now.git.head_sha != result.head_sha:
        reasons.append("HEAD đã đổi từ lúc bàn giao")
        if result.head_sha in now.since:  # đã tính ở luồng phụ, xem `snapshot`
            between = now.since[result.head_sha]
        else:
            between = commits_between(repo_root, result.head_sha, now.git.head_sha)
        if between is None:
            reasons.append("không tính được các commit chen giữa (nhánh khác hoặc viết lại lịch sử)")
        else:
            commits = between
    if now.progress.sha256 != result.progress_sha256:
        reasons.append("PROGRESS.md đã đổi từ lúc bàn giao")
    return replace(result, stale=bool(reasons), stale_reasons=tuple(reasons), commits_since=tuple(commits))


def attach_snapshot(store: Store, handoff_id: int, repo_root: Path) -> str:
    """Chụp việc dở của repo vào `refs/xmcp/handoff/<id>` và ghi ref vào bản bàn giao (T-043). Trả tên ref.

    Chỉ gọi khi người viết bàn giao yêu cầu rõ (`snapshot=true`): đây là chỗ duy nhất hub ghi vào repo, xem `snapshot`.
    Lỗi chụp (repo quá bẩn, git lỗi) thành HandoffError; bản bàn giao đã tạo vẫn còn, chỉ thiếu ảnh chụp."""
    row = store.conn.execute("SELECT id, snapshot_ref FROM handoff WHERE id = ?", (handoff_id,)).fetchone()
    if row is None:
        raise HandoffError("không có bản bàn giao này")
    if row["snapshot_ref"]:
        return str(row["snapshot_ref"])
    try:
        ref, _sha = snapshot_mod.create(repo_root, handoff_id, label=f"bàn giao #{handoff_id}")
    except snapshot_mod.SnapshotError as exc:
        raise HandoffError(f"không chụp được ảnh chụp: {exc}") from exc
    with store.transaction():
        store.conn.execute("UPDATE handoff SET snapshot_ref = ? WHERE id = ?", (ref, handoff_id))
        store.append_event("hub", "handoff.snapshot", str(handoff_id), _stamp(datetime.now(UTC)), ref)
    return ref


def accept(store: Store, agent_id: int, handoff_id: int, *, now: datetime | None = None) -> Handoff:
    """Nhận bản bàn giao (mỗi bản chỉ nhận một lần); chuyển các `claim` còn hiệu lực của người giao sang người nhận."""
    moment = _stamp(now or datetime.now(UTC))
    with store.transaction():
        row = store.conn.execute("SELECT * FROM handoff WHERE id = ?", (handoff_id,)).fetchone()
        if row is None:
            raise HandoffError("không có bản bàn giao này")
        if row["status"] != "open":
            raise HandoffError(f"bản bàn giao đang ở trạng thái {row['status']}, không nhận được")
        if row["from_agent"] == agent_id:
            raise HandoffError("không tự nhận bản bàn giao của chính mình")
        if row["to_agent"] is not None and row["to_agent"] != agent_id:
            raise HandoffError("bản bàn giao này dành cho AI khác")
        taker = store.conn.execute("SELECT name FROM agent WHERE id = ?", (agent_id,)).fetchone()
        if taker is None:
            raise HandoffError("người nhận không tồn tại")
        store.conn.execute(
            "UPDATE handoff SET status = 'accepted', accepted_by = ?, accepted_at = ? WHERE id = ?",
            (agent_id, moment, handoff_id),
        )
        held = store.conn.execute(
            "SELECT * FROM claim WHERE repo_id = ? AND agent_id = ? AND released_at IS NULL",
            (row["repo_id"], row["from_agent"]),
        ).fetchall()
        for claim in held:
            store.conn.execute("UPDATE claim SET released_at = ? WHERE id = ?", (moment, claim["id"]))
            store.conn.execute(
                "INSERT INTO claim(repo_id, agent_id, task_ref, branch, worktree, path_globs, exclusive, expires_at) "
                "VALUES (?, ?, ?, ?, ?, ?, ?, ?)",
                (claim["repo_id"], agent_id, claim["task_ref"], claim["branch"], claim["worktree"],
                 claim["path_globs"], claim["exclusive"], claim["expires_at"]),
            )  # fmt: skip
        store.append_event(taker["name"], "handoff.accepted", str(handoff_id), moment, f"claims={len(held)}")
        fresh = store.conn.execute("SELECT * FROM handoff WHERE id = ?", (handoff_id,)).fetchone()
    return _load(store, fresh)
