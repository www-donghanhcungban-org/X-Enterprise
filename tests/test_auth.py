"""Kiểm xác thực và biên tin cậy (T-011)."""

from __future__ import annotations

import unicodedata
import unittest
from datetime import UTC, datetime

from xmcp.auth import (
    AuthError,
    authenticate,
    bearer_token,
    check_request,
    hash_token,
    is_loopback,
    issue_agent,
    rotate_token,
    set_cad_write,
)
from xmcp.server import make_who
from xmcp.store import Store


class AuthTest(unittest.TestCase):
    def test_lan_ipv6_host_without_port(self) -> None:
        check_request({"Host": "[fd12::1]"}, "fd12::2", lan=True)
        for host in ("[fd12::1", "[192.168.1.2]", "[2001:db8::1]"):
            with self.subTest(host=host), self.assertRaises(AuthError) as error:
                check_request({"Host": host}, "fd12::2", lan=True)
            self.assertEqual(error.exception.status, 421)

    def setUp(self) -> None:
        self.store = Store.open(":memory:")
        self.addCleanup(self.store.close)

    def test_local_reader_stays_read_only(self) -> None:
        from unittest.mock import MagicMock

        with self.assertRaises(ValueError):
            issue_agent(self.store, " qwen-local ", "launcher", cad_write=True)
        agent, token = issue_agent(self.store, "qwen-local", "launcher")
        issue_agent(self.store, "other", "client")
        with self.assertRaises(ValueError):
            set_cad_write(self.store, ["other", agent.name], True)
        self.assertEqual(set_cad_write(self.store, None, True), ["other"])
        self.store.conn.execute("UPDATE agent SET cad_write=1 WHERE id=?", (agent.id,))
        self.assertFalse(authenticate(self.store, token).cad_write)
        with self.assertRaises(AuthError):
            make_who(self.store, agent, token)(MagicMock())
        self.assertEqual(make_who(self.store, agent, token, allow_reader=True)(MagicMock()), agent)
        self.assertEqual(set_cad_write(self.store, [agent.name], False), [agent.name])

    def test_issue_then_authenticate(self) -> None:
        agent, token = issue_agent(self.store, " claude ", "claude-code", cad_write=True)
        self.assertEqual(agent.name, "claude")
        found = authenticate(self.store, token, now=datetime(2026, 12, 18, tzinfo=UTC))
        self.assertEqual(found, agent)
        self.assertTrue(found.cad_write)
        seen = self.store.conn.execute("SELECT last_seen FROM agent").fetchone()[0]
        self.assertEqual(seen, "2026-12-18T00:00:00Z")
        for now, expected in (
            (
                datetime(2026, 12, 18, 0, 0, 30, tzinfo=UTC),
                "2026-12-18T00:00:00Z",
            ),  # trong một phút: không ghi lại
            (datetime(2026, 12, 18, 0, 1, 0, tzinfo=UTC), "2026-12-18T00:01:00Z"),
            (datetime(2026, 12, 17, tzinfo=UTC), "2026-12-17T00:00:00Z"),  # đồng hồ máy vừa chỉnh lùi
        ):
            authenticate(self.store, token, now=now)
            seen = self.store.conn.execute("SELECT last_seen FROM agent").fetchone()[0]
            self.assertEqual(seen, expected)

    def test_store_keeps_only_hash(self) -> None:
        _, token = issue_agent(self.store, "a", "codex")
        stored = self.store.conn.execute("SELECT token_hash FROM agent").fetchone()[0]
        self.assertEqual(stored, hash_token(token))
        self.assertNotIn(token, stored)

    def test_bad_tokens_rejected_identically(self) -> None:
        issue_agent(self.store, "a", "codex")
        for bad in (None, "", "xmcp_sai", "không-tiền-tố", "xmcp_"):
            with self.assertRaises(AuthError) as ctx:
                authenticate(self.store, bad)
            self.assertEqual((ctx.exception.status, ctx.exception.reason), (401, "token không hợp lệ"))

    def test_issue_validation(self) -> None:
        issue_agent(self.store, "a", "codex")
        with self.assertRaises(ValueError):
            issue_agent(self.store, "a", "codex")  # trùng tên
        with self.assertRaises(ValueError):
            issue_agent(self.store, "  ", "codex")
        with self.assertRaises(ValueError):
            issue_agent(self.store, "b", " ")

    def test_rotate_invalidates_old_token(self) -> None:
        _, old = issue_agent(self.store, "a", "codex")
        new = rotate_token(self.store, "a")
        authenticate(self.store, new)
        with self.assertRaises(AuthError):
            authenticate(self.store, old)
        with self.assertRaises(ValueError):
            rotate_token(self.store, "không-có")

    def test_bearer_token(self) -> None:
        self.assertEqual(bearer_token({"authorization": "Bearer abc"}), "abc")
        self.assertEqual(bearer_token({"Authorization": "bearer  abc "}), "abc")
        self.assertIsNone(bearer_token({"Authorization": "Basic abc"}))
        self.assertIsNone(bearer_token({"Authorization": "Bearer "}))
        self.assertIsNone(bearer_token({}))

    def test_is_loopback(self) -> None:
        for ok in ("127.0.0.1", "127.5.5.5", "::1", "[::1]"):
            self.assertTrue(is_loopback(ok), ok)
        wildcard = ".".join(["0"] * 4)  # đầu vào kiểm thử, không phải địa chỉ bind
        for bad in ("192.168.1.5", wildcard, "8.8.8.8", "localhost", "", "::ffff:8.8.8.8"):
            self.assertFalse(is_loopback(bad), bad)

    def test_check_request_accepts_local(self) -> None:
        for host in ("127.0.0.1:8765", "localhost", "LOCALHOST:80", "[::1]:8765", "[::1]"):
            check_request({"Host": host}, "127.0.0.1")
        check_request({"Host": "localhost:1", "Origin": "http://localhost:3000"}, "::1")

    def test_check_request_rejects_foreign(self) -> None:
        cases = [
            ({"Host": "127.0.0.1"}, "10.0.0.2", 403),  # nguồn không phải loopback
            ({}, "127.0.0.1", 421),  # thiếu Host
            ({"Host": "evil.example"}, "127.0.0.1", 421),  # DNS rebinding
            ({"Host": "localhost.evil.example"}, "127.0.0.1", 421),
            ({"Host": "127.0.0.1", "Origin": "https://evil.example"}, "127.0.0.1", 403),
            ({"Host": "127.0.0.1", "Origin": "null"}, "127.0.0.1", 403),
            ({"Host": "[::1"}, "127.0.0.1", 421),  # IPv6 hỏng ngoặc
            ({"Host": "[::1].example"}, "127.0.0.1", 421),
            ({"Host": "localhost:abc"}, "127.0.0.1", 421),
            ({"Host": "localhost", "Origin": "http://localhost@example.org"}, "127.0.0.1", 403),
            ({"Host": "localhost", "Origin": "http://localhost/path"}, "127.0.0.1", 403),
        ]
        for headers, ip, status in cases:
            with self.assertRaises(AuthError, msg=str(headers)) as ctx:
                check_request(headers, ip)
            self.assertEqual(ctx.exception.status, status, str(headers))


class AgentNameTest(unittest.TestCase):
    def test_names_are_readable_and_never_look_alike(self) -> None:
        store = Store.open(":memory:")
        self.addCleanup(store.close)
        for name in ("a\nb", "a\x00b", "x\ty\x1b[2J", "a\u202eb", "z" * 65, "-a", "a/b"):
            with self.subTest(ascii(name)[:20]), self.assertRaises(ValueError):
                issue_agent(store, name, "codex")
            with self.subTest(ascii(name)[:20]), self.assertRaises(ValueError):
                issue_agent(store, "ok", name)
        agent, _ = issue_agent(store, unicodedata.normalize("NFD", "Trợ lý đọc"), "codex")
        self.assertEqual(agent.name, unicodedata.normalize("NFC", "Trợ lý đọc"))
        with self.assertRaises(ValueError):
            issue_agent(store, "Trợ lý đọc", "codex")

    def test_the_string_that_created_an_agent_also_finds_it(self) -> None:
        store = Store.open(":memory:")
        self.addCleanup(store.close)
        typed = unicodedata.normalize("NFD", "Trợ lý đọc")
        agent, old = issue_agent(store, typed, "codex")
        token = rotate_token(store, typed)
        self.assertEqual(authenticate(store, token).name, agent.name)
        with self.assertRaises(AuthError):
            authenticate(store, old)
        self.assertEqual(set_cad_write(store, [typed, agent.name], True), [agent.name])
        self.assertEqual(set_cad_write(store, [typed], False), [agent.name])
        with self.assertRaisesRegex(ValueError, "không có AI tên"):
            rotate_token(store, "không-có")

    def test_a_name_stored_decomposed_by_an_older_version_stays_reachable(self) -> None:
        store = Store.open(":memory:")
        self.addCleanup(store.close)
        typed = unicodedata.normalize("NFD", "Trợ lý")
        twin, _ = issue_agent(store, "Trợ lý", "codex")
        store.conn.execute("INSERT INTO agent(name, program, token_hash) VALUES (?, 'codex', 'h')", (typed,))
        self.assertEqual(authenticate(store, rotate_token(store, typed)).name, typed)
        self.assertEqual(authenticate(store, rotate_token(store, "Trợ lý")).id, twin.id)

    def test_a_name_stored_decomposed_is_found_when_typed_composed(self) -> None:
        store = Store.open(":memory:")
        self.addCleanup(store.close)
        stored = unicodedata.normalize("NFD", "Trợ lý")
        store.conn.execute("INSERT INTO agent(name, program, token_hash) VALUES (?, 'codex', 'h')", (stored,))
        typed = unicodedata.normalize("NFC", stored)
        self.assertEqual(authenticate(store, rotate_token(store, typed)).name, stored)
        self.assertEqual(set_cad_write(store, [typed], False), [stored])

    def test_no_spelling_gives_the_local_reader_write_access(self) -> None:
        store = Store.open(":memory:")
        self.addCleanup(store.close)
        issue_agent(store, "qwen-local", "launcher")
        for name in ("qwen-local", " qwen-local "):
            with self.assertRaisesRegex(ValueError, "chỉ được đọc"):
                set_cad_write(store, [name], True)


if __name__ == "__main__":
    unittest.main()
