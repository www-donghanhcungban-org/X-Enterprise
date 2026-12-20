import tomllib
import unittest
from pathlib import Path

from xmcp import __version__

ROOT = Path(__file__).resolve().parents[1]


class ReleaseTest(unittest.TestCase):
    def test_versions(self) -> None:
        version = tomllib.loads((ROOT / "pyproject.toml").read_text(encoding="utf8"))["project"]["version"]
        self.assertEqual(__version__, version)
        self.assertEqual((ROOT / "VERSION").read_text(encoding="ascii").strip(), version)
        folder = ROOT / "addin/autocad"
        self.assertIn(
            f"<Version>{version}</Version>", (folder / "XmcpBridge.csproj").read_text(encoding="utf8")
        )
        self.assertIn(f'AppVersion="{version}"', (folder / "PackageContents.xml").read_text(encoding="utf8"))

    def test_uninstall_preserves_user_data(self) -> None:
        script = (ROOT / "installer/xmcp.iss").read_text(encoding="utf8").lower()
        self.assertNotIn("filesandordirs", script)
        self.assertIn("uninstalllogmode=overwrite", script)
        self.assertIn("uninstallable=touchsystem", script)
        self.assertIn("createuninstallregkey=touchsystem", script)
        for line in script.splitlines():
            if line.startswith('name: "{userprograms}') or 'destdir: "{userappdata}' in line:
                self.assertIn("check: touchsystem", line)
