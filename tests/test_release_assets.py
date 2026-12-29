"""Kiểm đầu ra chuyển tiếp bằng tệp giả, không gọi Inno hay gói thật."""

import hashlib
import runpy
import tempfile
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
BUILD = runpy.run_path(str(ROOT / "scripts/build-installer.py"))


class ReleaseAssetsTest(unittest.TestCase):
    def test_compiler_output_matches_release_files(self) -> None:
        for version, prefix in (("0.6.0", "XMCP"), ("0.6.1", "X-Enterprise")):
            args = BUILD["compiler_args"](version, Path("stage"), Path("xmcp.iss"))
            self.assertIn(f"/DSetupBase={prefix}-Setup-{version}", args)

    def test_names_and_version_boundary(self) -> None:
        names = BUILD["asset_names"]
        self.assertEqual(names("0.6.0"), ("XMCP-Setup-0.6.0.exe", "XmcpBridge-0.6.0.zip", None))
        for version in ("0.6.1", "0.10.0", "1.0.0"):
            self.assertEqual(
                names(version),
                (
                    f"X-Enterprise-Setup-{version}.exe",
                    f"X-Enterprise-Bridge-{version}.zip",
                    f"XMCP-Setup-{version}.exe",
                ),
            )
        for bad in ("../0.6.0", "01.2.3", "1.2", "1.2.3-beta"):
            with self.assertRaises(ValueError):
                names(bad)

    def test_identical_executables_and_sidecars(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            exe, archive, old = (root / name for name in BUILD["asset_names"]("0.7.0"))
            exe.write_bytes(b"fake installer")
            archive.write_bytes(b"fake bridge")
            BUILD["finish_assets"](root, "0.7.0")
            self.assertEqual(exe.read_bytes(), old.read_bytes())
            for path in (exe, archive, old):
                digest = hashlib.sha256(path.read_bytes()).hexdigest()
                self.assertEqual((root / (path.name + ".sha256")).read_text(), f"{digest}  {path.name}\n")
            old.write_bytes(b"unrelated")
            with self.assertRaises(FileExistsError):
                BUILD["finish_assets"](root, "0.7.0")
            self.assertEqual(old.read_bytes(), b"unrelated")

    def test_installer_identity_and_upgrade_notes(self) -> None:
        script = (ROOT / "installer/xmcp.iss").read_text(encoding="utf-8")
        self.assertIn("AppId={{6F1D0C52-8A47-4E39-B2C6-5D9E3A71F0B9}", script)
        self.assertIn(r"DefaultDirName={localappdata}\XMCP", script)
        self.assertIn("OutputBaseFilename={#SetupBase}", script)
        notes = (ROOT / "docs/ops/RUNBOOK.md").read_text(encoding="utf-8")
        self.assertIn("X-Enterprise-Setup-", notes)
        self.assertIn("X-Enterprise-Bridge-", notes)
