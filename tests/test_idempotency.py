"""BASE-DATA-008: thao tác ghi bị gửi lại là idempotent (tin nhắn, bàn giao, giữ việc), kể cả khi gửi đồng thời."""

from __future__ import annotations

import subprocess
import tempfile
import threading
import unittest
from datetime import UTC, datetime, timedelta
from functools import cached_property
from pathlib import Path
from typing import Any
from unittest.mock import patch

from xmcp import claims, handoff, idempotency, messages
from xmcp.auth import issue_agent
from xmcp.repo_reader import GitState, ProgressInfo, RepoSnapshot
from xmcp.repos import add_repo
from xmcp.store import Store

T0 = datetime(2026, 12, 21, 9, 0, 0, tzinfo=UTC)
KEY = "retry-0001-abcdef"
_ID = ["-c", "user.name=t", "-c", "user.email=t@example.invalid", "-c", "commit.gpgsign=false"]
FIELDS: dict[str, Any] = {"goal": "xong", "state_summary": "đã làm", "done": ["một"]}


def _git(root: Path, *args: str) -> None:
    subprocess.run(["git", *_ID, "-C", str(root), *args], capture_output=True, check=True, text=True)  # noqa: S603, S607 - tham số cố định, không qua shell; git có trong PATH của môi trường phát triển


def _text(result: Any) -> str:
    return "\n".join(getattr(block, "text", "") for block in result.content)


def _count(store: Store, table: str) -> int:
    return int(store.conn.execute(f"SELECT COUNT(*) FROM {table}").fetchone()[0])  # noqa: S608 - tên bảng là hằng trong test


class RetentionTest(unittest.TestCase):
    def setUp(self) -> None:
        self.store = Store.open(":memory:")
        self.addCleanup(self.store.close)
        self.sender = issue_agent(self.store, "a", "claude-code")[0].id
        issue_agent(self.store, "b", "codex")

    def send(self, when: datetime, body: str = "tin") -> int:
        return messages.send(self.store, self.sender, to=["b"], body=body, idempotency_key=KEY, now=when)

    def test_expiry_without_intervening_write(self) -> None:
        first = self.send(T0)
        expiry = T0 + timedelta(days=idempotency.RETENTION_DAYS)
        before = expiry - timedelta(seconds=1)
        self.assertEqual(first, self.send(before))
        with self.assertRaises(idempotency.IdempotencyError):
            self.send(before, "khác")
        second = self.send(expiry)
        self.assertNotEqual(first, second)
        self.assertEqual(second, self.send(expiry))
        self.assertEqual(_count(self.store, "message"), 2)
        self.assertEqual(_count(self.store, "idempotency"), 1)

    def test_expired_key_allows_new_content(self) -> None:
        first = self.send(T0)
        later = T0 + timedelta(days=idempotency.RETENTION_DAYS + 1)
        self.assertNotEqual(first, self.send(later, "mới"))

    def claim(self, when: datetime, key: str | None) -> int:
        return claims.acquire(
            self.store, self.sender, "own/x", path_globs=["src/**"], idempotency_key=key, now=when
        ).id

    def handoff_id(self, when: datetime, key: str | None) -> int:
        snap = RepoSnapshot("/x", ProgressInfo(False), GitState(True))
        return handoff.write(
            self.store, self.sender, "own/x", Path("/x"), FIELDS, current=snap, idempotency_key=key, now=when
        )

    def test_claim_expiry(self) -> None:
        add_repo(self.store, "own/x", "/x")
        first = self.claim(T0, KEY)
        self.assertEqual(first, self.claim(T0, KEY))
        later = T0 + timedelta(days=idempotency.RETENTION_DAYS + 1)
        self.assertNotEqual(first, self.claim(later, KEY))

    def test_handoff_expiry(self) -> None:
        add_repo(self.store, "own/x", "/x")
        first = self.handoff_id(T0, KEY)
        self.assertEqual(first, self.handoff_id(T0, KEY))
        later = T0 + timedelta(days=idempotency.RETENTION_DAYS + 1)
        self.assertNotEqual(first, self.handoff_id(later, KEY))

    def test_unkeyed_writes_skip_fingerprint(self) -> None:
        add_repo(self.store, "own/x", "/x")
        with patch.object(idempotency, "fingerprint", wraps=idempotency.fingerprint) as digest:
            self.claim(T0, None)
            self.handoff_id(T0, None)
            messages.send(self.store, self.sender, to=["b"], body="tin", now=T0)
            digest.assert_not_called()


class IdempotencyTest(unittest.TestCase):
    def setUp(self) -> None:
        self.store = Store.open(":memory:")
        self.addCleanup(self.store.close)
        self.a = issue_agent(self.store, "a", "claude-code")[0].id
        self.b = issue_agent(self.store, "b", "codex")[0].id
        add_repo(self.store, "own/x", "/x")

    @cached_property
    def root(self) -> Path:
        # Chỉ các bài bàn giao mới cần tạo repo Git thật.
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        root = Path(folder.name)
        _git(root, "init", "-q", "-b", "main")
        (root / "a.txt").write_text("x", encoding="utf-8")
        _git(root, "add", "a.txt")
        _git(root, "commit", "-q", "-m", "a")
        return root

    def test_send_twice_creates_one_message_with_same_result(self) -> None:
        first = messages.send(self.store, self.a, to=["b"], body="xin chào", idempotency_key=KEY, now=T0)
        again = messages.send(self.store, self.a, to=["b"], body="xin chào", idempotency_key=KEY, now=T0)
        self.assertEqual(first, again)
        self.assertEqual(_count(self.store, "message"), 1)
        self.assertEqual(_count(self.store, "delivery"), 1)
        self.assertEqual(len(messages.inbox(self.store, self.b, now=T0)), 1)

    def test_without_key_each_send_is_a_new_message(self) -> None:
        messages.send(self.store, self.a, to=["b"], body="một", now=T0)
        messages.send(self.store, self.a, to=["b"], body="một", now=T0)
        self.assertEqual(_count(self.store, "message"), 2)

    def test_replays_do_not_count_against_the_rate_limit(self) -> None:
        messages.send(self.store, self.a, to=["b"], body="đầu", idempotency_key=KEY, now=T0)
        for _ in range(messages.RATE_LIMIT + 5):
            messages.send(self.store, self.a, to=["b"], body="đầu", idempotency_key=KEY, now=T0)
        self.assertEqual(_count(self.store, "message"), 1)

    def test_same_key_with_other_content_is_an_error_not_a_silent_replay(self) -> None:
        messages.send(self.store, self.a, to=["b"], body="một", idempotency_key=KEY, now=T0)
        with self.assertRaises(idempotency.IdempotencyError):
            messages.send(self.store, self.a, to=["b"], body="hai", idempotency_key=KEY, now=T0)
        self.assertEqual(_count(self.store, "message"), 1)

    def test_keys_belong_to_one_agent(self) -> None:
        one = messages.send(self.store, self.a, to=["b"], body="từ a", idempotency_key=KEY, now=T0)
        other = messages.send(self.store, self.b, to=["a"], body="từ b", idempotency_key=KEY, now=T0)
        self.assertNotEqual(one, other)  # cùng khoá, khác AI: hai yêu cầu độc lập, không lộ kết quả của nhau
        self.assertEqual(_count(self.store, "message"), 2)

    def test_malformed_keys_are_rejected_not_ignored(self) -> None:
        for bad in ("", "ngắn", "có khoảng trắng 12345", "x" * 129, "tiếng-việt-có-dấu-ạ", "a\nb-12345678"):
            with self.assertRaises(idempotency.IdempotencyError, msg=repr(bad)):
                messages.send(self.store, self.a, to=["b"], body="x", idempotency_key=bad, now=T0)
        self.assertEqual(_count(self.store, "message"), 0)

    def test_failed_send_does_not_burn_the_key(self) -> None:
        with self.assertRaises(messages.MessageError):
            messages.send(self.store, self.a, to=["không-có"], body="x", idempotency_key=KEY, now=T0)
        self.assertEqual(_count(self.store, "idempotency"), 0)
        messages.send(self.store, self.a, to=["b"], body="x", idempotency_key=KEY, now=T0)  # gửi lại được

    def test_handoff_write_twice_creates_one_handoff(self) -> None:
        first = handoff.write(self.store, self.a, "own/x", self.root, FIELDS, idempotency_key=KEY, now=T0)
        again = handoff.write(self.store, self.a, "own/x", self.root, FIELDS, idempotency_key=KEY, now=T0)
        self.assertEqual(first, again)
        self.assertEqual(_count(self.store, "handoff"), 1)
        with self.assertRaises(idempotency.IdempotencyError):
            handoff.write(
                self.store,
                self.a,
                "own/x",
                self.root,
                {**FIELDS, "goal": "khác"},
                idempotency_key=KEY,
                now=T0,
            )

    def test_handoff_replay_does_not_supersede_again(self) -> None:
        old = handoff.write(self.store, self.a, "own/x", self.root, FIELDS, now=T0)
        new = handoff.write(
            self.store, self.a, "own/x", self.root, {**FIELDS, "goal": "mới"}, idempotency_key=KEY, now=T0
        )
        handoff.write(
            self.store, self.a, "own/x", self.root, {**FIELDS, "goal": "mới"}, idempotency_key=KEY, now=T0
        )
        status = {r["id"]: r["status"] for r in self.store.conn.execute("SELECT id, status FROM handoff")}
        self.assertEqual(status, {old: "superseded", new: "open"})

    def test_claim_acquire_twice_holds_one_claim(self) -> None:
        first = claims.acquire(
            self.store, self.a, "own/x", path_globs=["src/**"], idempotency_key=KEY, now=T0
        )
        again = claims.acquire(
            self.store, self.a, "own/x", path_globs=["src/**"], idempotency_key=KEY, now=T0
        )
        self.assertEqual(first.id, again.id)
        self.assertEqual(_count(self.store, "claim"), 1)

    def test_claim_replay_never_revives_a_dead_claim(self) -> None:
        """Gửi lại khoá cũ chỉ trả "đã giữ" khi claim đó còn sống: đã nhả, hết hạn hay đã chuyển đi thì phải báo."""

        def again(now: datetime) -> claims.Claim:
            return claims.acquire(
                self.store,
                self.a,
                "own/x",
                path_globs=["src/**"],
                ttl_minutes=30,
                idempotency_key=KEY,
                now=now,
            )

        first = again(T0)
        with self.assertRaisesRegex(claims.ClaimError, f"#{first.id}.*hết hạn"):
            again(T0 + timedelta(minutes=30))
        claims.release(self.store, self.a, first.id, now=T0)
        claims.acquire(self.store, self.b, "own/x", path_globs=["src/**"], now=T0)
        with self.assertRaisesRegex(claims.ClaimError, "khoá mới"):
            again(T0)
        self.assertEqual([c.agent for c in claims.list_active(self.store, now=T0)], ["b"])

    def test_claim_replay_after_handoff_does_not_take_it_back(self) -> None:
        now = datetime.now(UTC)
        args: dict[str, Any] = {"path_globs": ["src/**"], "idempotency_key": KEY, "now": now}
        claims.acquire(self.store, self.a, "own/x", **args)
        handoff.accept(self.store, self.b, handoff.write(self.store, self.a, "own/x", self.root, FIELDS))
        with self.assertRaises(claims.ClaimError):
            claims.acquire(self.store, self.a, "own/x", **args)
        self.assertEqual([c.agent for c in claims.list_active(self.store, now=now)], ["b"])

    def test_keys_expire_after_retention(self) -> None:
        messages.send(self.store, self.a, to=["b"], body="cũ", idempotency_key=KEY, now=T0)
        later = T0 + timedelta(days=idempotency.RETENTION_DAYS + 1)
        messages.send(
            self.store, self.a, to=["b"], body="mới", idempotency_key="retry-0002-abcdef", now=later
        )
        self.assertEqual(_count(self.store, "idempotency"), 1)  # khoá cũ đã bị dọn khi ghi khoá mới


class ToolLevelTest(unittest.IsolatedAsyncioTestCase):
    """Qua giao diện MCP thật: AI thử lại cùng lời gọi nhận cùng phản hồi, lỗi khoá trả lỗi có kiểm soát."""

    async def test_msg_send_retry_returns_same_response(self) -> None:
        from mcp import Client

        from xmcp.auth import Agent
        from xmcp.server import build_server

        store = Store.open(":memory:")
        self.addCleanup(store.close)
        sender = issue_agent(store, "a", "claude-code")[0]
        issue_agent(store, "b", "codex")
        server = build_server(store, fixed_agent=Agent(sender.id, "a", "claude-code", False))
        async with Client(server) as client:
            args = {"body": "thử lại", "to": ["b"], "idempotency_key": KEY}
            first = await client.call_tool("msg_send", args)
            again = await client.call_tool("msg_send", args)
            self.assertEqual(_text(first), _text(again))
            self.assertEqual(_count(store, "message"), 1)
            clash = await client.call_tool("msg_send", {**args, "body": "khác"})
            self.assertTrue(clash.is_error)
            self.assertIn("đã dùng cho một yêu cầu khác", _text(clash))
            bad = await client.call_tool("msg_send", {**args, "idempotency_key": "x"})
            self.assertTrue(bad.is_error)
            self.assertEqual(_count(store, "message"), 1)


class ConcurrentIdempotencyTest(unittest.TestCase):
    """Nhiều kết nối cùng gửi một yêu cầu: `BEGIN IMMEDIATE` tuần tự hoá, chỉ một bản ghi."""

    def test_parallel_identical_requests_create_one_message(self) -> None:
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "hub.db"
            seed = Store.open(path)
            sender = issue_agent(seed, "a", "claude-code")[0].id
            issue_agent(seed, "b", "codex")
            seed.close()
            results: list[int] = []
            errors: list[BaseException] = []
            gate = threading.Barrier(6)

            def worker() -> None:
                store = Store.open(path)
                try:
                    gate.wait()
                    results.append(
                        messages.send(store, sender, to=["b"], body="song song", idempotency_key=KEY, now=T0)
                    )
                except BaseException as exc:  # noqa: BLE001 - gom lỗi của luồng để assert ở luồng chính
                    errors.append(exc)
                finally:
                    store.close()

            threads = [threading.Thread(target=worker) for _ in range(6)]
            for t in threads:
                t.start()
            for t in threads:
                t.join(30)
            self.assertEqual(errors, [])
            self.assertEqual(len(set(results)), 1, results)  # cùng một id cho cả sáu lời gọi
            check = Store.open(path)
            try:
                self.assertEqual(_count(check, "message"), 1)
            finally:
                check.close()


if __name__ == "__main__":
    unittest.main()
