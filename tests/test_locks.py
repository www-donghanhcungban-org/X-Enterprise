"""Ensure the build and test dependency sets can be installed without a live resolver."""

import copy
import json
import re
import tomllib
import unittest
from pathlib import Path
from typing import Any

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


def direct(name: str) -> set[str]:
    """Gói mà tệp khoá ghi là do pyproject.toml yêu cầu trực tiếp (chú thích "via" của uv)."""
    found = set()
    package = ""
    for line in (ROOT / "requirements" / f"{name}.txt").read_text(encoding="utf-8").splitlines():
        if match := re.match(r"([A-Za-z0-9][\w.-]*)==", line):
            package = match[1].lower()
        elif line.startswith("    #") and "x-mcp (pyproject.toml)" in line:
            found.add(package)
    return found


class LockTest(unittest.TestCase):
    def test_pins_match_manifest(self) -> None:
        self.check_pins(tomllib.loads((ROOT / "pyproject.toml").read_text(encoding="utf-8")))

    def test_removing_a_direct_dependency_is_detected(self) -> None:
        """AUD-DEP-003: bỏ một gói khỏi pyproject mà quên khoá lại thì phải đỏ, không chỉ chiều ngược lại."""
        manifest = tomllib.loads((ROOT / "pyproject.toml").read_text(encoding="utf-8"))
        extras = manifest["project"]["optional-dependencies"]["dev"]
        for index, removed in enumerate(extras):
            changed = copy.deepcopy(manifest)
            del changed["project"]["optional-dependencies"]["dev"][index]
            with self.subTest(removed=removed), self.assertRaises(AssertionError):
                self.check_pins(changed)
        changed = copy.deepcopy(manifest)
        changed["project"]["dependencies"] = []
        with self.assertRaises(AssertionError):
            self.check_pins(changed)

    def test_audit_tool_is_locked_apart_from_the_project(self) -> None:
        """AUD-CI-004: công cụ quét có tệp khoá riêng, ghim đúng phiên bản, không nằm trong môi trường bị quét."""
        wanted = (ROOT / "requirements/audit.in").read_text(encoding="utf-8").splitlines()
        self.assertEqual(
            [line for line in wanted if line and not line.startswith("#")],
            ["pip-audit==" + pins("audit")["pip-audit"]],
        )
        self.assertNotIn("pip-audit", pins("dev"))

    def check_pins(self, project: dict[str, Any]) -> None:
        prod = pins("runtime")
        dev = pins("dev")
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
        # Chiều ngược lại: tệp khoá không được giữ gói mà pyproject đã bỏ.
        runtime = {dep.lower().partition("==")[0] for dep in project["project"]["dependencies"]}
        extra = {dep.lower().partition("==")[0] for dep in project["project"]["optional-dependencies"]["dev"]}
        self.assertEqual(direct("runtime"), runtime)
        self.assertEqual(direct("dev"), runtime | extra)
        self.assertEqual(project["build-system"]["requires"], ["setuptools==" + pins("build")["setuptools"]])

    def test_ci_and_installer_require_hashes(self) -> None:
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
