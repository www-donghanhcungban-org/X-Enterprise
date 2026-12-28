"""Kiểm các lệnh CLI dùng kho: token, repo, inbox, handoff, serve/stdio (T-017)."""

from __future__ import annotations

import contextlib
import io
import json
import os
import socket
import sqlite3
import subprocess
import tempfile
import unicodedata
import unittest
from pathlib import Path
from unittest import mock

from xmcp import cli, config, handoff, messages
from xmcp.auth import issue_agent
from xmcp.repos import add_repo
from xmcp.store import Store, StoreError, StoreLock

_ID = ["-c", "user.name=t", "-c", "user.email=t@example.invalid", "-c", "commit.gpgsign=false"]


class CliStoreTest(unittest.TestCase):
    def test_packaged_launcher_failure_and_missing_app(self) -> None:
        root = self.db.parent
        app = root / "desktop/X-Enterprise.exe"
        with (
            mock.patch("sys.platform", "win32"),
            mock.patch("sys.executable", str(root / "runtime/python.exe")),
            mock.patch.object(cli, "__file__", str(root / "package/xmcp/cli.py")),
            mock.patch.object(os, "startfile", create=True, side_effect=OSError("denied")) as start,
        ):
            self.assertEqual(self.run_cli("launcher", "open")[0], 2)
            start.assert_not_called()
            app.parent.mkdir()
            app.touch()
            code, _, error = self.run_cli("launcher", "open")
            self.assertEqual(code, 2)
            self.assertIn("denied", error)
            start.assert_called_once_with(str(app), "open", "--page launch", str(app.parent))
        with mock.patch("sys.platform", "linux"):
            self.assertIn("Windows", self.run_cli("launcher", "open")[2])

    def test_memory_grant_and_snapshot(self) -> None:
        store = self.store()
        issue_agent(store, "reader", "x")
        self.assertEqual(self.run_cli("memory", "init", "global")[0], 0)
        self.assertEqual(self.run_cli("memory", "grant", "global", "reader", "read")[0], 0)
        code, out, _ = self.run_cli("memory", "backup", "global", str(self.db.parent / "copies"))
        self.assertEqual(code, 0)
        self.assertTrue(Path(out.strip()).is_file())
        self.assertEqual(self.run_cli("memory", "restore", "global", out.strip(), "--yes")[0], 0)
        self.assertEqual(self.run_cli("memory", "recall", "global")[0], 0)

    @mock.patch.object(Path, "is_dir", return_value=True)
    def test_launcher_sync(self, exists: mock.Mock) -> None:
        file = self.db.with_suffix(".json")
        file.write_text(
            json.dumps(
                {
                    "projects": [
                        {"name": "Demo", "path": "~/demo", "distro": distro}
                        for distro in ("Ubuntu", "Debian")
                    ]
                }
            ),
            encoding="utf8",
        )
        args = ("launcher", "sync", "--config", str(file), "--home", "Ubuntu", "/home/u")
        self.assertEqual(self.run_cli(*args)[0], 2)
        self.assertIn("/home/u/demo/demo", self.run_cli("repo", "list")[1])
        result = self.run_cli(*args, "--home", "Debian", "/home/d")
        self.assertEqual(result[0], 0)
        self.assertIn("bỏ qua 1", result[1])
        self.assertIn("/home/d/demo", self.run_cli("repo", "list")[1])

    def test_launcher_open(self) -> None:
        with (
            mock.patch("sys.platform", "win32"),
            mock.patch.object(Path, "is_file", return_value=True),
            mock.patch("xmcp.cli.__file__", str(Path.cwd() / "src/xmcp/cli.py")),
            mock.patch.object(os, "startfile", create=True) as start,
        ):
            self.assertEqual(cli.main(["launcher", "open"]), 0)
            start.assert_called_once()
            self.assertEqual(
                Path(start.call_args.args[0]).parts[-3:], (".build", "desktop", "X-Enterprise.exe")
            )
            self.assertEqual(start.call_args.args[2], "--page launch")

    def setUp(self) -> None:
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.db = Path(self.tmp.name) / "hub.db"

    def run_cli(self, *argv: str, env: dict[str, str] | None = None) -> tuple[int, str, str]:
        out, err = io.StringIO(), io.StringIO()
        with (
            mock.patch.dict(os.environ, env or {}),
            contextlib.redirect_stdout(out),
            contextlib.redirect_stderr(err),
        ):
            code = cli.main(["--db", str(self.db), *argv])
        return code, out.getvalue(), err.getvalue()

    def store(self) -> Store:
        store = Store.open(self.db)
        self.addCleanup(store.close)
        return store

    def test_branch_run_forwards_args_and_reports_missing_program(self) -> None:
        args = ("branch-run", "--repo", "own/r", "--branch", "topic")
        with mock.patch("xmcp.branch_runner.run", return_value=7) as run:
            self.assertEqual(self.run_cli(*args, "--", "tool", "-v")[0], 7)
            run.assert_called_once_with("own/r", "topic", config.DEFAULT_PORT, ["--", "tool", "-v"])
        code, _, err = self.run_cli(*args)
        self.assertEqual(code, 2)
        self.assertIn("chương trình", err)
        self.assertFalse(self.db.exists())

    def test_only_serve_may_upgrade_the_store(self) -> None:
        with (
            mock.patch("xmcp.cli.Store.open", side_effect=StoreError("kho ở lược đồ cũ")) as opened,
            mock.patch("xmcp.cli._listen"),
        ):
            code, _, err = self.run_cli("token", "list")
            self.assertEqual((code, opened.call_args.kwargs), (2, {"upgrade": False}))
            self.assertIn("lược đồ cũ", err)
            self.assertEqual(self.run_cli("serve")[0], 2)
            self.assertEqual(opened.call_args.kwargs, {"upgrade": True})
            # Hook commit của mọi worktree dùng chung kho này: chỉ cảnh báo, trừ khi người dùng chọn chặn.
            self.assertEqual(self.run_cli("precommit", "--repo", "own/r")[0], 0)
            self.assertEqual(self.run_cli("precommit", "--repo", "own/r", "--strict")[0], 2)

    def test_busy_port_leaves_the_store_alone(self) -> None:
        with socket.create_server(("127.0.0.1", 0)) as busy:
            code, _, err = self.run_cli("serve", "--port", str(busy.getsockname()[1]))
        self.assertEqual(code, 2)
        self.assertIn("lỗi", err)
        self.assertFalse(self.db.exists())  # hub cũ còn giữ cổng thì chưa được đụng tới kho

    def test_second_port_does_not_upgrade_under_a_running_hub(self) -> None:
        for up, upgrade in ((True, False), (False, True)):
            with (
                mock.patch("xmcp.cli.Store.open", side_effect=StoreError("cũ")) as opened,
                mock.patch("xmcp.cli._listen"),
                mock.patch("xmcp.cli._hub_is_up", return_value=up),
                mock.patch.dict(
                    os.environ, {config.ENV_HOME: self.tmp.name}
                ),  # khoá kho không chạm dữ liệu thật
                contextlib.redirect_stderr(io.StringIO()),
            ):
                cli.main(["serve", "--port", "8931"])
            self.assertEqual(opened.call_args.kwargs, {"upgrade": upgrade})

    def test_running_hub_on_another_address_keeps_its_schema(self) -> None:
        """Hub cũ ở 127.0.0.1, lệnh mới ở địa chỉ khác cùng cổng: không đụng cổng nhưng chung kho nên không được nâng."""
        seen: list[bool] = []
        real = Store.open

        def spy(path: Path, *, upgrade: bool = False) -> Store:
            seen.append(upgrade)
            return real(path, upgrade=upgrade)

        def serve_inside(store: Store, host: str, port: int, listener: object) -> int:
            if len(seen) < 3:  # hub đang chạy: mở thêm hub nữa trên cùng kho
                self.assertEqual(self.run_cli("serve", "--host", f"127.0.0.{len(seen) + 2}")[0], 0)
            return 0

        with (
            mock.patch("xmcp.cli._listen"),
            mock.patch("xmcp.cli._serve", side_effect=serve_inside),
            mock.patch("xmcp.cli.Store.open", side_effect=spy),
        ):
            self.assertEqual(self.run_cli("serve")[0], 0)
            self.assertEqual(seen, [True, False, False])
            self.assertEqual(self.run_cli("serve")[0], 0)  # mọi hub đã tắt: được nâng lại
        self.assertTrue(seen[3])

    def test_store_upgraded_while_the_lock_is_lowered_stops_the_hub(self) -> None:
        share = StoreLock.share

        def newer_hub_slips_in(lock: StoreLock) -> None:
            share(lock)
            with contextlib.closing(sqlite3.connect(self.db)) as db:
                db.execute("PRAGMA user_version = 999")

        with (
            mock.patch("xmcp.cli._listen"),
            mock.patch("xmcp.cli._serve") as serve,
            mock.patch.object(StoreLock, "share", newer_hub_slips_in),
        ):
            code, _, err = self.run_cli("serve")
        self.assertEqual(code, 2)
        self.assertIn("lược đồ 999", err)
        serve.assert_not_called()

    def test_store_lock_is_shared_by_hubs_and_freed_on_exit(self) -> None:
        first = StoreLock(self.db)
        self.assertTrue(first.alone)
        first.share()
        second = StoreLock(self.db)
        self.assertFalse(second.alone)
        first.close()  # hub đầu tắt, hub thứ hai vẫn chạy: chưa ai được nâng
        third = StoreLock(self.db)
        self.assertFalse(third.alone)
        second.close()
        third.close()
        last = StoreLock(self.db)
        self.assertTrue(last.alone)
        last.close()
        self.assertFalse(self.db.exists())  # khoá không tạo kho

    def test_locked_store_never_blocks_a_commit(self) -> None:
        with mock.patch("xmcp.cli._precommit", side_effect=sqlite3.OperationalError("database is locked")):
            self.assertEqual(self.run_cli("precommit", "--repo", "own/r")[0], 0)
            self.assertEqual(self.run_cli("precommit", "--repo", "own/r", "--strict")[0], 2)

    def test_serve_passes_validated_address(self) -> None:
        with (
            mock.patch("xmcp.cli._listen") as listen,
            mock.patch.object(cli, "_serve", return_value=0) as serve,
        ):
            self.assertEqual(self.run_cli("serve", "--host", "127.0.0.1", "--port", "8931")[0], 0)
            serve.assert_called_once_with(mock.ANY, "127.0.0.1", 8931, listen.return_value)

    def test_token_create_rotate_list(self) -> None:
        code, out, _ = self.run_cli("token", "create", "claude", "--program", "claude-code", "--cad-write")
        self.assertEqual(code, 0)
        token = out.strip().splitlines()[-1]
        self.assertTrue(token.startswith("xmcp_"))
        code, out, _ = self.run_cli("token", "list")
        self.assertIn("claude\tclaude-code\tcad_write=1", out)
        self.assertNotIn(token, out)  # list không bao giờ in token
        code, out, _ = self.run_cli("token", "rotate", "claude", "--yes")
        self.assertNotEqual(out.strip().splitlines()[-1], token)
        self.assertEqual(self.run_cli("token", "create", "claude", "--program", "x")[0], 2)  # trùng tên
        self.assertEqual(self.run_cli("token", "rotate", "không-có", "--yes")[0], 2)

    def test_a_name_works_in_every_command_as_it_was_typed(self) -> None:
        typed = unicodedata.normalize("NFD", "Trợ lý đọc")
        self.assertEqual(self.run_cli("token", "create", typed, "--program", "codex")[0], 0)
        self.assertEqual(self.run_cli("memory", "init", "global")[0], 0)
        for args in (
            ("token", "rotate", typed, "--yes"),
            ("token", "grant", typed),
            ("token", "grant", typed, "--revoke", "--yes"),
            ("inbox", typed),
            ("memory", "grant", "global", typed, "read"),
        ):
            with self.subTest(args[:2]):
                self.assertEqual(self.run_cli(*args)[::2], (0, ""))
        # Quyền phải gắn với tên trong sổ, là tên mà hub tra khi AI gọi tới.
        catalog = self.store().memory("Trợ lý đọc").root / "catalog.sqlite"
        with contextlib.closing(sqlite3.connect(catalog)) as db:
            self.assertEqual(db.execute("SELECT agent FROM access").fetchall(), [("Trợ lý đọc",)])

    def test_a_name_stored_unnormalised_by_an_older_version_is_not_taken_twice(self) -> None:
        typed = unicodedata.normalize("NFD", "Trợ lý")
        self.store().conn.execute(
            "INSERT INTO agent(name, program, token_hash, cad_write) VALUES (?, 'codex', 'cu', 0)", (typed,)
        )
        code, _, err = self.run_cli("token", "create", typed, "--program", "codex")
        self.assertEqual(code, 2)
        self.assertIn("đã tồn tại", err)

    def test_token_create_all_skips_existing(self) -> None:
        self.run_cli("token", "create", "codex", "--program", "codex")
        code, out, _ = self.run_cli("token", "create-all", "--cad-write")
        self.assertEqual(code, 0)
        self.assertIn("codex: đã có, bỏ qua", out)
        self.assertIn("claude-code: đã tạo", out)
        self.assertIn("antigravity: đã tạo", out)
        listing = self.run_cli("token", "list")[1]
        self.assertIn("claude-code\tclaude-code\tcad_write=1", listing)
        self.assertIn("codex\tcodex\tcad_write=0", listing)  # AI có sẵn không bị đổi quyền
        tokens = [line for line in out.splitlines() if line.startswith("xmcp_")]
        self.assertEqual(len(tokens), 2)
        self.assertNotIn("xmcp_", listing)
        again = self.run_cli("token", "create-all")[1]
        self.assertNotIn("xmcp_", again)  # chạy lại không tạo gì

    def test_token_grant_and_revoke(self) -> None:
        self.run_cli("token", "create", "a", "--program", "codex")
        self.run_cli("token", "create", "b", "--program", "claude-code")
        code, out, _ = self.run_cli("token", "grant", "a")
        self.assertEqual(code, 0)
        self.assertIn("cấp cad_write cho 1 AI: a", out)
        listing = self.run_cli("token", "list")[1]
        self.assertIn("a\tcodex\tcad_write=1", listing)
        self.assertIn("b\tclaude-code\tcad_write=0", listing)
        code, out, _ = self.run_cli("token", "grant", "--all")
        self.assertIn("2 AI", out)
        self.assertNotIn("cad_write=0", self.run_cli("token", "list")[1])
        code, out, _ = self.run_cli("token", "grant", "--all", "--revoke", "--yes")
        self.assertIn("thu hồi", out)
        self.assertNotIn("cad_write=1", self.run_cli("token", "list")[1])
        self.assertEqual(self.run_cli("token", "grant", "không-có")[0], 2)  # tên lạ: không đổi gì
        self.assertEqual(self.run_cli("token", "grant")[0], 2)  # thiếu cả tên lẫn --all
        self.assertEqual(self.run_cli("token", "grant", "a", "--all")[0], 2)  # chọn cả hai

    def test_repo_add_list_import(self) -> None:
        self.assertEqual(self.run_cli("repo", "add", "own/x", "/home/u/x", "--distro", "Ubuntu")[0], 0)
        code, out, _ = self.run_cli("repo", "list")
        self.assertIn("own/x\t/home/u/x\t\\\\wsl.localhost\\Ubuntu\\home\\u\\x\tthu-cong", out)
        self.assertEqual(self.run_cli("repo", "add", "own/x", "/y")[0], 2)  # trùng
        cfg = Path(self.tmp.name) / "config.json"
        cfg.write_text(json.dumps({"projects": [{"name": "Dhcb", "path": "/mnt/c/dhcb"}]}), encoding="utf-8")
        code, out, _ = self.run_cli("repo", "import", "--config", str(cfg))
        self.assertIn("đã thêm 1", out)
        self.assertEqual(
            self.run_cli("repo", "import", "--config", str(cfg.with_name("không-có.json")))[0], 2
        )

    def test_default_ai_launch_config_path(self) -> None:
        with mock.patch.dict(os.environ, {"APPDATA": "C:/Roaming"}):
            self.assertEqual(cli._ai_launch_config(), Path("C:/Roaming") / "AI-Launch" / "config.json")
        env = {k: v for k, v in os.environ.items() if k != "APPDATA"}
        with mock.patch.dict(os.environ, env, clear=True):
            self.assertEqual(cli._ai_launch_config().name, "config.json")

    def test_inbox_peeks_without_marking_read(self) -> None:
        store = self.store()
        a = issue_agent(store, "a", "x")[0].id
        issue_agent(store, "b", "y")
        messages.send(store, a, to=["b"], body="gửi cho b")
        code, out, _ = self.run_cli("inbox", "b")
        self.assertEqual(code, 0)
        self.assertIn("gửi cho b", out)
        row = store.conn.execute("SELECT read_at FROM delivery").fetchone()
        self.assertIsNone(row["read_at"])  # CLI của người xem không làm mất trạng thái chưa đọc
        self.assertEqual(self.run_cli("inbox", "không-có")[0], 2)

    def test_handoff_show(self) -> None:
        root = Path(self.tmp.name) / "repo"
        root.mkdir()
        for args in (["init", "-q", "-b", "main"], ["commit", "-q", "--allow-empty", "-m", "c"]):
            subprocess.run(["git", *_ID, "-C", str(root), *args], capture_output=True, check=True)  # noqa: S603, S607 - chương trình và tham số cố định, không qua shell; git có trong PATH của môi trường phát triển
        store = self.store()
        add_repo(store, "own/x", "/x")
        store.conn.execute("UPDATE repo SET path = ?, win_path = ?", (str(root), str(root)))
        a = issue_agent(store, "a", "x")[0].id
        self.assertIn("chưa có bản bàn giao", self.run_cli("handoff", "show", "own/x")[1])
        handoff.write(store, a, "own/x", root, {"goal": "mục tiêu G", "state_summary": "s"})
        self.assertIn("mục tiêu: mục tiêu G", self.run_cli("handoff", "show", "own/x")[1])
        self.assertEqual(self.run_cli("handoff", "show", "không/có")[0], 2)

    def test_serve_refuses_non_loopback_before_touching_db(self) -> None:
        code, _, err = self.run_cli("serve", "--host", "0.0.0.0")  # noqa: S104 - kiểm hub từ chối địa chỉ nghe rộng
        self.assertEqual(code, 2)
        self.assertIn("loopback", err)
        self.assertFalse(self.db.exists())

    def test_stdio_requires_valid_token(self) -> None:
        code, _, err = self.run_cli("stdio", env={config.ENV_TOKEN: "xmcp_sai"})
        self.assertEqual(code, 2)
        self.assertIn(config.ENV_TOKEN, err)

    def test_unusable_db_path_is_an_error_not_a_traceback(self) -> None:
        blocker = Path(self.tmp.name) / "file"
        blocker.write_text("x", encoding="utf-8")
        out, err = io.StringIO(), io.StringIO()
        with contextlib.redirect_stdout(out), contextlib.redirect_stderr(err):
            code = cli.main(["--db", str(blocker / "sub" / "hub.db"), "token", "list"])
        self.assertEqual(code, 2)
        self.assertIn("lỗi", err.getvalue())


if __name__ == "__main__":
    unittest.main()
