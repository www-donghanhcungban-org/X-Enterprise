"""Nghiệm thu log an toàn, handler lỗi toàn cục và timeout tường minh (BASE-ERR-002/003/004/007/008/009)."""

import ast
import asyncio
import io
import json
import logging
import re
import unittest
from contextlib import redirect_stderr
from pathlib import Path
from typing import Any
from unittest.mock import patch

from xmcp import cli, logs
from xmcp.server import HubServer, ToolFailure, friendly

ROOT = Path(__file__).resolve().parents[1]
LEAK = re.compile(r"(Traceback|at .*\.(js|py|java)|SELECT |/home/|/var/|[A-Za-z]:\\\\|File \")")


def render(message: str = "x", **extra: object) -> dict[str, Any]:
    record = logging.LogRecord("xmcp", logging.INFO, __file__, 1, message, (), None)
    record.__dict__.update(extra)
    body: dict[str, Any] = json.loads(logs.JsonFormatter().format(record))
    return body


class LogTest(unittest.TestCase):
    def test_secrets_are_redacted(self) -> None:
        body = render(
            "gọi với Authorization: Bearer abcdef1234567890",
            password="hunter2",  # noqa: S106 - giá trị giả để kiểm che
            data={"api_key": "k", "nested": [{"Token": "t"}], "ok": 1},
        )
        text = json.dumps(body)
        for secret in ("hunter2", "abcdef1234567890", '"k"', '"t"'):
            self.assertNotIn(secret, text)
        self.assertEqual(body["password"], "[REDACTED]")
        self.assertEqual(body["data"]["api_key"], "[REDACTED]")
        self.assertEqual(body["data"]["ok"], 1)
        self.assertEqual(logs.redact(object(), "x")[:1], "<")
        self.assertIsNone(logs.redact(None, "x"))

    def test_secrets_are_redacted_everywhere_in_an_exception(self) -> None:
        bearer, token = "Bearer " + "abcdef1234567890", "xmcp_" + "Q" * 43
        try:
            try:
                raise KeyError(f"gọi hỏng với {bearer}")
            except KeyError as inner:
                raise RuntimeError(f"token {token} bị từ chối") from inner
        except RuntimeError as exc:
            record = logging.LogRecord(
                "xmcp", logging.ERROR, __file__, 1, "lỗi", (), (type(exc), exc, exc.__traceback__)
            )
        line = logs.JsonFormatter().format(record)
        self.assertNotIn("abcdef1234567890", line)
        self.assertNotIn(token, line)
        self.assertEqual(len(json.loads(line)["exception.causes"]), 2)

    def test_secrets_glued_to_other_characters_are_redacted(self) -> None:
        """KeyError in khoá bằng repr, nên xuống dòng thành chữ n dính liền trước token."""
        token = "xmcp_" + "Q" * 43
        exc = KeyError(f"dòng 1\n{token}\nBearer abcdef1234567890")
        record = logging.LogRecord("xmcp", logging.ERROR, __file__, 1, "lỗi", (), (KeyError, exc, None))
        for text in (logs.JsonFormatter().format(record), logs.mask(f"token_{token} %20{token}")):
            self.assertNotIn(token, text)
            self.assertNotIn("abcdef1234567890", text)

    def test_quoted_secret_is_masked_up_to_the_closing_quote(self) -> None:
        for text in (
            'password="mot hai, BA" sau',
            "password = 'mot hai; BA' sau",
            '{"secret_key": "mot) hai BA", "ok": "sau"}',
            'token="mot \\" hai BA" sau',
            r'"{\"api_key\": \"mot hai BA\", \"ok\": \"sau\"}"',
            r'"{\"api_key\": \"mot \\\" hai BA\", \"ok\": \"sau\"}"',
            "token='mot\nhai BA' sau",
            "mật khẩu: 'mot hai BA' sau",
            "secret_key=BA sau",
            "SECRET-KEY: BA sau",
            "aws_secret_access_key=BA sau",
        ):
            with self.subTest(text):
                masked = logs.mask(text)
                self.assertNotRegex(masked, "mot|hai|BA")
                self.assertIn(logs.REDACTED, masked)
                self.assertIn("sau", masked)

    def test_secret_with_no_closing_quote_is_masked_to_the_end_of_the_line(self) -> None:
        self.assertEqual(logs.mask('token="mot hai\ndòng sau'), 'token="[REDACTED]\ndòng sau')
        self.assertEqual(logs.mask("khoá 'a b' còn nguyên"), "khoá 'a b' còn nguyên")
        self.assertEqual(logs.mask(""), "")

    def test_unclosed_quote_does_not_borrow_the_next_secret(self) -> None:
        """Nháy mở của bí mật sau không được coi là nháy đóng của khoá trước."""
        for text in (
            'token="abc\npassword="SECRETVALUE123"',
            'password="abc\\" token="SECRETVALUE123"',
            'raise ValueError("Sai token: " + json.dumps(v))\nValueError: Sai token: "SECRETVALUE123"',
        ):
            with self.subTest(text):
                self.assertNotIn("SECRETVALUE123", logs.mask(text))

    def test_log_injection_is_one_json_line(self) -> None:
        record = logging.LogRecord(
            "xmcp", logging.ERROR, __file__, 1, "vào\n[ERROR] fake\r\x1b[31m", (), None
        )
        line = logs.JsonFormatter().format(record)
        self.assertNotIn("\n", line)
        self.assertEqual(len(line.splitlines()), 1)
        self.assertIn("[ERROR] fake", json.loads(line)["message"])
        self.assertEqual(json.loads(line)["message"].count("\n"), 0)

    def test_exception_fields_and_unbroken_cause_chain(self) -> None:
        try:
            try:
                raise KeyError("gốc")
            except KeyError as inner:
                raise RuntimeError("bọc") from inner
        except RuntimeError as exc:
            record = logging.LogRecord(
                "xmcp", logging.ERROR, __file__, 1, "lỗi", (), (type(exc), exc, exc.__traceback__)
            )
        body = json.loads(logs.JsonFormatter().format(record))
        self.assertEqual(body["exception.type"], "RuntimeError")
        self.assertEqual(body["exception.message"], "bọc")
        self.assertIn("Traceback", body["exception.stacktrace"])
        self.assertEqual(
            [c["exception.type"] for c in body["exception.causes"]], ["RuntimeError", "KeyError"]
        )

    def test_context_chain_without_cause(self) -> None:
        try:
            try:
                raise ValueError("a")
            except ValueError:
                raise OSError("b") from None
        except OSError as exc:
            chain = logs._causes(exc)
        self.assertEqual(len(chain), 1)
        try:
            try:
                raise ValueError("a")
            except ValueError:
                raise OSError("b")  # noqa: B904 - kiểm __context__
        except OSError as exc:
            self.assertEqual(len(logs._causes(exc)), 2)

    def test_sdk_messages_are_masked_too(self) -> None:
        token = "xmcp_" + "Q" * 43
        HubServer("thu")
        sink = io.StringIO()
        log = logging.getLogger("mcp")
        self.assertFalse(log.propagate)  # không còn bản ghi thô thứ hai
        with patch.object(log.handlers[0], "stream", sink):
            logging.getLogger("mcp.server.mcpserver.server").info(
                "Tool %r failed: %r", "msg_send", f"to {token}"
            )
        self.assertIn("msg_send", json.loads(sink.getvalue())["message"])
        self.assertNotIn(token, sink.getvalue())

    def test_logger_is_configured_once(self) -> None:
        log = logs.get_logger()
        self.assertIs(logs.get_logger(), log)
        self.assertEqual(len(log.handlers), 1)


class GlobalHandlerTest(unittest.TestCase):
    def test_tool_failure_has_reference_and_no_internals(self) -> None:
        @friendly
        async def boom() -> str:
            raise RuntimeError("SELECT * FROM agent /home/x/secret.py Traceback")

        async def call() -> str:
            return await boom()

        stream = io.StringIO()
        with patch.object(logs.get_logger().handlers[0], "stream", stream):
            with self.assertRaises(ToolFailure) as caught:
                asyncio.run(call())
        message = str(caught.exception)
        self.assertRegex(message, r"Mã tham chiếu: [0-9a-f]{12}")
        self.assertIsNone(LEAK.search(message))
        entry = json.loads(stream.getvalue().strip().splitlines()[-1])
        self.assertEqual(entry["level"], "ERROR")
        self.assertIn("RuntimeError", entry["exception.stacktrace"])
        self.assertIn(entry["trace_id"], message)

    def test_cli_unexpected_error_is_one_line_exit_1(self) -> None:
        err = io.StringIO()
        sink = io.StringIO()
        with (
            patch.object(cli, "_main", side_effect=RuntimeError("/var/db SELECT 1")),
            patch.object(logs.get_logger().handlers[0], "stream", sink),
            redirect_stderr(err),
        ):
            self.assertEqual(cli.main(["doctor"]), 1)
        lines = err.getvalue().strip().splitlines()
        self.assertEqual(len(lines), 1)
        self.assertIsNone(LEAK.search(lines[0]))
        self.assertIn("mã tham chiếu", lines[0])
        self.assertIn("RuntimeError", sink.getvalue())


class TimeoutTest(unittest.TestCase):
    def test_every_external_call_has_explicit_timeout(self) -> None:
        names = {
            "run",
            "check_output",
            "check_call",
            "urlopen",
            "open",
            "connect",
            "create_connection",
        }
        bad = []
        for folder in ("src/xmcp", "launcher", "office"):
            for path in (ROOT / folder).rglob("*.py"):
                tree = ast.parse(path.read_text(encoding="utf-8"))
                for node in ast.walk(tree):
                    if not isinstance(node, ast.Call) or not isinstance(node.func, ast.Attribute):
                        continue
                    owner = ast.unparse(node.func.value)
                    watched = (
                        (owner == "subprocess" and node.func.attr in names)
                        or (owner in ("opener", "urllib.request") and node.func.attr in names)
                        or (owner == "sqlite3" and node.func.attr == "connect")
                    )
                    if watched and not any(k.arg == "timeout" for k in node.keywords):
                        bad.append(f"{path.relative_to(ROOT)}:{node.lineno} {owner}.{node.func.attr}")
        self.assertEqual(bad, [])


if __name__ == "__main__":
    unittest.main()
