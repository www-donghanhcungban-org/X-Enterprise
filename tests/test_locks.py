"""Ensure the build and test dependency sets can be installed without a live resolver."""

import json
import re
import tomllib
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]


def pins(name: str) -> dict[str, str]:
    data = (ROOT / "requirements" / f"{name}.txt").read_text(encoding="utf-8")
    entries = data.replace("\\\n", " ").splitlines()
    result = {}
    for line in entries:
        if not line.strip() or line.lstrip().startswith("#"):
            continue
        package, version = line.split()[0].lower().split("==")
        if not re.search(r"--hash=sha256:[a-f0-9]{64}\b", line) or package in result:
            raise ValueError(f"Missing hash or conflicting versions for {package}")
        result[package] = version
    return result


def direct_names(name: str) -> set[str]:
    data = (ROOT / "requirements" / f"{name}.txt").read_text(encoding="utf-8")
    return {
        entry.split("==", 1)[0].lower()
        for entry in re.split(r"\n(?=[a-zA-Z0-9])", data)
        if "x-mcp (pyproject.toml)" in entry
    }


class LockTest(unittest.TestCase):
    def test_pins_match_manifest(self) -> None:
        project = tomllib.loads((ROOT / "pyproject.toml").read_text(encoding="utf-8"))
        prod = pins("runtime")
        dev = pins("dev")
        runtime = project["project"]["dependencies"]
        extra = project["project"]["optional-dependencies"]["dev"]
        self.assertEqual(direct_names("runtime"), {dep.lower().split("==")[0] for dep in runtime})
        self.assertEqual(direct_names("dev"), {dep.lower().split("==")[0] for dep in runtime + extra})
        for name, version in prod.items():
            self.assertEqual(dev[name], version)
        for dep in project["project"]["dependencies"]:
            name, version = dep.lower().split("==")
            self.assertEqual(prod[name], version)
        for dep in project["project"]["optional-dependencies"]["dev"]:
            name, exact, version = dep.lower().partition("==")
            self.assertIn(name, dev)
            if exact:
                self.assertEqual(dev[name], version)
        self.assertEqual(project["build-system"]["requires"], ["setuptools==" + pins("build")["setuptools"]])

    def test_ci_and_installer_require_hashes(self) -> None:
        audit = (ROOT / ".github/workflows/dependency-audit.yml").read_text(encoding="utf-8")
        self.assertIn("pip-audit", pins("audit"))
        self.assertIn("--require-hashes -r requirements/audit.txt", audit)
        self.assertIn("--path .venv-audit/lib/python3.13/site-packages", audit)
        self.assertIn("--include-transitive --no-restore", audit)
        for workflow in ("ci", "dependency-audit"):
            text = (ROOT / ".github/workflows" / f"{workflow}.yml").read_text(encoding="utf-8")
            self.assertIn("--locked-mode", text)
            self.assertIn("--require-hashes -r requirements/build.txt -r requirements/dev.txt", text)
            self.assertIn("--no-index --no-build-isolation", text)
        installer = (ROOT / "scripts/build-installer.py").read_text(encoding="utf-8")
        self.assertIn('"--require-hashes", "-r", str(locks / "runtime.txt")', installer)
        lock = ROOT / "addin/tests/XmcpPure.Tests/packages.lock.json"
        for package in json.loads(lock.read_text(encoding="utf-8"))["dependencies"]["net10.0"].values():
            self.assertTrue(package["contentHash"])
