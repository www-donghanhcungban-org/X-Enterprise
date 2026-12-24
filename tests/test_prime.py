"""Kiểm prime, repo_list, search (T-016)."""

from __future__ import annotations

import re
import subprocess
import tempfile
import unittest
from datetime import UTC, datetime
from pathlib import Path
from unittest import mock

from xmcp import handoff, messages
from xmcp.auth import issue_agent
from xmcp.repo_reader import GitState
from xmcp.repos import add_repo
from xmcp.store import Store
from xmcp.tools import (
    DATA_NOTICE,
    HARD_MAX_CHARS,
    MIN_MAX_CHARS,
    ToolError,
    active_claims,
    prime,
    repo_list,
    search,
    unread_count,
)

T0 = datetime(2026, 12, 18, 10, 0, 0, tzinfo=UTC)
_ID = ["-c", "user.name=t", "-c", "user.email=t@example.invalid", "-c", "commit.gpgsign=false"]


def _git(root: Path, *args: str) -> None:
    subprocess.run(["git", *_ID, "-C", str(root), *args], capture_output=True, check=True)  # noqa: S603, S607 - chương trình và tham số cố định, không qua shell; git có trong PATH của môi trường phát triển


class ToolsTest(unittest.TestCase):
    def setUp(self) -> None:
        self.store = Store.open(":memory:")
        self.addCleanup(self.store.close)
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.root = Path(self.tmp.name)
        _git(self.root, "init", "-q", "-b", "main")
        (self.root / "PROGRESS.md").write_text(
            "## Đang làm\n- việc một\n\n## Tiếp theo\n1. việc hai\n", encoding="utf-8"
        )
        _git(self.root, "add", "PROGRESS.md")
        _git(self.root, "commit", "-q", "-m", "đầu")
        self.repo = add_repo(self.store, "own/x", "/x")
        self.a = issue_agent(self.store, "a", "claude-code")[0].id
        self.b = issue_agent(self.store, "b", "codex")[0].id
        self.c = issue_agent(self.store, "c", "antigravity")[0].id

    def _claim(self, agent: int, expires: str = "2099-01-01T00:00:00Z", released: str | None = None) -> None:
        self.store.conn.execute(
            "INSERT INTO claim(repo_id, agent_id, task_ref, path_globs, expires_at, released_at) VALUES (?, ?, 'T-1', '[\"src/\"]', ?, ?)",
            (self.repo.id, agent, expires, released),
        )

    def test_prime_empty_repo_context(self) -> None:
        text = prime(self.store, self.b, "own/x", root=self.root, now=T0)
        for part in (
            "## Tin chưa xác nhận\n(không có)",
            "(không có)",
            "(không ai giữ)",
            "nhánh main @",
            "- việc một",
            "1. việc hai",
            DATA_NOTICE,
            "[chưa đọc: 0]",
        ):
            self.assertIn(part, text)

    def test_prime_shows_messages_handoff_claims(self) -> None:
        messages.send(self.store, self.a, to=["b"], body="xin chào b", repo="own/x", task_ref="T-012", now=T0)
        messages.send(self.store, self.a, to=["b"], body="tin repo khác không có repo", now=T0)
        handoff.write(
            self.store,
            self.a,
            "own/x",
            self.root,
            {"goal": "mục tiêu M", "state_summary": "tình trạng S", "next_steps": ["làm N"]},
            to_agent="b",
            now=T0,
        )
        self._claim(self.a)
        text = prime(self.store, self.b, "own/x", root=self.root, now=T0)
        self.assertIn("xin chào b", text)
        self.assertNotIn("tin repo khác", text)  # tin không gắn repo này không vào prime
        self.assertIn("mục tiêu: mục tiêu M", text)
        self.assertIn("việc kế: làm N", text)
        self.assertNotIn("cần người:", text)  # danh sách rỗng không in dòng trống
        self.assertIn("a T-1", text)
        self.assertIn("[chưa đọc: 1]", text)  # tin thứ hai chưa đọc, tin repo đã được đánh dấu đọc

    def test_prime_flags_stale_handoff(self) -> None:
        handoff.write(self.store, self.a, "own/x", self.root, {"goal": "g", "state_summary": "s"}, now=T0)
        (self.root / "f.txt").write_text("f", encoding="utf-8")
        _git(self.root, "add", "f.txt")
        _git(self.root, "commit", "-q", "-m", "chen giữa")
        text = prime(self.store, self.b, "own/x", root=self.root, now=T0)
        self.assertIn("⚠ CŨ", text)
        self.assertIn("chen giữa", text)

    def test_prime_accepted_handoff_not_shown_as_open(self) -> None:
        hid = handoff.write(
            self.store, self.a, "own/x", self.root, {"goal": "g", "state_summary": "s"}, now=T0
        )
        handoff.accept(self.store, self.b, hid, now=T0)
        self.assertIn(
            "## Bàn giao đang mở\n(không có)", prime(self.store, self.b, "own/x", root=self.root, now=T0)
        )

    def test_prime_degraded_inputs(self) -> None:
        with tempfile.TemporaryDirectory() as plain:
            text = prime(self.store, self.b, "own/x", root=Path(plain), now=T0)
        self.assertIn("không đọc được repo", text)
        self.assertIn("thư mục không phải git repo", text)  # nêu lý do, không chỉ báo chung
        self.assertIn("## PROGRESS.md\n(không có)", text)
        with self.assertRaises(ToolError):
            prime(self.store, self.b, "không/có", root=self.root)

    def test_prime_says_when_dirty_files_are_unknown(self) -> None:
        state = GitState(True, "main", "a" * 40, "a" * 40, error="git không trả lời sau 5 giây")
        with mock.patch("xmcp.repo_reader.read_git", return_value=state):
            text = prime(self.store, self.b, "own/x", root=self.root, now=T0)
        self.assertIn("file bẩn: không rõ (git không trả lời sau 5 giây)", text)
        self.assertNotIn("file bẩn: 0", text)

    def test_prime_warns_when_checkout_is_behind_main(self) -> None:
        self.assertNotIn("PROGRESS.md dưới đây", prime(self.store, self.b, "own/x", root=self.root, now=T0))
        _git(self.root, "branch", "feat/cu")
        (self.root / "f.txt").write_text("f", encoding="utf-8")
        _git(self.root, "add", "f.txt")
        _git(self.root, "commit", "-q", "-m", "main đi tiếp")
        _git(self.root, "checkout", "-q", "feat/cu")
        text = prime(self.store, self.b, "own/x", root=self.root, now=T0)
        self.assertIn("thiếu 1 commit của main", text)
        self.assertIn("PROGRESS.md dưới đây có thể đã cũ", text)

    def test_prime_respects_cap_and_keeps_footer(self) -> None:
        messages.send(self.store, self.a, to=["b"], body="đ" * 3000, repo="own/x", now=T0)
        (self.root / "PROGRESS.md").write_text("## Đang làm\n" + "p" * 3500 + "\n", encoding="utf-8")
        text = prime(self.store, self.b, "own/x", root=self.root, max_chars=MIN_MAX_CHARS, now=T0)
        self.assertLessEqual(len(text), MIN_MAX_CHARS)
        self.assertTrue(text.rstrip().endswith(DATA_NOTICE))
        self.assertIn("đã cắt", text)
        big = prime(self.store, self.b, "own/x", root=self.root, max_chars=10**9, now=T0)
        self.assertLessEqual(len(big), HARD_MAX_CHARS)

    def test_long_message_does_not_push_out_the_rest(self) -> None:
        long = messages.send(
            self.store, self.a, to=["b"], body="đ" * 8000, repo="own/x", importance=2, now=T0
        )
        for i in range(20):
            messages.send(self.store, self.a, to=["b"], body=f"tin {i} " + "x" * 250, repo="own/x", now=T0)
        handoff.write(
            self.store, self.a, "own/x", self.root, {"goal": "MỤC-TIÊU", "state_summary": "s"}, now=T0
        )
        text = prime(self.store, self.b, "own/x", root=self.root, now=T0)
        for part in (
            "MỤC-TIÊU",
            "## Đang giữ",
            "## Git",
            "## PROGRESS.md",
            "tin chưa hiện",
            "đọc đủ bằng msg_inbox",
        ):
            self.assertIn(part, text)
        read = {
            r[0] for r in self.store.conn.execute("SELECT message_id FROM delivery WHERE read_at IS NOT NULL")
        }
        self.assertNotIn(long, read)  # mới thấy phần đầu thì chưa phải đã đọc
        self.assertEqual(len(read), len(re.findall(r": tin \d", text)))

    def test_long_handoff_does_not_push_out_the_rest(self) -> None:
        self._claim(self.a)
        fields = {"goal": "g", "state_summary": "s" * 4000, "next_steps": ["việc kế " + "x" * 900] * 5}
        handoff.write(self.store, self.a, "own/x", self.root, fields)
        (self.root / "PROGRESS.md").write_text("## Đang làm\n- việc khác\n", encoding="utf-8")
        text = prime(self.store, self.b, "own/x", root=self.root, now=T0)
        self.assertLessEqual(len(text), 6000)
        for part in ("⚠ CŨ: ", "- a T-1", "nhánh main @", "- việc khác"):
            self.assertIn(part, text)

    def test_search_needs_every_word_but_not_the_phrase(self) -> None:
        messages.send(self.store, self.a, to=["b"], body="sửa đường dẫn cho repo WSL", now=T0)
        messages.send(self.store, self.a, to=["c"], body="đường khác tới WSL", now=T0)
        self.assertIn("sửa", search(self.store, self.b, "WSL đường"))
        self.assertNotIn("tới", search(self.store, self.b, "WSL đường"))  # tin gửi cho người khác
        self.assertIn("tới", search(self.store, self.a, "WSL đường"))
        self.assertIn("không có kết quả", search(self.store, self.b, "WSL vắng"))
        self.assertIn("không có kết quả", search(self.store, self.b, "?! \0"))

    def test_active_claims_ignore_expired_and_released(self) -> None:
        self._claim(self.a, expires="2020-01-01T00:00:00Z")
        self._claim(self.a, released="2026-01-01T00:00:00Z")
        self._claim(self.b)
        self.assertEqual([c["name"] for c in active_claims(self.store, self.repo.id, now=T0)], ["b"])
        self.assertEqual(len(active_claims(self.store, self.repo.id)), 1)

    def test_repo_list(self) -> None:
        empty = Store.open(":memory:")
        self.addCleanup(empty.close)
        self.assertIn("(chưa có repo nào)", repo_list(empty, 1))
        handoff.write(self.store, self.a, "own/x", self.root, {"goal": "g", "state_summary": "s"}, now=T0)
        self._claim(self.a)
        add_repo(self.store, "own/y", "/y", has_xt=True, source="ai-launch")
        text = repo_list(self.store, self.b, now=T0)
        self.assertIn("- own/x (thu-cong) xt=không bàn giao mở=1 claim=1", text)
        self.assertIn("- own/y (ai-launch) xt=có bàn giao mở=0 claim=0", text)
        self.assertIn("[chưa đọc: 0]", text)

    def test_search_only_returns_own_messages(self) -> None:
        messages.send(self.store, self.a, to=["b"], body="bí mật của a gửi b: mật khẩu cá heo", now=T0)
        handoff.write(
            self.store,
            self.a,
            "own/x",
            self.root,
            {"goal": "cá heo trong bàn giao", "state_summary": "s"},
            now=T0,
        )
        for who, expect_message in ((self.a, True), (self.b, True), (self.c, False)):
            text = search(self.store, who, "cá heo")
            self.assertEqual("message #" in text, expect_message, who)
            self.assertIn("handoff #", text)  # bàn giao cả hub thấy
        self.assertIn("(không có kết quả)", search(self.store, self.a, "không tồn tại"))

    def test_search_validation_limit_and_cap(self) -> None:
        with self.assertRaises(ToolError):
            search(self.store, self.a, "   ")
        for i in range(5):
            messages.send(
                self.store, self.a, to=["b"], body=f"từ khoá chung số {i}", now=T0.replace(second=i)
            )
        self.assertEqual(search(self.store, self.a, "từ khoá chung", limit=2).count("- message #"), 2)
        self.assertEqual(search(self.store, self.a, "từ khoá chung", limit=0).count("- message #"), 1)
        self.assertLessEqual(
            len(search(self.store, self.a, "từ khoá chung", max_chars=MIN_MAX_CHARS)), MIN_MAX_CHARS
        )

    def test_prime_lists_every_open_handoff(self) -> None:
        def write(task: str, goal: str) -> int:
            fields = {"task_ref": task, "goal": goal, "state_summary": "s"}
            return handoff.write(self.store, self.a, "own/x", self.root, fields, to_agent="c", now=T0)

        first = write("T-001", "việc cũ\n" + "x" * 3000)
        middle = write("T-002", "việc giữa")
        last = write("T-003", "việc mới")
        text = prime(self.store, self.c, "own/x", root=self.root, now=T0)
        self.assertIn(f"Bàn giao đang mở #{last} ", text)
        self.assertIn(f"#{middle} T-002 cho c: việc giữa", text)
        self.assertIn(f"#{first} T-001 cho c: việc cũ xxx", text)
        self.assertIn("handoff_read với handoff_id", text)  # bản không mã việc chỉ gọi được bằng số
        self.assertLess(len(text), 3000)  # mục tiêu dài của bản khác chỉ hiện phần đầu
        # Nhận bản mới nhất thì các bản còn mở vẫn phải hiện.
        handoff.accept(self.store, self.c, last, now=T0)
        text = prime(self.store, self.c, "own/x", root=self.root, now=T0)
        self.assertIn(f"Bàn giao đang mở #{middle} ", text)
        self.assertIn(f"#{first} T-001", text)
        self.assertNotIn("việc mới", text)

    def test_many_open_handoffs_stay_within_the_cap(self) -> None:
        for number in range(1, 15):
            fields = {"task_ref": f"T-{number}", "goal": "g" * 500, "state_summary": "s" * 3000}
            handoff.write(self.store, self.a, "own/x", self.root, fields, now=T0)
        for cap in (MIN_MAX_CHARS, 6000):
            text = prime(self.store, self.b, "own/x", root=self.root, now=T0, max_chars=cap)
            self.assertLessEqual(len(text), cap)
        self.assertIn("Còn mở", text)
        self.assertIn("## Đang giữ", text)
        self.assertRegex(text, r"còn \d+ bản nữa")

    def test_unread_count(self) -> None:
        self.assertEqual(unread_count(self.store, self.b), 0)
        mid = messages.send(self.store, self.a, to=["b"], body="x", now=T0)
        self.assertEqual(unread_count(self.store, self.b), 1)
        messages.ack(self.store, self.b, mid)
        self.assertEqual(unread_count(self.store, self.b), 0)


if __name__ == "__main__":
    unittest.main()
