"""Cô lập phiên Revit khỏi các bridge còn lại."""

import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

from xmcp import xmep_revit
from xmcp.cad_bridge import BridgeError


class Session(unittest.TestCase):
    def test_undo_requires_a_scoped_rehearsal(self) -> None:
        from xmcp.cad_tools import CadToolError

        self.assertIn("XMEP_CheckUndo", xmep_revit.catalog("checkundo", 1, 2000))
        cfg = {"ductId": 1447768, "dryRun": True}
        xmep_revit.validate_write("XMEP_CheckUndo", cfg, "a" * 32)
        with self.assertRaises(CadToolError):
            xmep_revit.validate_write("XMEP_Undo", cfg, "a" * 32)
        with self.assertRaises(CadToolError):
            xmep_revit.validate_write("XMEP_CheckUndo", dict(cfg, steps=2), "a" * 32)

    def test_rehearsal_has_a_separate_command(self) -> None:
        self.assertIn("XMEP_CheckDuct", xmep_revit.catalog("checkduct", 1, 2000))
        xmep_revit.validate_write("XMEP_CheckDuct", {"ductId": 1447768, "dryRun": True}, "a" * 32)

    def test_write_schema(self) -> None:
        from xmcp.cad_tools import CadToolError

        for cfg in ({}, {"ductId": True}, {"ductId": 0}, {"ductId": 1, "extra": "bad"}):
            with self.assertRaises(CadToolError):
                xmep_revit.validate_write("XMEP_ExtendDuct", cfg, "a" * 32)
        xmep_revit.validate_write("XMEP_ExtendDuct", {"ductId": 1, "dryRun": True}, "b" * 32)

    def test_session_key_missing_invalid_and_rotated(self) -> None:
        with tempfile.TemporaryDirectory() as base, patch("xmcp.xmep_revit.env", return_value=base):
            path = Path(base) / "X-Enterprise/MEP/Bridge/session.key"
            path.parent.mkdir(parents=True)
            for data in (None, b"", b"\xff", b"x" * 44):
                if data is not None:
                    path.write_bytes(data)
                with self.assertRaises(BridgeError):
                    xmep_revit.client()
            for value in ("a" * 43 + "=", "b" * 43 + "="):
                path.write_text(value, encoding="ascii")
                bridge = xmep_revit.client()
                self.assertEqual(bridge.base_url, "http://127.0.0.1:8775")
                self.assertEqual(bridge.token, value)
                self.assertNotIn(value, repr(bridge))
        with patch("xmcp.xmep_revit.env", return_value=""), self.assertRaises(BridgeError):
            xmep_revit.client()
