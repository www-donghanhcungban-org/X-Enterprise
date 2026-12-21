"""Nghiệm thu toàn vẹn dữ liệu: NFC ở biên (BASE-DATA-002) và thao tác nhiều bước tất cả-hoặc-không (BASE-DATA-009)."""

from __future__ import annotations

import subprocess
import tempfile
import unicodedata
import unittest
from datetime import UTC, datetime
from pathlib import Path
from unittest.mock import patch

from xmcp import messages
from xmcp.auth import issue_agent
from xmcp.enterprise import administer, initialize, register, workflow
from xmcp.handoff import read, write
from xmcp.repos import add_repo
from xmcp.store import Store

T0 = datetime(2026, 12, 21, 9, 0, tzinfo=UTC)
NFD = unicodedata.normalize("NFD", "Việt Nam đẹp")
NFC = unicodedata.normalize("NFC", NFD)
_ID = ["-c", "user.name=t", "-c", "user.email=t@example.invalid", "-c", "commit.gpgsign=false"]


def counts(store: Store, *tables: str) -> list[int]:
    return [store.conn.execute(f"SELECT COUNT(*) FROM {t}").fetchone()[0] for t in tables]  # noqa: S608 - tên bảng cố định


class HubTest(unittest.TestCase):
    def setUp(self) -> None:
        self.store = Store.open(":memory:")
        self.addCleanup(self.store.close)
        self.a = issue_agent(self.store, "a", "claude-code")[0].id
        self.b = issue_agent(self.store, "b", "codex")[0].id

    def test_message_body_is_stored_as_nfc(self) -> None:
        self.assertNotEqual(NFD, NFC)
        messages.send(self.store, self.a, to=["b"], body=NFD, now=T0)
        (item,) = messages.inbox(self.store, self.b, now=T0)
        self.assertEqual(item.body, NFC)
        self.assertEqual(unicodedata.normalize("NFC", item.body), item.body)

    def test_handoff_text_is_stored_as_nfc(self) -> None:
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            for args in (["init", "-q", "-b", "main"], ["commit", "-q", "--allow-empty", "-m", "x"]):
                subprocess.run(["git", *_ID, "-C", str(root), *args], check=True, capture_output=True)  # noqa: S603, S607 - chương trình và tham số cố định, không qua shell; git có trong PATH của môi trường phát triển
            add_repo(self.store, "own/x", "/x")
            fields = {"goal": NFD, "state_summary": NFD, "done": [NFD]}
            write(self.store, self.a, "own/x", root, fields, now=T0)
            found = read(self.store, "own/x")
        assert found is not None
        self.assertEqual((found.goal, found.state_summary, found.done), (NFC, NFC, [NFC]))

    def test_failure_after_insert_leaves_no_orphan_message(self) -> None:
        before = counts(self.store, "message", "event")
        with patch.object(Store, "append_event", side_effect=RuntimeError("giả lỗi bước cuối")):
            with self.assertRaises(RuntimeError):
                messages.send(self.store, self.a, to=["b"], body="xin chào", now=T0)
        self.assertEqual(counts(self.store, "message", "event"), before)
        self.assertEqual(messages.inbox(self.store, self.b, now=T0), [])
        messages.send(self.store, self.a, to=["b"], body="xin chào", now=T0)  # làm lại được, không bị kẹt
        self.assertEqual(len(messages.inbox(self.store, self.b, now=T0)), 1)

    def test_failure_keeps_previous_open_handoff(self) -> None:
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            for args in (["init", "-q", "-b", "main"], ["commit", "-q", "--allow-empty", "-m", "x"]):
                subprocess.run(["git", *_ID, "-C", str(root), *args], check=True, capture_output=True)  # noqa: S603, S607 - chương trình và tham số cố định, không qua shell; git có trong PATH của môi trường phát triển
            add_repo(self.store, "own/x", "/x")
            fields = {"goal": "một", "state_summary": "s", "task_ref": "T-001"}
            first = write(self.store, self.a, "own/x", root, fields, now=T0)
            before = counts(self.store, "handoff", "event")
            with patch.object(Store, "append_event", side_effect=RuntimeError("giả lỗi")):
                with self.assertRaises(RuntimeError):
                    write(self.store, self.a, "own/x", root, {**fields, "goal": "hai"}, now=T0)
            self.assertEqual(counts(self.store, "handoff", "event"), before)
            current = read(self.store, "own/x")
        assert current is not None
        self.assertEqual((current.id, current.goal, current.status), (first, "một", "open"))


class EnterpriseAtomicTest(unittest.TestCase):
    def setUp(self) -> None:
        self.db = Store.open(":memory:")
        self.addCleanup(self.db.close)
        initialize(self.db)

    def test_register_failure_leaves_no_identity(self) -> None:
        before = counts(self.db, "agent", "xe_principal", "event")
        with (
            patch("xmcp.enterprise._audit", side_effect=RuntimeError("giả lỗi")),
            self.assertRaises(RuntimeError),
        ):
            register(self.db, "ma-coi")
        self.assertEqual(counts(self.db, "agent", "xe_principal", "event"), before)
        register(self.db, "ma-coi")  # tên không bị chiếm bởi bản ghi mồ côi

    def test_task_failure_leaves_no_half_written_task(self) -> None:
        lead, _ = register(self.db, "lead")
        register(self.db, "worker")
        administer(self.db, "lead", "A", "lead")
        administer(self.db, "worker", "A", "engineer")
        before = counts(self.db, "xe_task", "event")
        with (
            patch("xmcp.enterprise._audit", side_effect=RuntimeError("giả lỗi")),
            self.assertRaises(RuntimeError),
        ):
            workflow(self.db, lead, "A", "create", "T1", 0, "worker", "nguồn", "a" * 64, "mục tiêu")
        self.assertEqual(counts(self.db, "xe_task", "event"), before)
        workflow(self.db, lead, "A", "create", "T1", 0, "worker", "nguồn", "a" * 64, "mục tiêu")
        self.assertEqual(counts(self.db, "xe_task")[0], 1)


if __name__ == "__main__":
    unittest.main()
