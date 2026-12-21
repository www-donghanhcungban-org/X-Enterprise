"""Nghiệm thu giao dịch với kho độc lập, không dùng danh tính thật."""

import io
import json
import tempfile
import unittest
from concurrent.futures import ThreadPoolExecutor
from contextlib import redirect_stderr
from datetime import UTC, datetime, timedelta
from pathlib import Path
from threading import Barrier
from unittest.mock import patch

from xmcp.auth import AuthError, authenticate
from xmcp.enterprise import administer, initialize, register, workflow
from xmcp.server import build_app
from xmcp.store import Store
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
            with patch("xmcp.cli._serve") as serve:
                run("serve")
                serve.assert_called_once()
            run("revoke", "bot")
