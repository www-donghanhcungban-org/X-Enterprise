"""Kiểm hộp thư (T-014)."""

from __future__ import annotations

import unicodedata
import unittest
from datetime import UTC, datetime, timedelta

from xmcp.auth import issue_agent
from xmcp.messages import (
    MAX_BODY_CHARS,
    MAX_RECIPIENTS,
    RATE_LIMIT,
    MessageError,
    RateLimited,
    ack,
    inbox,
    send,
)
from xmcp.repos import add_repo
from xmcp.store import Store

T0 = datetime(2026, 12, 18, 10, 0, 0, tzinfo=UTC)


class MessagesTest(unittest.TestCase):
    def setUp(self) -> None:
        self.store = Store.open(":memory:")
        self.addCleanup(self.store.close)
        self.a = issue_agent(self.store, "a", "claude-code")[0].id
        self.b = issue_agent(self.store, "b", "codex")[0].id
        self.c = issue_agent(self.store, "c", "antigravity")[0].id

    def test_send_direct_and_inbox(self) -> None:
        mid = send(self.store, self.a, to=["b"], body="xin chào", kind="question", task_ref="T-012", now=T0)
        got = inbox(self.store, self.b, now=T0)
        self.assertEqual(
            [(m.id, m.from_agent, m.kind, m.task_ref, m.body) for m in got],
            [(mid, "a", "question", "T-012", "xin chào")],
        )
        self.assertTrue(got[0].untrusted)
        self.assertEqual(got[0].thread_id, mid)
        self.assertEqual(inbox(self.store, self.c), [])  # c không phải người nhận
        self.assertEqual(inbox(self.store, self.a), [])  # người gửi không tự nhận

    def test_broadcast_reaches_everyone_else(self) -> None:
        send(self.store, self.a, body="cho tất cả", now=T0)
        self.assertEqual(len(inbox(self.store, self.b)), 1)
        self.assertEqual(len(inbox(self.store, self.c)), 1)
        self.assertEqual(len(inbox(self.store, self.a)), 0)

    def test_inbox_marks_read_and_ack_hides(self) -> None:
        mid = send(self.store, self.a, to=["b"], body="x", now=T0)
        inbox(self.store, self.b, now=T0 + timedelta(seconds=5))
        read = self.store.conn.execute("SELECT read_at, ack_at FROM delivery").fetchone()
        self.assertEqual((read["read_at"], read["ack_at"]), ("2026-12-18T10:00:05Z", None))
        self.assertEqual(len(inbox(self.store, self.b)), 1)  # đọc rồi vẫn còn tới khi ack
        self.assertTrue(ack(self.store, self.b, mid, now=T0 + timedelta(seconds=9)))
        self.assertEqual(inbox(self.store, self.b), [])
        self.assertFalse(ack(self.store, self.b, mid))  # lặp lại: no-op

    def test_ack_requires_recipient(self) -> None:
        mid = send(self.store, self.a, to=["b"], body="x")
        for who in (self.a, self.c):
            with self.assertRaises(MessageError):
                ack(self.store, who, mid)
        with self.assertRaises(MessageError):
            ack(self.store, self.b, 9999)

    def test_reply_keeps_thread_and_filters(self) -> None:
        root = send(self.store, self.a, to=["b"], body="gốc", now=T0)
        reply = send(self.store, self.b, to=["a"], body="đáp", reply_to=root, now=T0)
        other = send(self.store, self.c, to=["a"], body="luồng khác", now=T0)
        self.assertEqual(inbox(self.store, self.a, thread_id=root)[0].id, reply)
        self.assertEqual({m.id for m in inbox(self.store, self.a)}, {reply, other})
        with self.assertRaises(MessageError):
            send(self.store, self.a, to=["b"], body="x", reply_to=9999)

    def test_repo_tag_and_filter(self) -> None:
        add_repo(self.store, "own/x", "/x")
        send(self.store, self.a, to=["b"], body="có repo", repo="own/x")
        send(self.store, self.a, to=["b"], body="không repo")
        self.assertEqual([m.body for m in inbox(self.store, self.b, repo="own/x")], ["có repo"])
        self.assertEqual(len(inbox(self.store, self.b)), 2)
        with self.assertRaises(MessageError):
            send(self.store, self.a, to=["b"], body="x", repo="không/có")

    def test_importance_orders_inbox_and_limit(self) -> None:
        send(self.store, self.a, to=["b"], body="thường")
        send(self.store, self.a, to=["b"], body="gấp", importance=2)
        self.assertEqual([m.body for m in inbox(self.store, self.b)], ["gấp", "thường"])
        self.assertEqual(len(inbox(self.store, self.b, limit=1)), 1)
        self.assertEqual(len(inbox(self.store, self.b, limit=0)), 1)  # trần tối thiểu 1

    def test_validation(self) -> None:
        bad = [
            {"body": "x", "kind": "lạ"},
            {"body": "   "},
            {"body": "x" * (MAX_BODY_CHARS + 1)},
            {"body": "x", "task_ref": "t-1"},
            {"body": "x", "task_ref": "T-1234567"},
            {"body": "x", "importance": 3},
            {"body": "x", "to": ["không-có"]},
            {"body": "x", "to": ["a"]},  # chỉ có chính mình
            {"body": "x", "to": [f"n{i}" for i in range(MAX_RECIPIENTS + 1)]},
        ]
        for kwargs in bad:
            with self.assertRaises(MessageError, msg=str(kwargs)):
                send(self.store, self.a, **kwargs)  # type: ignore[arg-type]  # cố ý truyền sai kiểu để kiểm lỗi
        with self.assertRaises(MessageError):
            send(self.store, 999, to=["b"], body="x")
        self.assertEqual(self.store.conn.execute("SELECT COUNT(*) FROM message").fetchone()[0], 0)

    def test_no_recipients_when_alone(self) -> None:
        solo = Store.open(":memory:")
        self.addCleanup(solo.close)
        only = issue_agent(solo, "solo", "codex")[0].id
        with self.assertRaises(MessageError):
            send(solo, only, body="x")

    def test_duplicate_recipients_deduped(self) -> None:
        send(self.store, self.a, to=["b", "b"], body="x")
        self.assertEqual(self.store.conn.execute("SELECT COUNT(*) FROM delivery").fetchone()[0], 1)

    def test_rate_limit_and_recovery(self) -> None:
        for i in range(RATE_LIMIT):
            send(self.store, self.a, to=["b"], body=f"m{i}", now=T0 + timedelta(seconds=i))
        with self.assertRaises(RateLimited) as ctx:
            send(self.store, self.a, to=["b"], body="thừa", now=T0 + timedelta(seconds=RATE_LIMIT))
        self.assertGreaterEqual(ctx.exception.retry_after, 1)
        self.assertLessEqual(ctx.exception.retry_after, 61)
        send(self.store, self.b, to=["a"], body="người khác không bị ảnh hưởng", now=T0)
        send(self.store, self.a, to=["b"], body="đã hết cửa sổ", now=T0 + timedelta(seconds=90))
        self.assertEqual(
            self.store.conn.execute("SELECT COUNT(*) FROM message").fetchone()[0], RATE_LIMIT + 2
        )

    def test_search_and_events(self) -> None:
        mid = send(self.store, self.a, to=["b"], body="tìm được nhé", now=T0)
        ack(self.store, self.b, mid, now=T0)
        self.assertEqual([h["ref"] for h in self.store.search("tìm được")], [str(mid)])
        kinds = [r["kind"] for r in self.store.conn.execute("SELECT kind FROM event ORDER BY seq")]
        self.assertEqual(kinds, ["msg.sent", "msg.acked"])

    def test_failed_send_leaves_nothing(self) -> None:
        with self.assertRaises(MessageError):
            send(self.store, self.a, to=["b", "không-có"], body="x")
        for table in ("message", "delivery", "event"):
            self.assertEqual(self.store.conn.execute(f"SELECT COUNT(*) FROM {table}").fetchone()[0], 0)  # noqa: S608 - tên bảng cố định trong mã

    def test_recipient_typed_in_decomposed_form_is_found_once(self) -> None:
        reader = issue_agent(self.store, "Trợ lý", "codex")[0].id
        typed = unicodedata.normalize("NFD", "Trợ lý")
        send(self.store, self.a, to=[typed, "Trợ lý"], body="chào", now=T0)
        self.assertEqual([m.body for m in inbox(self.store, reader)], ["chào"])


if __name__ == "__main__":
    unittest.main()
