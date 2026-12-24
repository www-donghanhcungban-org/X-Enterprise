"""Kiểm claim: giữ việc và vùng file (T-040)."""

from __future__ import annotations

import subprocess
import unittest
from datetime import UTC, datetime, timedelta
from typing import Any

from mcp import Client

from xmcp.auth import issue_agent
from xmcp.claims import (
    MAX_GLOBS,
    MAX_TTL_MINUTES,
    ClaimError,
    acquire,
    globs_overlap,
    list_active,
    normalize_globs,
    release,
    renew,
)
from xmcp.repos import add_repo
from xmcp.server import build_server
from xmcp.store import Store

T0 = datetime(2026, 12, 18, 10, 0, 0, tzinfo=UTC)


class GlobTest(unittest.TestCase):
    def test_normalize(self) -> None:
        self.assertEqual(normalize_globs(None), ["**"])
        self.assertEqual(normalize_globs([]), ["**"])
        self.assertEqual(
            normalize_globs(["./src/auth/", "src\\x.py", ".", "src/x.py"]), ["src/auth/**", "src/x.py", "**"]
        )
        self.assertEqual(
            normalize_globs([".github/ci.yml"]), [".github/ci.yml"]
        )  # không cắt dấu chấm đầu tên

    def test_normalize_rejects_bad(self) -> None:
        for bad in (
            ["/abs"],
            ["C:/x"],
            ["a/../b"],
            [""],
            ["x" * 201],
            ["a\x00b"],
            [3],
            ["x"] * (MAX_GLOBS + 1),
        ):
            with self.assertRaises(ClaimError, msg=str(bad)[:30]):
                normalize_globs(bad)  # type: ignore[arg-type]  # cố ý truyền sai kiểu để kiểm lỗi

    def test_overlap_table(self) -> None:
        cases = [
            (["src/auth/**"], ["src/auth/login.py"], True),
            (["src/auth"], ["src/auth/login.py"], True),  # thư mục chính xác
            (["src/auth"], ["src/authors/x.py"], False),  # tiền tố chuỗi nhưng không phải thư mục
            (["src/auth"], ["src/auth"], True),
            (["src/auth.py"], ["src/auth/**"], False),
            (["src/*.py"], ["src/a.py"], True),
            (["src/*.py"], ["docs/a.py"], False),
            (["src/*"], ["src"], True),
            (["**"], ["bất/kỳ/đâu"], True),
            (["src/a*"], ["src/ab*"], True),
            (["src/a*"], ["tests/**"], False),
            (["a/**", "b/**"], ["c/**", "b/x"], True),
        ]
        for a, b, expected in cases:
            self.assertEqual(globs_overlap(a, b), expected, f"{a} vs {b}")
            self.assertEqual(globs_overlap(b, a), expected, f"{b} vs {a}")


class ClaimTest(unittest.TestCase):
    def setUp(self) -> None:
        self.store = Store.open(":memory:")
        self.addCleanup(self.store.close)
        add_repo(self.store, "own/x", "/x")
        add_repo(self.store, "own/y", "/y")
        self.a = issue_agent(self.store, "a", "claude-code")[0].id
        self.b = issue_agent(self.store, "b", "codex")[0].id

    def test_acquire_and_list(self) -> None:
        got = acquire(
            self.store, self.a, "own/x", path_globs=["src/auth/"], task_ref="T-012", ttl_minutes=30, now=T0
        )
        self.assertEqual(
            (got.agent, got.path_globs, got.exclusive, got.expires_at),
            ("a", ["src/auth/**"], True, "2026-12-18T10:30:00Z"),
        )
        self.assertEqual([c.id for c in list_active(self.store, "own/x", now=T0)], [got.id])
        self.assertEqual(list_active(self.store, "own/y", now=T0), [])
        self.assertEqual(len(list_active(self.store, None, now=T0)), 1)
        self.assertEqual(list_active(self.store, "own/x", now=T0 + timedelta(minutes=31)), [])  # hết hạn

    def test_conflict_names_holder(self) -> None:
        acquire(self.store, self.a, "own/x", path_globs=["src/**"], task_ref="T-012", now=T0)
        with self.assertRaises(ClaimError) as ctx:
            acquire(self.store, self.b, "own/x", path_globs=["src/auth/x.py"], now=T0)
        self.assertIn("a đang giữ", str(ctx.exception))
        self.assertIn("T-012", str(ctx.exception))
        acquire(self.store, self.b, "own/x", path_globs=["docs/**"], now=T0)  # vùng khác: được
        acquire(self.store, self.b, "own/y", path_globs=["src/**"], now=T0)  # repo khác: được

    def test_expired_and_released_do_not_conflict(self) -> None:
        first = acquire(self.store, self.a, "own/x", path_globs=["src/**"], ttl_minutes=10, now=T0)
        acquire(
            self.store, self.b, "own/x", path_globs=["src/**"], now=T0 + timedelta(minutes=11)
        )  # a hết hạn
        second = acquire(self.store, self.a, "own/x", path_globs=["lib/**"], now=T0)
        release(self.store, self.a, second.id, now=T0)
        acquire(self.store, self.b, "own/x", path_globs=["lib/**"], now=T0)
        self.assertGreater(first.id, 0)

    def test_shared_claims_coexist_but_exclusive_conflicts(self) -> None:
        acquire(self.store, self.a, "own/x", path_globs=["src/**"], exclusive=False, now=T0)
        acquire(
            self.store, self.b, "own/x", path_globs=["src/**"], exclusive=False, now=T0
        )  # hai bên chia sẻ: được
        c = issue_agent(self.store, "c", "antigravity")[0].id
        with self.assertRaises(ClaimError):
            acquire(
                self.store, c, "own/x", path_globs=["src/**"], exclusive=True, now=T0
            )  # độc quyền đụng chia sẻ

    def test_same_agent_may_hold_overlapping_claims(self) -> None:
        acquire(self.store, self.a, "own/x", path_globs=["src/**"], now=T0)
        acquire(self.store, self.a, "own/x", path_globs=["src/auth/**"], now=T0)

    def test_renew_rules(self) -> None:
        got = acquire(self.store, self.a, "own/x", ttl_minutes=10, now=T0)
        renewed = renew(self.store, self.a, got.id, ttl_minutes=60, now=T0 + timedelta(minutes=5))
        self.assertEqual(renewed.expires_at, "2026-12-18T11:05:00Z")
        with self.assertRaises(ClaimError):
            renew(self.store, self.b, got.id, now=T0)  # không phải của b
        with self.assertRaises(ClaimError):
            renew(self.store, self.a, got.id, now=T0 + timedelta(hours=2))  # hết hạn
        release(self.store, self.a, got.id, now=T0)
        with self.assertRaises(ClaimError):
            renew(self.store, self.a, got.id, now=T0)  # đã nhả
        with self.assertRaises(ClaimError):
            renew(self.store, self.a, 9999)

    def test_release_rules(self) -> None:
        got = acquire(self.store, self.a, "own/x", now=T0)
        with self.assertRaises(ClaimError):
            release(self.store, self.b, got.id)
        self.assertTrue(release(self.store, self.a, got.id, now=T0))
        self.assertFalse(release(self.store, self.a, got.id, now=T0))

    def test_validation(self) -> None:
        for minutes in (0, MAX_TTL_MINUTES + 1):
            with self.assertRaises(ClaimError):
                acquire(self.store, self.a, "own/x", ttl_minutes=minutes)
        with self.assertRaises(ClaimError):
            acquire(self.store, self.a, "không/có")
        with self.assertRaises(ClaimError):
            acquire(self.store, 9999, "own/x")

    def test_events_recorded(self) -> None:
        got = acquire(self.store, self.a, "own/x", now=T0)
        renew(self.store, self.a, got.id, now=T0)
        release(self.store, self.a, got.id, now=T0)
        kinds = [r["kind"] for r in self.store.conn.execute("SELECT kind FROM event ORDER BY seq")]
        self.assertEqual(kinds, ["claim.acquired", "claim.renewed", "claim.released"])


class ClaimToolTest(unittest.IsolatedAsyncioTestCase):
    async def asyncSetUp(self) -> None:
        self.store = Store.open(":memory:")
        self.addCleanup(self.store.close)
        add_repo(self.store, "own/x", "/x")
        self.a, _ = issue_agent(self.store, "a", "claude-code")
        self.b, _ = issue_agent(self.store, "b", "codex")

    async def _call(self, agent: Any, args: dict[str, Any]) -> Any:
        async with Client(build_server(self.store, fixed_agent=agent)) as client:
            return await client.call_tool("claim", args)

    @staticmethod
    def _text(result: Any) -> str:
        return "\n".join(getattr(b, "text", "") for b in result.content)

    async def test_full_cycle_over_mcp(self) -> None:
        got = await self._call(
            self.a, {"action": "acquire", "repo": "own/x", "path_globs": ["src/auth/"], "task_ref": "T-012"}
        )
        self.assertIn("đã giữ", self._text(got))
        listed = self._text(await self._call(self.b, {"action": "list", "repo": "own/x"}))
        self.assertIn("a T-012", listed)
        clash = await self._call(
            self.b, {"action": "acquire", "repo": "own/x", "path_globs": ["src/auth/x.py"]}
        )
        self.assertTrue(clash.is_error)
        self.assertIn("a đang giữ", self._text(clash))
        self.assertIn(
            "đã gia hạn",
            self._text(await self._call(self.a, {"action": "renew", "claim_id": 1, "ttl_minutes": 5})),
        )
        self.assertIn("đã nhả #1", self._text(await self._call(self.a, {"action": "release", "claim_id": 1})))
        self.assertIn("từ trước", self._text(await self._call(self.a, {"action": "release", "claim_id": 1})))
        self.assertIn("không có claim còn hạn", self._text(await self._call(self.b, {"action": "list"})))

    async def test_branch_follows_the_rule_of_git_itself(self) -> None:
        for branch in ("fix/#12", "release/0.5.0+rc1", "tính-năng/ống", "user/x@home", "a.", "refs/heads/a", "-a",
                       "a b", "a~1", "a^", "a:b", "a?", "a*", "a[b", "a\\b", "a..b", "a@{0}", "a./b", "/a", "a/", "a//b",
                       ".a", "a/.b", "a.lock", "a.lock/b", "a\nb", "", "z" * 201):  # fmt: skip
            command = ["git", "check-ref-format", "--branch", branch]
            git = subprocess.run(command, capture_output=True, check=False)  # noqa: S603 - danh sách cố định, không qua shell
            allowed = git.returncode == 0 and len(branch) <= 200 and not branch.startswith("refs/")
            got = await self._call(
                self.a, {"action": "acquire", "repo": "own/x", "path_globs": ["a"], "branch": branch}
            )
            with self.subTest(ascii(branch)[:40]):
                self.assertEqual(not got.is_error, allowed, self._text(got))
                if not allowed:
                    self.assertIn("branch phải là tên nhánh Git hợp lệ", self._text(got))

    async def test_missing_arguments_are_tool_errors(self) -> None:
        for args in ({"action": "acquire"}, {"action": "renew"}, {"action": "release"}, {"action": "lạ"}):
            self.assertTrue((await self._call(self.a, args)).is_error, str(args))


if __name__ == "__main__":
    unittest.main()
