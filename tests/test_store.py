"""Kiểm kho SQLite (T-010)."""

from __future__ import annotations

import sqlite3
import tempfile
import time
import unicodedata
import unittest
from pathlib import Path

from xmcp.store import SCHEMA_VERSION, Store, StoreError


def _agent(store: Store, name: str = "a") -> int:
    cur = store.conn.execute(
        "INSERT INTO agent(name, program, token_hash) VALUES (?, 'claude-code', 'h')", (name,)
    )
    assert cur.lastrowid is not None
    return cur.lastrowid


_MSG = "INSERT INTO message(thread_id, from_agent, kind, body, created_at) VALUES (1, ?, ?, 'x', 't')"


class StoreTest(unittest.TestCase):
    def setUp(self) -> None:
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.path = Path(self.tmp.name) / "sub" / "hub.db"
        self.store = Store.open(self.path)
        self.addCleanup(self.store.close)

    def test_creates_file_with_wal_and_version(self) -> None:
        self.assertTrue(self.path.exists())
        self.assertEqual(self.store.conn.execute("PRAGMA journal_mode").fetchone()[0], "wal")
        self.assertEqual(self.store.version, SCHEMA_VERSION)

    def test_reopen_is_idempotent(self) -> None:
        aid = _agent(self.store)
        self.store.close()
        again = Store.open(self.path)
        self.addCleanup(again.close)
        self.assertEqual(again.version, SCHEMA_VERSION)
        self.assertEqual(again.conn.execute("SELECT id FROM agent").fetchone()[0], aid)

    def test_newer_schema_rejected(self) -> None:
        self.store.conn.execute(f"PRAGMA user_version = {SCHEMA_VERSION + 1}")
        self.store.close()
        with self.assertRaises(StoreError):
            Store.open(self.path)

    def test_memory_store(self) -> None:
        mem = Store.open(":memory:")
        self.addCleanup(mem.close)
        self.assertEqual(mem.version, SCHEMA_VERSION)

    def test_transaction_rolls_back_on_error(self) -> None:
        with self.assertRaises(RuntimeError), self.store.transaction():
            _agent(self.store)
            raise RuntimeError("hỏng giữa chừng")
        self.assertEqual(self.store.conn.execute("SELECT COUNT(*) FROM agent").fetchone()[0], 0)

    def test_transaction_commits(self) -> None:
        with self.store.transaction():
            _agent(self.store)
        self.assertEqual(self.store.conn.execute("SELECT COUNT(*) FROM agent").fetchone()[0], 1)

    def test_constraints(self) -> None:
        _agent(self.store, "dup")
        with self.assertRaises(sqlite3.IntegrityError):
            _agent(self.store, "dup")  # tên trùng
        with self.assertRaises(sqlite3.IntegrityError):
            self.store.conn.execute(_MSG, (999, "note"))  # khoá ngoại
        aid = _agent(self.store, "b")
        with self.assertRaises(sqlite3.IntegrityError):
            self.store.conn.execute(_MSG, (aid, "bậy"))  # kind lạ
        self.store.conn.execute(_MSG, (aid, "note"))

    def test_event_is_append_only(self) -> None:
        seq = self.store.append_event("a", "msg.sent", "m1", "2026-12-18T00:00:00Z", "nội dung")
        self.assertEqual(seq, 1)
        with self.assertRaises(sqlite3.DatabaseError):
            self.store.conn.execute("UPDATE event SET body = 'sửa' WHERE seq = 1")
        with self.assertRaises(sqlite3.DatabaseError):
            self.store.conn.execute("DELETE FROM event WHERE seq = 1")

    def test_search_finds_text_and_handles_empty(self) -> None:
        self.store.index_text("message", "1", "bàn giao việc cho Codex")
        self.store.index_text("handoff", "2", "sửa lỗi đường dẫn WSL")
        hits = self.store.search("Codex")
        self.assertEqual([(h["kind"], h["ref"]) for h in hits], [("message", "1")])
        self.assertEqual(self.store.search("không có"), [])

    def test_search_treats_query_as_literal(self) -> None:
        self.store.index_text("message", "1", "tìm AND thấy")
        for q in ('"', "NEAR(", "a OR", "*", "tìm AND"):  # cú pháp FTS không được làm lỗi
            self.store.search(q)
        self.assertEqual(len(self.store.search("tìm AND")), 1)
        self.assertEqual(len(self.store.search("tìm", limit=0)), 1)  # trần tối thiểu 1
        self.store.index_text("message", "2", 'cỡ a"b nối')
        for q in ("tìm\0thấy", 'a"b', "nối cỡ", unicodedata.normalize("NFD", "nối")):
            self.assertEqual(len(self.store.search(q)), 1, q)

    def test_a_pasted_table_row_does_not_hang_the_hub(self) -> None:
        for i in range(10):
            self.store.index_text("message", str(i), "0 1 " * 2000)
        started = time.monotonic()
        self.assertEqual(len(self.store.search("0 " * 100 + "1 0 1")), 10)
        self.assertLess(time.monotonic() - started, 5)


if __name__ == "__main__":
    unittest.main()
