"""Kiểm bàn giao (T-015)."""

from __future__ import annotations

import subprocess
import tempfile
import unicodedata
import unittest
from datetime import UTC, datetime
from pathlib import Path
from typing import Any

from xmcp.auth import issue_agent
from xmcp.handoff import MAX_ITEMS, MAX_TEXT, HandoffError, accept, read, write
from xmcp.repo_reader import commits_between
from xmcp.repos import add_repo
from xmcp.store import Store

T0 = datetime(2026, 12, 18, 10, 0, 0, tzinfo=UTC)
_ID = ["-c", "user.name=t", "-c", "user.email=t@example.invalid", "-c", "commit.gpgsign=false"]


def _git(root: Path, *args: str) -> str:
    done = subprocess.run(["git", *_ID, "-C", str(root), *args], capture_output=True, check=True, text=True)  # noqa: S603, S607 - chương trình và tham số cố định, không qua shell; git có trong PATH của môi trường phát triển
    return done.stdout.strip()


def _commit(root: Path, name: str, text: str = "x") -> None:
    (root / name).write_text(text, encoding="utf-8")
    _git(root, "add", name)
    _git(root, "commit", "-q", "-m", f"thêm {name}")


FIELDS: dict[str, Any] = {
    "task_ref": "T-012",
    "goal": "xong sổ repo",
    "state_summary": "đã có repos.py",
    "done": ["viết repos.py"],
    "decisions": [{"what": "slug chữ thường", "why": "ổn định"}],
    "next_steps": ["T-013"],
    "open_questions": [],
    "gotchas": ["WSL path"],
    "verification": [{"cmd": "unittest", "exit_code": 0, "at": "2026-12-18T09:00:00Z"}],
    "human_questions": ["chọn phương án A/B/C?"],
}


class HandoffTest(unittest.TestCase):
    def setUp(self) -> None:
        self.store = Store.open(":memory:")
        self.addCleanup(self.store.close)
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.root = Path(self.tmp.name)
        _git(self.root, "init", "-q", "-b", "main")
        _commit(self.root, "a.txt")
        (self.root / "PROGRESS.md").write_text("## Đang làm\n- một\n", encoding="utf-8")
        _git(self.root, "add", "PROGRESS.md")
        _git(self.root, "commit", "-q", "-m", "progress")
        add_repo(self.store, "own/x", "/x")
        self.a = issue_agent(self.store, "a", "claude-code")[0].id
        self.b = issue_agent(self.store, "b", "codex")[0].id
        self.c = issue_agent(self.store, "c", "antigravity")[0].id

    def _write(self, **kw: Any) -> int:
        return write(self.store, self.a, "own/x", self.root, kw.pop("fields", FIELDS), now=T0, **kw)

    def test_recipient_typed_in_decomposed_form_is_found(self) -> None:
        reader = issue_agent(self.store, "Trợ lý", "codex")[0].id
        hid = self._write(to_agent=unicodedata.normalize("NFD", "Trợ lý"))
        self.assertEqual(accept(self.store, reader, hid).accepted_by, "Trợ lý")

    def test_an_older_handoff_without_task_is_read_by_id(self) -> None:
        plain = {k: v for k, v in FIELDS.items() if k != "task_ref"}
        first = self._write(fields=plain | {"goal": "việc không mã"})
        last = self._write()
        found = read(self.store, "own/x", handoff_id=first, repo_root=self.root)
        assert found is not None
        self.assertEqual((found.id, found.goal, found.stale), (first, "việc không mã", False))
        newest = read(self.store, "own/x")
        assert newest is not None
        self.assertEqual(newest.id, last)
        self._write()  # thay thế bản có mã: hỏi đúng số thì vẫn đọc được, kèm trạng thái
        replaced = read(self.store, "own/x", handoff_id=last)
        assert replaced is not None
        self.assertEqual(replaced.status, "superseded")
        add_repo(self.store, "own/y", "/y")
        for slug, number in (("own/x", 999), ("own/y", first)):
            with self.assertRaisesRegex(HandoffError, "không có bản bàn giao"):
                read(self.store, slug, handoff_id=number)

    def test_write_captures_machine_facts(self) -> None:
        (self.root / "bẩn.txt").write_text("d", encoding="utf-8")
        hid = self._write()
        h = read(self.store, "own/x")
        assert h is not None
        self.assertEqual(h.id, hid)
        self.assertEqual((h.from_agent, h.status, h.branch), ("a", "open", "main"))
        self.assertEqual(h.head_sha, _git(self.root, "rev-parse", "HEAD"))
        self.assertEqual(h.dirty, ["bẩn.txt"])
        self.assertIsNotNone(h.progress_sha256)
        self.assertEqual((h.goal, h.done, h.next_steps), ("xong sổ repo", ["viết repos.py"], ["T-013"]))
        self.assertEqual(h.decisions, [{"what": "slug chữ thường", "why": "ổn định"}])
        self.assertEqual(h.verification[0]["exit_code"], 0)
        self.assertTrue(h.untrusted)
        self.assertFalse(h.stale)

    def test_verification_by_check_name(self) -> None:
        evidence = {"check_name": "Kiểm thử CLI", "exit_code": 1, "at": T0.isoformat()}
        self._write(fields={**FIELDS, "verification": [evidence]})
        h = read(self.store, "own/x")
        assert h is not None
        self.assertEqual(h.verification, [{"cmd": "Kiểm thử CLI", "exit_code": 1, "at": T0.isoformat()}])
        for extra in ({"cmd": "other"}, {"check_name": "  "}, {"check_name": 7}):
            with self.subTest(extra=extra), self.assertRaises(HandoffError):
                self._write(fields={**FIELDS, "verification": [{**evidence, **extra}]})

    def test_read_missing_and_task_filter(self) -> None:
        self.assertIsNone(read(self.store, "own/x"))
        self._write()
        self.assertIsNone(read(self.store, "own/x", task_ref="T-999"))
        self.assertIsNotNone(read(self.store, "own/x", task_ref="T-012"))
        self.assertIsNone(read(self.store, "không/có"))

    def test_new_write_supersedes_open_same_task(self) -> None:
        first = self._write()
        second = self._write()
        other = write(self.store, self.a, "own/x", self.root, {**FIELDS, "task_ref": "T-013"}, now=T0)
        h = read(self.store, "own/x", task_ref="T-012")
        assert h is not None
        self.assertEqual((h.id, h.supersedes), (second, first))
        status = {r["id"]: r["status"] for r in self.store.conn.execute("SELECT id, status FROM handoff")}
        self.assertEqual(status, {first: "superseded", second: "open", other: "open"})

    def test_stale_flags_and_commits_between(self) -> None:
        self._write()
        fresh = read(self.store, "own/x", repo_root=self.root)
        assert fresh is not None
        self.assertFalse(fresh.stale)
        _commit(self.root, "b.txt")
        _commit(self.root, "c.txt")
        (self.root / "PROGRESS.md").write_text("## Đang làm\n- hai\n", encoding="utf-8")
        stale = read(self.store, "own/x", repo_root=self.root)
        assert stale is not None
        self.assertTrue(stale.stale)
        self.assertEqual(len(stale.stale_reasons), 2)
        self.assertEqual([c.split(" ", 1)[1] for c in stale.commits_since], ["thêm c.txt", "thêm b.txt"])

    def test_stale_when_history_rewritten(self) -> None:
        self._write()
        _git(self.root, "checkout", "-q", "--orphan", "moi")
        _commit(self.root, "z.txt")
        stale = read(self.store, "own/x", repo_root=self.root)
        assert stale is not None
        self.assertTrue(stale.stale)
        self.assertEqual(stale.commits_since, ())
        self.assertTrue(any("không tính được" in r for r in stale.stale_reasons))

    def test_accept_once_and_rules(self) -> None:
        hid = self._write()
        with self.assertRaises(HandoffError):
            accept(self.store, self.a, hid)  # tự nhận
        got = accept(self.store, self.b, hid, now=T0)
        self.assertEqual(
            (got.status, got.accepted_by, got.accepted_at), ("accepted", "b", "2026-12-18T10:00:00Z")
        )
        with self.assertRaises(HandoffError):
            accept(self.store, self.c, hid)  # đã nhận
        with self.assertRaises(HandoffError):
            accept(self.store, self.b, 9999)
        with self.assertRaises(HandoffError):
            accept(self.store, 9999, self._write())

    def test_directed_handoff_only_for_target(self) -> None:
        hid = write(self.store, self.a, "own/x", self.root, FIELDS, to_agent="b", now=T0)
        with self.assertRaises(HandoffError):
            accept(self.store, self.c, hid)
        accept(self.store, self.b, hid)
        with self.assertRaises(HandoffError):
            write(self.store, self.a, "own/x", self.root, FIELDS, to_agent="không-có")

    def test_accept_transfers_claims(self) -> None:
        repo_id = self.store.conn.execute("SELECT id FROM repo").fetchone()[0]
        self.store.conn.execute(
            "INSERT INTO claim(repo_id, agent_id, task_ref, path_globs, expires_at) VALUES (?, ?, 'T-012', '[\"src/\"]', 'z')",
            (repo_id, self.a),
        )
        accept(self.store, self.b, self._write(), now=T0)
        rows = self.store.conn.execute(
            "SELECT agent_id, released_at, path_globs FROM claim ORDER BY id"
        ).fetchall()
        self.assertEqual(
            [(r["agent_id"], r["released_at"]) for r in rows],
            [(self.a, "2026-12-18T10:00:00Z"), (self.b, None)],
        )
        self.assertEqual(rows[1]["path_globs"], '["src/"]')

    def test_validation(self) -> None:
        bad: list[dict[str, Any]] = [
            {**FIELDS, "goal": " "},
            {**FIELDS, "state_summary": None},
            {**FIELDS, "goal": "x" * (MAX_TEXT + 1)},
            {**FIELDS, "task_ref": "t-1"},
            {**FIELDS, "task_ref": 5},
            {**FIELDS, "lạ": 1},
            {**FIELDS, "done": "không phải list"},
            {**FIELDS, "done": ["x"] * (MAX_ITEMS + 1)},
            {**FIELDS, "done": [""]},
            {**FIELDS, "done": [3]},
            {**FIELDS, "goal": 3},
            {**FIELDS, "decisions": ["x"]},
            {**FIELDS, "decisions": [{"why": "thiếu what"}]},
            {**FIELDS, "verification": ["x"]},
            {**FIELDS, "verification": [{"cmd": "x", "exit_code": True}]},
            {**FIELDS, "verification": [{"cmd": "x", "exit_code": "0"}]},
        ]
        for fields in bad:
            with self.assertRaises(HandoffError, msg=str(fields)[:60]):
                self._write(fields=fields)
        minimal = {"goal": "g", "state_summary": "s"}
        self._write(fields=minimal)
        with self.assertRaises(HandoffError):
            write(self.store, self.a, "không/có", self.root, FIELDS)
        with self.assertRaises(HandoffError):
            write(self.store, 9999, "own/x", self.root, FIELDS)
        with tempfile.TemporaryDirectory() as plain, self.assertRaises(HandoffError):
            write(self.store, self.a, "own/x", Path(plain), FIELDS)

    def test_search_and_events(self) -> None:
        hid = self._write()
        self.assertEqual([h["ref"] for h in self.store.search("slug chữ thường")], [str(hid)])
        accept(self.store, self.b, hid)
        kinds = [r["kind"] for r in self.store.conn.execute("SELECT kind FROM event ORDER BY seq")]
        self.assertEqual(kinds, ["handoff.written", "handoff.accepted"])


class CommitsBetweenTest(unittest.TestCase):
    def test_rejects_non_sha(self) -> None:
        self.assertIsNone(commits_between(Path("."), "HEAD~1", "HEAD"))
        self.assertIsNone(commits_between(Path("."), "a" * 40, "--output=x"))

    def test_unknown_sha_returns_none(self) -> None:
        with tempfile.TemporaryDirectory() as d:
            self.assertIsNone(commits_between(Path(d), "a" * 40, "b" * 40))


if __name__ == "__main__":
    unittest.main()
