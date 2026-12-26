"""Hàng rào cho SECURITY.md và workflow: không hứa kênh chưa bật, action ghim SHA (hồi quy AUD-SEC-001, PR #63)."""

from __future__ import annotations

import re
import tomllib
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
SHA_PIN = re.compile(r"^[0-9a-f]{40}$")


class SecurityPolicyTest(unittest.TestCase):
    def test_voice_lock_records_package_origins(self) -> None:
        lock = (ROOT / "requirements/voice.txt").read_text(encoding="utf-8")
        entries = re.split(r"(?m)^(?=[\w.-]+==)", lock)[1:]
        self.assertTrue(entries)
        for entry in entries:
            name, version = entry.split("==", 1)
            with self.subTest(package=name):
                expected = "https://pypi.org/simple"
                if name in {"torch", "torchaudio"}:
                    cuda = version.split()[0].split("+")[-1]
                    self.assertRegex(cuda, r"^cu\d+$")
                    expected = f"https://download.pytorch.org/whl/{cuda}"
                self.assertEqual(re.findall(r"(?m)^\s*# from (\S+)", entry), [expected])
                self.assertRegex(entry, r"--hash=sha256:[0-9a-f]{64}\b")

    def test_no_pillow_image_math_while_cve_2026_137940_is_open(self) -> None:
        # Kiểm mọi điểm nhập PIL hiện có, kể cả import dưới tên khác.
        for folder in ("launcher", "office", "src/xmcp"):
            for path in (ROOT / folder).rglob("*.py"):
                self.assertNotRegex(
                    path.read_text(encoding="utf-8"), r"\b(?:ImageMath|_imagingmath)\b", str(path)
                )

    def test_cuda_packages_are_also_audited_as_public_versions(self) -> None:
        flow = (ROOT / ".github/workflows/dependency-audit.yml").read_text(encoding="utf-8")
        self.assertIn("pip-audit -r requirements/voice.txt --require-hashes --disable-pip", flow)
        self.assertIn('pip-audit --strict --disable-pip --no-deps -r "$public"', flow)
        for name in ("torch", "torchaudio"):
            self.assertIn(f"grep -q '^{name}=='", flow)

    def test_ci_and_audit_share_image_dependencies(self) -> None:
        project = tomllib.loads((ROOT / "pyproject.toml").read_text(encoding="utf-8"))["project"]
        dev = project["optional-dependencies"]["dev"]
        for package in ("openpyxl", "Pillow", "pypdf"):
            self.assertTrue(any(item.startswith(package + "==") for item in dev))
        for path in ("xt.yaml", ".github/workflows/ci.yml", ".github/workflows/dependency-audit.yml"):
            text = (ROOT / path).read_text(encoding="utf-8")
            self.assertIn(".[dev]", text)
            self.assertNotRegex(text, "(?i)(pillow|openpyxl|pypdf)==")

    def test_dependency_audit_always_runs(self) -> None:
        text = (ROOT / ".github/workflows/dependency-audit.yml").read_text(encoding="utf-8")
        triggers = text.split("\non:\n", 1)[1].split("\npermissions:", 1)[0]
        self.assertIn("\n  pull_request:\n", "\n" + triggers)
        self.assertNotRegex(triggers, r"(?m)^\s*(?:paths|branches)-ignore:|^\s*paths:")
        self.assertIn('cron: "17 1 * * 1"', triggers)
        self.assertIn("--include-transitive", text)
        self.assertIn("pip-audit --skip-editable", text)

    def test_audit_tool_never_touches_the_scanned_environment(self) -> None:
        """AUD-CI-004: pip-audit cài ở môi trường riêng từ tệp khoá có băm, rồi quét môi trường đích từ bên ngoài."""
        text = (ROOT / ".github/workflows/dependency-audit.yml").read_text(encoding="utf-8")
        installs = [line.strip() for line in text.splitlines() if "/pip install" in line]
        self.assertIn(
            ".venv-tool/bin/pip install --only-binary=:all: --require-hashes -r requirements/audit.txt",
            installs,
        )
        for line in installs:
            self.assertRegex(line, "--require-hashes|--no-index")
            self.assertNotIn("pip-audit", line)
        self.assertNotIn(".venv-audit/bin/pip-audit", text)
        self.assertIn('.venv-tool/bin/pip-audit --skip-editable --path "$SITE"', text)
        # D-017: vẫn quét cả công cụ, chỉ tách khỏi môi trường của dự án.
        self.assertIn("pip-audit -r requirements/audit.txt --require-hashes --disable-pip", text)

    def test_nuget_scan_covers_every_locked_project_with_one_restore(self) -> None:
        """AUD-CI-005 và các gói của ứng dụng desktop: khôi phục một lần theo tệp khoá, quét không khôi phục lại."""
        text = (ROOT / ".github/workflows/dependency-audit.yml").read_text(encoding="utf-8")
        scan = text.split("- name: NuGet", 1)[1]
        restores = re.findall(r"dotnet restore (\S+)(.*)", scan)
        # XEnterprise.Tests tham chiếu XEnterprise và XTyping.Core nên khôi phục nó là đủ cho cả ba.
        self.assertEqual(
            restores,
            [
                ("addin/tests/XmcpPure.Tests", " --locked-mode"),
                ("desktop/XEnterprise.Tests", " --locked-mode"),
            ],
        )
        lists = [line for line in scan.splitlines() if "dotnet list" in line]
        self.assertTrue(lists)
        for line in lists:
            self.assertIn("--no-restore", line)
        for project in ("addin/tests/XmcpPure.Tests", "desktop/XEnterprise", "desktop/XEnterprise.Tests"):
            self.assertRegex(scan, rf"(?m)^\s+for project in .*(?<=\s){re.escape(project)}(?=[\s;])")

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
