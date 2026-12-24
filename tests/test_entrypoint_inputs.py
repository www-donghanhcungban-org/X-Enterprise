"""Input xấu ở mọi cửa vào (BASE-SEC-001): lệnh con CLI, tool MCP và tầng HTTP đều phải từ chối có kiểm soát.

Mỗi tool có một lời gọi hợp lệ (`TOOLS`); test tự thay từng tham số bằng giá trị sai kiểu, `null`, ngoài khoảng, quá dài,
Unicode lạ. Quan hệ gãy (mã không có, thiếu tham số đi kèm) khai tay ở `BROKEN`, lệnh con khai ở `CLI` và `XE_CLI`.
`CompletenessTest` đỏ khi có lệnh con, tool hay tham số mới chưa có dòng nào.
"""

from __future__ import annotations

import argparse
import contextlib
import io
import json
import os
import subprocess
import tempfile
import unittest
from collections.abc import Callable, Iterable, Iterator
from pathlib import Path
from typing import Any
from unittest import mock

import httpx2 as httpx
from mcp import Client
from mcp.server.mcpserver import MCPServer

from xmcp import cli, handoff, messages, server, xe
from xmcp.auth import issue_agent
from xmcp.cad_server import build_cad_server
from xmcp.enterprise import administer, initialize, register
from xmcp.repos import add_repo
from xmcp.server import build_app, build_branch_server, build_server
from xmcp.store import Store

Args = dict[str, Any]

LONG = "z" * 100_000
HUGE = 2**70
SHA = "a" * 64
ODD_TEXT = ("a\x00b", "a\x1b[2Jb", "a\u202eb", "a\x85b")
ODD_NAMES = (*ODD_TEXT, "a\nb", "a\tb", LONG, "", "  ")
KEY = "lan-gui-0001"

# ------------------------------------------------------------------------------------------------- tool MCP

# Máy chủ → tool → lời gọi hợp lệ, đủ mọi tham số để từng tham số một được thử giá trị xấu.
TOOLS: dict[str, dict[str, Args]] = {
    "main": {
        "prime": {"repo": "own/x", "max_chars": 6000},
        "project_search": {"project": "Demo", "query": "D21"},
        "repo_list": {"max_chars": 6000},
        "search": {"query": "chào", "limit": 10},
        "memory_recall": {"scope": "global", "query": "bơm"},
        "memory_propose": {"scope": "global", "topic": "bơm", "body": "dự phòng", "source": "R1", "base": 0},
        "msg_send": {
            "body": "chào", "to": ["b"], "kind": "note", "repo": "own/x", "task_ref": "T-1", "importance": 0,
            "reply_to": 1, "idempotency_key": KEY,
        },
        "msg_inbox": {"repo": "own/x", "thread_id": 1, "limit": 20, "max_chars": 6000},
        "msg_ack": {"message_id": 2},
        "handoff_write": {
            "repo": "own/x", "goal": "g", "state_summary": "s", "task_ref": "T-2", "done": ["a"],
            "decisions": [{"what": "a", "why": "b"}], "next_steps": ["a"], "open_questions": ["a"],
            "gotchas": ["a"], "verification": [{"cmd": "test", "exit_code": 0}], "human_questions": ["a"],
            "to_agent": "b", "snapshot": False, "idempotency_key": KEY,
        },
        "handoff_read": {"repo": "own/x", "task_ref": "T-1", "handoff_id": 1, "max_chars": 6000},
        "handoff_accept": {"handoff_id": 1},
        "claim": {
            "action": "acquire", "repo": "own/x", "path_globs": ["src/**"], "task_ref": "T-1", "branch": "feat/a",
            "worktree": "../x-feat", "exclusive": True, "ttl_minutes": 30, "idempotency_key": KEY,
        },
    },
    "branch": {
        "branch_work": {"action": "acquire", "repo": "own/x", "branch": "feat/a", "ttl_seconds": 60},
    },
    "cad": {
        "cad_status": {"app": "autocad"},
        "cad_catalog": {"app": "autocad", "search": "layer", "limit": 20, "max_chars": 6000},
        "cad_block_catalog": {
            "he": "OG", "nhom": "a", "search": "a", "limit": 20, "offset": 0, "include_rules": False,
        },
        "cad_query": {
            "app": "autocad", "query": "layers", "limit": 5, "params": {"a": 1}, "document_id": "d.dwg",
            "max_chars": 6000,
        },
        "cad_preview": {"app": "autocad", "command": "purge", "config": {"a": 1}, "document_id": "d.dwg"},
        "cad_commit": {"app": "autocad", "preview_token": "0" * 32},
        "cad_job": {"app": "autocad", "job_id": "a-1", "cancel": False},
    },
    "xe": {
        "xe_task": {
            "project": "A", "action": "create", "task": "U", "version": 0, "assignee": "bot", "source": "dwg:1",
            "digest": SHA, "text": "kiểm tra",
        },
    },
}  # fmt: skip

# Tham số loại trừ nhau với lời gọi hợp lệ ở trên → lời gọi dùng để thử riêng nó.
EXTRA: dict[str, dict[str, Args]] = {
    "claim": {"claim_id": {"action": "renew", "claim_id": 1}},
    "branch_work": {
        "lease_id": {"action": "renew", "repo": "own/x", "branch": "feat/a", "lease_id": "0" * 32},
        "checkpoint_sha": {"action": "checkpoint", "repo": "own/x", "branch": "feat/a", "checkpoint_sha": "a" * 40},
        "checkpoint_note": {
            "action": "checkpoint", "repo": "own/x", "branch": "feat/a", "checkpoint_sha": "a" * 40,
            "checkpoint_note": "a",
        },
    },
}  # fmt: skip

# Tool → các thay đổi làm gãy quan hệ hay ngữ nghĩa. Giá trị `...` = bỏ hẳn tham số đó.
BROKEN: dict[str, list[Args]] = {
    "prime": [{"repo": "không/có"}],
    "project_search": [{"project": "ChuaDangKy"}, {"query": "   "}],
    "repo_list": [{"max_chars": HUGE}],
    "search": [{"query": "   "}, {"limit": 0}, {"limit": 51}],
    "memory_recall": [{"scope": "projects/../x"}],
    "memory_propose": [{"base": 99}, {"scope": "projects/ChuaDangKy"}],
    "msg_send": [
        {"to": ["không-có"]},
        {"repo": "không/có"},
        {"reply_to": 999},
        {"reply_to": -1},
        {"kind": "lạ"},
        {"importance": 3},
        {"task_ref": "T-1\n"},
        {"task_ref": "T-١٢"},
        {"body": "  "},
        {"idempotency_key": "ngắn"},
    ],
    "msg_inbox": [{"limit": 0}, {"limit": -5}, {"limit": 51}],
    "msg_ack": [{"message_id": 999}, {"message_id": -1}],
    "handoff_write": [
        {"repo": "không/có"},
        {"to_agent": "không-có"},
        {"task_ref": "T-1\n"},
        {"verification": [{"cmd": "a", "exit_code": "0"}]},
        {"verification": [{"cmd": "a", "exit_code": HUGE}]},
        {"decisions": [{"why": "a"}]},
        {"done": ["a\x1b[2J"]},
        {"done": '["a\\u001b[2J"]'},  # SDK tự giải JSON trong chuỗi: vẫn phải bị kiểm
    ],
    "handoff_read": [
        {"repo": "không/có"},
        {"handoff_id": 999},
        {"handoff_id": -1},
        {"task_ref": "KHÔNG\nPHẢI MÃ"},
    ],
    "handoff_accept": [{"handoff_id": 999}],
    "claim": [
        {"repo": ...},
        {"repo": "không/có"},
        {"action": "renew"},
        {"action": "release"},
        {"action": "renew", "claim_id": 999},
        {"ttl_minutes": 0},
        {"task_ref": "KHÔNG\nPHẢI MÃ"},
        {"branch": "a..b"},
        {"branch": "a\n"},
        {"worktree": "a\nb"},
        {"worktree": ""},
        {"path_globs": ["src/\nx"]},
        {"path_globs": ["../x"]},
    ],
    "branch_work": [
        {"repo": "không/có"},
        {"branch": "refs/heads/a"},
        {"ttl_seconds": 29},
        {"action": "renew"},
        {"action": "checkpoint"},
        {"checkpoint_sha": "a" * 40},
    ],
    "cad_status": [{"app": "word"}],
    "cad_catalog": [{"limit": 0}, {"limit": 101}],
    "cad_block_catalog": [{"he": "ZZ"}, {"offset": -1}, {"offset": 10**9}, {"limit": 0}],
    "cad_query": [
        {"query": "layers\n"},
        {"limit": 0},
        {"limit": ...},
        {"query": "show_entities"},
        {"document_id": " "},
    ],
    "cad_preview": [
        {"command": "purge\n"},
        {"command": "khong_co_lenh"},
        {"command": "layers"},
        {"document_id": " "},
    ],
    "cad_commit": [{"preview_token": "0" * 32 + "\n"}, {"preview_token": "f" * 32}],
    "cad_job": [{"job_id": "../x"}, {"job_id": "việc"}, {"job_id": "a\n"}],
    "xe_task": [
        {"project": "../A"},
        {"version": 7},
        {"assignee": "không-có"},
        {"digest": "a"},
        {"action": "xoá"},
        {"text": " "},
    ],
}


class StubBridge:
    """Bridge giả trong bộ nhớ: đủ để lời gọi hợp lệ đi trọn đường, không mở kết nối nào."""

    token: str | None = "t" * 40
    flavor = "dhcb"

    def __init__(self, app: str) -> None:
        self.app = app

    def __repr__(self) -> str:
        return f"StubBridge({self.app})"

    def health(self, *, timeout: float = 3.0) -> Args:
        return {"version": "thử"}

    def tools(self) -> Args:
        return {"tools": [{"name": "purge", "writesModel": True}, {"name": "layers", "aliases": []}]}

    def query(self, query: str, **options: Any) -> Args:
        return {"rows": []}

    def execute(self, command: str, config: Args, **options: Any) -> Args:
        return {"success": True, "previewToken": "0" * 32, "documentId": "d.dwg", "summary": "ok"}

    def progress(self, job_id: str) -> Args:
        return {"status": "running"}

    def cancel(self, job_id: str) -> Args:
        return {"status": "running"}


def _accepts(schema: Args, kind: str) -> bool:
    return schema.get("type") == kind or any(_accepts(s, kind) for s in schema.get("anyOf", []))


def bad_values(schema: Args) -> Iterator[Any]:
    """Giá trị xấu suy từ lược đồ của một tham số."""
    if not _accepts(schema, "null"):
        yield None
    if _accepts(schema, "string"):
        yield from (5, ["a"], LONG, *ODD_TEXT, "a\ud800")
    elif _accepts(schema, "integer"):
        yield from ("mười", True, 1.5, HUGE, -HUGE)
    elif _accepts(schema, "boolean"):
        yield from ("có", 7, [])
    elif _accepts(schema, "array"):
        yield from (5, {"a": 1}, [None], [LONG], ["a\x00b"], ["a"] * 1000)
    else:
        assert _accepts(schema, "object"), schema
        yield from (5, ["a"], {"a\x00": 1}, {"a": "\x1b[2J"}, {"a": {"b": [HUGE]}}, {"a": LONG})


def missing_rows(tools: Iterable[tuple[str, Args]], good: dict[str, Args]) -> list[str]:
    """Tool hoặc tham số chưa có dòng input xấu nào."""
    out = []
    for name, schema in tools:
        if name not in good or not BROKEN.get(name):
            out.append(name)
            continue
        covered = good[name].keys() | EXTRA.get(name, {}).keys()
        out += [f"{name}.{key}" for key in schema.get("properties", {}) if key not in covered]
    return out


class Sandbox(unittest.IsolatedAsyncioTestCase):
    """Mọi đường dẫn mặc định (kho, AppData, hồ sơ người dùng) trỏ vào một thư mục tạm riêng."""

    def setUp(self) -> None:
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name).resolve()
        kept = {k: v for k, v in os.environ.items() if not k.upper().startswith(("XMCP_", "DHCB_"))}
        places = ("XMCP_HOME", "APPDATA", "LOCALAPPDATA", "XDG_DATA_HOME", "HOME", "USERPROFILE")
        patched = mock.patch.dict(os.environ, kept | dict.fromkeys(places, str(self.root)), clear=True)
        patched.start()
        self.addCleanup(patched.stop)

    def open_store(self, name: str = "hub.db") -> Store:
        store = Store.open(self.root / name)
        self.addCleanup(store.close)
        return store

    def servers(self) -> dict[str, MCPServer]:
        """Mọi máy chủ MCP của hub, với đúng dữ liệu mà các lời gọi trong `TOOLS` cần."""
        store = self.open_store()
        repo = self.root / "repo"
        repo.mkdir()
        git = ["git", "-c", "user.name=t", "-c", "user.email=t@example.invalid", "-c", "commit.gpgsign=false"]
        for args in (["init", "-q", "-b", "main"], ["commit", "-q", "--allow-empty", "-m", "c"]):
            subprocess.run([*git, "-C", str(repo), *args], check=True, capture_output=True)
        add_repo(store, "own/x", "/x")
        store.conn.execute("UPDATE repo SET path = ?, win_path = ?", (str(repo), str(repo)))
        agent, _ = issue_agent(store, "a", "codex", cad_write=True)
        other, _ = issue_agent(store, "b", "codex")
        local = store.memory()
        local.register("global")
        local.grant("global", "a", "propose")
        project = self.root / "Demo"
        project.mkdir()
        local.register("projects/Demo", project)
        local.grant("projects/Demo", "a", "propose")
        messages.send(store, agent.id, to=["b"], body="gốc")
        messages.send(store, other.id, to=["a"], body="gửi a")
        handoff.write(store, other.id, "own/x", repo, {"goal": "g", "state_summary": "s", "task_ref": "T-1"})

        own = self.open_store("xe.db")
        initialize(own)
        lead, _ = register(own, "lead")
        register(own, "bot")
        administer(own, "lead", "A", "lead")
        administer(own, "bot", "A", "engineer")
        with mock.patch.object(server, "make_who", return_value=lambda ctx: lead):
            enterprise = server._enterprise_server(own)
        return {
            "main": build_server(store, fixed_agent=agent),
            "branch": build_branch_server(store, fixed_agent=agent),
            "cad": build_cad_server(store, fixed_agent=agent, bridge_factory=StubBridge),
            "xe": enterprise,
        }


class ToolInputsTest(Sandbox):
    async def prepare(self, client: Client, tool: str) -> None:
        """`cad_commit` cần một lần xem trước, nếu không thì mọi token đều bị từ chối dù phép kiểm có hỏng."""
        if tool == "cad_commit":
            ready = await client.call_tool("cad_preview", TOOLS["cad"]["cad_preview"])
            self.assertFalse(ready.is_error, ready.content)

    async def refused(self, client: Client, tool: str, args: Args) -> str | None:
        """`None` khi bị từ chối có kiểm soát, ngược lại là mô tả chỗ hỏng."""
        result = await client.call_tool(tool, args)
        text = "\n".join(getattr(part, "text", "") for part in result.content)
        shown = f"{tool} {ascii(args)[:200]} → {ascii(text)[:160]}"
        if not result.is_error:
            return "được nhận: " + shown
        if "Lỗi nội bộ" in text or text == f"Error executing tool {tool}":
            return "lỗi nội bộ: " + shown
        if len(text) > 2000:
            return f"chép lại đầu vào ({len(text)} ký tự): " + shown
        return None

    async def test_every_parameter_rejects_bad_values(self) -> None:
        for kind, mcp in self.servers().items():
            async with Client(mcp) as client:
                for tool in (await client.list_tools()).tools:
                    await self.prepare(client, tool.name)
                    bad: list[str | None] = []
                    for key, schema in tool.input_schema.get("properties", {}).items():
                        base = EXTRA.get(tool.name, {}).get(key, TOOLS[kind][tool.name])
                        for value in bad_values(schema):
                            bad.append(await self.refused(client, tool.name, base | {key: value}))
                    with self.subTest(tool=tool.name):
                        self.assertEqual([line for line in bad if line], [])

    async def test_broken_relations_and_unknown_parameters(self) -> None:
        for kind, mcp in self.servers().items():
            async with Client(mcp) as client:
                for name, good in TOOLS[kind].items():
                    await self.prepare(client, name)
                    bad = [await self.refused(client, name, good | {"To": ["b"]})]
                    for change in BROKEN[name]:
                        args = {k: v for k, v in (good | change).items() if v is not ...}
                        bad.append(await self.refused(client, name, args))
                    with self.subTest(tool=name):
                        self.assertEqual([line for line in bad if line], [])

    async def test_a_trailing_newline_is_refused_by_the_format_check_itself(self) -> None:
        """`$` của `re` bỏ qua xuống dòng cuối. Bước sau cũng từ chối, nên phải đòi đúng thông điệp của phép kiểm."""
        async with Client(self.servers()["cad"]) as client:
            await self.prepare(client, "cad_commit")
            for tool, key, expected in (
                ("cad_preview", "command", "command phải là tên lệnh"),
                ("cad_commit", "preview_token", "previewToken không đúng định dạng"),
                ("cad_query", "query", "tên truy vấn chỉ gồm"),
            ):
                good = TOOLS["cad"][tool]
                result = await client.call_tool(tool, good | {key: good[key] + "\n"})
                self.assertIn(expected, str(result.content), tool)

    async def test_the_good_calls_are_really_good(self) -> None:
        """Không có test này thì một lời gọi mẫu hỏng sẽ làm mọi ca xấu xanh giả."""
        for kind, mcp in self.servers().items():
            async with Client(mcp) as client:
                for name, args in TOOLS[kind].items():
                    await self.prepare(client, name)
                    result = await client.call_tool(name, args)
                    self.assertFalse(result.is_error, f"{name}: {result.content}")

    async def test_unknown_parameter_never_widens_the_audience(self) -> None:
        async with Client(self.servers()["main"]) as client:
            result = await client.call_tool("msg_send", {"body": "riêng cho b", "To": ["b"]})
            self.assertTrue(result.is_error)
            self.assertIn("'To'", str(result.content))
            self.assertIn("reply_to", str(result.content))  # nêu tên đúng để AI tự sửa
            found = await client.call_tool("search", {"query": "riêng"})
            self.assertIn("không có kết quả", str(found.content))

    async def test_ordinary_multiline_vietnamese_text_still_passes(self) -> None:
        async with Client(self.servers()["main"]) as client:
            body = "Dòng một\r\n\tdòng hai\n👩‍🔧 Ống Ø21"
            self.assertFalse((await client.call_tool("msg_send", {"body": body, "to": ["b"]})).is_error)
            self.assertFalse(
                (await client.call_tool("msg_send", {"body": body, "importance": "1"})).is_error
            )  # số viết dạng chữ không mất thông tin nên SDK vẫn đổi giúp


# ------------------------------------------------------------------------------------------------------ CLI

# Lệnh con → các dòng đối số xấu, chạy với kho tạm. Mọi dòng phải ra mã 2, một thông báo và không có traceback.
CLI: dict[str, list[list[str]]] = {
    "memory init": [["projects/../x"], [LONG], ["global\n"], ["projects/Demo", "--folder", "khong-co"]],
    "memory grant": [["global", "khong-co", "read"], ["global", "reader", "root"], ["global"]],
    "memory propose": [
        ["global", "", "b", "s"],
        ["global", "a", LONG, "s"],
        ["global", "a", "b\x1b[2J", "s"],
        ["global", "a\x00", "b", "s"],
        ["global", "a", "b", "s", "--base", "một"],
        ["global", "a", "b", "s", "--base", str(HUGE)],
        ["global", "a", "b", "s", "--expires", "mai"],
        ["global", "a", "b", "s", "--expires", "2000-01-01T00:00:00+00:00"],
        ["global", "a", "b", "s", "--expires", "9999-12-31T23:59:59-23:59"],
    ],
    "memory approve": [["global", "0"], ["global", str(HUGE)], ["global", "x"], ["office", "1"]],
    "memory reject": [["global", "99"], ["global"]],
    "memory withdraw": [["global", "99"], ["global"]],
    "memory recall": [["global", "*"], ["global", LONG], ["projects/ChuaDangKy"], ["sai phạm vi"]],
    "memory history": [["office"], []],
    "memory backup": [["office", "ban-sao"], ["global"]],
    "memory restore": [["global", "khong-co.sqlite", "--yes"], ["global"]],
    "launcher open": [["thừa"]],
    "launcher sync": [["--config", "khong-co.json"], ["--config", "deep.json"], ["--home", "Ubuntu"]],
    "doctor": [["--timeout", "nan"], ["--timeout", "-1"], ["--timeout", "x"]],
    "config": [
        ["word"],
        ["codex", "--host", "8.8.8.8"],
        ["codex", "--port", "0"],
        ["codex", "--port", str(HUGE)],
        ["codex", "--name", "máy²"],
        ["codex", "--name", "a]\n[b"],
        ["codex", "--name", LONG],
        ["codex", "--name", ""],
    ],
    "hook": [["codex", "--repo", "demo"], ["claude-code", "--repo", "demo\n"], ["claude-code", "--repo", LONG]],
    "agents-snippet": [["--repo", "demo\n"], ["--repo", "a/../b"], ["--repo", ""], ["--repo", LONG]],
    "precommit": [[], ["--repo"], ["--repo", "demo", "--strict=1"]],
    "precommit-hook": [["--repo", "demo\n"], ["--repo", "$(x)"], []],
    "prime": [["khong/co"], ["demo", "--max-chars", "x"], []],
    "serve": [["--host", "0.0.0.0"], ["--port", "70000"], ["--port", "x"], ["--host", "a\x00"]],  # noqa: S104 - kiểm hub từ chối địa chỉ nghe rộng
    "branch-run": [
        ["--repo", "demo", "--branch", "a"],
        ["--repo", "demo", "--branch", "a", "--port", "0", "--", "x"],
        ["--repo", "demo", "--", "x"],
    ],
    "stdio": [[], ["thừa"]],
    "token create": [*([name, "--program", "x"] for name in ODD_NAMES), ["x", "--program", "a\nb"], ["x"]],
    "token rotate": [["khong-co", "--yes"], [], ["reader"]],
    "token list": [["thừa"]],
    "token create-all": [["thừa"]],
    "token grant": [["khong-co"], [], ["reader", "--all"]],
    "setup": [["word"], ["codex", "--dry-run", "--port", "0"], ["codex", "--dry-run", "--host", "example.com"]],
    "repo add": [
        ["Bad Slug", "/x"],
        ["a/../b", "/x"],
        ["_a", "/x"],
        [LONG, "/x"],
        ["b", "tuong-doi"],
        ["b", "/x\n\x1b[31m"],
        ["b", "/" + LONG],
        ["b", "/x/../y"],
        ["b", "/x", "--distro", "bad name!/.."],
        ["b", "/x", "--distro", ""],
        ["b"],
    ],
    "repo list": [["thừa"]],
    "repo import": [["--config", "khong-co.json"], ["--config", "deep.json"], ["--config", "list.json"]],
    "inbox": [["khong-co"], []],
    "handoff show": [["khong/co"], ["demo", "--task", "KHÔNG"], []],
}  # fmt: skip

XE_CLI: dict[str, list[list[str]]] = {
    "register": [["a b", "--token-file", "t"], ["x", "--owner", "khong-co", "--token-file", "t"], ["x"]],
    "grant": [
        ["khong-co", "A", "lead"],
        ["bot", "../A", "lead"],
        ["bot", "A", "vua"],
        ["bot", "A", "lead", "--days", "0"],
        ["bot", "A", "lead", "--days", str(HUGE)],
    ],
    "revoke": [["khong-co"], []],
    "serve": [["--host", "0.0.0.0"], ["--port", "0"]],  # noqa: S104 - kiểm hub từ chối địa chỉ nghe rộng
}


def leaves(parser: argparse.ArgumentParser, prefix: str = "") -> Iterator[str]:
    """Tên mọi lệnh con không còn lệnh con nào bên dưới."""
    children = [a for a in parser._actions if isinstance(a, argparse._SubParsersAction)]
    if not children:
        yield prefix.strip()
    for action in children:
        for name, child in action.choices.items():
            yield from leaves(child, f"{prefix} {name}")


class CliInputsTest(Sandbox):
    def setUp(self) -> None:
        super().setUp()
        store = Store.open(self.root / "hub.db")
        issue_agent(store, "reader", "codex")
        add_repo(store, "demo", str(self.root / "demo"))
        store.memory().register("global")
        store.close()
        own = Store.open(self.root / "xe.db")
        initialize(own)
        register(own, "bot")
        own.close()
        (self.root / "deep.json").write_text("[" * 200_000, encoding="utf-8")
        (self.root / "list.json").write_text("[]", encoding="utf-8")
        # Đường dẫn tương đối trong bảng không được chạm thư mục đang làm việc.
        self.addCleanup(os.chdir, Path.cwd())
        os.chdir(self.root)

    def check(self, words: list[str], call: Callable[[], object]) -> None:
        label = ascii(words)[:120]
        err = io.StringIO()
        with (
            mock.patch("sys.stdin", io.StringIO("")),
            contextlib.redirect_stdout(io.StringIO()),
            contextlib.redirect_stderr(err),
            self.subTest(label),
        ):
            try:
                code = call()
            except SystemExit as exc:
                code = exc.code
            shown = f"{label}: {ascii(err.getvalue())[:300]}"
            self.assertEqual(code, 2, shown)
            self.assertTrue(err.getvalue().strip(), shown)
            self.assertNotIn("Traceback", err.getvalue(), shown)
            self.assertNotIn("lỗi nội bộ", err.getvalue(), shown)

    def test_every_subcommand_rejects_bad_input(self) -> None:
        for command, rows in CLI.items():
            for row in [["--khong-co-tham-so-nay"], *rows]:
                words = [*command.split(), *row]
                self.check(words, lambda words=words: cli.main(words))  # type: ignore[misc]  # mypy không suy ra kiểu mặc định của lambda

    def test_every_xe_subcommand_rejects_bad_input(self) -> None:
        for command, rows in XE_CLI.items():
            for row in [["--khong-co-tham-so-nay"], *rows]:
                with mock.patch("sys.argv", ["xe", command, *row]):
                    self.check([command, *row], xe.main)
        self.assertFalse((self.root / "t").exists())  # đăng ký hỏng không để lại tệp token

    def test_oversized_stdin_is_refused_without_reading_it_all(self) -> None:
        asked = []

        class Endless(io.StringIO):
            def read(self, size: int | None = -1, /) -> str:
                asked.append(size)
                return "z" * 100_000

        with mock.patch("sys.stdin", Endless()), contextlib.redirect_stderr(io.StringIO()):
            self.assertEqual(cli.main(["memory", "propose", "global", "a", "-", "s"]), 2)
        self.assertTrue(asked and all(size and 0 < size < 1_000_000 for size in asked), asked)


# ----------------------------------------------------------------------------------------------------- HTTP


class HttpInputsTest(Sandbox):
    async def test_body_and_headers(self) -> None:
        store = self.open_store()
        _, token = issue_agent(store, "a", "codex")
        app = build_app(store)
        good: dict[str, str | None] = {
            "authorization": f"Bearer {token}",
            "accept": "application/json, text/event-stream",
            "content-type": "application/json",
        }
        ping = json.dumps({"jsonrpc": "2.0", "id": 1, "method": "ping"}).encode()
        rows: list[tuple[str, dict[str, str | None], bytes, int]] = [
            ("thiếu token", {"authorization": None}, ping, 401),
            ("token sai", {"authorization": "Bearer xmcp_sai"}, ping, 401),
            ("token dài", {"authorization": "Bearer xmcp_" + LONG}, ping, 401),
            ("token rỗng", {"authorization": "Bearer "}, ping, 401),
            ("Host lạ", {"host": "evil.example"}, ping, 421),
            ("Origin lạ", {"origin": "https://evil.example"}, ping, 403),
            ("không khai kiểu", {"content-type": None}, ping, 400),
            ("sai kiểu nội dung", {"content-type": "text/plain"}, ping, 400),
            ("thân rỗng", {}, b"", 400),
            ("JSON hỏng", {}, b"{", 400),
            ("không phải UTF-8", {}, b'{"a": "\xff"}', 400),
            ("JSON lồng quá sâu", {}, b"[" * 100_000, 400),
            ("không phải JSON-RPC", {}, b"5", 400),
            ("null", {}, b"null", 400),
            ("quá lớn", {}, b" " * (5 * 1024 * 1024), 413),
        ]
        transport = httpx.ASGITransport(app=app, client=("127.0.0.1", 5555))
        async with contextlib.AsyncExitStack() as stack:
            for endpoint in app.apps.values():
                await stack.enter_async_context(endpoint.router.lifespan_context(endpoint))
            async with httpx.AsyncClient(transport=transport, base_url="http://127.0.0.1:8930") as client:
                for path in app.apps:
                    for label, change, body, status in rows:
                        headers = {k: v for k, v in (good | change).items() if v is not None}
                        reply = await client.post(path, headers=headers, content=body)
                        with self.subTest(path=path, row=label):
                            self.assertEqual(reply.status_code, status, reply.text[:200])
                            self.assertNotIn("Traceback", reply.text)
                            self.assertLess(len(reply.text), 2000)


# ------------------------------------------------------------------------------------------- không sót cửa nào


class CompletenessTest(Sandbox):
    async def test_every_tool_and_parameter_has_a_bad_input_row(self) -> None:
        servers = self.servers()
        self.assertEqual(servers.keys(), TOOLS.keys())
        for kind, mcp in servers.items():
            listed = [(t.name, t.input_schema) for t in await mcp.list_tools()]
            self.assertEqual(missing_rows(listed, TOOLS[kind]), [])
            self.assertEqual({name for name, _ in listed}, TOOLS[kind].keys())

    async def test_a_new_tool_turns_the_check_red(self) -> None:
        mcp = self.servers()["branch"]

        async def tool_moi(repo: str) -> str:
            return repo  # pragma: no cover - chỉ đăng ký, không gọi

        mcp.add_tool(tool_moi)
        listed = [(t.name, t.input_schema) for t in await mcp.list_tools()]
        self.assertEqual(missing_rows(listed, TOOLS["branch"]), ["tool_moi"])
        changed: list[tuple[str, Args]] = [("branch_work", {"properties": {"repo": {}, "tham_so_moi": {}}})]
        self.assertEqual(missing_rows(changed, TOOLS["branch"]), ["branch_work.tham_so_moi"])

    async def test_no_endpoint_outside_the_table(self) -> None:
        store = self.open_store()
        self.assertEqual(set(build_app(store).apps), {"/mcp", "/mcp/cad", "/mcp/branch"})
        initialize(store)
        self.assertEqual(set(build_app(store).apps), {"/mcp"})

    def test_every_subcommand_has_a_bad_input_row(self) -> None:
        self.assertEqual({name for name, rows in CLI.items() if rows}, set(leaves(cli.build_parser())))
        self.assertEqual({name for name, rows in XE_CLI.items() if rows}, set(leaves(xe.build_parser())))
        parser = argparse.ArgumentParser()
        parser.add_subparsers().add_parser("moi")
        self.assertEqual(set(leaves(parser)) - CLI.keys(), {"moi"})


if __name__ == "__main__":
    unittest.main()
