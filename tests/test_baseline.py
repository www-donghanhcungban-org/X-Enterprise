"""Kiểm máy cho các mục MUST nền tảng: mã hoá, ràng buộc kho, phiên bản, kênh báo lỗ hổng."""

import ast
import importlib.util
import re
import sqlite3
import subprocess
import sys
import unicodedata
import unittest
from pathlib import Path

from xmcp.enterprise import administer, initialize, register, workflow
from xmcp.store import Store

ROOT = Path(__file__).resolve().parents[1]
TEXT = {".py", ".md", ".yml", ".yaml", ".toml", ".json", ".cs", ".csproj", ".txt", ".html", ".css", ".js"}


def tracked() -> list[Path]:
    out = subprocess.run(["git", "ls-files", "-z"], cwd=ROOT, capture_output=True, check=True).stdout.decode(
        "utf-8"
    )  # noqa: S607 - fixed git query
    return [ROOT / name for name in out.split("\0") if name]


class BaselineTest(unittest.TestCase):
    def test_no_embedded_hosts_or_secrets(self) -> None:
        """CFG-001: mã chỉ mang mặc định loopback; không có khoá/host nội bộ literal."""
        secret = re.compile(
            r"AKIA[0-9A-Z]{16}|-----BEGIN (RSA|EC|OPENSSH) PRIVATE KEY-----|postgres(ql)?://\w+:\w+@"
        )
        url = re.compile(r"https?://(?!127\.0\.0\.1|localhost|\[::1\]|\{|\$)([A-Za-z0-9.-]+)")
        allowed = (
            "github.com",
            "www.w3.org",
            "schemas.",
            "example",
            "anthropic.com",
            "modelcontextprotocol",
            "huggingface.co",
            # Địa chỉ tài liệu/tải về công khai và cố định, không đổi theo môi trường:
            "python.org",
            "download.pytorch.org",
            "endoflife.date",
            "claude.com",
            "chatgpt.com",
            "antigravity.google",
        )
        bad = []
        for path in tracked():
            rel = path.relative_to(ROOT)
            if (
                rel.parts[0] not in ("src", "launcher", "office", "installer", "scripts")
                or path.suffix not in TEXT - {".md"}  # tài liệu có thể dẫn liên kết ngoài
            ):
                continue
            text = path.read_text(encoding="utf-8", errors="replace")
            if secret.search(text):
                bad.append(f"{rel}: khoá literal")
            bad += [
                f"{rel}: {m.group(0)}"
                for m in url.finditer(text)
                if not any(a in m.group(1) for a in allowed)
            ]
        self.assertEqual(bad, [])

    def test_client_bundle_has_no_public_env_or_secrets(self) -> None:
        """CFG-008: UI phía client không nhúng biến môi trường công khai hay bí mật."""
        public = re.compile(r"NEXT_PUBLIC_|VITE_|EXPO_PUBLIC_|(?<![A-Z])PUBLIC_[A-Z]")
        secret = re.compile(
            r"XMCP_TOKEN|bridge-token|Bearer\s+[A-Za-z0-9]{8,}|api[_-]?key\s*[:=]\s*[\"'][^\"']{8,}", re.I
        )
        bad = []
        for path in tracked():
            rel = path.relative_to(ROOT)
            if rel.parts[:2] == ("desktop", "XEnterprise") and path.suffix in {".cs", ".axaml", ".csproj"}:
                text = path.read_text(encoding="utf-8")
                if public.search(text) or secret.search(text):
                    bad.append(str(rel))
        self.assertEqual(bad, [])

    def test_timestamps_are_utc_rfc3339(self) -> None:
        """DATA-006: mọi thời điểm tạo bằng đồng hồ có múi giờ UTC; schema không dùng giờ cục bộ."""
        bad = []
        for path in (ROOT / "src" / "xmcp").glob("*.py"):
            text = path.read_text(encoding="utf-8")
            if re.search(r"datetime\('now'|CURRENT_TIMESTAMP|utcnow\(|localtime", text):
                bad.append(f"{path.name}: giờ SQL/cục bộ")
            tree = ast.parse(text)
            for node in ast.walk(tree):
                if isinstance(node, ast.Call) and isinstance(node.func, ast.Attribute):
                    owner = ast.unparse(node.func.value)
                    if (
                        owner == "datetime"
                        and node.func.attr in ("now", "fromtimestamp")
                        and not (node.args or any(k.arg == "tz" for k in node.keywords))
                    ):
                        bad.append(f"{path.name}:{node.lineno} datetime.{node.func.attr}() thiếu múi giờ")
                    if (
                        owner == "datetime"
                        and node.func.attr == "fromtimestamp"
                        and len(node.args) < 2
                        and not node.keywords
                    ):
                        bad.append(f"{path.name}:{node.lineno} fromtimestamp thiếu tz")
        self.assertEqual(bad, [])
        store = Store.open(":memory:")
        self.addCleanup(store.close)
        initialize(store)
        register(store, "ghi-su-kien")
        stamps = [row[0] for row in store.conn.execute("SELECT ts FROM event")]
        self.assertTrue(stamps)
        for stamp in stamps:
            self.assertRegex(stamp, r"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(\.\d+)?(Z|\+00:00)$")

    def test_text_files_are_utf8_without_bom(self) -> None:
        self.assertIn("charset = utf-8", (ROOT / ".editorconfig").read_text(encoding="utf-8"))
        bad = []
        for path in tracked():
            if path.suffix.lower() in TEXT and path.is_file():
                raw = path.read_bytes()
                if raw.startswith(b"\xef\xbb\xbf") and path.suffix != ".csproj":  # MSBuild chấp nhận BOM
                    bad.append(f"{path.name}: BOM")
                try:
                    raw.decode("utf-8")
                except UnicodeDecodeError:
                    bad.append(f"{path.name}: không phải UTF-8")
        self.assertEqual(bad, [])

    def test_store_roundtrips_vietnamese_and_emoji(self) -> None:
        db = Store.open(":memory:")
        self.addCleanup(db.close)
        value = "Tiếng Việt 🇻🇳"
        db.conn.execute("CREATE TABLE t(v TEXT)")
        db.conn.execute("INSERT INTO t VALUES(?)", (value,))
        self.assertEqual(db.conn.execute("SELECT v FROM t").fetchone()[0], value)

    def test_input_text_is_nfc_at_boundary(self) -> None:
        db = Store.open(":memory:")
        self.addCleanup(db.close)
        initialize(db)
        for name, role in (("lead", "lead"), ("worker", "engineer")):
            register(db, name)
            administer(db, name, "A", role)
        lead = db.conn.execute("SELECT id,name FROM agent WHERE name='lead'").fetchone()
        from xmcp.auth import Agent

        agent = Agent(id=lead[0], name="lead", program="human", cad_write=False)
        nfd = unicodedata.normalize("NFD", "Việt")
        self.assertNotEqual(nfd, "Việt")
        workflow(db, agent, "A", "create", "T1", 0, "worker", "nguồn", "a" * 64, nfd)
        goal = db.conn.execute("SELECT goal FROM xe_task WHERE code='T1'").fetchone()[0]
        self.assertEqual(goal, unicodedata.normalize("NFC", "Việt"))
        self.assertEqual(goal, unicodedata.normalize("NFC", goal))

    def test_database_enforces_constraints_directly(self) -> None:
        db = Store.open(":memory:")
        self.addCleanup(db.close)
        initialize(db)
        register(db, "lead")
        db.conn.execute("PRAGMA foreign_keys=ON")
        with self.assertRaises(sqlite3.IntegrityError):  # UNIQUE
            db.conn.execute("INSERT INTO agent(name,program,token_hash) VALUES('lead','human','x')")
        with self.assertRaises(sqlite3.IntegrityError):  # CHECK enum
            db.conn.execute("INSERT INTO xe_member VALUES('A',1,'boss','2030-01-01')")
        with self.assertRaises(sqlite3.IntegrityError):  # FK
            db.conn.execute("INSERT INTO xe_member VALUES('KHONG',1,'lead','2030-01-01')")
        with self.assertRaises(sqlite3.IntegrityError):  # CHECK không âm
            db.conn.execute("INSERT INTO xe_project VALUES('A')")
            db.conn.execute(
                "INSERT INTO xe_task(project,code,source,digest,goal,state,version) VALUES('A','X','s','d','g','draft',0)"
            )

    def test_runtime_is_pinned_and_supported(self) -> None:
        pinned = (ROOT / ".python-version").read_text(encoding="utf-8").strip()
        major, minor = (int(part) for part in pinned.split(".")[:2])
        self.assertGreaterEqual((major, minor), (3, 11))
        self.assertIn(f'requires-python = ">={major}.{minor}"', (ROOT / "pyproject.toml").read_text("utf-8"))

    def test_vulnerability_channel_has_response_commitment(self) -> None:
        text = (ROOT / "SECURITY.md").read_text(encoding="utf-8")
        self.assertIn("Report a vulnerability", text)
        self.assertRegex(text, r"14 ngày")

    def test_no_swallowed_errors_or_disabled_tls(self) -> None:
        pattern = re.compile(
            r"except(\s+(Base)?Exception)?\s*:\s*\n?\s*pass\b|verify\s*=\s*False|shell\s*=\s*True|InsecureSkipVerify"
        )
        mine = ("src", "launcher", "office", "scripts", "tools", "installer", "tests")
        hits = [
            f"{p.relative_to(ROOT)}"
            for p in tracked()
            if p.suffix == ".py"
            and p.name != "test_baseline.py"
            and p.relative_to(ROOT).parts[0] in mine
            and pattern.search(p.read_text(encoding="utf-8"))
        ]
        self.assertEqual(hits, [])

    def test_secret_scanning_covers_full_history_and_rotation_is_documented(self) -> None:
        """SEC-002: gitleaks quét toàn lịch sử mỗi PR; có quy trình xoay token; không có khoá literal trong mã."""
        scan = (ROOT / ".github/workflows/secret-scan.yml").read_text(encoding="utf-8")
        self.assertIn("gitleaks", scan)
        self.assertIn("fetch-depth: 0", scan)
        self.assertIn("pull_request", scan)
        self.assertIn("xmcp token rotate", (ROOT / "SECURITY.md").read_text(encoding="utf-8"))
        literal = re.compile(r"AKIA[0-9A-Z]{16}|-----BEGIN (RSA|EC|OPENSSH) PRIVATE KEY-----")
        hits = [
            str(p.relative_to(ROOT))
            for p in tracked()
            if p.suffix in (".py", ".json", ".yml", ".md", ".cs")
            and p.name != "test_baseline.py"
            and literal.search(p.read_text(encoding="utf-8", errors="replace"))
        ]
        self.assertEqual(hits, [])

    def test_release_write_is_isolated_after_g7(self) -> None:
        text = (ROOT / ".github/workflows/release.yml").read_text(encoding="utf-8")
        before, release = text.split("\n  release:\n")
        self.assertEqual(
            re.findall(r"(?m)^  ([\w-]+):", text),
            ["workflow_dispatch", "contents", "SOURCE", "verify", "release"],
        )
        self.assertIn(
            "if: github.ref == 'refs/heads/main' && github.repository == 'www-donghanhcungban-org/X-Enterprise'",
            release,
        )
        self.assertIn("if not xt_release_ops.approved_for_tag(", before)
        self.assertTrue(release.startswith("    needs: verify\n"))
        self.assertIn("&& (inputs.operation == 'prepare' || inputs.operation == 'publish')", release)
        self.assertIn('dotnet-version: "10.0.x"', before)
        self.assertIn("    permissions:\n      actions: read\n      contents: write\n    steps:", release)
        self.assertNotIn("uses:", release)
        self.assertNotIn("checkout", release)
        self.assertNotIn("secrets.", text)
        self.assertEqual(release.count("run: |"), 1)
        self.assertIn('runs[0]["conclusion"] == "success"', release)
        self.assertIn("require(len(assets) == 2", release)
        self.assertLess(release.index('"Invalid assets"'), release.index("draft=False"))
        publish = release.split('elif mode == "publish":')[1]
        self.assertIn('obj["type"] == "tag"', release)
        self.assertIn('note["object"]["sha"] == source', release)
        before_publish, after_publish = publish.split('api(path, "PATCH"')
        self.assertLess(
            before_publish.index("check_release(api(path), True)"), before_publish.index('api("git/tags"')
        )
        self.assertIn('api("git/refs", "POST", ref=ref, sha=note["sha"])', before_publish)
        self.assertIn("check_release(api(path), True)", before_publish.split("check_tag()")[1])
        self.assertIn("check_release(api(path), False)", after_publish)
        self.assertIn("check_tag()", after_publish)

    def test_least_privilege_workflows_and_processes(self) -> None:
        """SEC-006: workflow khai quyền tối thiểu; không sudo/root trong mã chạy; quyền token được tài liệu hoá."""
        for path in (ROOT / ".github" / "workflows").glob("*.yml"):
            text = path.read_text(encoding="utf-8")
            self.assertRegex(text, r"(?m)^permissions:\s*\n\s+contents: read", path.name)
            writes = re.findall(r"(?m)^\s*(contents|packages|actions|id-token):\s*write\b", text)
            self.assertEqual(writes, ["contents"] if path.name == "release.yml" else [], path.name)
        runtime = [
            p
            for p in tracked()
            if p.relative_to(ROOT).parts[0] in ("src", "scripts", "installer", "launcher")
        ]
        offenders = [
            str(p.relative_to(ROOT))
            for p in runtime
            if p.suffix in (".py", ".ps1", ".sh", ".pyw")
            and re.search(r"\bsudo\b|\bUSER\s+root\b", p.read_text(encoding="utf-8", errors="replace"))
        ]
        self.assertEqual(offenders, [])
        self.assertFalse(any(p.name.startswith("Dockerfile") for p in tracked()))
        security = (ROOT / "SECURITY.md").read_text(encoding="utf-8")
        for phrase in ("không dùng `sudo`", "contents: read", "cad_write"):
            self.assertIn(phrase, security)

    def test_environment_is_read_only_in_config_module(self) -> None:
        """BASE-CFG-002: ngoài `config.py` không đâu trong `src/` được đọc `os.environ`/`os.getenv`."""
        offenders = []
        for path in sorted((ROOT / "src" / "xmcp").rglob("*.py")):
            if path.name == "config.py":
                continue
            tree = ast.parse(path.read_text(encoding="utf-8"))
            for node in ast.walk(tree):
                if isinstance(node, ast.Attribute) and node.attr in {"environ", "getenv", "putenv"}:
                    if isinstance(node.value, ast.Name) and node.value.id == "os":
                        offenders.append(f"{path.relative_to(ROOT)}:{node.lineno}")
        self.assertEqual(offenders, [])

    def test_every_suppression_has_a_reason(self) -> None:
        """GATE-003: mỗi `noqa`/`type: ignore` nêu lý do tại chỗ (sau ` - ` hoặc một chú thích `#` nữa)."""
        noqa = re.compile(r"#\s*noqa(?::\s*[A-Z0-9]+(?:,\s*[A-Z0-9]+)*)?(?P<rest>.*)$")
        ignore = re.compile(r"#\s*type:\s*ignore(?:\[[a-z-, ]+\])?(?P<rest>.*)$")
        mine = ("src", "launcher", "office", "scripts", "tools", "tests")
        bad = []
        for path in tracked():
            rel = path.relative_to(ROOT)
            if path.suffix != ".py" or rel.parts[0] not in mine or rel.name == "test_baseline.py":
                continue
            for number, line in enumerate(path.read_text(encoding="utf-8").splitlines(), 1):
                for pattern in (noqa, ignore):
                    found = pattern.search(line)
                    if found and not found.group("rest").strip().startswith(("- ", "— ", "# ")):
                        bad.append(f"{rel}:{number}")
        self.assertEqual(bad, [])

    def test_lint_and_format_are_clean(self) -> None:
        spec = importlib.util.spec_from_file_location("check_project", ROOT / "scripts/check_project.py")
        assert spec and spec.loader
        check_project = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(check_project)
        paths: list[str] = check_project.LINT_PATHS
        # Cổng chạy tay, hook và CI phải quét cùng một danh sách.
        for name in ("xt.yaml", ".github/workflows/ci.yml"):
            found = re.findall(
                r"ruff (?:check|format(?: --check)?) ([^\"\n]+)", (ROOT / name).read_text(encoding="utf-8")
            )
            self.assertGreaterEqual(len(found), 2, name)
            self.assertEqual({tuple(item.split()) for item in found}, {tuple(paths)}, name)
        for args in (["format", "--check"], ["check"]):
            run = subprocess.run(  # noqa: S603 - fixed project command
                [sys.executable, "-m", "ruff", *args, *paths], cwd=ROOT, capture_output=True, text=True
            )
            self.assertEqual(run.returncode, 0, run.stdout[-800:])


if __name__ == "__main__":
    unittest.main()
