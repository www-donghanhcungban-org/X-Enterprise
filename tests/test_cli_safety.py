"""Nghiệm thu CLI an toàn: không treo khi stdin đóng, --dry-run/--yes, đọc stdin bằng "-", quyền file 0600."""

import io
import os
import stat
import sys
import tempfile
import unittest
from contextlib import redirect_stderr, redirect_stdout
from pathlib import Path
from unittest.mock import patch

from xmcp import cli
from xmcp.setup_client import _atomic_write
from xmcp.store import Store


class CliSafetyTest(unittest.TestCase):
    def setUp(self) -> None:
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.db = str(Path(folder.name) / "hub.db")
        self.run_cli("token", "create", "reader", "--program", "codex")

    def run_cli(self, *args: str, stdin: str = "", tty: bool = False) -> tuple[int, str, str]:
        out, err = io.StringIO(), io.StringIO()
        source = io.StringIO(stdin)
        source.isatty = lambda: tty  # type: ignore[method-assign]  # gán giả lập trong test
        with patch.object(sys, "stdin", source), redirect_stdout(out), redirect_stderr(err):
            code = cli.main(["--db", self.db, *args])
        return code, out.getvalue(), err.getvalue()

    def agents(self) -> str:
        return self.run_cli("token", "list")[1]

    def test_no_prompt_without_tty_and_refuses_without_yes(self) -> None:
        for args in (("token", "rotate", "reader"), ("token", "grant", "reader", "--revoke")):
            code, out, err = self.run_cli(*args)  # stdin đóng/rỗng, không TTY: không được treo
            self.assertNotEqual(code, 0)
            self.assertIn("--yes", err)
            self.assertNotIn("token mới", out)

    def test_dry_run_changes_nothing(self) -> None:
        store = Store.open(self.db)
        before = store.conn.execute("SELECT token_hash,cad_write FROM agent").fetchall()
        store.close()
        for args in (
            ("token", "rotate", "reader", "--dry-run"),
            ("token", "grant", "reader", "--revoke", "--dry-run"),
            ("token", "grant", "reader", "--dry-run"),
            ("setup", "codex", "--dry-run"),
        ):
            self.assertEqual(self.run_cli(*args)[0], 0, args)
        store = Store.open(self.db)
        after = store.conn.execute("SELECT token_hash,cad_write FROM agent").fetchall()
        store.close()
        self.assertEqual([tuple(r) for r in before], [tuple(r) for r in after])

    def test_yes_and_interactive_confirmation(self) -> None:
        self.assertIn("token mới", self.run_cli("token", "rotate", "reader", "--yes")[1])
        self.assertIn("token mới", self.run_cli("token", "rotate", "reader", tty=True, stdin="yes\n")[1])
        code, out, _ = self.run_cli("token", "rotate", "reader", tty=True, stdin="no\n")
        self.assertEqual(code, 0)
        self.assertIn("đã huỷ", out)

    def test_setup_requires_confirmation_without_tty(self) -> None:
        code, _, err = self.run_cli("setup", "codex")
        self.assertNotEqual(code, 0)
        self.assertIn("--yes", err)
        with patch.object(cli, "setup") as fake:
            fake.return_value.describe.return_value = "xong"
            self.assertEqual(self.run_cli("setup", "codex", "--yes")[0], 0)
            self.assertEqual(self.run_cli("setup", "codex", tty=True, stdin="n\n")[0], 0)
        fake.assert_called_once()

    def test_memory_restore_gate(self) -> None:
        code, _, err = self.run_cli("memory", "restore", "global", "x.sqlite")
        self.assertNotEqual(code, 0)
        self.assertIn("--yes", err)
        self.assertIn("thử", self.run_cli("memory", "restore", "global", "x.sqlite", "--dry-run")[1])

    def test_dash_reads_body_from_stdin(self) -> None:
        with patch.object(cli, "_memory_command", wraps=cli._memory_command):
            with patch("xmcp.memory.Memory.propose", return_value="đã gửi") as propose:
                code, out, _ = self.run_cli(
                    "memory", "propose", "global", "chủ đề", "-", "nguồn", stdin="nội dung\n"
                )
        self.assertEqual(code, 0)
        self.assertEqual(propose.call_args.args[2], "nội dung\n")
        self.assertIn("đã gửi", out)

    def test_credential_file_is_private(self) -> None:
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "sub" / "mcp_config.json"
            _atomic_write(path, '{"token": "x"}')
            _atomic_write(path, '{"token": "y"}')  # ghi lại khi file/tmp đã tồn tại
            self.assertEqual(path.read_text(encoding="utf-8"), '{"token": "y"}')
            if os.name != "nt":  # Windows không có bit POSIX; dựa vào ACL của hồ sơ người dùng
                self.assertEqual(stat.S_IMODE(path.stat().st_mode), 0o600)
            with patch("os.chmod") as chmod:
                _atomic_write(path, "z")
            chmod.assert_called_once()
            self.assertEqual(chmod.call_args.args[1], 0o600)


if __name__ == "__main__":
    unittest.main()
