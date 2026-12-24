"""Nghiệm thu giao dịch với kho độc lập, không dùng danh tính thật."""

import io
import json
import socket
import sqlite3
import tempfile
import unicodedata
import unittest
from concurrent.futures import ThreadPoolExecutor
from contextlib import closing, redirect_stderr
from datetime import UTC, datetime, timedelta
from pathlib import Path
from threading import Barrier
from unittest.mock import patch

from xmcp.auth import AuthError, authenticate
from xmcp.enterprise import administer, initialize, register, workflow
from xmcp.server import build_app
from xmcp.store import SCHEMA_VERSION, Store
from xmcp.xe import main

SHA = "a" * 64


class EnterpriseTest(unittest.TestCase):
    def setUp(self) -> None:
        self.db = db = Store.open(":memory:")
        self.addCleanup(db.close)
        initialize(db)
        initialize(db)
        self.lead, _ = register(db, "lead")
        self.owner, _ = register(db, "owner")
        self.bot, self.token = register(db, "bot", "owner")
        self.review, _ = register(db, "review")
        self.other, _ = register(db, "other")
        for name, role in (
            ("lead", "lead"),
            ("owner", "engineer"),
            ("bot", "engineer"),
            ("review", "reviewer"),
        ):
            administer(db, name, "A", role)
        administer(db, "other", "B", "lead")
        self.assertEqual(workflow(db, self.lead, "A", "create", "T", 0, "bot", "dwg:1", SHA, "kiểm tra"), "1")
        self.assertEqual(workflow(db, self.lead, "A", "ready", "T", 1), "2")

    def test_scope(self) -> None:
        db = self.db
        self.assertEqual(set(build_app(db).apps), {"/mcp"})
        for action in ("list", "search", "read", "claim", "submit", "withdraw"):
            with self.assertRaises(ValueError):
                workflow(db, self.other, "A", action, "T", 2)
        self.assertEqual(workflow(db, self.other, "B", "list"), "[]")
        workflow(db, self.lead, "A", "create", "U", 0, "owner", "sheet:1", SHA, "khác")
        self.assertEqual([t["code"] for t in json.loads(workflow(db, self.bot, "A", "list"))], ["T"])
        self.assertEqual(workflow(db, self.bot, "A", "read", "U"), "[]")
        self.assertEqual(authenticate(db, self.token), self.bot)
        administer(db, "owner")
        with self.assertRaises(AuthError):
            authenticate(db, self.token)
        with self.assertRaises(ValueError):
            workflow(db, self.bot, "A", "list")

    def test_expiry(self) -> None:
        db = self.db
        start = datetime.now(UTC)
        end = start + timedelta(minutes=15)
        self.assertEqual(workflow(db, self.bot, "A", "claim", "T", 2, now=start), "3")
        for version in (2, 3):
            with self.assertRaises(ValueError):
                workflow(db, self.bot, "A", "claim", "T", version, now=start)
        with self.assertRaises(ValueError):
            workflow(db, self.bot, "A", "submit", "T", 3, digest=SHA, text="old", now=end)
        self.assertEqual(workflow(db, self.bot, "A", "claim", "T", 3, now=end), "4")
        with self.assertRaises(ValueError):
            workflow(db, self.bot, "A", "submit", "T", 3, digest=SHA, text="old", now=end)
        with self.assertRaises(ValueError):
            workflow(db, self.bot, "A", "list", now=start + timedelta(days=31))

    def test_review(self) -> None:
        db = self.db
        workflow(db, self.bot, "A", "claim", "T", 2)
        workflow(db, self.bot, "A", "submit", "T", 3, digest=SHA, text="trang 3")
        self.assertEqual(workflow(db, self.review, "A", "search"), "[]")
        administer(db, "owner", "A", "reviewer")
        with self.assertRaises(ValueError):
            workflow(db, self.owner, "A", "approve", "T", 4, digest=SHA)
        with self.assertRaises(ValueError):
            workflow(db, self.review, "A", "approve", "T", 4, digest="b" * 64)
        workflow(db, self.review, "A", "return", "T", 4, digest=SHA, text="kiểm lại")
        workflow(db, self.bot, "A", "claim", "T", 5)
        workflow(db, self.bot, "A", "submit", "T", 6, digest=SHA, text="trang 4")
        for _ in range(2):
            self.assertEqual(workflow(db, self.review, "A", "approve", "T", 7, digest=SHA), "8")
        self.assertEqual(db.conn.execute("SELECT count(*) FROM xe_release").fetchone()[0], 1)
        self.assertIn("trang 4", workflow(db, self.owner, "A", "search", text="trang"))
        workflow(db, self.lead, "A", "withdraw", "T", 8)
        for action in ("read", "search", "list"):
            self.assertEqual(workflow(db, self.owner, "A", action, "T"), "[]")

    def test_reason_and_evidence_survive_the_next_step(self) -> None:
        db = self.db

        def row() -> dict[str, object]:
            found: dict[str, object] = json.loads(workflow(db, self.bot, "A", "read", "T"))[0]
            return found

        workflow(db, self.bot, "A", "claim", "T", 2)
        workflow(db, self.bot, "A", "submit", "T", 3, digest=SHA, text="trang 3")
        workflow(db, self.review, "A", "return", "T", 4, digest=SHA, text="thiếu tầng 5")
        self.assertEqual((row()["reason"], row()["evidence"]), ("thiếu tầng 5", "trang 3"))
        workflow(db, self.bot, "A", "claim", "T", 5)
        self.assertEqual((row()["reason"], row()["evidence"]), ("thiếu tầng 5", "trang 3"))
        workflow(db, self.bot, "A", "submit", "T", 6, digest=SHA, text="trang 4")
        self.assertEqual((row()["reason"], row()["evidence"]), ("thiếu tầng 5", "trang 4"))
        workflow(db, self.review, "A", "approve", "T", 7, digest=SHA)
        self.assertEqual((row()["reason"], row()["evidence"]), (None, "trang 4"))  # đã duyệt thì hết việc sửa
        workflow(db, self.lead, "A", "withdraw", "T", 8)
        kept = db.conn.execute(
            "SELECT state,evidence,reviewer,deadline FROM xe_task WHERE code='T'"
        ).fetchone()
        self.assertEqual(tuple(kept), ("withdrawn", "trang 4", self.review.id, None))

    def test_search_ignores_case_and_unicode_form(self) -> None:
        db = self.db
        workflow(db, self.bot, "A", "claim", "T", 2)
        workflow(db, self.bot, "A", "submit", "T", 3, digest=SHA, text="Ống gió Tầng 5")
        workflow(db, self.review, "A", "approve", "T", 4, digest=SHA)
        for text in ("ống gió", "ỐNG GIÓ", unicodedata.normalize("NFD", "Ống gió"), "Kiểm", "tầng 5"):
            self.assertIn('"T"', workflow(db, self.owner, "A", "search", text=text), ascii(text))
        self.assertEqual(workflow(db, self.owner, "A", "search", text="tầng 6"), "[]")

    def test_claim_race(self) -> None:
        barrier = Barrier(2)
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "xe.db"
            shared = Store.open(path)
            try:
                self.db.conn.backup(shared.conn)
            finally:
                shared.close()

            def claim() -> str:
                db = Store.open(path)
                try:
                    barrier.wait(timeout=10)
                    return workflow(db, self.bot, "A", "claim", "T", 2)
                except ValueError:
                    return "rejected"
                finally:
                    db.close()

            with ThreadPoolExecutor(max_workers=2) as pool:
                attempts = [pool.submit(claim) for _ in range(2)]
                self.assertCountEqual([a.result() for a in attempts], ["3", "rejected"])

    def test_read_requires_task(self) -> None:
        with self.assertRaises(ValueError):
            workflow(self.db, self.bot, "A", "read")

    def test_invalid(self) -> None:
        db = self.db
        with self.assertRaises(ValueError):
            register(db, "next", "bot")
        for role in ("lead", "reviewer"):
            with self.assertRaises(ValueError):
                administer(db, "bot", "A", role)
        for code in ("", "../a"):
            with self.assertRaises(ValueError):
                workflow(db, self.lead, code, "list")
        for target, digest, goal in (("other", SHA, "x"), ("owner", "", "x"), ("owner", SHA, " ")):
            with self.assertRaises(ValueError):
                workflow(db, self.lead, "A", "create", "U", 0, target, "p", digest, goal)
        with self.assertRaises(ValueError):
            workflow(db, self.lead, "A", "create", "T", 0, "owner", "p", SHA, "x")
        administer(db, "bot")
        with self.assertRaises(ValueError):
            workflow(db, self.bot, "A", "read", "T")


class AdminTest(unittest.TestCase):
    def test_store_error_is_a_message_not_a_traceback(self) -> None:
        err = io.StringIO()
        with (
            tempfile.TemporaryDirectory() as folder,
            patch("xmcp.xe.data_dir", return_value=Path(folder)),
            patch("xmcp.xe.administer", side_effect=sqlite3.OperationalError("database is locked")),
            patch("sys.argv", ["xe", "revoke", "bot"]),
            redirect_stderr(err),
            self.assertRaises(SystemExit) as stopped,
        ):
            main()
        self.assertEqual(stopped.exception.code, 2)
        self.assertIn("database is locked", err.getvalue())

    def test_registration_retry(self) -> None:
        with tempfile.TemporaryDirectory() as folder, patch("xmcp.xe.data_dir", return_value=Path(folder)):
            token = Path(folder) / "bot.token"

            def run(*args: str) -> None:
                with patch("sys.argv", ["xe", *args]), redirect_stderr(io.StringIO()):
                    main()

            with self.assertRaises(SystemExit):
                run("register", "bot", "--owner", "missing", "--token-file", str(token))
            self.assertFalse(token.exists())
            run("register", "bot", "--token-file", str(token))
            original = token.read_bytes()
            self.assertTrue(original)
            with self.assertRaises(SystemExit):
                run("register", "other", "--token-file", str(token))
            self.assertTrue(original == token.read_bytes())
            run("grant", "bot", "A", "engineer")
            with patch("xmcp.cli._serve") as serve, patch("xmcp.cli._listen"), patch("xmcp.cli._hub_is_up"):
                run("serve")
                serve.assert_called_once()
            run("revoke", "bot")


class ServerStoreTest(unittest.TestCase):
    """Máy chủ xe đang chạy thì không lệnh nào được nâng lược đồ `xe.db` dưới chân nó."""

    def setUp(self) -> None:
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.folder = Path(tmp.name)
        self.path = self.folder / "xe.db"
        self.enterContext(patch("xmcp.xe.data_dir", return_value=self.folder))
        self.upgrades: list[bool] = []
        real = Store.open

        def spy(path: Path, *, upgrade: bool = False) -> Store:
            self.upgrades.append(upgrade)
            return real(path, upgrade=upgrade)

        self.enterContext(patch("xmcp.xe.Store.open", side_effect=spy))
        self.probe = self.enterContext(patch("xmcp.cli._hub_is_up", return_value=False))

    def run_xe(self, *args: str) -> tuple[int, str]:
        err = io.StringIO()
        with patch("sys.argv", ["xe", *args]), redirect_stderr(err):
            try:
                main()
            except SystemExit as exc:
                return int(exc.code or 0), err.getvalue()
        return 0, err.getvalue()

    def test_only_the_first_server_may_upgrade(self) -> None:
        def inside(*args: object) -> int:
            if len(self.upgrades) == 1:
                self.assertEqual(self.run_xe("register", "bot", "--token-file", str(self.folder / "t"))[0], 0)
                self.assertEqual(self.run_xe("grant", "bot", "A", "engineer")[0], 0)
                self.assertEqual(self.run_xe("serve", "--port", "8932")[0], 0)
            return 0

        with patch("xmcp.cli._listen"), patch("xmcp.cli._serve", side_effect=inside):
            self.assertEqual(self.run_xe("serve")[0], 0)
            self.assertEqual(self.upgrades, [True, False, False, False])
            self.assertEqual(self.run_xe("serve")[0], 0)  # mọi máy chủ đã tắt: được nâng lại
            self.assertTrue(self.upgrades[4])
            self.probe.return_value = True  # máy chủ bản cũ chưa biết khoá kho, chỉ thấy qua cổng mặc định
            self.assertEqual(self.run_xe("serve", "--port", "8932")[0], 0)
        self.assertFalse(self.upgrades[5])
        self.probe.assert_called_with(8931)

    def test_admin_command_refuses_an_older_store_and_leaves_it_alone(self) -> None:
        with closing(sqlite3.connect(self.path)) as conn:
            conn.execute(f"PRAGMA user_version = {SCHEMA_VERSION - 1}")
        code, err = self.run_xe("revoke", "bot")
        self.assertEqual(code, 2)
        self.assertIn("python -m xmcp.xe serve", err)  # nêu đúng lệnh nâng kho này
        with closing(sqlite3.connect(self.path)) as conn:
            self.assertEqual(conn.execute("PRAGMA user_version").fetchone()[0], SCHEMA_VERSION - 1)

    def test_busy_port_leaves_the_store_alone(self) -> None:
        with socket.create_server(("127.0.0.1", 0)) as busy, patch("xmcp.cli._serve") as serve:
            code, _ = self.run_xe("serve", "--port", str(busy.getsockname()[1]))
        self.assertEqual(code, 2)
        serve.assert_not_called()
        self.assertFalse(self.path.exists())
