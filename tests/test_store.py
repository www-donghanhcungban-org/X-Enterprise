"""Kiểm kho SQLite (T-010)."""

from __future__ import annotations

import sqlite3
import tempfile
import threading
import unittest
from pathlib import Path

from xmcp import store as store_module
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

    def _older(self) -> Path:
        """Kho thật ở lược đồ trước, có một AI trong đó."""
        path = Path(self.tmp.name) / "old.db"
        conn = sqlite3.connect(path, isolation_level=None)
        conn.execute("PRAGMA journal_mode = WAL")  # như mọi kho do Store tạo
        for number in range(SCHEMA_VERSION - 1):
            for statement in store_module._split(store_module._MIGRATIONS[number]):
                conn.execute(statement)
        conn.execute(f"PRAGMA user_version = {SCHEMA_VERSION - 1}")
        conn.execute("INSERT INTO agent(name, program, token_hash) VALUES ('cũ', 'codex', 'h')")
        conn.close()
        return path

    def test_only_the_hub_upgrades_an_older_store(self) -> None:
        path = self._older()
        with self.assertRaisesRegex(StoreError, "xmcp serve"):
            Store.open(path)
        conn = sqlite3.connect(path)
        self.addCleanup(conn.close)
        self.assertEqual(conn.execute("PRAGMA user_version").fetchone()[0], SCHEMA_VERSION - 1)
        self.assertEqual(list(path.parent.glob("*.bak")), [])

    def test_upgrade_leaves_a_working_copy_of_the_old_store(self) -> None:
        path = self._older()
        store = Store.open(path, upgrade=True)
        self.addCleanup(store.close)
        self.assertEqual(store.version, SCHEMA_VERSION)
        self.assertEqual(store.conn.execute("SELECT name FROM agent").fetchone()[0], "cũ")
        (copy,) = path.parent.glob("old.db.*")  # cả tệp tạm dở dang cũng không được sót, trừ -wal/-shm
        self.assertEqual(copy.name, f"old.db.v{SCHEMA_VERSION - 1}.bak")
        conn = sqlite3.connect(copy)
        self.addCleanup(conn.close)
        self.assertEqual(conn.execute("PRAGMA user_version").fetchone()[0], SCHEMA_VERSION - 1)
        self.assertEqual(conn.execute("SELECT name FROM agent").fetchone()[0], "cũ")
        self.assertEqual(conn.execute("PRAGMA integrity_check").fetchone()[0], "ok")

    def test_no_copy_means_no_upgrade(self) -> None:
        path = self._older()
        Path(f"{path}.v{SCHEMA_VERSION - 1}.bak").mkdir()  # chỗ của bản sao bị chiếm
        with self.assertRaises(OSError):
            Store.open(path, upgrade=True)
        conn = sqlite3.connect(path)
        self.addCleanup(conn.close)
        self.assertEqual(conn.execute("PRAGMA user_version").fetchone()[0], SCHEMA_VERSION - 1)

    def test_two_hubs_upgrading_together(self) -> None:
        path = self._older()
        problems: list[BaseException] = []

        def upgrade() -> None:
            try:
                Store.open(path, upgrade=True).close()
            except BaseException as exc:
                problems.append(exc)

        threads = [threading.Thread(target=upgrade) for _ in range(4)]
        for thread in threads:
            thread.start()
        for thread in threads:
            thread.join()
        self.assertEqual(problems, [])
        conn = sqlite3.connect(f"{path}.v{SCHEMA_VERSION - 1}.bak")
        self.addCleanup(conn.close)
        self.assertEqual(conn.execute("PRAGMA user_version").fetchone()[0], SCHEMA_VERSION - 1)
        self.assertEqual(list(path.parent.glob("*.tmp")), [])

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


if __name__ == "__main__":
    unittest.main()
