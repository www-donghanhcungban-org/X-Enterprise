"""Hàng rào cho SECURITY.md và workflow: không hứa kênh chưa bật, action ghim SHA (hồi quy AUD-SEC-001, PR #63)."""

from __future__ import annotations

import re
import tomllib
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
SHA_PIN = re.compile(r"^[0-9a-f]{40}$")


class SecurityPolicyTest(unittest.TestCase):
    def test_ci_and_audit_share_image_dependencies(self) -> None:
        project = tomllib.loads((ROOT / "pyproject.toml").read_text(encoding="utf-8"))["project"]
        dev = project["optional-dependencies"]["dev"]
        for package in ("openpyxl", "Pillow"):
            self.assertTrue(any(item.startswith(package + "==") for item in dev))
        for path in ("xt.yaml", ".github/workflows/ci.yml", ".github/workflows/dependency-audit.yml"):
            text = (ROOT / path).read_text(encoding="utf-8")
            self.assertIn(".[dev]", text)
            self.assertNotRegex(text, "(?i)(pillow|openpyxl)==")

    def test_dependency_audit_always_runs(self) -> None:
        text = (ROOT / ".github/workflows/dependency-audit.yml").read_text(encoding="utf-8")
        triggers = text.split("\non:\n", 1)[1].split("\npermissions:", 1)[0]
        self.assertIn("\n  pull_request:\n", "\n" + triggers)
        self.assertNotRegex(triggers, r"(?m)^\s*(?:paths|branches)-ignore:|^\s*paths:")
        self.assertIn('cron: "17 1 * * 1"', triggers)
        self.assertIn("--include-transitive", text)
        self.assertIn("pip-audit --skip-editable", text)

    def test_grouped_updates_cover_ci_python_and_test_packages(self) -> None:
        text = (ROOT / ".github/dependabot.yml").read_text(encoding="utf-8")
        entries = text.split("  - package-ecosystem: ")[1:]
        self.assertEqual({entry.splitlines()[0] for entry in entries}, {"github-actions", "pip", "nuget"})
        for entry in entries:
            self.assertIn("interval: monthly", entry)
            self.assertIn("open-pull-requests-limit: 3", entry)
            self.assertIn('update-types: ["minor", "patch"]', entry)

    def test_security_md_names_the_private_reporting_channel(self) -> None:
        # Kênh này phải được bật ở Settings của repo (kiểm tay: `gh api repos/<repo>/private-vulnerability-reporting` →
        # enabled true; bật ngày 2026-12-19). Test chỉ giữ cho SECURITY.md không mất lời chỉ kênh và không dặn mở issue công khai.
        text = (ROOT / "SECURITY.md").read_text(encoding="utf-8")
        self.assertIn("Report a vulnerability", text)
        self.assertIn("Đừng mở issue công", text)

    def test_every_action_is_pinned_to_a_full_sha(self) -> None:
        workflows = sorted((ROOT / ".github" / "workflows").glob("*.yml"))
        self.assertTrue(workflows)
        for path in workflows:
            for line in path.read_text(encoding="utf-8").splitlines():
                match = re.match(r"^\s*-?\s*uses:\s*(\S+?)@(\S+)", line)
                if match and not match.group(1).startswith("./"):
                    self.assertRegex(match.group(2), SHA_PIN, msg=f"{path.name}: {line.strip()}")


if __name__ == "__main__":
    unittest.main()
