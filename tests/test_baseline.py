"""Kiểm máy cho các mục MUST nền tảng: mã hoá, ràng buộc kho, phiên bản, kênh báo lỗ hổng."""

import re
import sqlite3
import subprocess
import sys
import unicodedata
import unittest
from pathlib import Path

from xmcp.enterprise import administer, initialize, register, workflow
from xmcp.store import Store

ROOT = Path(__file__).resolve().parents[1]
TEXT = {".py", ".md", ".yml", ".yaml", ".toml", ".json", ".cs", ".csproj", ".txt", ".html", ".css", ".js"}


def tracked() -> list[Path]:
    out = subprocess.run(["git", "ls-files", "-z"], cwd=ROOT, capture_output=True, check=True).stdout.decode(
        "utf-8"
    )  # noqa: S607 - fixed git query
    return [ROOT / name for name in out.split("\0") if name]


class BaselineTest(unittest.TestCase):
    def test_text_files_are_utf8_without_bom(self) -> None:
        self.assertIn("charset = utf-8", (ROOT / ".editorconfig").read_text(encoding="utf-8"))
        bad = []
        for path in tracked():
            if path.suffix.lower() in TEXT and path.is_file():
                raw = path.read_bytes()
                if raw.startswith(b"\xef\xbb\xbf") and path.suffix != ".csproj":  # MSBuild chấp nhận BOM
                    bad.append(f"{path.name}: BOM")
                try:
                    raw.decode("utf-8")
                except UnicodeDecodeError:
                    bad.append(f"{path.name}: không phải UTF-8")
        self.assertEqual(bad, [])

    def test_store_roundtrips_vietnamese_and_emoji(self) -> None:
        db = Store.open(":memory:")
        self.addCleanup(db.close)
        value = "Tiếng Việt 🇻🇳"
        db.conn.execute("CREATE TABLE t(v TEXT)")
        db.conn.execute("INSERT INTO t VALUES(?)", (value,))
        self.assertEqual(db.conn.execute("SELECT v FROM t").fetchone()[0], value)

    def test_input_text_is_nfc_at_boundary(self) -> None:
        db = Store.open(":memory:")
        self.addCleanup(db.close)
        initialize(db)
        for name, role in (("lead", "lead"), ("worker", "engineer")):
            register(db, name)
            administer(db, name, "A", role)
        lead = db.conn.execute("SELECT id,name FROM agent WHERE name='lead'").fetchone()
        from xmcp.auth import Agent

        agent = Agent(id=lead[0], name="lead", program="human", cad_write=False)
        nfd = unicodedata.normalize("NFD", "Việt")
        self.assertNotEqual(nfd, "Việt")
        workflow(db, agent, "A", "create", "T1", 0, "worker", "nguồn", "a" * 64, nfd)
        goal = db.conn.execute("SELECT goal FROM xe_task WHERE code='T1'").fetchone()[0]
        self.assertEqual(goal, unicodedata.normalize("NFC", "Việt"))
        self.assertEqual(goal, unicodedata.normalize("NFC", goal))

    def test_database_enforces_constraints_directly(self) -> None:
        db = Store.open(":memory:")
        self.addCleanup(db.close)
        initialize(db)
        register(db, "lead")
        db.conn.execute("PRAGMA foreign_keys=ON")
        with self.assertRaises(sqlite3.IntegrityError):  # UNIQUE
            db.conn.execute("INSERT INTO agent(name,program,token_hash) VALUES('lead','human','x')")
        with self.assertRaises(sqlite3.IntegrityError):  # CHECK enum
            db.conn.execute("INSERT INTO xe_member VALUES('A',1,'boss','2030-01-01')")
        with self.assertRaises(sqlite3.IntegrityError):  # FK
            db.conn.execute("INSERT INTO xe_member VALUES('KHONG',1,'lead','2030-01-01')")
        with self.assertRaises(sqlite3.IntegrityError):  # CHECK không âm
            db.conn.execute("INSERT INTO xe_project VALUES('A')")
            db.conn.execute(
                "INSERT INTO xe_task(project,code,source,digest,goal,state,version) VALUES('A','X','s','d','g','draft',0)"
            )

    def test_runtime_is_pinned_and_supported(self) -> None:
        pinned = (ROOT / ".python-version").read_text(encoding="utf-8").strip()
        major, minor = (int(part) for part in pinned.split(".")[:2])
        self.assertGreaterEqual((major, minor), (3, 11))
        self.assertIn(f'requires-python = ">={major}.{minor}"', (ROOT / "pyproject.toml").read_text("utf-8"))

    def test_vulnerability_channel_has_response_commitment(self) -> None:
        text = (ROOT / "SECURITY.md").read_text(encoding="utf-8")
        self.assertIn("Report a vulnerability", text)
        self.assertRegex(text, r"14 ngày")

    def test_no_swallowed_errors_or_disabled_tls(self) -> None:
        pattern = re.compile(
            r"except(\s+(Base)?Exception)?\s*:\s*\n?\s*pass\b|verify\s*=\s*False|shell\s*=\s*True|InsecureSkipVerify"
        )
        mine = ("src", "launcher", "office", "scripts", "tools", "installer", "tests")
        hits = [
            f"{p.relative_to(ROOT)}"
            for p in tracked()
            if p.suffix == ".py"
            and p.name != "test_baseline.py"
            and p.relative_to(ROOT).parts[0] in mine
            and pattern.search(p.read_text(encoding="utf-8"))
        ]
        self.assertEqual(hits, [])

    def test_lint_and_format_are_clean(self) -> None:
        paths = ["src", "tests", "launcher", "office", "scripts/check_project.py"]
        for args in (["format", "--check"], ["check"]):
            run = subprocess.run(  # noqa: S603 - fixed project command
                [sys.executable, "-m", "ruff", *args, *paths], cwd=ROOT, capture_output=True, text=True
            )
            self.assertEqual(run.returncode, 0, run.stdout[-800:])


if __name__ == "__main__":
    unittest.main()
