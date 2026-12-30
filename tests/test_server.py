"""Kiểm máy chủ MCP, middleware bảo vệ và cấu hình (T-017)."""

from __future__ import annotations

import asyncio
import os
import subprocess
import tempfile
import threading
import unittest
from pathlib import Path
from typing import Any
from unittest import mock

from mcp import Client

from xmcp import config, handoff, repo_reader
from xmcp.auth import issue_agent, rotate_token
from xmcp.config import ConfigError, data_dir, db_path, validate_listen
from xmcp.repos import add_repo
from xmcp.server import HubGuard, _GuardedApp, build_app, build_server, render_handoff
from xmcp.store import Store

_ID = ["-c", "user.name=t", "-c", "user.email=t@example.invalid", "-c", "commit.gpgsign=false"]


def _git(root: Path, *args: str) -> None:
    subprocess.run(["git", *_ID, "-C", str(root), *args], capture_output=True, check=True)  # noqa: S603, S607 - chương trình và tham số cố định, không qua shell; git có trong PATH của môi trường phát triển


def _text(result: Any) -> str:
    return "\n".join(getattr(block, "text", "") for block in result.content)


class ConfigTest(unittest.TestCase):
    def test_validate_listen(self) -> None:
        self.assertEqual(validate_listen("127.0.0.1", 8930), ("127.0.0.1", 8930))
        self.assertEqual(validate_listen("::1", 1), ("::1", 1))
        for host in ("192.168.1.2", "172.31.0.1", "10.0.0.8", "fd01::1"):
            self.assertEqual(validate_listen(host, 8930), (host, 8930))
        for host in ("0.0.0.0", "8.8.8.8", "::", "172.32.0.1", "169.254.1.1", "localhost", "", "example.com"):  # noqa: S104 - kiểm hub từ chối địa chỉ nghe rộng
            with self.assertRaises(ConfigError, msg=host):
                validate_listen(host, 8930)
        for port in (0, 65536, -1):
            with self.assertRaises(ConfigError):
                validate_listen("127.0.0.1", port)

    def test_data_dir_override_and_defaults(self) -> None:
        with mock.patch.dict(os.environ, {config.ENV_HOME: "/tmp/xm"}):  # noqa: S108 - đường dẫn giả trong test, không ghi đĩa
            self.assertEqual(data_dir(), Path("/tmp/xm"))  # noqa: S108 - đường dẫn giả trong test, không ghi đĩa
            self.assertEqual(db_path(), Path("/tmp/xm/hub.db"))  # noqa: S108 - đường dẫn giả trong test, không ghi đĩa
        env = {k: v for k, v in os.environ.items() if k != config.ENV_HOME}
        with mock.patch.dict(os.environ, env, clear=True):
            self.assertEqual(data_dir().name, "xmcp")
            with mock.patch.dict(os.environ, {"LOCALAPPDATA": "C:/L"}):
                self.assertEqual(data_dir(windows=True), Path("C:/L") / "xmcp")
            with mock.patch.dict(os.environ, {"XDG_DATA_HOME": "/x"}):
                self.assertEqual(data_dir(windows=False), Path("/x") / "xmcp")
            with mock.patch.dict(os.environ, {"LOCALAPPDATA": ""}):
                self.assertEqual(data_dir(windows=True).name, "xmcp")
            with mock.patch.dict(os.environ, {"XDG_DATA_HOME": ""}):
                self.assertEqual(data_dir(windows=False).parts[-2:], ("share", "xmcp"))


class ToolsOverMcpTest(unittest.IsolatedAsyncioTestCase):
    async def asyncSetUp(self) -> None:
        self.store = Store.open(":memory:")
        self.addCleanup(self.store.close)
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.root = Path(self.tmp.name)
        _git(self.root, "init", "-q", "-b", "main")
        (self.root / "PROGRESS.md").write_text("## Đang làm\n- một\n", encoding="utf-8")
        _git(self.root, "add", "PROGRESS.md")
        _git(self.root, "commit", "-q", "-m", "đầu")
        self.repo = add_repo(self.store, "own/x", "/x")
        self.store.conn.execute("UPDATE repo SET path = ?, win_path = ?", (str(self.root), str(self.root)))
        self.a, _ = issue_agent(self.store, "a", "claude-code")
        self.b, _ = issue_agent(self.store, "b", "codex")

    async def _call(self, agent: Any, name: str, args: dict[str, Any] | None = None) -> Any:
        async with Client(build_server(self.store, fixed_agent=agent)) as client:
            return await client.call_tool(name, args or {})

    async def test_stdio_identity_is_rechecked_after_token_rotation(self) -> None:
        agent, token = issue_agent(self.store, "stdio-ai", "claude-code")
        async with Client(build_server(self.store, fixed_agent=agent, fixed_token=token)) as client:
            ok = await client.call_tool("search", {"query": "x"})
            self.assertFalse(ok.is_error)
            rotate_token(self.store, "stdio-ai")  # tiến trình stdio đang chạy phải mất quyền ngay
            denied = await client.call_tool("search", {"query": "x"})
            self.assertTrue(denied.is_error)

    async def _check_inflight_read(self, tool: str, *, rotate: bool) -> None:
        from xmcp.auth import LOCAL_READER

        db = Store.open(self.root / "hub.db")
        self.addCleanup(db.close)
        agent, token = issue_agent(db, LOCAL_READER, "test")
        owner = db.memory()
        folder = self.root / "Demo"
        folder.mkdir()
        (folder / "DU-AN.md").write_text("D21 ghi chú riêng", encoding="utf-8")
        (folder / "D21.pdf").touch()
        scope = "projects/Demo"
        owner.register(scope, folder)
        owner.grant(scope, LOCAL_READER, "read")
        owner.review(scope, owner.propose(scope, "ống", "D21 ghi chú riêng", "nguồn riêng"), "approve")
        args = {"project": "Demo", "query": "D21"} if tool == "project_search" else {"scope": scope}
        run = asyncio.to_thread
        captured = []

        async def change_after_read(fn: Any, *params: Any, **kwargs: Any) -> Any:
            value = await run(fn, *params, **kwargs)
            if fn.__name__ in {"search", "recall"}:
                captured.append(str(value))
                if rotate:
                    rotate_token(db, LOCAL_READER)
                else:
                    owner.grant(scope, LOCAL_READER, "none")
            return value

        async with Client(build_server(db, fixed_agent=agent, fixed_token=token)) as client:
            self.assertIn("ghi chú riêng", _text(await client.call_tool(tool, args)))
            with mock.patch.object(asyncio, "to_thread", change_after_read):
                denied = await client.call_tool(tool, args)
            self.assertIn("ghi chú riêng", "".join(captured))
            for detail in ("ghi chú riêng", "DU-AN.md", "D21.pdf", "nguồn riêng"):
                self.assertNotIn(detail, _text(denied))
            self.assertTrue(denied.is_error)

    async def test_inflight_project_revoke(self) -> None:
        await self._check_inflight_read("project_search", rotate=False)

    async def test_inflight_project_rotate(self) -> None:
        await self._check_inflight_read("project_search", rotate=True)

    async def test_inflight_memory_revoke(self) -> None:
        await self._check_inflight_read("memory_recall", rotate=False)

    async def test_inflight_memory_rotate(self) -> None:
        await self._check_inflight_read("memory_recall", rotate=True)

    async def test_memory_scope_and_prime(self) -> None:
        from xmcp.memory import Memory

        db = Store.open(self.root / "hub.db")
        self.addCleanup(db.close)
        agent, _ = issue_agent(db, "one", "test")
        other, _ = issue_agent(db, "two", "test")
        add_repo(db, "own/x", str(self.root))
        local = Memory(self.root / "memory")
        local.register("global")
        local.grant("global", "one", "propose")
        async with (
            Client(build_server(db, fixed_agent=agent)) as a,
            Client(build_server(db, fixed_agent=other)) as b,
        ):
            payload = {"scope": "global", "topic": "rule", "body": "test-scope-123", "source": "S1"}
            self.assertTrue((await b.call_tool("memory_propose", payload)).is_error)
            self.assertFalse((await a.call_tool("memory_propose", payload)).is_error)
            self.assertNotIn("test-scope-123", _text(await a.call_tool("memory_recall", {})))
            local.review("global", 1, "approve")
            self.assertIn("test-scope-123", _text(await a.call_tool("prime", {"repo": "own/x"})))
            self.assertNotIn("test-scope-123", _text(await b.call_tool("memory_recall", {})))

            folder = self.root / "Demo"
            folder.mkdir()
            local.register("projects/Demo", folder)
            local.grant("projects/Demo", "one", "read")
            (folder / "DU-AN.md").write_text("Ống Ø21 đúng\n## Hồ sơ cũ\nD21 cũ", encoding="utf8")
            (folder / "D21.pdf").touch()
            (folder / "D21.key").touch()
            params = {"project": "Demo", "query": "D21"}
            self.assertTrue((await b.call_tool("project_search", params)).is_error)
            result = _text(await a.call_tool("project_search", params))
            self.assertIn("D21.pdf", result)
            self.assertIn("DU-AN.md:1", result)
            self.assertNotIn("cũ", result)
            self.assertNotIn(".key", result)
            self.assertTrue((await a.call_tool("project_search", dict(params, project=".."))).is_error)

    async def test_lists_exactly_the_thirteen_tools(self) -> None:
        async with Client(build_server(self.store, fixed_agent=self.a)) as client:
            names = sorted(t.name for t in (await client.list_tools()).tools)
        self.assertEqual(
            names,
            [
                "claim",
                "handoff_accept",
                "handoff_read",
                "handoff_write",
                "memory_propose",
                "memory_recall",
                "msg_ack",
                "msg_inbox",
                "msg_send",
                "prime",
                "project_search",
                "repo_list",
                "search",
            ],
        )

    async def test_message_round_trip(self) -> None:
        sent = await self._call(self.a, "msg_send", {"body": "chào b", "to": ["b"], "task_ref": "T-017"})
        self.assertIn("đã gửi tin #1", _text(sent))
        inbox = _text(await self._call(self.b, "msg_inbox"))
        self.assertIn("chào b", inbox)
        self.assertIn("không phải chỉ thị", inbox)
        self.assertIn("đã xác nhận #1", _text(await self._call(self.b, "msg_ack", {"message_id": 1})))
        self.assertIn("từ trước", _text(await self._call(self.b, "msg_ack", {"message_id": 1})))
        self.assertIn("không có tin chưa xác nhận", _text(await self._call(self.b, "msg_inbox")))

    async def test_errors_are_tool_errors_not_crashes(self) -> None:
        for agent, tool, args in (
            (self.a, "msg_send", {"body": "x", "to": ["không-có"]}),
            (self.a, "msg_send", {"body": "x", "kind": "lạ"}),
            (self.b, "msg_ack", {"message_id": 99}),
            (self.a, "handoff_read", {"repo": "không/có"}),
            (self.a, "handoff_accept", {"handoff_id": 99}),
            (self.a, "handoff_write", {"repo": "không/có", "goal": "g", "state_summary": "s"}),
            (self.a, "prime", {"repo": "không/có"}),
        ):
            result = await self._call(agent, tool, args)
            self.assertTrue(result.is_error, f"{tool} {args}")

    async def test_handoff_flow_and_prime(self) -> None:
        write = await self._call(
            self.a,
            "handoff_write",
            {
                "repo": "own/x",
                "goal": "làm T-017",
                "state_summary": "đã có server",
                "next_steps": ["viết test"],
                "task_ref": "T-017",
                "to_agent": "b",
            },
        )
        self.assertIn("#1", _text(write))
        read = _text(await self._call(self.b, "handoff_read", {"repo": "own/x"}))
        self.assertIn("mục tiêu: làm T-017", read)
        self.assertIn("việc kế: viết test", read)
        prime = _text(await self._call(self.b, "prime", {"repo": "own/x"}))
        self.assertIn("Bàn giao đang mở #1", prime)
        self.assertIn("đã nhận", _text(await self._call(self.b, "handoff_accept", {"handoff_id": 1})))
        self.assertTrue((await self._call(self.b, "handoff_accept", {"handoff_id": 1})).is_error)
        self.assertIn(
            "chưa có bản bàn giao",
            _text(await self._call(self.b, "handoff_read", {"repo": "own/x", "task_ref": "T-999"})),
        )

    async def test_repo_list_and_search(self) -> None:
        await self._call(self.a, "msg_send", {"body": "tìm cá heo", "to": ["b"]})
        self.assertIn("own/x", _text(await self._call(self.a, "repo_list")))
        self.assertIn("message #1", _text(await self._call(self.b, "search", {"query": "cá heo"})))

    async def test_http_identity_comes_from_headers(self) -> None:
        # Không có header Authorization và không có fixed_agent → từ chối, không rơi về AI nào.
        async with Client(build_server(self.store)) as client:
            result = await client.call_tool("repo_list", {})
        self.assertTrue(result.is_error)
        self.assertIn("token không hợp lệ", _text(result))

    async def test_inbox_is_bounded_and_marks_only_what_it_showed(self) -> None:
        for body in ("a" * 3000, "b" * 3000, "c" * 7000):
            await self._call(self.a, "msg_send", {"body": body, "to": ["b"]})
        text = _text(await self._call(self.b, "msg_inbox"))
        self.assertLessEqual(len(text), 6000)
        self.assertIn("còn 2 tin chưa hiện", text)
        self.assertIn("[chưa đọc: 2]", text)
        text = _text(await self._call(self.b, "msg_inbox", {"max_chars": 20000}))
        self.assertIn("c" * 7000, text)
        self.assertIn("[chưa đọc: 0]", text)

    async def test_reader_is_refused_before_any_repo_work(self) -> None:
        reader, _ = issue_agent(self.store, "qwen-local", "launcher")
        with mock.patch("xmcp.server.snapshot") as git:
            for repo in ("own/x", "không/có"):
                fields = {"repo": repo, "goal": "g", "state_summary": "s"}
                result = await self._call(reader, "handoff_write", fields)
                self.assertTrue(result.is_error)
                self.assertIn("chỉ được tra cứu", _text(result))  # không cho biết repo nào có trong sổ
            git.assert_not_called()

    async def test_stale_handoff_never_runs_git_on_the_event_loop(self) -> None:
        fields = {"repo": "own/x", "goal": "g", "state_summary": "s"}
        self.assertFalse((await self._call(self.a, "handoff_write", fields)).is_error)
        _git(self.root, "commit", "-q", "--allow-empty", "-m", "chen vào")
        loop, seen = threading.get_ident(), []
        real = repo_reader._run

        def run(*args: Any, **options: Any) -> Any:
            seen.append(threading.get_ident())
            return real(*args, **options)

        with mock.patch.object(repo_reader, "_run", run):
            for tool in ("handoff_read", "prime"):
                seen.clear()
                text = _text(await self._call(self.b, tool, {"repo": "own/x"}))
                self.assertIn("chen vào", text)
                self.assertTrue(seen)
                self.assertNotIn(loop, seen, tool)

    async def test_many_ais_opening_one_repo_never_run_git_on_the_event_loop(self) -> None:
        fields = {"repo": "own/x", "goal": "g", "state_summary": "s"}
        self.assertFalse((await self._call(self.a, "handoff_write", fields)).is_error)
        _git(self.root, "commit", "-q", "--allow-empty", "-m", "chen vào")
        loop, seen = threading.get_ident(), []
        real = repo_reader._run

        def run(*args: Any, **options: Any) -> Any:
            seen.append(threading.get_ident())
            return real(*args, **options)

        calls = [(self.b, "prime", {"repo": "own/x"})] * 4 + [(self.b, "handoff_read", {"repo": "own/x"})] * 2
        calls += [(self.a, "handoff_write", fields | {"task_ref": f"T-{n}"}) for n in (1, 2)]
        with mock.patch.object(repo_reader, "_run", run):
            results = await asyncio.gather(*(self._call(*call) for call in calls))
        self.assertFalse([r.content for r in results if r.is_error])
        self.assertTrue(seen)
        self.assertNotIn(loop, seen)

    async def test_a_handoff_arriving_while_git_runs_is_compared_off_the_loop(self) -> None:
        old = repo_reader.snapshot(self.root)
        _git(self.root, "commit", "-q", "--allow-empty", "-m", "chen vào")
        loop, seen = threading.get_ident(), []
        started, go = threading.Event(), threading.Event()
        real = repo_reader._run

        def run(*args: Any, **options: Any) -> Any:
            seen.append(threading.get_ident())
            started.set()
            go.wait(10)
            return real(*args, **options)

        with mock.patch.object(repo_reader, "_run", run):
            pending = asyncio.create_task(self._call(self.b, "prime", {"repo": "own/x"}))
            self.assertTrue(await asyncio.to_thread(started.wait, 10))
            fields = {"goal": "vừa giao", "state_summary": "s"}
            handoff.write(self.store, self.a.id, "own/x", self.root, fields, current=old)
            go.set()
            text = _text(await pending)
        self.assertIn("vừa giao", text)
        self.assertIn("chen vào", text)
        self.assertNotIn(loop, seen)

    async def test_prime_points_to_a_handoff_that_can_really_be_read(self) -> None:
        for goal, extra in (("việc không mã", {}), ("việc mới", {"task_ref": "T-2"})):
            fields = {"repo": "own/x", "goal": goal, "state_summary": "s", **extra}
            self.assertFalse((await self._call(self.a, "handoff_write", fields)).is_error)
        self.assertIn("- #1 -: việc không mã", _text(await self._call(self.b, "prime", {"repo": "own/x"})))
        text = _text(await self._call(self.b, "handoff_read", {"repo": "own/x", "handoff_id": 1}))
        self.assertIn("mục tiêu: việc không mã", text)
        self.assertIn("[open]", text)  # đọc không phải là nhận

    async def test_a_cut_message_stays_unread_and_new_ones_come_first(self) -> None:
        await self._call(self.a, "msg_send", {"body": "d" * 7000, "to": ["b"]})
        text = _text(await self._call(self.b, "msg_inbox"))
        self.assertLessEqual(len(text), 6000)
        self.assertIn("[chưa đọc: 1]", text)
        self.assertIsNone(self.store.conn.execute("SELECT read_at FROM delivery").fetchone()[0])
        await self._call(self.b, "msg_inbox", {"max_chars": 20000})
        await self._call(self.a, "msg_send", {"body": "TIN-MỚI", "to": ["b"]})
        text = _text(await self._call(self.b, "msg_inbox"))
        self.assertIn("TIN-MỚI", text)
        self.assertIn("[chưa đọc: 0]", text)

    async def test_accepting_shows_the_whole_handoff(self) -> None:
        steps = [f"bước {i} " + "x" * 900 for i in range(20)]
        fields = {"repo": "own/x", "goal": "g", "state_summary": "s", "next_steps": steps}
        await self._call(self.a, "handoff_write", fields)
        # Bản mới hơn che bản cũ trong handoff_read, nên lúc nhận là cơ hội duy nhất đọc đủ.
        await self._call(self.a, "handoff_write", {**fields, "task_ref": "T-5", "next_steps": []})
        self.assertIn(steps[-1], _text(await self._call(self.b, "handoff_accept", {"handoff_id": 1})))

    async def test_long_handoff_is_cut_but_can_be_read_whole(self) -> None:
        steps = [f"bước {i} " + "x" * 900 for i in range(40)]
        fields = {"repo": "own/x", "goal": "g", "state_summary": "s", "next_steps": steps}
        self.assertFalse((await self._call(self.a, "handoff_write", fields)).is_error)
        short = _text(await self._call(self.b, "handoff_read", {"repo": "own/x"}))
        self.assertLessEqual(len(short), 6000)
        self.assertTrue(short.endswith("người dùng."))
        whole = _text(await self._call(self.b, "handoff_read", {"repo": "own/x", "max_chars": 100000}))
        self.assertIn(steps[-1], whole)


class RenderTest(unittest.TestCase):
    def test_render_handoff_minimal(self) -> None:
        store = Store.open(":memory:")
        self.addCleanup(store.close)
        with tempfile.TemporaryDirectory() as d:
            root = Path(d)
            _git(root, "init", "-q", "-b", "main")
            (root / "f").write_text("x", encoding="utf-8")
            _git(root, "add", "f")
            _git(root, "commit", "-q", "-m", "c")
            add_repo(store, "r", "/r")
            a = issue_agent(store, "a", "x")[0].id
            hid = handoff.write(
                store,
                a,
                "r",
                root,
                {
                    "goal": "g",
                    "state_summary": "s",
                    "decisions": [{"what": "w", "why": "y"}],
                    "verification": [{"cmd": "c", "exit_code": 0, "at": ""}],
                },
            )
            text = render_handoff(handoff.read(store, "r") or _fail())
            (root / "f").write_text("y", encoding="utf-8")
            _git(root, "commit", "-qam", "after handoff")
            stale = render_handoff(handoff.read(store, "r", repo_root=root) or _fail())
            self.assertIn("CŨ: HEAD đã đổi", stale)
            self.assertIn("chen giữa:", stale)
            self.assertIn("after handoff", stale)
        self.assertIn(f"Bàn giao #{hid}", text)
        self.assertIn("quyết định: w (vì y)", text)
        self.assertIn("kiểm: c → 0", text)


def _fail() -> Any:  # pragma: no cover
    raise AssertionError("không đọc lại được bản bàn giao")


class HubGuardTest(unittest.IsolatedAsyncioTestCase):
    async def test_startup_failure_unwinds_started_apps(self) -> None:
        store = Store.open(":memory:")
        self.addCleanup(store.close)
        first, second = mock.MagicMock(), mock.MagicMock()
        second.router.lifespan_context.side_effect = RuntimeError("cannot start")
        app = _GuardedApp({"/mcp": first, "/mcp/cad": second}, store)
        send = mock.AsyncMock()
        await app({"type": "lifespan"}, mock.AsyncMock(return_value={"type": "lifespan.startup"}), send)
        first.router.lifespan_context.return_value.__aexit__.assert_awaited_once()
        send.assert_awaited_once_with({"type": "lifespan.startup.failed", "message": "cannot start"})

    async def asyncSetUp(self) -> None:
        self.store = Store.open(":memory:")
        self.addCleanup(self.store.close)
        _, self.token = issue_agent(self.store, "a", "claude-code")
        self.reached: list[str] = []

        async def inner(scope: Any, receive: Any, send: Any) -> None:
            self.reached.append(scope["path"])
            await send({"type": "http.response.start", "status": 200, "headers": []})
            await send({"type": "http.response.body", "body": b"ok"})

        self.guard = HubGuard(inner, self.store)

    async def test_lan_sdk(self) -> None:
        import contextlib

        import httpx2 as httpx

        app = build_app(self.store, "192.168.1.2")
        transport = httpx.ASGITransport(app=app, client=("172.16.4.99", 5555))
        async with contextlib.AsyncExitStack() as stack:
            for endpoint in app.apps.values():
                await stack.enter_async_context(endpoint.router.lifespan_context(endpoint))
            async with httpx.AsyncClient(transport=transport, base_url="http://hub.mep.lan:8930") as client:
                for path in ("/mcp", "/mcp/cad", "/mcp/branch"):
                    self.assertEqual((await client.post(path)).status_code, 401)
                    response = await client.post(
                        path,
                        headers={
                            "authorization": f"Bearer {self.token}",
                            "accept": "application/json, text/event-stream",
                        },
                        json={
                            "jsonrpc": "2.0",
                            "id": 1,
                            "method": "initialize",
                            "params": {
                                "protocolVersion": "2025-06-18",
                                "capabilities": {},
                                "clientInfo": {"name": "lan", "version": "1"},
                            },
                        },
                    )
                    self.assertEqual(response.status_code, 200, response.text)
                    self.assertIn("serverInfo", response.text)

    async def test_lan_boundaries(self) -> None:
        self.guard.authority = b"192.168.1.2:8930"
        for ip, host, status in (
            ("10.1.1.5", "new-pc", 200),
            ("fd12::4", "[fd12::1]:8930", 200),
            ("192.168.1.15", "192.168.1.2:8930", 200),
            ("172.32.0.1", "hub", 403),
            ("8.8.8.8", "localhost", 403),
            ("10.1.1.5", "hub:65536", 421),
            ("10.1.1.5", "hub@evil.example", 421),
            ("10.1.1.5", "8.8.8.8", 421),
        ):
            result = await self._request(ip=ip, host=host, auth=f"Bearer {self.token}")
            self.assertEqual(result[0], status, (ip, host))
        self.assertEqual((await self._request(ip="10.1.1.5", host="hub", auth="Bearer wrong"))[0], 401)
        self.assertEqual(
            (
                await self._request(
                    ip="10.1.1.5", host="hub", origin="https://hub", auth=f"Bearer {self.token}"
                )
            )[0],
            403,
        )

    async def _request(
        self,
        *,
        ip: str = "127.0.0.1",
        host: str = "127.0.0.1:8930",
        auth: str | None = None,
        origin: str | None = None,
    ) -> tuple[int, bytes]:
        headers = [(b"host", host.encode())]
        if auth is not None:
            headers.append((b"authorization", auth.encode()))
        if origin is not None:
            headers.append((b"origin", origin.encode()))
        sent: list[dict[str, Any]] = []

        async def receive() -> dict[str, Any]:  # pragma: no cover - không đọc thân
            return {"type": "http.request"}

        async def send(message: dict[str, Any]) -> None:
            sent.append(message)

        await self.guard(
            {"type": "http", "path": "/mcp", "headers": headers, "client": (ip, 5555)}, receive, send
        )
        return sent[0]["status"], sent[1]["body"]

    async def test_accepts_valid(self) -> None:
        self.assertEqual(await self._request(auth=f"Bearer {self.token}"), (200, b"ok"))
        self.assertEqual(self.reached, ["/mcp"])

    async def test_duplicate_authority_rejected(self) -> None:
        for key in (b"host", b"origin", b"authorization"):
            send = mock.AsyncMock()
            await self.guard(
                {"type": "http", "client": ("127.0.0.1", 1), "headers": [(key, b"x"), (key.upper(), b"y")]},
                mock.AsyncMock(),
                send,
            )
            self.assertEqual(send.await_args_list[0].args[0]["status"], 400)
        self.assertEqual(self.reached, [])

    async def test_rejections_never_reach_app(self) -> None:
        good = f"Bearer {self.token}"
        cases = [
            (dict(auth=None), 401),
            (dict(auth="Bearer xmcp_sai"), 401),
            (dict(auth=good, ip="10.0.0.5"), 403),
            (dict(auth=good, host="evil.example"), 421),
            (dict(auth=good, origin="https://evil.example"), 403),
        ]
        for kwargs, status in cases:
            got, body = await self._request(**kwargs)  # type: ignore[arg-type]  # cố ý truyền sai kiểu để kiểm lỗi
            self.assertEqual(got, status, str(kwargs))
            self.assertIn(b"error", body)
        self.assertEqual(self.reached, [])

    async def test_missing_client_is_rejected(self) -> None:
        sent: list[dict[str, Any]] = []

        async def send(message: dict[str, Any]) -> None:
            sent.append(message)

        async def receive() -> dict[str, Any]:  # pragma: no cover
            return {"type": "http.request"}

        await self.guard(
            {"type": "http", "path": "/mcp", "headers": [(b"host", b"127.0.0.1")]}, receive, send
        )
        self.assertEqual(sent[0]["status"], 403)

    async def test_non_http_scopes_pass_through(self) -> None:
        seen: list[str] = []

        async def inner(scope: Any, receive: Any, send: Any) -> None:
            seen.append(scope["type"])

        await HubGuard(inner, self.store)({"type": "lifespan"}, None, None)  # type: ignore[arg-type]  # cố ý truyền sai kiểu để kiểm lỗi
        self.assertEqual(seen, ["lifespan"])


class BuildAppTest(unittest.TestCase):
    def test_refuses_non_loopback_and_builds_for_loopback(self) -> None:
        store = Store.open(":memory:")
        self.addCleanup(store.close)
        with self.assertRaises(ConfigError):
            build_app(store, "0.0.0.0", 8930)  # noqa: S104 - kiểm hub từ chối địa chỉ nghe rộng
        self.assertTrue(callable(build_app(store, "127.0.0.1", 8930)))
        asyncio.run(asyncio.sleep(0))


if __name__ == "__main__":
    unittest.main()
