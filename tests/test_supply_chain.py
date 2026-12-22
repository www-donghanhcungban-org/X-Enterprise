"""Nghiệm thu kiểm chuỗi cung ứng: license, ngoại lệ lỗ hổng, vòng đời runtime (BASE-DEP-003/004/005)."""

import importlib.util
import io
import json
import unittest
from contextlib import redirect_stderr, redirect_stdout
from datetime import date
from pathlib import Path
from typing import Any
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[1]
spec = importlib.util.spec_from_file_location("supply_chain", ROOT / "scripts" / "supply_chain.py")
assert spec and spec.loader
sc = importlib.util.module_from_spec(spec)
spec.loader.exec_module(sc)

TODAY = date(2026, 12, 21)
GOOD = {"reason": "r", "approved_by": "a", "expires": "2027-06-30"}


def run(*args: str, fetch: Any = None) -> tuple[int, str, str]:
    out, err = io.StringIO(), io.StringIO()
    with redirect_stdout(out), redirect_stderr(err):
        code = sc.main(list(args), fetch=fetch) if fetch else sc.main(list(args))
    return code, out.getvalue(), err.getvalue()


class LicenseTest(unittest.TestCase):
    def test_installed_packages_are_allowed(self) -> None:
        """Môi trường đang chạy test: mọi gói (kể cả transitive) có license trong allowlist hoặc ngoại lệ còn hạn."""
        code, _, err = run("licenses")
        self.assertEqual(code, 0, err)

    def test_unknown_and_disallowed_licenses_are_reported(self) -> None:
        policy = {"allow": ["MIT"], "exceptions": []}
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
        ok = {"package": "C", **GOOD}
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
        # Đúng danh sách chủ repo đã duyệt: thêm hoặc gỡ ngoại lệ phải sửa cả dòng này. CVE-2026-137940: Pillow, tới 2027-01-22.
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


if __name__ == "__main__":
    unittest.main()
