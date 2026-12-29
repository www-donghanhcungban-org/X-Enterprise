"""Nghiệm thu kiểm chuỗi cung ứng: license, ngoại lệ lỗ hổng, vòng đời runtime (BASE-DEP-003/004/005)."""

import http.client
import importlib.util
import io
import json
import shutil
import subprocess
import sys
import tempfile
import unittest
from contextlib import redirect_stderr, redirect_stdout
from datetime import date
from pathlib import Path
from types import ModuleType
from typing import Any
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[1]


def load(name: str) -> ModuleType:
    spec = importlib.util.spec_from_file_location(name.replace("-", "_"), ROOT / "scripts" / f"{name}.py")
    assert spec and spec.loader
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


sc = load("supply_chain")

TODAY = date(2026, 12, 21)
GOOD = {"reason": "r", "approved_by": "a", "expires": "2027-06-30"}


def run(*args: str, fetch: Any = None) -> tuple[int, str, str]:
    out, err = io.StringIO(), io.StringIO()
    with redirect_stdout(out), redirect_stderr(err):
        code = sc.main(list(args), fetch=fetch) if fetch else sc.main(list(args))
    return code, out.getvalue(), err.getvalue()


class LicenseTest(unittest.TestCase):
    def test_nuget_license_is_bound_to_locked_content(self) -> None:
        with tempfile.TemporaryDirectory() as folder:
            lock = Path(folder) / "packages.lock.json"
            item = {"type": "Transitive", "resolved": "1.0", "contentHash": "abc"}
            lock.write_text(json.dumps({"dependencies": {"net10.0": {"Lib": item}}}), encoding="utf-8")
            record = {"license": "MIT", "contentHash": "abc"}
            inventory = {"lib@1.0": record}
            self.assertEqual(sc.check_nuget_inventory([lock], inventory), [])
            self.assertTrue(sc.check_nuget_inventory([], inventory))
            self.assertTrue(sc.check_nuget_inventory([lock], {}))
            for change in (
                {"license": ""},
                {"license": "UNKNOWN"},
                {"license": "BSD-2-Clause"},
                {"contentHash": "def"},
            ):
                self.assertTrue(sc.check_nuget_inventory([lock], {"lib@1.0": record | change}))

    def test_installed_packages_are_allowed(self) -> None:
        """Môi trường đang chạy test: mọi gói (kể cả transitive) có license trong allowlist hoặc ngoại lệ còn hạn."""
        code, _, err = run("licenses")
        self.assertEqual(code, 0, err)

    def test_unknown_and_disallowed_licenses_are_reported(self) -> None:
        policy = {"allow": ["MIT"], "exceptions": []}
        self.assertTrue(sc.check_licenses(policy, {"mixed": {"MIT", "GPL-3.0"}}, TODAY))
        problems = sc.check_licenses(policy, {"a": {"MIT"}, "b": set(), "c": {"GPL-3.0"}}, TODAY)
        self.assertEqual(len(problems), 2)
        self.assertTrue(any("b: không rõ" in p for p in problems))
        self.assertTrue(any("c:" in p and "allowlist" in p for p in problems))

    def test_license_exception_needs_fields_and_not_expired(self) -> None:
        packages = {"c": {"GPL-3.0"}}
        for entry in (
            {"package": "c", "reason": "", "approved_by": "a", "expires": "2027-01-01"},
            {"package": "c", **GOOD, "expires": "2026-01-01"},
            {"package": "c", **GOOD, "expires": "không-phải-ngày"},
        ):
            self.assertTrue(sc.check_licenses({"allow": [], "exceptions": [entry]}, packages, TODAY), entry)
        ok = {"package": "C", "license": "GPL-3.0", **GOOD}
        for changed in (set(), {"GPL-2.0"}, {"GPL-3.0", "GPL-2.0"}):
            self.assertTrue(sc.check_licenses({"exceptions": [ok]}, {"c": changed}, TODAY))
        self.assertTrue(sc.check_licenses({"exceptions": [{"package": "C", **GOOD}]}, packages, TODAY))
        self.assertEqual(sc.check_licenses({"allow": [], "exceptions": [ok]}, packages, TODAY), [])
        self.assertTrue(sc.check_licenses({"exceptions": "x"}, packages, TODAY))
        self.assertTrue(sc.check_licenses({"exceptions": ["x"]}, packages, TODAY))

    def test_repository_policy_has_no_expired_exception(self) -> None:
        policy = json.loads((ROOT / "license-policy.json").read_text(encoding="utf-8"))
        self.assertEqual(sc._check_entries(policy["exceptions"], "package", date.today()), [])


class ExceptionTest(unittest.TestCase):
    def test_repository_file_is_valid(self) -> None:
        code, out, err = run("exceptions")
        self.assertEqual((code, err), (0, ""))
        # Chỉ còn Pillow tới 2027-01-22. Không bỏ qua CVE của torch sau nâng cấp.
        self.assertEqual(out.split(), ["--ignore-vuln", "CVE-2026-137940"])

    def test_ignore_flags_only_for_valid_unexpired(self) -> None:
        flags, problems = sc.ignore_flags([{"cve": "CVE-2026-0001", **GOOD}], TODAY)
        self.assertEqual((flags, problems), (["--ignore-vuln", "CVE-2026-0001"], []))
        flags, problems = sc.ignore_flags([{"cve": "CVE-2026-0002", **GOOD, "expires": "2026-12-20"}], TODAY)
        self.assertEqual(flags, [])
        self.assertIn("quá hạn", problems[0])
        self.assertTrue(sc.ignore_flags([{"cve": "X"}], TODAY)[1])

    def test_ids_are_strict_so_flags_cannot_be_injected(self) -> None:
        """Rà soát PR 100: `cve` không được mang thêm tham số cho pip-audit."""
        for bad in (
            "CVE-2026-0001 -r /dev/null",
            "--ignore-vuln",
            "CVE-2026-1",
            "cve-2026-0001",
            "GHSA-xxxx",
            "",
            "CVE-2026-0001\n",  # `$` khớp trước xuống dòng cuối: sẽ sinh tham số rỗng cho pip-audit
            "PYSEC-2026-42\n",
            "CVE-٢٠٢٦-٠٠٠١",  # chữ số Unicode
            "CVE-２０２６-０００１",
        ):
            flags, problems = sc.ignore_flags([{"cve": bad, **GOOD}], TODAY)
            self.assertEqual(flags, [], bad)
            self.assertTrue(problems, bad)
        for good in ("CVE-2026-12345", "GHSA-abcd-1234-wxyz", "PYSEC-2026-42"):
            self.assertEqual(sc.ignore_flags([{"cve": good, **GOOD}], TODAY)[1], [], good)

    def test_vulnerability_exceptions_have_a_ceiling(self) -> None:
        far = {"cve": "CVE-2026-0003", **GOOD, "expires": "2030-01-01"}
        flags, problems = sc.ignore_flags([far], TODAY)
        self.assertEqual(flags, [])
        self.assertIn("vượt trần", problems[0])

    def test_main_prints_flags_or_fails(self) -> None:
        with patch.object(sc, "_load", return_value=[{"cve": "CVE-2026-0001", **GOOD}]):
            self.assertEqual(run("exceptions")[1].splitlines(), ["--ignore-vuln", "CVE-2026-0001"])
        with patch.object(sc, "_load", return_value=[{"cve": "CVE-2026-0001"}]):
            self.assertEqual(run("exceptions")[0], 1)
        self.assertEqual(sc._load(ROOT / "khong-co.json", "mặc định"), "mặc định")


class EolTest(unittest.TestCase):
    cycles = [
        {"cycle": "3.13", "eol": "2029-10-31"},
        {"cycle": "3.9", "eol": "2025-10-31"},
        {"cycle": "3.14", "eol": "2027-01-15"},
        {"cycle": "3.99", "eol": False},
    ]

    def test_supported_and_expiring_runtimes(self) -> None:
        self.assertEqual(sc.check_eol("3.13", self.cycles, TODAY), [])
        self.assertEqual(sc.check_eol("3.99.1", self.cycles, TODAY), [])
        self.assertTrue(sc.check_eol("3.9", self.cycles, TODAY))
        self.assertTrue(sc.check_eol("3.14", self.cycles, TODAY))  # còn dưới 90 ngày
        self.assertTrue(sc.check_eol("3.1", self.cycles, TODAY))  # không có trong danh sách

    def test_pinned_runtime_is_supported_by_live_data_shape(self) -> None:
        code, _, err = run("eol", fetch=lambda: [{"cycle": "3.13", "eol": "2099-01-01"}])
        self.assertEqual(code, 0, err)
        self.assertEqual(run("eol", fetch=lambda: [])[0], 1)

    def test_fetch_accepts_only_https_list(self) -> None:
        with self.assertRaises(ValueError):
            sc._fetch_cycles("http://endoflife.date/api/python.json")
        response = io.BytesIO(b'{"cycle": "3.13"}')
        with patch("urllib.request.urlopen", return_value=response), self.assertRaises(ValueError):
            sc._fetch_cycles()
        ok = io.BytesIO(b'[{"cycle": "3.13", "eol": false}]')
        with patch("urllib.request.urlopen", return_value=ok):
            self.assertEqual(sc._fetch_cycles()[0]["cycle"], "3.13")


class NewDependencyTest(unittest.TestCase):
    DIFF = "+++ b/requirements/dev.txt\n+Foo_Bar==1.0 \\\n+requests==2.0\n-requests==1.9\n+httpx==3 --hash=sha256:ab\n"

    def test_only_truly_new_packages_are_detected(self) -> None:
        self.assertEqual(sc.added_packages(self.DIFF), {"foo-bar", "httpx"})
        self.assertEqual(sc.added_packages(""), set())

    def test_move_between_lockfiles_requires_review(self) -> None:
        diff = (
            "diff --git a/dev.txt b/dev.txt\n-requests==2.0\ndiff --git a/run.txt b/run.txt\n+requests==2.0\n"
        )
        self.assertEqual(sc.added_packages(diff), {"requests"})

    def test_pr_body_must_name_each_new_package(self) -> None:
        added = {"foo-bar", "httpx"}
        self.assertEqual(sc.check_pr_dependencies(set(), ""), [])
        self.assertTrue(sc.check_pr_dependencies(added, ""))
        self.assertTrue(sc.check_pr_dependencies(added, "## Phụ thuộc mới\nKhông\n"))
        body = "## Thay đổi\nx\n## Phụ thuộc mới\n- foo_bar · MIT · lý do · stdlib không có\n- httpx · BSD\n## Khác\ny"
        self.assertEqual(sc.check_pr_dependencies(added, body), [])
        self.assertTrue(sc.check_pr_dependencies({"zzz"}, body))  # tên nằm ngoài mục đúng không tính

    def test_template_comment_and_substring_names_do_not_count(self) -> None:
        """Rà soát PR 100: chú thích HTML của mẫu và tên gói chứa tên khác không được coi là đã nêu."""
        template = (ROOT / ".github/pull_request_template.md").read_text(encoding="utf-8")
        self.assertTrue(
            sc.check_pr_dependencies({"lockfile"}, template)
        )  # câu "CI so lockfile" nằm trong chú thích
        self.assertTrue(sc.check_pr_dependencies({"attrs"}, "## Phụ thuộc mới\ncattrs · MIT\n"))
        self.assertEqual(sc.check_pr_dependencies({"attrs"}, "## Phụ thuộc mới\nattrs, MIT\n"), [])
        self.assertEqual(sc.check_pr_dependencies({"attrs"}, "## Phụ thuộc mới\n- `attrs`: MIT\n"), [])
        # Dấu chấm cuối câu và CRLF không làm báo động giả; tên theo PEP 503 (zope.interface = zope-interface).
        self.assertEqual(
            sc.check_pr_dependencies({"attrs"}, "## Phụ thuộc mới\r\nThêm attrs. License MIT.\r\n"), []
        )
        self.assertEqual(
            sc.check_pr_dependencies({"zope-interface"}, "## Phụ thuộc mới\nzope.interface · ZPL\n"), []
        )
        self.assertEqual(sc.added_packages("+Zope.Interface==6.0 \\\n"), {"zope-interface"})

    def test_newdeps_command_reads_git_diff_and_body(self) -> None:
        done = type("Done", (), {"stdout": self.DIFF})()
        with (
            patch.object(sc.subprocess, "run", return_value=done),
            patch.dict(sc.os.environ, {"PR_BODY": ""}),
        ):
            self.assertEqual(run("newdeps")[0], 1)
        with (
            patch.object(sc.subprocess, "run", return_value=done),
            patch.dict(sc.os.environ, {"PR_BODY": "## Phụ thuộc mới\nfoo-bar, httpx: MIT\n"}),
        ):
            self.assertEqual(run("newdeps", "--base", "origin/main")[0], 0)

    NUGET = """diff --git a/requirements/voice-models.json b/requirements/voice-models.json
--- a/requirements/voice-models.json
+++ b/requirements/voice-models.json
+      "config.json": {
+        "sha256": "ab"
diff --git a/desktop/XEnterprise/packages.lock.json b/desktop/XEnterprise/packages.lock.json
--- a/desktop/XEnterprise/packages.lock.json
+++ b/desktop/XEnterprise/packages.lock.json
@@ -1,9 +1,20 @@
     "net10.0": {
-      "Avalonia.Old": {
+      "Avalonia.New": {
         "type": "Direct",
-        "resolved": "12.2.1",
+        "resolved": "12.2.2",
         "dependencies": {
+          "Avalonia": "12.2.2"
+        }
+      },
+      "Moved.Package": {
+        "type": "Transitive",
+      "xtyping.new": {
+        "type": "Project"
-      "Moved.Package": {
+    "net10.0/win-x64": {
"""

    def test_new_nuget_packages_are_detected(self) -> None:
        """Gói NuGet đóng vào bộ cài cũng phải nêu trong PR. Nâng phiên bản và dự án nội bộ thì không."""
        self.assertEqual(sc.added_packages(self.NUGET), {"avalonia-new"})
        # Gỡ gói Python cùng tên không che gói NuGet mới.
        self.assertEqual(sc.added_packages("-avalonia.new==1.0 \\\n" + self.NUGET), {"avalonia-new"})

    def test_newdeps_command_looks_at_every_nuget_lock(self) -> None:
        def git(command: list[str], **_: object) -> Any:
            stdout = self.NUGET if any("packages.lock.json" in item for item in command) else ""
            return type("Done", (), {"stdout": stdout})()

        with patch.object(sc.subprocess, "run", side_effect=git), patch.dict(sc.os.environ, {"PR_BODY": ""}):
            code, _, err = run("newdeps")
        self.assertEqual(code, 1)
        self.assertIn("avalonia-new", err)

    def test_pull_request_template_and_workflow(self) -> None:
        template = (ROOT / ".github/pull_request_template.md").read_text(encoding="utf-8")
        self.assertIn("## Phụ thuộc mới", template)
        flow = (ROOT / ".github/workflows/pr-dependencies.yml").read_text(encoding="utf-8")
        self.assertIn("scripts/supply_chain.py newdeps", flow)
        self.assertIn("fetch-depth: 0", flow)


class WorkflowTest(unittest.TestCase):
    def test_clean_checkout_build_has_no_cache_or_soft_fail(self) -> None:
        """GATE-008: runner mới, cài phụ thuộc đóng băng có băm, bước build, không continue-on-error/cache."""
        ci = (ROOT / ".github/workflows/ci.yml").read_text(encoding="utf-8")
        self.assertIn("actions/checkout@", ci)
        self.assertIn("--require-hashes", ci)
        self.assertIn("name: build", ci)
        self.assertNotIn("continue-on-error", ci)
        self.assertNotRegex(ci, r"actions/cache|cache:\s*pip")

    def test_main_requires_the_dependency_and_desktop_checks(self) -> None:
        """BASE-DEP-004: quét phụ thuộc đỏ phải chặn merge, không chỉ chạy. Đây là bản ghi của ruleset thật."""
        saved = json.loads((ROOT / ".github/rulesets/main.json").read_text(encoding="utf-8"))
        rule = next(r for r in saved["rules"] if r["type"] == "required_status_checks")
        required = {check["context"] for check in rule["parameters"]["required_status_checks"]}
        self.assertLessEqual(
            {"gate", "audit", "new-dependencies", "readme-smoke", "test-desktop-windows"}, required
        )

    def test_workflows_run_supply_chain_checks(self) -> None:
        audit = (ROOT / ".github/workflows/dependency-audit.yml").read_text(encoding="utf-8")
        self.assertIn("scripts/supply_chain.py exceptions", audit)
        # Rà soát PR 100: process substitution nuốt mã thoát, nên bước phải `wait` để ngoại lệ sai làm đỏ CI.
        self.assertRegex(audit, r'mapfile -t IGNORES < <\(.*exceptions\)\n\s+wait "\$!"')
        self.assertIn('"${IGNORES[@]}"', audit)
        self.assertIn("pip-audit", audit)
        ci = (ROOT / ".github/workflows/ci.yml").read_text(encoding="utf-8")
        self.assertIn("scripts/supply_chain.py licenses", ci)
        eol = (ROOT / ".github/workflows/runtime-eol.yml").read_text(encoding="utf-8")
        self.assertIn("schedule:", eol)
        self.assertIn("scripts/supply_chain.py eol", eol)


class LinkProbeTest(unittest.TestCase):
    def test_dropped_connection_is_a_dead_link_not_a_crash(self) -> None:
        """Một máy chủ ngắt kết nối giữa chừng không được làm mất kết quả của các liên kết khác."""
        links = load("check_links")
        for error in (
            http.client.RemoteDisconnected("đóng khi nhận HEAD"),
            ConnectionResetError("đặt lại kết nối"),
            http.client.BadStatusLine("x"),
        ):
            with self.subTest(error=type(error).__name__), patch("urllib.request.urlopen", side_effect=error):
                self.assertFalse(links.probe("https://a.example"))


class DesktopReportTest(unittest.TestCase):
    """scripts/test_desktop.py không được gọi bài bị bỏ qua là đạt."""

    def report(self, summaries: dict[str, tuple[int, str]]) -> tuple[int, str]:
        runner = load("test_desktop")

        def fake(command: list[Any], **_: object) -> Any:
            code, out = 0, ""
            if "-list" in command:
                out = json.dumps(list(summaries))
            elif "-class" in command:
                code, out = summaries[command[-1]]
            return type("Done", (), {"returncode": code, "stdout": out, "stderr": ""})()

        printed = io.StringIO()
        with (
            patch.object(runner.subprocess, "run", side_effect=fake),
            patch.object(runner.shutil, "which", return_value="dotnet"),
            patch.object(sys, "argv", ["test_desktop.py"]),
            redirect_stdout(printed),
            self.assertRaises(SystemExit) as stop,
        ):
            runner.main()
        return int(str(stop.exception.code)), printed.getvalue()

    @staticmethod
    def summary(total: int, skipped: int, failed: int = 0) -> str:
        return f"   X.Tests  Total: {total}, Errors: 0, Failed: {failed}, Skipped: {skipped}, Not Run: 0, Time: 0.1s\n"

    def test_skipped_tests_are_counted_and_never_called_passed(self) -> None:
        code, out = self.report(
            {
                "X.StudioTests": (0, self.summary(57, 8)),
                "X.RealWindowTests": (0, self.summary(1, 1)),
                "X.FilesTests": (0, self.summary(3, 0)),
            }
        )
        lines = out.splitlines()
        self.assertEqual(code, 0, out)
        self.assertIn("đạt  StudioTests: 49 bài, bỏ qua 8", lines)
        self.assertIn("đạt  FilesTests: 3 bài", lines)
        self.assertIn("bỏ qua  RealWindowTests: cả 1 bài", lines)
        self.assertNotRegex(out, "đạt  RealWindowTests")
        self.assertEqual(lines[-1], "Tổng: 52 bài đạt, 9 bài bỏ qua")

    def test_failures_and_unreadable_summaries_stay_red(self) -> None:
        for name, result in {
            "lỗi": (1, self.summary(5, 1, failed=2)),
            "không có bài nào": (0, self.summary(0, 0)),
            "không đọc được dòng tổng": (0, "hỏng"),
            "bỏ qua hết nhưng tiến trình lỗi": (1, self.summary(1, 1)),
        }.items():
            with self.subTest(name):
                code, out = self.report({"X.BadTests": result, "X.GoodTests": (0, self.summary(2, 0))})
                self.assertEqual(code, 1)
                self.assertIn("ĐỎ  BadTests", out)
                self.assertIn("đạt  GoodTests: 2 bài", out)


class InstallerTest(unittest.TestCase):
    def test_installer_rejects_unfinished_or_modified_core(self) -> None:
        builder = load("build-installer")
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            core = root / "desktop/XTyping.Core"
            (root / "scripts").mkdir()
            shutil.copy2(ROOT / "scripts/sync_xtyping.py", root / "scripts")
            shutil.copytree(ROOT / "desktop/XTyping.Core/engine", core / "engine")
            shutil.copy2(ROOT / "desktop/XTyping.Core/SOURCE.json", core)
            with patch.object(builder, "ROOT", root):
                self.assertEqual(builder.verified_core(), (core / "SOURCE.json").read_bytes())
                lock = core / ".sync-xtyping"
                lock.mkdir()
                with self.assertRaises(subprocess.CalledProcessError):
                    builder.verified_core()
                lock.rmdir()
                (core / "engine/Telex.cs").write_bytes(b"modified")
                with self.assertRaises(subprocess.CalledProcessError):
                    builder.verified_core()

    def test_hub_package_ignores_leftovers_of_an_earlier_build(self) -> None:
        """setuptools chép cả build/lib cũ vào gói, nên mô-đun đã xoá khỏi src từng quay lại trong bộ cài."""
        with patch.object(sys, "argv", ["build-installer.py"]):
            builder = load("build-installer")
        with tempfile.TemporaryDirectory() as folder:
            root, out, site = (Path(folder) / name for name in ("root", "out", "site"))
            for path in (root / "src/xmcp", root / "build/lib/xmcp", out, site):
                path.mkdir(parents=True)
            (root / "pyproject.toml").write_text(
                '[build-system]\nrequires = ["setuptools"]\nbuild-backend = "setuptools.build_meta"\n'
                '[project]\nname = "x-mcp"\nversion = "0"\n'
                '[tool.setuptools.packages.find]\nwhere = ["src"]\n',
                encoding="utf-8",
            )
            (root / "src/xmcp/__init__.py").touch()
            (root / "build/lib/xmcp/da_xoa.py").touch()
            pip = [
                sys.executable,
                "-m",
                "pip",
                "install",
                "-q",
                "--no-compile",
                "--disable-pip-version-check",
            ]
            with (
                patch.object(builder, "ROOT", root),
                patch.object(builder, "OUT", out),
                redirect_stdout(io.StringIO()),
            ):
                builder.install_hub(site, pip)
            self.assertTrue((site / "xmcp/__init__.py").is_file())
            self.assertFalse((site / "xmcp/da_xoa.py").exists())

    def test_setup_keeps_the_hub_off_while_copying(self) -> None:
        """Lịch lặp 5 phút không được bật lại hub giữa lúc chép. Huỷ hoặc lỗi giữa chừng thì phải bật lại lịch."""
        script = (ROOT / "installer/xmcp.iss").read_text(encoding="utf-8")
        code = script.split("[Code]", 1)[1]
        copying = code.split("procedure CurStepChanged", 1)[1].split("\nend;", 1)[0]
        self.assertIn("/Change /TN XMCP-Hub /DISABLE", copying)
        self.assertLess(copying.index("/DISABLE"), copying.index("/End /TN XMCP-Hub"))
        self.assertIn("procedure DeinitializeSetup", code)
        closing = code.split("procedure DeinitializeSetup", 1)[1].split("\nend;", 1)[0]
        self.assertIn("if HubDisabled then", closing)
        self.assertIn("/Change /TN XMCP-Hub /ENABLE", closing)

    def test_setup_only_turns_the_hub_back_on_when_needed(self) -> None:
        """Tác vụ chủ máy đã tự tắt (RUNBOOK, Quay lui) phải giữ nguyên. Cài xong thì không đụng tác vụ vừa bật."""
        code = (ROOT / "installer/xmcp.iss").read_text(encoding="utf-8").split("[Code]", 1)[1]
        self.assertIn("function HubEnabled: Boolean;", code)
        query = code.split("function HubEnabled", 1)[1].split("\nend;", 1)[0]
        # Thiếu tác vụ hoặc không hỏi được cũng ra mã khác 0, tức không coi là đang bật.
        self.assertIn("Get-ScheduledTask -TaskName XMCP-Hub -ErrorAction Stop", query)
        self.assertIn("(Code = 0)", query)
        # State của tác vụ đã tắt mà hub còn chạy vẫn là Running, nên phải đọc cờ bật.
        self.assertIn(".Settings.Enabled", query)
        self.assertNotIn(".State", query)
        copying = code.split("procedure CurStepChanged", 1)[1].split("\nend;", 1)[0]
        self.assertIn("WasEnabled := HubEnabled;", copying)
        self.assertLess(copying.index("WasEnabled := HubEnabled;"), copying.index("/DISABLE"))
        self.assertRegex(copying, r"HubDisabled := Exec\(.*/DISABLE.*\) and \(Code = 0\) and WasEnabled;")
        closing = code.split("procedure DeinitializeSetup", 1)[1].split("\nend;", 1)[0]
        self.assertRegex(closing, r"if HubDisabled then\s+if not HubEnabled then\s+Exec\(.*/ENABLE")


if __name__ == "__main__":
    unittest.main()
