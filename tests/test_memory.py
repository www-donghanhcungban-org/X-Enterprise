import sqlite3
import sys
import tempfile
import unicodedata
import unittest
from concurrent.futures import ThreadPoolExecutor
from contextlib import closing
from datetime import UTC, datetime, timedelta
from pathlib import Path
from unittest.mock import patch

from xmcp import memory
from xmcp.cli import main


class LongTermTest(unittest.TestCase):
    def test_register_conflict_and_missing_source(self) -> None:
        folder = self.root / "Site"
        folder.mkdir()
        scope = "projects/Site"
        with self.assertRaisesRegex(ValueError, "Sai thư mục"):
            self.owner.register(scope, self.root)
        self.owner.register(scope, folder)
        alternate = self.root / "other/Site"
        alternate.mkdir(parents=True)
        with self.assertRaisesRegex(ValueError, "nơi khác"):
            self.owner.register(scope, alternate)
        with self.assertRaisesRegex(ValueError, "Không đọc được nguồn"):
            self.owner.propose(scope, "item", "value", "file:DU-AN.md")
        self.assertEqual(self.owner.history(scope), [])

    def test_owner_can_distinguish_unknown_scope_from_empty_results(self) -> None:
        with self.assertRaises(memory.ScopeUnavailable):
            self.owner.recall("projects/Unknown")
        self.assertEqual(self.ai.recall("projects/Unknown"), [])
        for topic in ("first", "second"):
            number = self.owner.propose("global", topic, "value", "R1")
            self.owner.review("global", number, "approve")
        self.assertEqual(len(self.owner.recall("global", limit=1)), 1)
        self.assertEqual(len(self.owner.recall("global", limit=2)), 2)

    def test_missing_or_mismatched_vault(self) -> None:
        snap = self.owner.backup("office", self.root / "backup")
        target = self.root / (snap.name.split("-")[0] + ".sqlite")
        with closing(sqlite3.connect(target)) as db:
            db.execute("UPDATE vault SET marker='unrelated'")
            db.commit()
        with self.assertRaisesRegex(ValueError, "không khớp"):
            self.owner.recall("office")
        target.rename(target.with_suffix(".saved"))
        with self.assertRaisesRegex(ValueError, "Thiếu kho"):
            self.owner.recall("office")
        self.owner.restore("office", snap)
        self.assertEqual(self.owner.history("office"), [])

    def test_restore_refuses_unsafe_target_and_journal(self) -> None:
        snap = self.owner.backup("global", self.root / "backup")
        target = self.root / (snap.name.split("-")[0] + ".sqlite")
        before = target.read_bytes()
        with (
            patch.object(Path, "is_symlink", return_value=True),
            self.assertRaisesRegex(ValueError, "Đường dẫn"),
        ):
            self.owner.restore("global", snap)
        journal = Path(str(target) + "-journal")
        journal.touch()
        with self.assertRaisesRegex(ValueError, "nhật ký"):
            self.owner.restore("global", snap)
        self.assertTrue(journal.exists())
        self.assertEqual(target.read_bytes(), before)

    def test_restore_checks_snapshot_before_replacing_vault(self) -> None:
        snap = self.owner.backup("global", self.root / "backup")
        target = self.root / (snap.name.split("-")[0] + ".sqlite")
        before = target.read_bytes()
        connect = sqlite3.connect

        class FailedCheck(sqlite3.Connection):
            def execute(self, sql: str, parameters: object = (), /) -> sqlite3.Cursor:
                if sql == "PRAGMA quick_check":
                    return super().execute("SELECT 'integrity error'")
                raise AssertionError(sql)

        def open_db(database: str, *, uri: bool, timeout: float) -> sqlite3.Connection:
            factory = FailedCheck if database.endswith("?mode=ro") else sqlite3.Connection
            return connect(database, uri=uri, factory=factory, timeout=timeout)

        with patch.object(sqlite3, "connect", open_db), self.assertRaisesRegex(ValueError, "bị hỏng"):
            self.owner.restore("global", snap)
        self.assertEqual(target.read_bytes(), before)
        self.assertEqual(self.owner.history("global"), [])

    def test_windows_sealed(self) -> None:
        if sys.platform == "win32":
            text = "TESTSECRETCONTENTS_99252"
            n = self.owner.propose("global", "example", text, "doc")
            self.owner.review("global", n, "approve")
            self.owner.backup("global", self.root / "snap")
            self.assertIn(text, self.owner.recall("global", text)[0])
            for path in self.root.rglob("*.sqlite"):
                raw = path.read_bytes().lower()
                self.assertNotIn(text.lower().encode(), raw)

    def setUp(self) -> None:
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.owner = memory.Memory(self.root)
        for scope in ("global", "office", "projects/A", "projects/B"):
            self.owner.register(scope)
        self.ai = memory.Memory(self.root, "a")

    def test_isolation_and_lifecycle(self) -> None:
        owner = self.owner
        self.assertEqual(self.ai.recall("global"), [])
        with self.assertRaises(ValueError):
            self.ai.propose("projects/A", "x", "y", "z")
        for scope, body in zip(
            ("global", "office", "projects/A", "projects/B"),
            ("method", "sheet", "Ø42 đệ trình 12 mm", "private"),
            strict=True,
        ):
            owner.grant(scope, "a", "propose" if scope != "projects/B" else "none")
            n = owner.propose(scope, "rule", body, "R01")
            self.assertEqual(owner.recall(scope), [])
            owner.review(scope, n, "approve")
        self.assertEqual(len(self.ai.context("projects/A", office=True)), 3)
        self.assertEqual(len(self.ai.recall("projects/A", "D42 de trinh")), 1)
        self.assertEqual(self.ai.recall("projects/A", "DN42"), [])
        self.assertEqual(self.ai.recall("projects/B"), [])
        self.assertEqual(self.ai.recall("global", "private"), [])
        n = self.ai.propose("projects/A", "rule", "Ø42 15 mm", "R02", 1)
        self.assertEqual(n, self.ai.propose("projects/A", "rule", "Ø42 15 mm", "R02", 1))
        other = self.ai.propose("projects/A", "rule", "Ø42 16 mm", "R03", 1)
        with self.assertRaises(ValueError):
            self.ai.review("projects/A", n, "approve")
        owner.review("projects/A", n, "approve")
        with self.assertRaises(ValueError):
            owner.review("projects/A", other, "approve")
        owner.review("projects/A", other, "reject")
        self.assertEqual(self.ai.recall("projects/A", "12"), [])
        self.assertIn("15 mm", self.ai.recall("projects/A")[0])
        owner.review("projects/A", n, "withdraw")
        self.assertEqual(self.ai.recall("projects/A"), [])
        self.assertEqual(len(owner.history("projects/A")), 3)

    def test_cli(self) -> None:
        args = ["--db", str(self.root / "hub.db"), "memory"]
        self.assertEqual(main([*args, "init", "global"]), 0)
        self.assertEqual(main([*args, "propose", "global", "term", "Dữ liệu mẫu", "S1"]), 0)
        self.assertEqual(main([*args, "approve", "global", "1"]), 0)
        self.assertEqual(main([*args, "history", "global"]), 0)
        self.assertEqual(main([*args, "recall", "global", "mau"]), 0)
        self.assertEqual(main([*args, "grant", "global", "missing", "propose"]), 2)

    def test_file_change_and_permissions(self) -> None:
        folder = self.root / "Site"
        folder.mkdir()
        name = "projects/Site"
        source = folder / "DU-AN.md"
        source.write_text("r1")
        self.owner.register(name, folder)
        self.owner.register(name, folder)
        self.owner.grant(name, "a", "read")
        with self.assertRaises(ValueError):
            self.ai.propose(name, "item", "value", "source")
        n = self.owner.propose(name, "item", "value", "file:DU-AN.md#1")
        self.owner.review(name, n, "approve")
        self.assertTrue(self.ai.recall(name))
        self.owner.grant(name, "a", "none")
        self.assertFalse(self.ai.recall(name))
        n2 = self.owner.propose(name, "item", "new", "file:DU-AN.md#1", n)
        source.write_text("r2")
        self.assertFalse(self.owner.recall(name))
        with self.assertRaises(ValueError):
            self.owner.review(name, n2, "approve")
        for value in ("file:../secret", "password=abcdef", "xmcp_fake"):
            with self.assertRaises(ValueError):
                self.owner.propose(name, "another", "data", value)

    def test_retries_preserve_backup_and_topic_identity(self) -> None:
        topic = "Quạt"
        nfd = unicodedata.normalize("NFD", topic)
        self.owner.grant("global", "a", "read")
        i = self.owner.propose("global", nfd, "model", "R1")
        self.owner.review("global", i, "approve")
        snap = self.owner.backup("global", self.root / "backup")
        self.assertEqual(self.owner.propose("global", topic, "model", "R1"), i)
        self.owner.grant("global", "a", "read")
        self.owner.restore("global", snap)
        with self.assertRaises(ValueError):
            self.owner.propose("global", nfd, "new", "R2")
        self.assertEqual(self.owner.history("global")[0]["topic"], topic)

    def test_restore(self) -> None:
        n = self.owner.propose("global", "topic", "value", "R1")
        self.owner.review("global", n, "approve")
        snap = self.owner.backup("global", self.root / "backup")
        self.owner.restore("global", snap)
        self.assertTrue(self.owner.recall("global"))
        self.owner.review("global", n, "withdraw")
        with self.assertRaises(ValueError):
            self.owner.restore("global", snap)
        self.assertFalse(self.owner.recall("global"))

    def test_corrupt_destination_and_read_failure(self) -> None:
        self.owner.grant("global", "a", "read")
        n = self.owner.propose("global", "Quạt", "Ø21,5", "R1")
        self.owner.review("global", n, "approve")
        self.assertFalse(self.ai.recall("global", "D21"))
        self.assertTrue(self.ai.recall("global", "D21.5"))
        with patch("xmcp.memory.protect", side_effect=ValueError("DPAPI")), self.assertRaises(ValueError):
            self.ai.recall("global")
        snap = self.owner.backup("global", self.root / "backup")
        target = self.root / (snap.name.split("-")[0] + ".sqlite")
        self.assertTrue(target.is_file())
        target.write_bytes(b"not a sqlite file")
        with patch("xmcp.memory.protect", side_effect=ValueError("DPAPI")), self.assertRaises(ValueError):
            self.owner.restore("global", snap)
        self.assertEqual(target.read_bytes(), b"not a sqlite file")
        self.owner.restore("global", snap)
        self.assertTrue(self.ai.recall("global", "Quạt"))

    def test_topic_case_and_integer_boundary(self) -> None:
        drawing = self.owner.propose("office", "Hồ sơ", "Xem D21.dwg", "R1")
        self.owner.review("office", drawing, "approve")
        self.assertTrue(self.owner.recall("office", "D21"))
        i = self.owner.propose("global", "Quạt", "model", "R1")
        self.owner.review("global", i, "approve")
        with self.assertRaises(ValueError):
            self.owner.propose("global", "QUẠT", "khác", "R2")
        with self.assertRaises(ValueError):
            self.owner.propose("global", "x", "y", "z", base=2**63)
        with self.assertRaises(ValueError):
            self.owner.review("global", 2**63, "approve")
        updated = self.owner.propose("global", "QUẠT", "khác", "R2", base=i)
        self.owner.review("global", updated, "approve")
        self.assertEqual(len(self.owner.recall("global")), 1)

    def test_limits_and_expiry(self) -> None:
        with self.assertRaises(ValueError):
            self.owner.register("projects/../B")
        with self.assertRaises(ValueError):
            self.owner.grant("global", "a", "approve")
        with self.assertRaises(ValueError):
            self.owner.propose("global", "", "", "")
        with self.assertRaises(ValueError):
            self.owner.propose("global", "term", "body", "S1", expires="2000-01-01")
        with self.assertRaises(ValueError):
            self.owner.recall("global", "*")
        with self.assertRaises(ValueError):
            self.owner.review("global", 5, "approve")
        end = datetime.now(UTC) + timedelta(days=1)
        n = self.owner.propose("global", "term", "body", "S1", expires=end.isoformat())
        self.owner.review("global", n, "approve")
        with patch("xmcp.memory.now", return_value=end.isoformat()):
            self.assertEqual(self.owner.recall("global"), [])

    def test_agent_cannot_tell_which_scopes_exist(self) -> None:
        def answer(agent: memory.Memory, scope: str) -> str:
            with self.assertRaises(memory.ScopeUnavailable) as caught:
                agent.propose(scope, "x", "y", "z")
            return str(caught.exception)

        hidden, missing = answer(self.ai, "projects/A"), answer(self.ai, "projects/KhongCo")
        self.assertEqual(hidden, missing)
        self.owner.grant("projects/A", "a", "read")  # chỉ đọc được thì đã biết phạm vi có thật
        self.assertEqual(answer(self.ai, "projects/A"), missing)
        self.assertEqual(answer(memory.Memory(self.root / "trong", "a"), "global"), missing)
        self.assertIn("Chưa đăng ký", answer(self.owner, "projects/KhongCo"))  # chủ máy vẫn thấy lý do thật

    def test_conflict_names_the_current_base(self) -> None:
        """Nguồn đổi thì dữ kiện biến khỏi `recall`, nên lỗi xung đột là nơi duy nhất cho biết bản nền."""
        folder = self.root / "Site"
        folder.mkdir()
        (folder / "DU-AN.md").write_text("r1", encoding="utf-8")
        self.owner.register("projects/Site", folder)
        self.owner.grant("projects/Site", "a", "propose")
        first = self.ai.propose("projects/Site", "bơm", "2 máy", "file:DU-AN.md")
        self.owner.review("projects/Site", first, "approve")
        (folder / "DU-AN.md").write_text("r2", encoding="utf-8")
        self.assertEqual(self.ai.recall("projects/Site"), [])
        with self.assertRaisesRegex(ValueError, f"#{first}"):
            self.ai.propose("projects/Site", "bơm", "3 máy", "file:DU-AN.md")
        self.assertTrue(self.ai.propose("projects/Site", "bơm", "3 máy", "file:DU-AN.md", first))
        with self.assertRaisesRegex(ValueError, "base=0"):
            self.ai.propose("projects/Site", "quạt", "1 máy", "file:DU-AN.md", 7)

    def test_race(self) -> None:
        one, two = [self.owner.propose("office", "term", value, "S1") for value in ("first", "second")]

        def approve(i: int) -> bool:
            try:
                self.owner.review("office", i, "approve")
                return True
            except ValueError:
                return False

        with ThreadPoolExecutor(max_workers=2) as pool:
            self.assertEqual(sum(pool.map(approve, (one, two))), 1)
        self.assertEqual(len(self.owner.recall("office")), 1)
