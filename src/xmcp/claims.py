"""Giữ việc và vùng file giữa các AI (T-040): acquire, renew, release, có hạn, phát hiện chồng lấn.

Claim là lời hứa phối hợp, không phải khoá cứng: hub không chặn ai sửa file, chỉ báo ai đang giữ gì (T-041 cảnh báo
khi commit). Vùng file là danh sách glob tương đối trong repo; hai vùng coi là chồng lấn khi phần cố định đứng trước
ký tự đại diện đầu tiên của vùng này là tiền tố của vùng kia (bảo thủ: nghi ngờ thì báo chồng lấn).
"""

from __future__ import annotations

import json
import re
import sqlite3
from dataclasses import dataclass
from datetime import UTC, datetime, timedelta

from . import idempotency, inputs
from .store import Store

DEFAULT_TTL_MINUTES = 120
MAX_TTL_MINUTES = 24 * 60
MAX_GLOBS = 20
MAX_GLOB_CHARS = 200
MAX_BRANCH_CHARS = 200
_WILDCARDS = "*?[{"
# Chỗ `git check-ref-format` cấm trong tên nhánh. Chỉ là ghi chú để hiện, nên theo đúng Git chứ không chặt như branch_work.
_NOT_BRANCH = re.compile(r"[ ~^:?*\[\\]|\.\.|@\{|//|^[-/]|^refs/|(?:^|/)\.|\.lock(?:/|\Z)|[/.]\Z")


class ClaimError(ValueError):
    """Đầu vào sai, không có quyền, hoặc chồng lấn với claim của AI khác."""


@dataclass(frozen=True)
class Claim:
    id: int
    repo: str
    agent: str
    task_ref: str | None
    branch: str | None
    worktree: str | None
    path_globs: list[str]
    exclusive: bool
    expires_at: str


def _stamp(moment: datetime) -> str:
    return moment.astimezone(UTC).strftime("%Y-%m-%dT%H:%M:%SZ")


def normalize_globs(globs: list[str] | None) -> list[str]:
    """Chuẩn hoá về dạng posix tương đối; rỗng nghĩa là cả repo (`**`)."""
    if not globs:
        return ["**"]
    if len(globs) > MAX_GLOBS:
        raise ClaimError(f"tối đa {MAX_GLOBS} vùng file")
    out: list[str] = []
    for raw in globs:
        if not isinstance(raw, str) or not inputs.is_line(raw, MAX_GLOB_CHARS):
            raise ClaimError("vùng file phải là chuỗi một dòng, không rỗng, ≤ 200 ký tự")
        glob = raw.strip().replace("\\", "/")
        if glob.startswith("/") or (len(glob) > 1 and glob[1] == ":") or ".." in glob.split("/"):
            raise ClaimError(f"vùng file phải tương đối và không chứa '..': {raw!r}")
        while glob.startswith("./"):
            glob = glob[2:]
        if glob in ("", "."):
            glob = "**"
        out.append(glob.rstrip("/") + "/**" if glob.endswith("/") else glob)
    return list(dict.fromkeys(out))


def _cover(glob: str) -> tuple[str, bool]:
    """(phần cố định đứng trước ký tự đại diện đầu tiên, `exact` = không có ký tự đại diện)."""
    for i, ch in enumerate(glob):
        if ch in _WILDCARDS:
            return glob[:i], False
    return glob, True  # `src/auth` là một file hoặc cả thư mục


def _pair_overlaps(x: str, y: str) -> bool:
    px, ex = _cover(x)
    py, ey = _cover(y)
    if ex and ey:
        return px == py or px.startswith(py + "/") or py.startswith(px + "/")
    if ex or ey:
        exact, prefix = (px, py) if ex else (py, px)
        return exact.startswith(prefix) or prefix.startswith(exact + "/") or exact == prefix.rstrip("/")
    return px.startswith(py) or py.startswith(px)  # cả hai có ký tự đại diện: bảo thủ theo tiền tố


def globs_overlap(a: list[str], b: list[str]) -> bool:
    return any(_pair_overlaps(x, y) for x in a for y in b)


def _row(store: Store, row: sqlite3.Row) -> Claim:
    repo = store.conn.execute("SELECT slug FROM repo WHERE id = ?", (row["repo_id"],)).fetchone()["slug"]
    agent = store.conn.execute("SELECT name FROM agent WHERE id = ?", (row["agent_id"],)).fetchone()["name"]
    return Claim(
        row["id"], repo, agent, row["task_ref"], row["branch"], row["worktree"],
        json.loads(row["path_globs"]), bool(row["exclusive"]), row["expires_at"],
    )  # fmt: skip


def _ttl(minutes: int) -> timedelta:
    if not 1 <= minutes <= MAX_TTL_MINUTES:
        raise ClaimError(f"ttl_minutes trong [1, {MAX_TTL_MINUTES}]")
    return timedelta(minutes=minutes)


def acquire(
    store: Store,
    agent_id: int,
    repo_slug: str,
    *,
    path_globs: list[str] | None = None,
    task_ref: str | None = None,
    branch: str | None = None,
    worktree: str | None = None,
    exclusive: bool = True,
    ttl_minutes: int = DEFAULT_TTL_MINUTES,
    idempotency_key: str | None = None,
    now: datetime | None = None,
) -> Claim:
    """Giữ vùng file. Chồng lấn với claim còn hạn của AI khác (khi một bên độc quyền) → ClaimError nêu người giữ.

    Có `idempotency_key`: gửi lại cùng khoá và cùng nội dung trả đúng claim cũ, không giữ thêm claim thứ hai
    (BASE-DATA-008). Claim cũ đã nhả hoặc hết hạn thì báo lỗi: gói tin gửi lại muộn không được dựng nó dậy."""
    moment = now or datetime.now(UTC)
    globs = normalize_globs(path_globs)
    ttl = _ttl(ttl_minutes)
    # `prime` của AI khác in các trường này, nên phải là một dòng đúng dạng.
    if task_ref is not None and not inputs.is_task_ref(task_ref):
        raise ClaimError("task_ref phải dạng T-NNN")
    if branch is not None and (not inputs.is_line(branch, MAX_BRANCH_CHARS) or _NOT_BRANCH.search(branch)):
        raise ClaimError(
            f"branch phải là tên nhánh Git hợp lệ, tối đa {MAX_BRANCH_CHARS} ký tự: không dấu cách, không có "
            "~ ^ : ? * [ \\ .. @{ hay //, không bắt đầu bằng - hoặc refs/, không kết thúc bằng / . hoặc .lock"
        )
    if worktree is not None and not inputs.is_line(worktree, inputs.MAX_PATH):
        raise ClaimError("worktree phải là đường dẫn một dòng, không rỗng")
    key = idempotency.check_key(idempotency_key)
    if key is not None:
        fp = idempotency.fingerprint(
            {"repo": repo_slug, "globs": globs, "task_ref": task_ref, "branch": branch, "worktree": worktree,
             "exclusive": exclusive, "ttl_minutes": ttl_minutes}
        )  # fmt: skip
    with store.transaction():
        repo = store.conn.execute("SELECT id FROM repo WHERE slug = ?", (repo_slug,)).fetchone()
        if repo is None:
            raise ClaimError(f"repo {repo_slug!r} chưa có trong sổ")
        me = store.conn.execute("SELECT name FROM agent WHERE id = ?", (agent_id,)).fetchone()
        if me is None:
            raise ClaimError("AI không tồn tại")
        if key is not None:
            earlier = idempotency.lookup(store, agent_id, "claim_acquire", key, fp, moment)
            if earlier is not None:
                old = store.conn.execute("SELECT * FROM claim WHERE id = ?", (int(earlier),)).fetchone()
                if old["released_at"] is not None or old["expires_at"] <= _stamp(moment):
                    raise ClaimError(
                        f"claim #{earlier} của khoá này đã nhả, chuyển cho AI khác hoặc hết hạn; "
                        "muốn giữ lại thì gọi acquire với khoá mới"
                    )
                return _row(store, old)
        others = store.conn.execute(
            "SELECT c.*, a.name AS holder FROM claim c JOIN agent a ON a.id = c.agent_id "
            "WHERE c.repo_id = ? AND c.agent_id != ? AND c.released_at IS NULL AND c.expires_at > ?",
            (repo["id"], agent_id, _stamp(moment)),
        ).fetchall()
        for other in others:
            if (exclusive or other["exclusive"]) and globs_overlap(globs, json.loads(other["path_globs"])):
                raise ClaimError(
                    f"{other['holder']} đang giữ {json.loads(other['path_globs'])}"
                    f"{' cho ' + other['task_ref'] if other['task_ref'] else ''} đến {other['expires_at']}"
                )
        cur = store.conn.execute(
            "INSERT INTO claim(repo_id, agent_id, task_ref, branch, worktree, path_globs, exclusive, expires_at) "
            "VALUES (?, ?, ?, ?, ?, ?, ?, ?)",
            (
                repo["id"],
                agent_id,
                task_ref,
                branch,
                worktree,
                json.dumps(globs),
                int(exclusive),
                _stamp(moment + ttl),
            ),
        )
        claim_id = int(cur.lastrowid or 0)
        store.append_event(me["name"], "claim.acquired", str(claim_id), _stamp(moment), repo_slug)
        if key is not None:
            idempotency.remember(store, agent_id, "claim_acquire", key, fp, str(claim_id), moment)
        return _row(store, store.conn.execute("SELECT * FROM claim WHERE id = ?", (claim_id,)).fetchone())


def _own(store: Store, agent_id: int, claim_id: int) -> sqlite3.Row:
    row: sqlite3.Row | None = store.conn.execute("SELECT * FROM claim WHERE id = ?", (claim_id,)).fetchone()
    if row is None or row["agent_id"] != agent_id:
        raise ClaimError("không có claim này của bạn")
    return row


def renew(
    store: Store,
    agent_id: int,
    claim_id: int,
    *,
    ttl_minutes: int = DEFAULT_TTL_MINUTES,
    now: datetime | None = None,
) -> Claim:
    """Gia hạn tính từ bây giờ. Claim đã nhả hoặc đã hết hạn thì không gia hạn được: giữ lại bằng `acquire`."""
    moment = now or datetime.now(UTC)
    ttl = _ttl(ttl_minutes)
    with store.transaction():
        row = _own(store, agent_id, claim_id)
        if row["released_at"] is not None:
            raise ClaimError("claim đã được nhả")
        if row["expires_at"] <= _stamp(moment):
            raise ClaimError("claim đã hết hạn; hãy giữ lại bằng acquire")
        store.conn.execute("UPDATE claim SET expires_at = ? WHERE id = ?", (_stamp(moment + ttl), claim_id))
        name = store.conn.execute("SELECT name FROM agent WHERE id = ?", (agent_id,)).fetchone()["name"]
        store.append_event(name, "claim.renewed", str(claim_id), _stamp(moment))
        return _row(store, store.conn.execute("SELECT * FROM claim WHERE id = ?", (claim_id,)).fetchone())


def release(store: Store, agent_id: int, claim_id: int, *, now: datetime | None = None) -> bool:
    """Nhả claim. Nhả lại là no-op (trả False)."""
    moment = now or datetime.now(UTC)
    with store.transaction():
        row = _own(store, agent_id, claim_id)
        if row["released_at"] is not None:
            return False
        store.conn.execute("UPDATE claim SET released_at = ? WHERE id = ?", (_stamp(moment), claim_id))
        name = store.conn.execute("SELECT name FROM agent WHERE id = ?", (agent_id,)).fetchone()["name"]
        store.append_event(name, "claim.released", str(claim_id), _stamp(moment))
    return True


def list_active(store: Store, repo_slug: str | None = None, *, now: datetime | None = None) -> list[Claim]:
    """Claim còn hạn và chưa nhả, của một repo hoặc mọi repo."""
    sql = (
        "SELECT c.* FROM claim c JOIN repo r ON r.id = c.repo_id "
        "WHERE c.released_at IS NULL AND c.expires_at > ?"
    )
    params: list[object] = [_stamp(now or datetime.now(UTC))]
    if repo_slug is not None:
        sql += " AND r.slug = ?"
        params.append(repo_slug)
    return [_row(store, r) for r in store.conn.execute(sql + " ORDER BY c.id", params)]
