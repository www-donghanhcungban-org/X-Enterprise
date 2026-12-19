from __future__ import annotations

import tempfile
import unittest
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
from threading import Barrier
from unittest.mock import patch

from xmcp import branch_lease
from xmcp.auth import issue_agent
from xmcp.repos import add_repo
from xmcp.store import Store


class BranchLeaseTest(unittest.TestCase):
    def setUp(self) -> None:
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.path = Path(self.tmp.name) / "hub.db"
        self.store = Store.open(self.path)
        self.addCleanup(self.store.close)
        add_repo(self.store, "own/repo", "/repo")
        self.a, _ = issue_agent(self.store, "a", "claude-code")
        self.b, _ = issue_agent(self.store, "b", "claude-code")

    def act(
        self,
        who: int,
        action: branch_lease.Action,
        branch: str = "feat/demo",
        *,
        lease_id: str | None = None,
        ttl_seconds: int = 30,
        checkpoint_sha: str | None = None,
        checkpoint_note: str | None = None,
    ) -> tuple[branch_lease.LeaseStatus, str | None]:
        return branch_lease.run(
            self.store,
            who,
            action,
            "own/repo",
            branch,
            lease_id=lease_id,
            ttl_seconds=ttl_seconds,
            checkpoint_sha=checkpoint_sha,
            checkpoint_note=checkpoint_note,
        )

    def test_handoff_after_release(self) -> None:
        free, _ = self.act(self.b.id, "status")
        self.assertEqual(free["state"], "free")
        a, grant = self.act(self.a.id, "acquire")
        self.assertEqual(a["holder"], "a")
        self.assertIsNotNone(grant)
        seen, secret = self.act(self.b.id, "status", "FEAT/demo")
        self.assertEqual(seen["state"], "held")
        self.assertIsNone(secret)
        for who in (self.a.id, self.b.id):
            with self.assertRaisesRegex(ValueError, "đang được giữ"):
                self.act(who, "acquire")
        with self.assertRaisesRegex(ValueError, "không có quyền"):
            self.act(self.b.id, "release", lease_id=grant)
        with self.assertRaisesRegex(ValueError, "không có quyền"):
            self.act(self.a.id, "renew")  # thiếu lease_id
        sha = "a" * 40
        saved, _ = self.act(
            self.a.id, "checkpoint", lease_id=grant, checkpoint_sha=sha, checkpoint_note="Còn chạy test"
        )
        self.assertEqual(saved["checkpoint_by"], "a")
        released, _ = self.act(self.a.id, "release", lease_id=grant)
        self.assertEqual(released["state"], "released")
        taken, latest = self.act(self.b.id, "acquire", "feat/DEMO")
        self.assertNotEqual(latest, grant)
        self.assertEqual(taken["checkpoint_sha"], sha)
        self.assertEqual(taken["checkpoint_note"], "Còn chạy test")
        with self.assertRaisesRegex(ValueError, "không có quyền"):
            self.act(self.a.id, "checkpoint", lease_id=grant, checkpoint_sha="b" * 40)

    def test_heartbeat_and_expired_handoff(self) -> None:
        with patch("xmcp.branch_lease.time.time", return_value=1000) as clock:
            _, old = self.act(self.a.id, "acquire")
            clock.return_value = 1029
            renewed, _ = self.act(self.a.id, "renew", lease_id=old)
            self.assertEqual(renewed["expires_at"], 1059)
            clock.return_value = 1059
            self.assertEqual(self.act(self.b.id, "status")[0]["state"], "expired")
            with self.assertRaisesRegex(ValueError, "không có quyền"):
                self.act(self.a.id, "renew", lease_id=old)
            _, new = self.act(self.b.id, "acquire")
            self.assertNotEqual(old, new)
            with self.assertRaisesRegex(ValueError, "không có quyền"):
                self.act(self.a.id, "checkpoint", lease_id=old, checkpoint_sha="c" * 40)
            self.assertEqual(self.act(self.b.id, "renew", lease_id=new)[0]["state"], "held")

    def test_two_connections_race_for_one_branch(self) -> None:
        ready = Barrier(2)

        def try_take(who: int) -> bool:
            peer = Store.open(self.path)
            try:
                ready.wait(timeout=5)
                try:
                    branch_lease.run(peer, who, "acquire", "own/repo", "feat/demo")
                except ValueError as exc:
                    self.assertIn("đang được giữ", str(exc))
                    return False
                return True
            finally:
                peer.close()

        with ThreadPoolExecutor(max_workers=2) as pool:
            result = list(pool.map(try_take, (self.a.id, self.b.id)))
        self.assertEqual(sum(result), 1)
        self.assertEqual(self.act(self.b.id, "acquire", "feat/separate")[0]["state"], "held")

    def test_invalid_input(self) -> None:
        for branch in ("main~1", "feat//foo", "feat/x.lock", "refs/heads/main", "foo..bar", "-bad"):
            with self.assertRaisesRegex(ValueError, "tên nhánh"):
                self.act(self.a.id, "acquire", branch)
        with self.assertRaisesRegex(ValueError, "ttl_seconds"):
            self.act(self.a.id, "acquire", ttl_seconds=29)
        with self.assertRaisesRegex(ValueError, "SHA"):
            self.act(self.a.id, "checkpoint", checkpoint_sha="deadbeef")
        with self.assertRaisesRegex(ValueError, "2000"):
            self.act(self.a.id, "checkpoint", checkpoint_sha="a" * 40, checkpoint_note="x" * 2001)
        with self.assertRaisesRegex(ValueError, "chỉ action"):
            self.act(self.a.id, "acquire", checkpoint_note="không")
        with self.assertRaisesRegex(ValueError, "chưa có"):
            branch_lease.run(self.store, self.a.id, "status", "own/missing", "feat/demo")
