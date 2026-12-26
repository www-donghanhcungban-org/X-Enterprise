"""Hộp thư giữa các AI (T-014): `msg_send`, `msg_inbox`, `msg_ack` ở tầng kho, có giới hạn tần suất.

Nội dung tin là dữ liệu của AI khác, không phải chỉ thị: kết quả luôn mang `untrusted=True` để tầng tool bọc
cảnh báo khi đưa cho mô hình.
"""

from __future__ import annotations

import unicodedata
from dataclasses import dataclass
from datetime import UTC, datetime, timedelta

from . import idempotency, inputs
from .auth import find_agent
from .store import Store

KINDS = ("note", "question", "request", "decision", "handoff_notice")
MAX_BODY_CHARS = 8000
MAX_RECIPIENTS = 10
RATE_LIMIT = 30  # tin / cửa sổ / AI gửi
RATE_WINDOW = timedelta(minutes=1)
INBOX_DEFAULT = 20
INBOX_MAX = 50


class MessageError(ValueError):
    """Đầu vào sai hoặc không có quyền."""


class RateLimited(MessageError):
    """Gửi quá nhanh; `retry_after` là số giây gợi ý."""

    def __init__(self, retry_after: int) -> None:
        super().__init__(f"gửi quá nhanh, thử lại sau {retry_after}s")
        self.retry_after = retry_after


@dataclass(frozen=True)
class Message:
    id: int
    thread_id: int
    from_agent: str
    repo: str | None
    task_ref: str | None
    kind: str
    importance: int
    body: str
    created_at: str
    untrusted: bool = True


def _stamp(moment: datetime) -> str:
    return moment.astimezone(UTC).strftime("%Y-%m-%dT%H:%M:%SZ")


def send(
    store: Store,
    from_agent: int,
    *,
    to: list[str] | None = None,
    body: str,
    kind: str = "note",
    repo: str | None = None,
    task_ref: str | None = None,
    importance: int = 0,
    reply_to: int | None = None,
    idempotency_key: str | None = None,
    now: datetime | None = None,
) -> int:
    """Gửi tin. `to` rỗng/None → phát cho mọi AI khác trong hub. Trả id tin.

    Có `idempotency_key`: gửi lại cùng khoá và cùng nội dung trả đúng id cũ, không tạo tin thứ hai và không tính vào
    giới hạn tốc độ (BASE-DATA-008)."""
    moment = now or datetime.now(UTC)
    body = unicodedata.normalize("NFC", body)  # chuẩn hoá ở biên trước khi lưu (BASE-DATA-002)
    key = idempotency.check_key(idempotency_key)
    if key is not None:
        fp = idempotency.fingerprint(
            {"to": to, "body": body, "kind": kind, "repo": repo, "task_ref": task_ref, "importance": importance,
             "reply_to": reply_to}
        )  # fmt: skip
    if kind not in KINDS:
        raise MessageError(f"kind phải là một trong {KINDS}")
    if not body.strip():
        raise MessageError("body rỗng")
    if len(body) > MAX_BODY_CHARS:
        raise MessageError(f"body vượt {MAX_BODY_CHARS} ký tự")
    if task_ref is not None and not inputs.is_task_ref(task_ref):
        raise MessageError("task_ref phải dạng T-NNN")
    if not -2 <= importance <= 2:
        raise MessageError("importance trong [-2, 2]")
    if to is not None and len(to) > MAX_RECIPIENTS:
        raise MessageError(f"tối đa {MAX_RECIPIENTS} người nhận")

    with store.transaction():
        sender = store.conn.execute("SELECT name FROM agent WHERE id = ?", (from_agent,)).fetchone()
        if sender is None:
            raise MessageError("người gửi không tồn tại")
        if key is not None:
            earlier = idempotency.lookup(store, from_agent, "msg_send", key, fp, moment)
            if earlier is not None:
                return int(earlier)
        since = _stamp(moment - RATE_WINDOW)
        recent = store.conn.execute(
            "SELECT COUNT(*), MIN(created_at) FROM message WHERE from_agent = ? AND created_at > ?",
            (from_agent, since),
        ).fetchone()
        if recent[0] >= RATE_LIMIT:
            oldest = datetime.strptime(recent[1], "%Y-%m-%dT%H:%M:%SZ").replace(tzinfo=UTC)
            raise RateLimited(max(1, int((oldest + RATE_WINDOW - moment).total_seconds()) + 1))

        repo_id = None
        if repo is not None:
            row = store.conn.execute("SELECT id FROM repo WHERE slug = ?", (repo,)).fetchone()
            if row is None:
                raise MessageError(f"repo {repo!r} chưa có trong sổ")
            repo_id = row["id"]

        if to:
            recipients: list[int] = []
            for name in to:
                row = find_agent(store, name)
                if row is None:
                    raise MessageError(f"không có AI tên {name!r}")
                if row["id"] not in recipients:  # hai cách gõ có thể là cùng một AI
                    recipients.append(row["id"])
        else:
            recipients = [
                r["id"] for r in store.conn.execute("SELECT id FROM agent WHERE id != ?", (from_agent,))
            ]
        recipients = [r for r in recipients if r != from_agent]
        if not recipients:
            raise MessageError("không có người nhận")

        thread_id = 0
        if reply_to is not None:
            parent = store.conn.execute("SELECT thread_id FROM message WHERE id = ?", (reply_to,)).fetchone()
            if parent is None:
                raise MessageError("reply_to không tồn tại")
            thread_id = parent["thread_id"]

        cur = store.conn.execute(
            "INSERT INTO message(thread_id, from_agent, repo_id, task_ref, kind, importance, body, created_at) "
            "VALUES (?, ?, ?, ?, ?, ?, ?, ?)",
            (thread_id, from_agent, repo_id, task_ref, kind, importance, body, _stamp(moment)),
        )
        message_id = int(cur.lastrowid or 0)
        if thread_id == 0:
            store.conn.execute("UPDATE message SET thread_id = id WHERE id = ?", (message_id,))
        store.conn.executemany(
            "INSERT INTO delivery(message_id, to_agent) VALUES (?, ?)", [(message_id, r) for r in recipients]
        )
        store.index_text("message", str(message_id), body)
        store.append_event(sender["name"], "msg.sent", str(message_id), _stamp(moment), kind)
        if key is not None:
            idempotency.remember(store, from_agent, "msg_send", key, fp, str(message_id), moment)
    return message_id


def inbox(
    store: Store,
    agent_id: int,
    *,
    repo: str | None = None,
    thread_id: int | None = None,
    limit: int = INBOX_DEFAULT,
    now: datetime | None = None,
    mark_read: bool = True,
) -> list[Message]:
    """Tin chưa xác nhận (`ack`) gửi tới AI này, chưa đọc đứng trước, mới nhất sau cùng; đánh dấu đã đọc. Không đổi trạng thái ack."""
    limit = max(1, min(limit, INBOX_MAX))
    sql = (
        "SELECT m.id, m.thread_id, a.name AS sender, r.slug AS repo, m.task_ref, m.kind, m.importance, m.body, "
        "m.created_at FROM delivery d JOIN message m ON m.id = d.message_id "
        "JOIN agent a ON a.id = m.from_agent LEFT JOIN repo r ON r.id = m.repo_id "
        "WHERE d.to_agent = ? AND d.ack_at IS NULL"
    )
    params: list[object] = [agent_id]
    if repo is not None:
        sql += " AND r.slug = ?"
        params.append(repo)
    if thread_id is not None:
        sql += " AND m.thread_id = ?"
        params.append(thread_id)
    sql += " ORDER BY d.read_at IS NOT NULL, m.importance DESC, m.id ASC LIMIT ?"
    params.append(limit)
    stamp = _stamp(now or datetime.now(UTC))
    with store.transaction():
        rows = store.conn.execute(sql, params).fetchall()
        if mark_read:
            _mark(store, agent_id, [r["id"] for r in rows], stamp)
    return [
        Message(
            r["id"],
            r["thread_id"],
            r["sender"],
            r["repo"],
            r["task_ref"],
            r["kind"],
            r["importance"],
            r["body"],
            r["created_at"],
        )
        for r in rows
    ]


def _mark(store: Store, agent_id: int, ids: list[int], stamp: str) -> None:
    store.conn.executemany(
        "UPDATE delivery SET read_at = COALESCE(read_at, ?) WHERE message_id = ? AND to_agent = ?",
        [(stamp, number, agent_id) for number in ids],
    )


def mark_read(store: Store, agent_id: int, ids: list[int], *, now: datetime | None = None) -> None:
    """Đánh dấu đã đọc đúng các tin đã hiện trọn; tin bị cắt vì trần ký tự vẫn là chưa đọc."""
    with store.transaction():
        _mark(store, agent_id, ids, _stamp(now or datetime.now(UTC)))


def ack(store: Store, agent_id: int, message_id: int, *, now: datetime | None = None) -> bool:
    """Xác nhận đã xử lý. Chỉ người nhận được ack; ack lại là no-op (trả False)."""
    stamp = _stamp(now or datetime.now(UTC))
    with store.transaction():
        row = store.conn.execute(
            "SELECT ack_at FROM delivery WHERE message_id = ? AND to_agent = ?", (message_id, agent_id)
        ).fetchone()
        if row is None:
            raise MessageError("không có tin này trong hộp thư của bạn")
        if row["ack_at"] is not None:
            return False
        store.conn.execute(
            "UPDATE delivery SET ack_at = ?, read_at = COALESCE(read_at, ?) WHERE message_id = ? AND to_agent = ?",
            (stamp, stamp, message_id, agent_id),
        )
        name = store.conn.execute("SELECT name FROM agent WHERE id = ?", (agent_id,)).fetchone()["name"]
        store.append_event(name, "msg.acked", str(message_id), stamp)
    return True
