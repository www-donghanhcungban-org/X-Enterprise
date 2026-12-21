"""Kiểm bộ nối bridge Dhcb-Tools bằng bridge giả (T-030)."""

from __future__ import annotations

import json
import os
import socket
import tempfile
import unittest
from pathlib import Path
from unittest import mock

from tests.fake_bridge import CATALOG, TOKEN, FakeBridge
from xmcp.cad_bridge import (
    APP_PORTS,
    ENV_BRIDGE_TOKEN,
    BridgeClient,
    BridgeError,
    load_token,
    token_file,
)


class TokenTest(unittest.TestCase):
    def test_env_wins_then_file(self) -> None:
        with tempfile.TemporaryDirectory() as d:
            path = Path(d) / "bridge-token.txt"
            path.write_text("f" * 40 + "\n", encoding="utf-8")
            with mock.patch.dict(os.environ, {ENV_BRIDGE_TOKEN: "e" * 40}):
                self.assertEqual(load_token(path), "e" * 40)
            clean = {k: v for k, v in os.environ.items() if k != ENV_BRIDGE_TOKEN}
            with mock.patch.dict(os.environ, clean, clear=True):
                self.assertEqual(load_token(path), "f" * 40)

    def test_rejects_missing_short_and_odd_tokens(self) -> None:
        clean = {k: v for k, v in os.environ.items() if k != ENV_BRIDGE_TOKEN}
        with tempfile.TemporaryDirectory() as d, mock.patch.dict(os.environ, clean, clear=True):
            path = Path(d) / "t.txt"
            with self.assertRaises(BridgeError) as ctx:
                load_token(path)  # không có file
            self.assertEqual(ctx.exception.kind, "no_token")
            for bad in ("ngắn", "a b " * 20, "x" * 31, ""):
                path.write_text(bad, encoding="utf-8")
                with self.assertRaises(BridgeError, msg=bad[:10]):
                    load_token(path)

    def test_default_token_file_location(self) -> None:
        with mock.patch.dict(os.environ, {"APPDATA": "C:/Roaming"}):
            self.assertEqual(token_file(), Path("C:/Roaming") / "DHCB" / "bridge-token.txt")
        clean = {k: v for k, v in os.environ.items() if k != "APPDATA"}
        with mock.patch.dict(os.environ, clean, clear=True):
            self.assertEqual(token_file().name, "bridge-token.txt")


class ClientTest(unittest.TestCase):
    def setUp(self) -> None:
        self.bridge = FakeBridge()
        self.bridge.__enter__()
        self.addCleanup(self.bridge.__exit__)
        self.client = BridgeClient("autocad", port=self.bridge.port, token=TOKEN)

    def test_ports_and_validation(self) -> None:
        self.assertEqual(APP_PORTS, {"autocad": 8766, "revit": 8765})
        self.assertEqual(BridgeClient("revit").base_url, "http://127.0.0.1:8765")
        with self.assertRaises(ValueError):
            BridgeClient("excel")
        with self.assertRaises(ValueError):
            BridgeClient("autocad", host="10.0.0.5")  # không bao giờ ra khỏi loopback
        with self.assertRaises(ValueError):
            BridgeClient("autocad", host="localhost")

    def test_repr_never_contains_token(self) -> None:
        self.assertNotIn(TOKEN, repr(self.client))
        self.assertNotIn(TOKEN, str(self.client))

    def test_health_needs_no_token(self) -> None:
        keyless = BridgeClient("autocad", port=self.bridge.port, token=None)
        with mock.patch.dict(os.environ, {ENV_BRIDGE_TOKEN: ""}):
            self.assertEqual(keyless.health()["status"], "ok")
        self.assertNotIn("authorization", self.bridge.requests[-1]["headers"])

    def test_tools_and_auth_header(self) -> None:
        self.assertEqual(self.client.tools(), CATALOG)
        self.assertEqual(self.bridge.requests[-1]["headers"]["authorization"], f"Bearer {TOKEN}")

    def test_never_sends_browser_headers(self) -> None:
        self.client.tools()
        self.client.query("layers")
        for request in self.bridge.requests:
            self.assertNotIn("origin", request["headers"])
            self.assertNotIn("sec-fetch-site", request["headers"])

    def test_query_body_and_json_content_type(self) -> None:
        reply = self.client.query("layers", params={"limit": 5}, document_id="doc-1")
        sent = json.loads(self.bridge.requests[-1]["body"])
        self.assertEqual(sent, {"query": "layers", "params": {"limit": 5}, "documentId": "doc-1"})
        self.assertEqual(self.bridge.requests[-1]["headers"]["content-type"], "application/json")
        self.assertEqual(reply["echo"], sent)
        with self.assertRaises(ValueError):
            self.client.query("   ")

    def test_wrong_token_is_unauthorized_and_never_echoed(self) -> None:
        bad = BridgeClient("autocad", port=self.bridge.port, token="x" * 40)
        with self.assertRaises(BridgeError) as ctx:
            bad.tools()
        self.assertEqual((ctx.exception.kind, ctx.exception.status), ("unauthorized", 401))
        self.assertNotIn("x" * 40, str(ctx.exception))

    def test_error_kinds_and_job_id(self) -> None:
        cases = {
            400: "bad_request", 403: "forbidden", 404: "not_found", 413: "too_large", 429: "locked_or_busy",
            500: "server", 503: "busy", 504: "timeout",
        }  # fmt: skip
        for status, kind in cases.items():
            self.bridge.query_handler = lambda body, s=status: (s, {"error": f"lỗi {s}", "id": "job-9"})
            with self.assertRaises(BridgeError) as ctx:
                self.client.query("layers")
            self.assertEqual((ctx.exception.kind, ctx.exception.status), (kind, status))
            self.assertEqual(ctx.exception.job_id, "job-9")  # 504 mang id để hỏi /progress, không gửi lại

    def test_error_message_scrubs_token_and_is_capped(self) -> None:
        self.bridge.query_handler = lambda body: (500, {"error": f"lộ {TOKEN} " + "y" * 2000})
        with self.assertRaises(BridgeError) as ctx:
            self.client.query("layers")
        self.assertNotIn(TOKEN, str(ctx.exception))
        self.assertLessEqual(len(ctx.exception.message), 500)

    def test_non_json_and_non_object_replies_are_protocol_errors(self) -> None:
        for raw in (b"<html>", b"[1,2]", b"\xff\xfe"):
            self.bridge.query_handler = lambda body, r=raw: (200, r)
            with self.assertRaises(BridgeError) as ctx:
                self.client.query("layers")
            self.assertEqual(ctx.exception.kind, "protocol")

    def test_error_body_not_json_still_gives_error(self) -> None:
        self.bridge.query_handler = lambda body: (500, "không phải json".encode())
        with self.assertRaises(BridgeError) as ctx:
            self.client.query("layers")
        self.assertEqual((ctx.exception.kind, ctx.exception.message), ("server", "HTTP 500"))

    def test_progress(self) -> None:
        self.assertEqual(self.client.progress("job-1")["status"], "running")
        with self.assertRaises(BridgeError) as ctx:
            self.client.progress("job-404")
        self.assertEqual(ctx.exception.kind, "not_found")
        for bad in ("", "../tools", "a/b", "a b"):
            with self.assertRaises(ValueError, msg=bad):
                self.client.progress(bad)

    def test_execute_sends_command_config_document_and_token(self) -> None:
        out = self.client.execute("delete_entities", {"handles": ["A"], "dryRun": True})
        self.assertTrue(out["success"])
        sent = json.loads(self.bridge.requests[-1]["body"])
        self.assertEqual((sent["command"], sent["config"]["dryRun"]), ("delete_entities", True))
        self.assertNotIn("previewToken", sent)  # chỉ gửi khi có
        self.client.execute(
            "delete_entities",
            {"handles": ["A"], "dryRun": False},
            document_id="doc-1",
            preview_token=out["previewToken"],
        )
        sent = json.loads(self.bridge.requests[-1]["body"])
        self.assertEqual((sent["documentId"], sent["previewToken"]), ("doc-1", out["previewToken"]))
        with self.assertRaises(ValueError):
            self.client.execute(" ", {})

    def test_execute_returns_business_failure_but_raises_on_timeout(self) -> None:
        out = self.client.execute(
            "delete_entities", {"dryRun": False}
        )  # thiếu token: bridge trả 500 success:false
        self.assertFalse(out["success"])
        self.assertIn("E-PREVIEW-REQUIRED", out["errors"][0])
        self.bridge.commit_mode = "timeout"
        token = self.client.execute("delete_entities", {"handles": ["Z"]})["previewToken"]
        with self.assertRaises(BridgeError) as ctx:
            self.client.execute(
                "delete_entities",
                {"handles": ["Z"], "dryRun": False},
                document_id="doc-1",
                preview_token=token,
            )
        self.assertEqual((ctx.exception.kind, ctx.exception.job_id), ("timeout", "job-1"))

    def test_execute_plain_server_error_still_raises(self) -> None:
        self.bridge.execute = lambda body: (500, {"error": "Lỗi nội bộ Bridge"})  # type: ignore[method-assign]  # gán giả lập trong test
        with self.assertRaises(BridgeError) as ctx:
            self.client.execute("delete_entities", {})
        self.assertEqual(ctx.exception.kind, "server")

    def test_cancel(self) -> None:
        running = self.client.cancel("job-1")  # 409: việc đã nhận, trả chi tiết thay vì ném
        self.assertEqual(running["status"], "running")
        with self.assertRaises(BridgeError) as ctx:
            self.client.cancel("job-404")
        self.assertEqual(ctx.exception.kind, "not_found")
        with self.assertRaises(ValueError):
            self.client.cancel("../x")

    def test_does_not_follow_redirects(self) -> None:
        self.bridge.query_redirect = "/health"
        self.bridge.query_handler = lambda body: (302, {"error": "chuyển hướng"})
        with self.assertRaises(BridgeError) as ctx:
            self.client.query("layers")
        self.assertEqual(ctx.exception.status, 302)
        self.assertEqual(len(self.bridge.requests), 1)

    def test_unreachable_port_is_clear_error(self) -> None:
        with socket.socket() as sock:
            sock.bind(("127.0.0.1", 0))
            free = int(sock.getsockname()[1])
        down = BridgeClient("autocad", port=free, token=TOKEN)
        with self.assertRaises(BridgeError) as ctx:
            down.health(timeout=2)
        self.assertEqual(ctx.exception.kind, "unreachable")
        self.assertIn(str(free), ctx.exception.message)

    def test_timeout_is_reported_as_timeout(self) -> None:
        with mock.patch("urllib.request.OpenerDirector.open", side_effect=TimeoutError):
            with self.assertRaises(BridgeError) as ctx:
                self.client.health()
        self.assertEqual(ctx.exception.kind, "timeout")

    def test_oversized_reply_is_rejected(self) -> None:
        with mock.patch("xmcp.cad_bridge.MAX_RESPONSE_BYTES", 10):
            self.bridge.query_handler = lambda body: (200, {"rows": ["x" * 50]})
            with self.assertRaises(BridgeError) as ctx:
                self.client.query("layers")
        self.assertEqual(ctx.exception.kind, "protocol")


if __name__ == "__main__":
    unittest.main()
