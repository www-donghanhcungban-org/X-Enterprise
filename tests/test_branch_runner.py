from __future__ import annotations

import asyncio
import json
import sys
import unittest
from unittest.mock import AsyncMock, patch

from mcp import Client

from xmcp import branch_lease, branch_runner
from xmcp.auth import issue_agent
from xmcp.config import ENV_TOKEN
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
            "import os,time; assert os.environ['XMCP_BRANCH_NAME']=='xmcp/runner'; time.sleep(0.2)",
        ]
        with (
            patch("xmcp.branch_runner.RENEW_SECONDS", 0.03),
            patch("xmcp.branch_runner._call", side_effect=track),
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

    async def test_transient_hub_outage_does_not_kill_the_child(self) -> None:
        original = branch_runner._call
        renews: list[int] = []

        async def blip(client: Client, action: str, args: dict[str, object]) -> str:
            if action == "renew":
                renews.append(1)
                if len(renews) == 1:
                    raise branch_runner.HubUnreachable("hub đang khởi động lại")
            return await original(client, action, args)

        with (
            patch("xmcp.branch_runner.RENEW_SECONDS", 0.03),
            patch("xmcp.branch_runner.RETRY_SECONDS", 0.01),
            patch("xmcp.branch_runner._call", side_effect=blip),
        ):
            async with Client(self.server) as client:
                code = await branch_runner.supervise(
                    client, REPO, BRANCH, [sys.executable, "-c", "import time; time.sleep(0.4)"]
                )
        self.assertEqual(code, 0)
        self.assertGreaterEqual(len(renews), 2)  # lỗi một lần rồi gia hạn lại được

    async def test_long_outage_stops_the_child_near_lease_expiry(self) -> None:
        real = branch_runner._call

        async def down_after_acquire(client: Client, action: str, args: dict[str, object]) -> str:
            if action == "acquire":
                return await real(client, action, {**args, "ttl_seconds": 120})  # hub đòi TTL hợp lệ
            raise branch_runner.HubUnreachable("hub tắt")

        with (
            patch("xmcp.branch_runner.LEASE_SECONDS", 0.2),
            patch("xmcp.branch_runner.RENEW_SECONDS", 0.05),
            patch("xmcp.branch_runner.RETRY_SECONDS", 0.02),
        ):
            async with Client(self.server) as client:
                with patch("xmcp.branch_runner._call", side_effect=down_after_acquire):
                    with self.assertRaises(branch_runner.HubUnreachable):
                        await asyncio.wait_for(
                            branch_runner.supervise(
                                client, REPO, BRANCH, [sys.executable, "-c", "import time; time.sleep(60)"]
                            ),
                            5,
                        )

    def test_run_ignores_ctrl_c_and_restores_the_handler(self) -> None:
        import signal

        seen: list[object] = []

        def fake_run(coro: object) -> int:
            seen.append(signal.getsignal(signal.SIGINT))
            coro.close()  # type: ignore[attr-defined]
            return 0

        before = signal.getsignal(signal.SIGINT)
        with (
            patch.dict("os.environ", {ENV_TOKEN: "t"}),
            patch("xmcp.branch_runner.asyncio.run", side_effect=fake_run),
        ):
            self.assertEqual(branch_runner.run(REPO, BRANCH, 8930, ["--", "x"]), 0)
        self.assertEqual(seen, [signal.SIG_IGN])
        self.assertEqual(signal.getsignal(signal.SIGINT), before)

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
