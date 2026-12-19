"""Kiểm ảnh chụp việc dở vào refs/xmcp/handoff (T-043)."""

from __future__ import annotations

import os
import subprocess
import tempfile
import unittest
from pathlib import Path
from typing import Any
from unittest import mock

from mcp import Client

from xmcp import handoff, snapshot
from xmcp.auth import issue_agent
from xmcp.handoff import HandoffError
from xmcp.repos import add_repo
from xmcp.server import build_server
from xmcp.snapshot import REF_PREFIX, SnapshotError
from xmcp.store import Store

_ID = ["-c", "user.name=t", "-c", "user.email=t@example.invalid", "-c", "commit.gpgsign=false"]


def _git(root: Path, *args: str) -> str:
    done = subprocess.run(
        ["git", *_ID, "-C", str(root), *args], capture_output=True, check=True, text=True, encoding="utf-8"
    )  # noqa: S603, S607
    return done.stdout.strip()


class SnapshotTest(unittest.TestCase):
    def setUp(self) -> None:
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.root = Path(self.tmp.name)
        _git(self.root, "init", "-q", "-b", "main")
        (self.root / ".gitignore").write_text("*.log\n", encoding="utf-8")
        (self.root / "a.txt").write_text("gốc", encoding="utf-8")
        (self.root / "gone.txt").write_text("sẽ xoá", encoding="utf-8")
        _git(self.root, "add", ".")
        _git(self.root, "commit", "-q", "-m", "đầu")

    def _dirty(self) -> None:
        (self.root / "a.txt").write_text("đã sửa dở", encoding="utf-8")  # tracked, sửa
        (self.root / "gone.txt").unlink()  # tracked, xoá
        (self.root / "mới.txt").write_text("chưa theo dõi", encoding="utf-8")  # untracked
        (self.root / "dir").mkdir()
        (self.root / "dir" / "sâu.txt").write_text("trong thư mục mới", encoding="utf-8")
        (self.root / "debug.log").write_text("bị ignore", encoding="utf-8")  # ignored
        _git(self.root, "add", "a.txt")  # một phần đã staged, một phần chưa

    def test_captures_tracked_deleted_and_untracked_but_not_ignored(self) -> None:
        self._dirty()
        ref, sha = snapshot.create(self.root, 7, label="thử")
        self.assertEqual(ref, f"{REF_PREFIX}7")
        self.assertEqual(_git(self.root, "rev-parse", ref), sha)
        self.assertEqual(_git(self.root, "show", f"{ref}:a.txt"), "đã sửa dở")
        self.assertEqual(_git(self.root, "show", f"{ref}:mới.txt"), "chưa theo dõi")
        self.assertEqual(_git(self.root, "show", f"{ref}:dir/sâu.txt"), "trong thư mục mới")
        files = _git(self.root, "ls-tree", "-r", "--name-only", ref).splitlines()
        self.assertNotIn("gone.txt", files)  # file đã xoá không có trong ảnh chụp
        self.assertNotIn("debug.log", files)  # ignore được tôn trọng
        self.assertEqual(_git(self.root, "rev-parse", f"{ref}^"), _git(self.root, "rev-parse", "HEAD"))
        self.assertIn("xmcp handoff #7: thử", _git(self.root, "log", "-1", "--format=%s", ref))

    def test_does_not_touch_worktree_index_or_branch(self) -> None:
        self._dirty()
        before_status = _git(self.root, "status", "--porcelain=v1", "--untracked-files=all")
        before_index = (self.root / ".git" / "index").read_bytes()
        before_head = _git(self.root, "rev-parse", "HEAD")
        before_files = {p.name: p.read_bytes() for p in self.root.iterdir() if p.is_file()}
        snapshot.create(self.root, 1)
        self.assertEqual(before_status, _git(self.root, "status", "--porcelain=v1", "--untracked-files=all"))
        self.assertEqual(before_index, (self.root / ".git" / "index").read_bytes())
        self.assertEqual(before_head, _git(self.root, "rev-parse", "HEAD"))
        self.assertEqual(before_files, {p.name: p.read_bytes() for p in self.root.iterdir() if p.is_file()})
        self.assertEqual(_git(self.root, "branch", "--list"), "* main")
        self.assertEqual(_git(self.root, "stash", "list"), "")

    def test_ref_is_not_a_branch_or_tag(self) -> None:
        snapshot.create(self.root, 3)
        self.assertEqual(
            _git(self.root, "for-each-ref", "refs/heads", "refs/tags", "--format=%(refname)"),
            "refs/heads/main",
        )

    def test_clean_repo_gives_snapshot_equal_to_head_tree(self) -> None:
        ref, _ = snapshot.create(self.root, 2)
        self.assertEqual(
            _git(self.root, "rev-parse", f"{ref}^{{tree}}"), _git(self.root, "rev-parse", "HEAD^{tree}")
        )

    def test_repo_without_commits(self) -> None:
        with tempfile.TemporaryDirectory() as d:
            root = Path(d)
            _git(root, "init", "-q", "-b", "main")
            (root / "x.txt").write_text("đầu tiên", encoding="utf-8")
            ref, _ = snapshot.create(root, 1)
            self.assertEqual(_git(root, "show", f"{ref}:x.txt"), "đầu tiên")
            self.assertEqual(_git(root, "rev-list", "--count", ref), "1")  # không có cha

    def test_never_overwrites_existing_ref(self) -> None:
        snapshot.create(self.root, 5)
        (self.root / "b.txt").write_text("b", encoding="utf-8")
        with self.assertRaises(SnapshotError):
            snapshot.create(self.root, 5)

    def test_refuses_too_many_files_and_non_repo(self) -> None:
        for i in range(5):
            (self.root / f"f{i}.txt").write_text("x", encoding="utf-8")
        with mock.patch("xmcp.snapshot.MAX_PATHS", 3), self.assertRaises(SnapshotError) as ctx:
            snapshot.create(self.root, 9)
        self.assertIn("quá nhiều file", str(ctx.exception))
        self.assertFalse(snapshot.exists(self.root, f"{REF_PREFIX}9"))
        with tempfile.TemporaryDirectory() as plain, self.assertRaises(SnapshotError):
            snapshot.create(Path(plain), 1)
        with self.assertRaises(SnapshotError):
            snapshot.ref_for(0)

    def test_exists_and_delete_are_confined_to_our_namespace(self) -> None:
        snapshot.create(self.root, 4)
        self.assertTrue(snapshot.exists(self.root, f"{REF_PREFIX}4"))
        self.assertFalse(snapshot.exists(self.root, "refs/heads/main"))  # ngoài vùng tên: coi như không có
        for bad in ("refs/heads/main", f"{REF_PREFIX}../heads/main", f"{REF_PREFIX}abc", "HEAD"):
            with self.assertRaises(SnapshotError, msg=bad):
                snapshot.delete(self.root, bad)
        self.assertTrue(snapshot.delete(self.root, f"{REF_PREFIX}4"))
        self.assertFalse(snapshot.delete(self.root, f"{REF_PREFIX}4"))
        self.assertEqual(_git(self.root, "branch", "--list"), "* main")  # nhánh còn nguyên

    def test_git_failure_is_a_snapshot_error(self) -> None:
        with mock.patch("subprocess.run", side_effect=FileNotFoundError), self.assertRaises(SnapshotError):
            snapshot.create(self.root, 1)


class HandoffIntegrationTest(unittest.IsolatedAsyncioTestCase):
    async def asyncSetUp(self) -> None:
        self.store = Store.open(":memory:")
        self.addCleanup(self.store.close)
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.root = Path(self.tmp.name)
        _git(self.root, "init", "-q", "-b", "main")
        (self.root / "a.txt").write_text("a", encoding="utf-8")
        _git(self.root, "add", ".")
        _git(self.root, "commit", "-q", "-m", "đầu")
        add_repo(self.store, "own/x", "/x")
        self.store.conn.execute("UPDATE repo SET path = ?, win_path = ?", (str(self.root), str(self.root)))
        self.a, _ = issue_agent(self.store, "a", "claude-code")
        self.b, _ = issue_agent(self.store, "b", "codex")

    async def _call(
        self, agent: Any, name: str, args: dict[str, Any], *, allow_snapshots: bool = True
    ) -> str:
        server = build_server(self.store, fixed_agent=agent, allow_snapshots=allow_snapshots)
        async with Client(server) as client:
            result = await client.call_tool(name, args)
        return "\n".join(getattr(b, "text", "") for b in result.content)

    async def test_default_never_writes_to_the_repo(self) -> None:
        (self.root / "dở.txt").write_text("dở", encoding="utf-8")
        text = await self._call(self.a, "handoff_write", {"repo": "own/x", "goal": "g", "state_summary": "s"})
        self.assertNotIn("ảnh chụp", text)
        self.assertEqual(_git(self.root, "for-each-ref", "refs/xmcp"), "")

    async def test_opt_in_snapshot_is_recorded_and_visible_to_the_next_ai(self) -> None:
        (self.root / "dở.txt").write_text("dở dang", encoding="utf-8")
        text = await self._call(
            self.a, "handoff_write", {"repo": "own/x", "goal": "g", "state_summary": "s", "snapshot": True}
        )
        self.assertIn("refs/xmcp/handoff/1", text)
        self.assertEqual(_git(self.root, "show", "refs/xmcp/handoff/1:dở.txt"), "dở dang")
        read = await self._call(self.b, "handoff_read", {"repo": "own/x"})
        self.assertIn("ảnh chụp việc dở: refs/xmcp/handoff/1", read)
        self.assertIn("git diff HEAD refs/xmcp/handoff/1", read)
        events = [r["kind"] for r in self.store.conn.execute("SELECT kind FROM event ORDER BY seq")]
        self.assertIn("handoff.snapshot", events)

    async def test_snapshot_flag_alone_does_not_write_without_the_owner_switch(self) -> None:
        (self.root / "dở.txt").write_text("dở", encoding="utf-8")
        args = {"repo": "own/x", "goal": "g", "state_summary": "s", "snapshot": True}
        text = await self._call(self.a, "handoff_write", args, allow_snapshots=False)
        self.assertIn("đã tạo bản bàn giao #1", text)
        self.assertIn("KHÔNG chụp", text)
        self.assertEqual(_git(self.root, "for-each-ref", "refs/xmcp"), "")  # repo không bị ghi
        self.assertIsNotNone(handoff.read(self.store, "own/x"))  # bản bàn giao vẫn có

    async def test_owner_switch_comes_from_the_environment_by_default(self) -> None:
        (self.root / "dở.txt").write_text("dở", encoding="utf-8")
        args = {"repo": "own/x", "goal": "g", "state_summary": "s", "snapshot": True}
        for value, expected in (("1", True), ("0", False), ("", False)):
            with mock.patch.dict(os.environ, {"XMCP_ALLOW_SNAPSHOTS": value}):
                async with Client(build_server(self.store, fixed_agent=self.a)) as client:
                    result = await client.call_tool("handoff_write", args)
            text = "\n".join(getattr(c, "text", "") for c in result.content)
            self.assertEqual("kèm ảnh chụp" in text, expected, value)

    async def test_snapshot_failure_keeps_the_handoff(self) -> None:
        with mock.patch("xmcp.snapshot.create", side_effect=SnapshotError("hỏng")):
            text = await self._call(
                self.a,
                "handoff_write",
                {"repo": "own/x", "goal": "g", "state_summary": "s", "snapshot": True},
            )
        self.assertIn("đã tạo bản bàn giao #1 nhưng", text)
        self.assertIn("hỏng", text)
        self.assertIsNotNone(handoff.read(self.store, "own/x"))  # bản bàn giao vẫn còn

    def test_attach_is_idempotent_and_validates(self) -> None:
        hid = handoff.write(self.store, self.a.id, "own/x", self.root, {"goal": "g", "state_summary": "s"})
        first = handoff.attach_snapshot(self.store, hid, self.root)
        self.assertEqual(
            handoff.attach_snapshot(self.store, hid, self.root), first
        )  # lần hai: không chụp lại
        with self.assertRaises(HandoffError):
            handoff.attach_snapshot(self.store, 9999, self.root)


if __name__ == "__main__":
    unittest.main()
