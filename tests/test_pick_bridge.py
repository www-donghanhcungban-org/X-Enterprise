"""Chọn bridge: add-in riêng của X-MCP (độc lập Dhcb-Tools) ưu tiên, Dhcb-Tools là dự phòng; token riêng."""

from __future__ import annotations

import copy
import os
import socket
import tempfile
import unittest
from pathlib import Path
from typing import Any
from unittest import mock

from tests import fake_bridge
from tests.fake_bridge import TOKEN, FakeBridge
from xmcp import cad_bridge
from xmcp.cad_bridge import BridgeClient, BridgeError, load_xmcp_token, pick_bridge

READ_ONLY = {"app": "autocad", "tools": [copy.deepcopy(fake_bridge.CATALOG["tools"][0])]}


def free_port() -> int:
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        return int(sock.getsockname()[1])


class FlavorTest(unittest.TestCase):
    def test_xmcp_flavor_uses_its_own_port_and_hides_token(self) -> None:
        client = BridgeClient("autocad", flavor="xmcp", token="x" * 40)
        self.assertEqual(client.effective_port, 8776)
        self.assertEqual(BridgeClient("autocad").effective_port, 8766)
        self.assertNotIn("x" * 40, repr(client))
        self.assertIn("xmcp", repr(client))

    def test_invalid_combinations(self) -> None:
        with self.assertRaises(ValueError):
            BridgeClient("revit", flavor="xmcp")  # add-in riêng chưa có Revit
        with self.assertRaises(ValueError):
            BridgeClient("autocad", flavor="khac")


class XmcpTokenTest(unittest.TestCase):
    def test_env_then_file_then_errors(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "t.txt"
            with mock.patch.dict(os.environ, {"XMCP_AUTOCAD_BRIDGE_TOKEN": ""}):
                with self.assertRaises(BridgeError) as missing:
                    load_xmcp_token(path)
                self.assertEqual(missing.exception.kind, "no_token")
                path.write_text("ngan", encoding="utf-8")
                with self.assertRaises(BridgeError):
                    load_xmcp_token(path)
                path.write_text("a" * 40 + "\n", encoding="utf-8")
                self.assertEqual(load_xmcp_token(path), "a" * 40)
            with mock.patch.dict(os.environ, {"XMCP_AUTOCAD_BRIDGE_TOKEN": "b" * 40}):
                self.assertEqual(load_xmcp_token(path), "b" * 40)  # env ưu tiên
            with mock.patch.dict(os.environ, {"XMCP_AUTOCAD_BRIDGE_TOKEN": "co khoang trang " * 3}):
                with self.assertRaises(BridgeError):
                    load_xmcp_token(path)

    def test_default_path_is_under_appdata(self) -> None:
        with mock.patch.dict(os.environ, {"APPDATA": r"C:\Users\x\AppData\Roaming"}):
            self.assertEqual(cad_bridge.xmcp_token_file().name, "autocad-bridge-token.txt")
            self.assertEqual(cad_bridge.xmcp_token_file().parent.name, "XMCP")

    def test_client_reads_the_xmcp_token_not_the_dhcb_one(self) -> None:
        with (
            FakeBridge() as bridge,
            mock.patch.dict(os.environ, {"XMCP_AUTOCAD_BRIDGE_TOKEN": TOKEN, "DHCB_BRIDGE_TOKEN": "z" * 40}),
        ):
            own = BridgeClient("autocad", port=bridge.port, flavor="xmcp")
            self.assertEqual(own.query("list_layers")["echo"]["query"], "list_layers")
            with self.assertRaises(BridgeError) as denied:  # token của Dhcb không mở được bridge của X-MCP
                BridgeClient("autocad", port=bridge.port).query("list_layers")
            self.assertEqual(denied.exception.kind, "unauthorized")


class PickBridgeTest(unittest.TestCase):
    def _ports(self, own_port: int) -> Any:
        return mock.patch.dict(cad_bridge.XMCP_PORTS, {"autocad": own_port})

    def test_auto_prefers_running_own_addin_for_reads(self) -> None:
        with FakeBridge() as own, self._ports(own.port), mock.patch.object(fake_bridge, "CATALOG", READ_ONLY):
            with mock.patch.dict(os.environ, {"XMCP_CAD_BRIDGE": "auto"}):
                read = pick_bridge("autocad")
                self.assertEqual((read.flavor, read.effective_port), ("xmcp", own.port))
                # add-in không có lệnh ghi đó → việc ghi sang bridge có lệnh
                write = pick_bridge("autocad", write=True, command="delete_entities")
                self.assertEqual(write.flavor, "dhcb")

    def test_auto_picks_the_bridge_that_has_the_exact_write_command(self) -> None:
        with FakeBridge() as own, self._ports(own.port):  # CATALOG mặc định có lệnh ghi delete_entities
            env = {"XMCP_CAD_BRIDGE": "auto", "XMCP_AUTOCAD_BRIDGE_TOKEN": TOKEN}
            with mock.patch.dict(os.environ, env):
                self.assertEqual(pick_bridge("autocad", write=True, command="delete_entities").flavor, "xmcp")
                self.assertEqual(pick_bridge("autocad", write=True, command="DELETE_ENTITIES").flavor, "xmcp")
                # lệnh add-in không có (chỉ Dhcb có) và việc không nêu lệnh (job/huỷ) → Dhcb
                self.assertEqual(pick_bridge("autocad", write=True, command="layer_import").flavor, "dhcb")
                self.assertEqual(pick_bridge("autocad", write=True).flavor, "dhcb")
                self.assertEqual(pick_bridge("autocad", write=True, command="list_layers").flavor, "dhcb")

    def test_auto_falls_back_to_dhcb_when_addin_is_not_running(self) -> None:
        with self._ports(free_port()), mock.patch.dict(os.environ, {"XMCP_CAD_BRIDGE": "auto"}):
            self.assertEqual(pick_bridge("autocad").flavor, "dhcb")
            self.assertEqual(pick_bridge("autocad", write=True).flavor, "dhcb")

    def test_forced_modes_and_other_apps(self) -> None:
        with FakeBridge() as own, self._ports(own.port):
            with mock.patch.dict(os.environ, {"XMCP_CAD_BRIDGE": "dhcb"}):
                self.assertEqual(pick_bridge("autocad").flavor, "dhcb")
            with mock.patch.dict(os.environ, {"XMCP_CAD_BRIDGE": "auto"}):
                self.assertEqual(pick_bridge("revit").flavor, "dhcb")  # chưa có add-in riêng cho Revit
        with self._ports(free_port()), mock.patch.dict(os.environ, {"XMCP_CAD_BRIDGE": "xmcp"}):
            self.assertEqual(pick_bridge("autocad").flavor, "xmcp")  # ép: không dự phòng ngầm

    def test_tools_failure_means_no_writes(self) -> None:
        with (
            FakeBridge() as own,
            self._ports(own.port),
            mock.patch.dict(
                os.environ,
                {
                    "XMCP_CAD_BRIDGE": "auto",
                    "XMCP_AUTOCAD_BRIDGE_TOKEN": "",
                    "APPDATA": tempfile.gettempdir(),
                },
            ),
        ):
            # Không có file token (thư mục XMCP không tồn tại) → /tools không gọi được → coi như không có lệnh ghi.
            with mock.patch.object(cad_bridge, "xmcp_token_file", return_value=Path("khong-co/token.txt")):
                self.assertEqual(pick_bridge("autocad", write=True, command="delete_entities").flavor, "dhcb")
                self.assertEqual(pick_bridge("autocad").flavor, "xmcp")


if __name__ == "__main__":
    unittest.main()
