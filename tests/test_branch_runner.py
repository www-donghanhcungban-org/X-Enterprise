from __future__ import annotations

import asyncio
import json
import os
import sys
import unittest
from unittest.mock import AsyncMock, patch

from mcp import Client

from xmcp import branch_lease, branch_runner
from xmcp.auth import issue_agent
from xmcp.repos import add_repo
from xmcp.server import build_branch_server
from xmcp.store import Store

REPO, BRANCH = "own/repo", "xmcp/runner"


class BranchRunnerTest(unittest.IsolatedAsyncioTestCase):
    def setUp(self) -> None:
        self.store = Store.open(":memory:")
        self.addCleanup(self.store.close)
        add_repo(self.store, REPO, "/repo")
        self.a, _ = issue_agent(self.store, "a", "claude-code")
        self.server = build_branch_server(self.store, fixed_agent=self.a)

    async def test_renew_running_then_release_cleanly(self) -> None:
        calls: list[str] = []
        real_call = branch_runner._call

        async def track(client: Client, action: str, args: dict[str, object]) -> str:
            calls.append(action)
            return await real_call(client, action, args)

        program = [
            sys.executable,
            "-c",
            "import os,time; assert os.environ['XMCP_BRANCH_NAME']=='xmcp/runner'; "
            "assert 'XMCP_GITHUB_INSTALLATION_TOKEN' not in os.environ; time.sleep(0.2)",
        ]
        with (
            patch("xmcp.branch_runner.RENEW_SECONDS", 0.03),
            patch("xmcp.branch_runner._call", side_effect=track),
            patch.dict(os.environ, {"XMCP_GITHUB_INSTALLATION_TOKEN": "not-passed"}),
        ):
            async with Client(self.server) as client:
                self.assertEqual(await branch_runner.supervise(client, REPO, BRANCH, program), 0)
        self.assertEqual(calls[0], "acquire")
        self.assertIn("renew", calls)
        self.assertEqual(calls[-1], "release")
        self.assertEqual(
            branch_lease.run(self.store, self.a.id, "status", REPO, BRANCH)[0]["state"], "released"
        )

    async def test_lost_renewal_stops_child_without_releasing(self) -> None:
        original = branch_runner._call
        sent: list[str] = []

        async def flaky(client: Client, action: str, args: dict[str, object]) -> str:
            sent.append(action)
            if action == "renew":
                raise branch_runner.RunnerError("network")
            return await original(client, action, args)

        with (
            patch("xmcp.branch_runner.RENEW_SECONDS", 0.05),
            patch("xmcp.branch_runner._call", side_effect=flaky),
        ):
            async with Client(self.server) as client:
                with self.assertRaisesRegex(branch_runner.RunnerError, "network"):
                    await asyncio.wait_for(
                        branch_runner.supervise(
                            client, REPO, BRANCH, [sys.executable, "-c", "import time; time.sleep(60)"]
                        ),
                        5,
                    )
        self.assertEqual(sent, ["acquire", "renew"])
        self.assertEqual(branch_lease.run(self.store, self.a.id, "status", REPO, BRANCH)[0]["state"], "held")

    async def test_failed_spawn_releases_while_nonzero_exit_retains(self) -> None:
        async with Client(self.server) as client:
            with self.assertRaisesRegex(branch_runner.RunnerError, "đã nhả"):
                await branch_runner.supervise(client, REPO, BRANCH, ["xmcp-no-such-test-program"])
            result = await branch_runner.supervise(
                client, REPO, BRANCH, [sys.executable, "-c", "raise SystemExit(7)"]
            )
        self.assertEqual(result, 7)
        self.assertEqual(branch_lease.run(self.store, self.a.id, "status", REPO, BRANCH)[0]["state"], "held")

    async def test_bad_lease_response_never_spawns(self) -> None:
        async with Client(self.server) as client:
            with patch("xmcp.branch_runner.asyncio.create_subprocess_exec", new_callable=AsyncMock) as spawn:
                for result in ("[]", json.dumps({"lease_id": "bad"})):
                    with patch("xmcp.branch_runner._call", return_value=result):
                        with self.assertRaises(branch_runner.RunnerError):
                            await branch_runner.supervise(client, REPO, BRANCH, [sys.executable])
                spawn.assert_not_called()
