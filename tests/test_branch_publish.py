from __future__ import annotations

import asyncio
import threading
import unittest
from unittest.mock import patch

from mcp import Client

from xmcp import branch_lease, branch_publish
from xmcp.auth import Agent, issue_agent
from xmcp.repos import add_repo
from xmcp.server import build_branch_server
from xmcp.store import Store

OLD, NEW = "a" * 40, "b" * 40
REPO, BRANCH = "own/repo", "xmcp/handoff"


class BranchPublishTest(unittest.IsolatedAsyncioTestCase):
    def setUp(self) -> None:
        self.store = Store.open(":memory:")
        self.addCleanup(self.store.close)
        add_repo(self.store, REPO, "/repo")
        self.a = issue_agent(self.store, "a", "claude-code")[0].id
        self.b = issue_agent(self.store, "b", "codex")[0].id
        self.writer = branch_publish.GitHubWriter.configured(
            {
                "XMCP_BRANCH_PUBLISH_TARGET": f"{REPO}:{BRANCH}",
                "XMCP_GITHUB_INSTALLATION_TOKEN": "test-value",
                "XMCP_BRANCH_PUBLISH_AGENTS": "a, b",
            }
        )
        assert self.writer is not None
        _, grant = branch_lease.run(self.store, self.a, "acquire", REPO, BRANCH, ttl_seconds=30)
        assert grant is not None
        self.grant = grant

    async def test_unlisted_agent_is_blocked_even_with_a_grant(self) -> None:
        writer = branch_publish.GitHubWriter(REPO, BRANCH, "test-value", frozenset({"b"}))
        with patch.object(branch_publish.GitHubWriter, "ref") as ref:
            with self.assertRaisesRegex(ValueError, "agent không có quyền"):
                await branch_publish.publish(self.store, writer, self.a, self.grant, OLD, NEW)
        ref.assert_not_called()

    async def test_optional_mcp_writer_and_agent_allowlist(self) -> None:
        writer = branch_publish.GitHubWriter(REPO, BRANCH, "test-value", frozenset({"a"}))
        denied = Agent(self.b, "b", "codex", False)
        allowed = Agent(self.a, "a", "claude-code", False)
        async with Client(build_branch_server(self.store, writer, fixed_agent=denied)) as client:
            r = await client.call_tool("branch_work", {"action": "status", "repo": REPO, "branch": BRANCH})
            self.assertTrue(r.is_error)
        with patch.object(branch_publish.GitHubWriter, "ref", side_effect=[(200, OLD), (200, NEW)]):
            async with Client(build_branch_server(self.store, writer, fixed_agent=allowed)) as client:
                r = await client.call_tool(
                    "branch_publish_commit", {"lease_id": self.grant, "expected_sha": OLD, "target_sha": NEW}
                )
                self.assertFalse(r.is_error)

    async def test_publish_success_and_stale_owner(self) -> None:
        writer = self.writer
        assert writer is not None
        with patch.object(branch_publish.GitHubWriter, "ref", side_effect=[(200, OLD), (200, NEW)]) as ref:
            with self.assertRaisesRegex(ValueError, "không có quyền"):
                await branch_publish.publish(self.store, writer, self.b, self.grant, OLD, NEW)
            ref.assert_not_called()
            op = await branch_publish.publish(self.store, writer, self.a, self.grant, OLD, NEW)
            self.assertEqual(ref.call_args.args, (NEW,))
        self.assertEqual(
            self.store.conn.execute("SELECT state FROM branch_publish WHERE op_id=?", (op,)).fetchone()[0],
            "published",
        )
        branch_lease.run(self.store, self.a, "release", REPO, BRANCH, lease_id=self.grant)
        self.assertEqual(branch_lease.run(self.store, self.b, "acquire", REPO, BRANCH)[0]["holder"], "b")

    async def test_inflight_blocks_expired_takeover_and_timeout_requires_reconciliation(self) -> None:
        writer = self.writer
        assert writer is not None
        ready, finish = threading.Event(), threading.Event()

        def ref(target: str | None = None) -> branch_publish.Response:
            if target is None:
                return 200, OLD
            ready.set()
            if not finish.wait(timeout=3):
                raise AssertionError("test chưa mở cổng")
            raise TimeoutError

        with patch.object(branch_publish.GitHubWriter, "ref", side_effect=ref):
            task = asyncio.create_task(
                branch_publish.publish(self.store, writer, self.a, self.grant, OLD, NEW)
            )
            try:
                self.assertTrue(await asyncio.to_thread(ready.wait, 2))
                self.store.conn.execute("UPDATE branch_lease SET expires_at=0")
                with self.assertRaisesRegex(ValueError, "chưa đối soát"):
                    branch_lease.run(self.store, self.b, "acquire", REPO, BRANCH)
                with self.assertRaisesRegex(ValueError, "chưa đối soát"):
                    branch_lease.run(self.store, self.a, "release", REPO, BRANCH, lease_id=self.grant)
            finally:
                finish.set()
            with self.assertRaisesRegex(ValueError, "chưa rõ"):
                await task
        op = branch_lease.run(self.store, self.b, "status", REPO, BRANCH)[0]["pending_publish"]
        assert op is not None
        with patch.object(branch_publish.GitHubWriter, "ref", return_value=(200, OLD)):
            with self.assertRaisesRegex(ValueError, "chưa đối soát"):
                branch_publish.reconcile(self.store, writer, op)
        with patch.object(branch_publish.GitHubWriter, "ref", return_value=(200, NEW)):
            branch_publish.reconcile(self.store, writer, op)
        self.assertEqual(branch_lease.run(self.store, self.b, "acquire", REPO, BRANCH)[0]["holder"], "b")

    async def test_preflight_and_definitive_rejection_do_not_keep_fence(self) -> None:
        writer = self.writer
        assert writer is not None
        for first in ((200, NEW), OSError("offline")):
            with patch.object(branch_publish.GitHubWriter, "ref", side_effect=[first]) as ref:
                with self.assertRaisesRegex(ValueError, "chưa gửi ghi"):
                    await branch_publish.publish(self.store, writer, self.a, self.grant, OLD, NEW)
                self.assertEqual(ref.call_count, 1)
        with patch.object(branch_publish.GitHubWriter, "ref", side_effect=[(200, OLD), (422, None)]):
            with self.assertRaisesRegex(ValueError, "từ chối"):
                await branch_publish.publish(self.store, writer, self.a, self.grant, OLD, NEW)
        self.assertIsNone(branch_lease.run(self.store, self.b, "status", REPO, BRANCH)[0]["pending_publish"])

    async def test_expired_while_reading_never_sends_patch(self) -> None:
        writer = self.writer
        assert writer is not None
        with (
            patch("xmcp.branch_publish._now", side_effect=[0, 10**12]),
            patch.object(branch_publish.GitHubWriter, "ref", return_value=(200, OLD)) as ref,
        ):
            with self.assertRaisesRegex(ValueError, "hết hạn"):
                await branch_publish.publish(self.store, writer, self.a, self.grant, OLD, NEW)
        self.assertEqual(ref.call_count, 1)

    def test_config_and_https_transport(self) -> None:
        self.assertIsNone(branch_publish.GitHubWriter.configured({}))
        with self.assertRaisesRegex(ValueError, "GitHub App"):
            branch_publish.GitHubWriter.configured({"XMCP_BRANCH_PUBLISH_TARGET": f"{REPO}:main"})
        writer = self.writer
        assert writer is not None
        self.assertNotIn("test-value", repr(writer))
        with patch("xmcp.branch_publish.http.client.HTTPSConnection") as http:
            conn = http.return_value
            conn.getresponse.return_value.status = 200
            conn.getresponse.return_value.read.return_value = b'{"object":{"sha":"' + NEW.encode() + b'"}}'
            self.assertEqual(writer.ref(NEW), (200, NEW))
            self.assertEqual(
                conn.request.call_args.args, ("PATCH", "/repos/own/repo/git/refs/heads/xmcp/handoff")
            )
            self.assertIn('"force": false', conn.request.call_args.kwargs["body"])
            http.assert_called_once_with("api.github.com", timeout=5)
            conn.getresponse.return_value.status = 302
            self.assertEqual(writer.ref(), (302, None))
            self.assertEqual(conn.request.call_count, 2)
            self.assertEqual(conn.close.call_count, 2)
