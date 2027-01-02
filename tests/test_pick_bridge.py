"""Chọn bridge: chỉ có add-in X-MCP cho AutoCAD, token riêng, không dự phòng sang bridge ngoài dự án (ADR-0012)."""

from __future__ import annotations

import os
import re
import socket
import tempfile
import unittest
from pathlib import Path
from typing import Any
from unittest import mock

from tests.fake_bridge import TOKEN, FakeBridge
from xmcp import cad_bridge
from xmcp.cad_bridge import BridgeClient, BridgeError, load_token, pick_bridge

SOURCE = Path(__file__).resolve().parents[1]


def free_port() -> int:
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        return int(sock.getsockname()[1])


class TokenTest(unittest.TestCase):
    def test_env_then_file_then_errors(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "t.txt"
            with mock.patch.dict(os.environ, {"XMCP_AUTOCAD_BRIDGE_TOKEN": ""}):
                with self.assertRaises(BridgeError) as missing:
                    load_token(path)
                self.assertEqual(missing.exception.kind, "no_token")
                path.write_text("a" * 40 + "\n", encoding="utf-8")
                self.assertEqual(load_token(path), "a" * 40)
            with mock.patch.dict(os.environ, {"XMCP_AUTOCAD_BRIDGE_TOKEN": "b" * 40}):
                self.assertEqual(load_token(path), "b" * 40)  # env ưu tiên
            with mock.patch.dict(os.environ, {"XMCP_AUTOCAD_BRIDGE_TOKEN": "co khoang trang " * 3}):
                with self.assertRaises(BridgeError):
                    load_token(path)

    def test_token_of_the_removed_bridge_is_ignored(self) -> None:
        with tempfile.TemporaryDirectory() as tmp, FakeBridge() as bridge:
            old = Path(tmp) / "DHCB" / "bridge-token.txt"
            old.parent.mkdir()
            old.write_text(TOKEN, encoding="utf-8")
            env = {"APPDATA": tmp, "DHCB_BRIDGE_TOKEN": TOKEN, "XMCP_AUTOCAD_BRIDGE_TOKEN": ""}
            with mock.patch.dict(os.environ, env):
                client = BridgeClient("autocad", port=bridge.port)
                with self.assertRaises(BridgeError) as denied:
                    client.query("layers")
                self.assertEqual(denied.exception.kind, "no_token")
                self.assertEqual(bridge.requests, [])
                with mock.patch.dict(os.environ, {"XMCP_AUTOCAD_BRIDGE_TOKEN": TOKEN}):
                    self.assertEqual(client.query("layers")["echo"]["query"], "layers")


class PickBridgeTest(unittest.TestCase):
    def _ports(self, own_port: int) -> Any:
        return mock.patch.dict(cad_bridge.APP_PORTS, {"autocad": own_port})

    def test_every_setting_reaches_the_own_addin(self) -> None:
        for value in ("", "auto", "xmcp"):  # biến đặt sẵn trên máy không đổi kết quả
            with self.subTest(value), mock.patch.dict(os.environ, {"XMCP_CAD_BRIDGE": value}):
                client = pick_bridge("autocad")
                self.assertEqual((client.app, client.effective_port), ("autocad", 8776))

    def test_no_fallback_when_the_addin_is_not_running(self) -> None:
        port = free_port()
        with self._ports(port), mock.patch.dict(os.environ, {"XMCP_AUTOCAD_BRIDGE_TOKEN": TOKEN}):
            client = pick_bridge("autocad")
            for call in (client.health, client.tools):
                with self.assertRaises(BridgeError) as down:
                    call()
                self.assertEqual(down.exception.kind, "unreachable")
                self.assertIn(str(port), down.exception.message)

    def test_running_addin_answers(self) -> None:
        with FakeBridge() as own, self._ports(own.port):
            self.assertEqual(pick_bridge("autocad").health()["status"], "ok")

    def test_revit_has_no_shared_bridge(self) -> None:
        with self.assertRaises(BridgeError) as refused:
            pick_bridge("revit")
        self.assertEqual(refused.exception.kind, "unsupported")
        self.assertIn("xmep:status", refused.exception.message)


class NoOutsideBridgeTest(unittest.TestCase):
    def test_product_code_has_no_path_to_the_removed_bridge(self) -> None:
        """Hàng rào: cổng, token hay tên bridge ngoài dự án không được quay lại mã chạy."""
        hub, addin = SOURCE / "src" / "xmcp", SOURCE / "addin" / "autocad"
        files = [*hub.rglob("*.py"), *hub.rglob("*.txt"), *addin.glob("*.cs"), *addin.glob("*.xml")]
        self.assertGreater(len(files), 30)
        for file in files:
            found = re.search(r"dhcb|\b876[56]\b", file.read_text(encoding="utf-8"), re.IGNORECASE)
            self.assertIsNone(found, file.name)


if __name__ == "__main__":
    unittest.main()
