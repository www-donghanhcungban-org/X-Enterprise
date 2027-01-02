"""Nghiệm thu validate cấu hình lúc khởi động (BASE-CFG-002): sai thì thoát ≠ 0 và chỉ nêu tên biến."""

import io
import os
import tempfile
import unittest
from contextlib import redirect_stderr
from pathlib import Path
from unittest.mock import patch

from xmcp import cli
from xmcp.config import ConfigError, validate_environment

SECRET = "gia-tri-nhay-cam-khong-duoc-lo"  # noqa: S105 - giá trị giả


class EnvironmentTest(unittest.TestCase):
    def test_empty_environment_is_valid(self) -> None:
        validate_environment({})
        validate_environment(
            {"XMCP_HOME": "", "XMCP_DXF_DIR": "  ", "XMCP_ALLOW_SNAPSHOTS": "", "XMCP_CAD_BRIDGE": " "}
        )  # rỗng = chưa đặt, đúng như nơi dùng hiểu

    def test_valid_values(self) -> None:
        with tempfile.TemporaryDirectory() as folder:
            validate_environment(
                {
                    "XMCP_CAD_BRIDGE": " XMCP ",
                    "XMCP_ALLOW_SNAPSHOTS": "1",
                    "XMCP_HOME": str(Path(folder) / "chua-tao"),
                    "XMCP_DXF_DIR": folder,
                }
            )

    def test_removed_bridge_choice_is_rejected_by_name(self) -> None:
        for kept in ("auto", "xmcp"):  # máy đã đặt sẵn biến vẫn khởi động được
            validate_environment({"XMCP_CAD_BRIDGE": kept})
        with self.assertRaises(ConfigError) as caught:
            validate_environment({"XMCP_CAD_BRIDGE": "dhcb"})
        self.assertIn("XMCP_CAD_BRIDGE", str(caught.exception))

    def test_invalid_values_name_variables_but_never_print_values(self) -> None:
        with tempfile.NamedTemporaryFile() as handle:
            env = {
                "XMCP_CAD_BRIDGE": SECRET,
                "XMCP_ALLOW_SNAPSHOTS": "yes",
                "XMCP_HOME": "tuong/doi/" + SECRET,
                "XMCP_DXF_DIR": handle.name,  # là tệp, không phải thư mục
            }
            with self.assertRaises(ConfigError) as caught:
                validate_environment(env)
        message = str(caught.exception)
        for name in env:
            self.assertIn(name, message)
        self.assertNotIn(SECRET, message)
        self.assertNotIn(handle.name, message)

    def test_home_pointing_to_a_file_is_rejected(self) -> None:
        with tempfile.NamedTemporaryFile() as handle, self.assertRaises(ConfigError):
            validate_environment({"XMCP_HOME": handle.name})
        with tempfile.NamedTemporaryFile() as handle, self.assertRaises(ConfigError):
            validate_environment(
                {"XMCP_HOME": handle.name + "  "}
            )  # nơi dùng cắt khoảng trắng nên kiểm bản đã cắt

    def test_validation_matches_how_values_are_used(self) -> None:
        """Rà soát PR 100: giá trị qua validate phải được nơi dùng hiểu đúng."""
        from xmcp.config import data_dir

        with patch.dict(os.environ, {"XMCP_HOME": "   "}):
            self.assertTrue(data_dir().is_absolute())  # khoảng trắng = chưa đặt, dùng mặc định
        from xmcp.dxf_bridge import DxfBridge

        with tempfile.TemporaryDirectory() as folder:
            for padded in (f" {folder}", f"\t{folder}\t", f"{folder} "):
                env = {"XMCP_DXF_DIR": padded}
                validate_environment(env)  # qua kiểm tra lúc khởi động thì nơi dùng phải dùng được
                with patch.dict(os.environ, env):
                    self.assertEqual(DxfBridge()._dir, Path(folder))
            self.assertEqual(
                DxfBridge(Path(folder))._dir, Path(folder)
            )  # đường dẫn truyền tường minh không đổi
        with patch.dict(os.environ, {"XMCP_ALLOW_SNAPSHOTS": " 1 "}):
            validate_environment()  # " 1 " hợp lệ vì nơi dùng cũng cắt khoảng trắng (server.build_server)

    def test_serve_and_stdio_exit_nonzero_on_bad_environment(self) -> None:
        for command in ("serve", "stdio"):
            err = io.StringIO()
            with patch.dict(os.environ, {"XMCP_CAD_BRIDGE": SECRET}), redirect_stderr(err):
                code = cli.main([command])
            self.assertEqual(code, 2)
            self.assertIn("XMCP_CAD_BRIDGE", err.getvalue())
            self.assertNotIn(SECRET, err.getvalue())


if __name__ == "__main__":
    unittest.main()
