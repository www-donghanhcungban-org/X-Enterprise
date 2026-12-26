"""Nghiệm thu tài liệu: lệnh README chạy được, liên kết không gãy, tham chiếu CLI sinh từ parser (BASE-DOC-005/006/007)."""

import importlib.util
import io
import unittest
from contextlib import redirect_stderr
from pathlib import Path
from types import ModuleType
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[1]


def load(name: str) -> ModuleType:
    spec = importlib.util.spec_from_file_location(name, ROOT / "scripts" / f"{name}.py")
    assert spec and spec.loader
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


smoke = load("readme_smoke")
links = load("check_links")
gen = load("gen_cli_docs")


class ReadmeSmokeTest(unittest.TestCase):
    def test_readme_commands_are_extracted_and_translated(self) -> None:
        commands = smoke.readme_commands((ROOT / "README.md").read_text(encoding="utf-8"))
        joined = "\n".join(commands)
        self.assertIn("python3 -m venv .venv", joined)
        self.assertIn("--require-hashes", joined)
        self.assertIn(".venv/bin/python scripts/check_project.py", joined)
        self.assertNotIn("Scripts", joined)
        self.assertNotIn("powershell", joined)

    def test_only_the_startup_section_is_used(self) -> None:
        """Rà soát PR 100: xoá khối của mục khởi động thì không được chạy nhầm khối của mục kế."""
        other = f"{smoke.HEADING}\nchỉ có chữ\n\n## Mục khác\n```powershell\nrm -rf /\n```\n"
        with self.assertRaises(ValueError):
            smoke.readme_commands(other)

    def test_missing_sections_are_errors(self) -> None:
        with self.assertRaises(ValueError):
            smoke.readme_commands("không có mục")
        with self.assertRaises(ValueError):
            smoke.readme_commands(smoke.HEADING + "\nkhông có khối mã")

    def test_runner_stops_at_first_failure(self) -> None:
        text = f"{smoke.HEADING}\n```powershell\necho một\nfalse\necho ba\n```\n"
        calls: list[list[str]] = []

        def fake(args: list[str], **_: object) -> object:
            calls.append(args)
            return type("Done", (), {"returncode": 1 if args == ["false"] else 0})()

        with (
            patch.object(smoke.Path, "read_text", return_value=text),
            patch.object(smoke.subprocess, "run", side_effect=fake),
            redirect_stderr(io.StringIO()),
        ):
            self.assertEqual(smoke.main(), 1)
        self.assertEqual(calls, [["echo", "một"], ["false"]])
        with patch.object(
            smoke.Path, "read_text", return_value=f"{smoke.HEADING}\n```powershell\necho x\n```\n"
        ):
            with patch.object(smoke.subprocess, "run", side_effect=fake):
                self.assertEqual(smoke.main(), 0)

    def test_ci_runs_the_smoke_script(self) -> None:
        flow = (ROOT / ".github/workflows/readme-smoke.yml").read_text(encoding="utf-8")
        self.assertIn("scripts/readme_smoke.py", flow)
        self.assertNotIn("continue-on-error", flow)


class LinkTest(unittest.TestCase):
    def test_repository_has_no_broken_internal_links(self) -> None:
        problems: list[str] = []
        for path in links.markdown_files():
            problems += links.broken_internal(path, path.read_text(encoding="utf-8"))
        self.assertEqual(problems, [])

    def test_checker_detects_breakage_and_ignores_code_and_external(self) -> None:
        text = "[ok](README.md) [x](khong-co.md#a) [web](https://a.b) [neo](#top) `[code](khong.md)`\n```\n[f](khong2.md)\n```\n"
        found = links.broken_internal(ROOT / "README.md", text)
        self.assertEqual(found, ["README.md: khong-co.md#a"])
        self.assertEqual(links.links('![ảnh](a.png) [l](b.md "tiêu đề")'), ["b.md"])

    def test_external_mode(self) -> None:
        text = "[a](https://song.example) [b](https://chet.example) [c](rel.md)"
        self.assertEqual(links.dead_external(text, lambda url: "song" in url), ["https://chet.example"])
        with (
            patch.object(links, "markdown_files", return_value=[ROOT / "README.md"]),
            patch.object(links, "probe", return_value=False),
            redirect_stderr(io.StringIO()),
        ):
            self.assertEqual(links.main(["external"]), 1)
        with patch.object(links, "markdown_files", return_value=[]):
            self.assertEqual(links.main(["internal"]), 0)

    def test_probe_classifies_responses(self) -> None:
        import urllib.error
        from email.message import Message

        ok = type("R", (), {"status": 200, "__enter__": lambda s: s, "__exit__": lambda s, *a: None})()
        with patch("urllib.request.urlopen", return_value=ok):
            self.assertTrue(links.probe("https://a.b"))
        # NuGet trả 404 cho HEAD ngay cả khi trang gói còn đọc được.
        missing = urllib.error.HTTPError("u", 404, "x", Message(), None)
        with patch("urllib.request.urlopen", side_effect=[missing, ok]) as fetch:
            self.assertTrue(links.probe("https://www.nuget.org/packages/Avalonia"))
            self.assertEqual([call.args[0].get_method() for call in fetch.call_args_list], ["HEAD", "GET"])
        for error, alive in (
            (urllib.error.HTTPError("u", 403, "x", None, None), True),  # type: ignore[arg-type]  # cố ý truyền sai kiểu để kiểm lỗi
            (urllib.error.HTTPError("u", 404, "x", None, None), False),  # type: ignore[arg-type]  # cố ý truyền sai kiểu để kiểm lỗi
            (urllib.error.URLError("down"), False),
            (TimeoutError(), False),
        ):
            with patch("urllib.request.urlopen", side_effect=error):
                self.assertEqual(links.probe("https://a.b"), alive)

    def test_weekly_external_workflow_only_warns(self) -> None:
        flow = (ROOT / ".github/workflows/links.yml").read_text(encoding="utf-8")
        self.assertIn("schedule:", flow)
        self.assertIn("scripts/check_links.py external", flow)


class CliReferenceTest(unittest.TestCase):
    def test_reference_matches_parser(self) -> None:
        self.assertEqual(gen.main(["--check"]), 0)

    def test_check_detects_drift_and_write_regenerates(self) -> None:
        with (
            patch.object(gen, "OUTPUT", ROOT / "docs" / "khong-co.md"),
            redirect_stderr(io.StringIO()),
        ):
            self.assertEqual(gen.main(["--check"]), 1)
        import tempfile

        with tempfile.TemporaryDirectory() as folder:
            target = Path(folder) / "ref.md"
            with patch.object(gen, "OUTPUT", target):
                self.assertEqual(gen.main([]), 0)
                self.assertEqual(gen.main(["--check"]), 0)
            self.assertIn("## `xmcp token rotate`", target.read_text(encoding="utf-8"))

    def test_every_command_is_documented(self) -> None:
        text = (ROOT / "docs" / "cli-reference.md").read_text(encoding="utf-8")
        self.assertIn("## `xmcp`\n", text)  # tham số gốc: --db, --version
        self.assertIn("`--db`", text)
        self.assertIn("`--version`", text)
        for command in ("memory restore", "token rotate", "setup", "serve", "doctor", "handoff show"):
            self.assertIn(f"## `xmcp {command}`", text)
        self.assertIn("`--yes`", text)


class McpReferenceTest(unittest.TestCase):
    """BASE-DOC-007: giao diện MCP (tên tool, tham số, kiểu, mặc định) sinh từ `tools/list` đang chạy."""

    mcp: ModuleType
    text: str

    @classmethod
    def setUpClass(cls) -> None:
        cls.mcp = load("gen_mcp_docs")
        cls.text = cls.mcp.render()

    def test_committed_reference_matches_running_servers(self) -> None:
        committed = (ROOT / "docs" / "mcp-reference.md").read_text(encoding="utf-8").replace("\r\n", "\n")
        self.assertEqual(committed, self.text, "chạy python scripts/gen_mcp_docs.py")

    def test_every_tool_of_every_endpoint_is_listed_with_its_parameters(self) -> None:
        for name in (
            "msg_send",
            "handoff_write",
            "claim",
            "cad_commit",
            "cad_query",
            "branch_work",
            "xe_task",
        ):
            self.assertIn(f"### `{name}`", self.text)
        self.assertIn("| `limit` |", self.text)  # tham số bắt buộc của cad_query
        self.assertIn("| `version` | integer | không | `0` |", self.text)  # mặc định lấy từ chữ ký hàm
        self.assertNotIn(
            "ctx", [line.split("`")[1] for line in self.text.splitlines() if line.startswith("| `")]
        )

    def test_check_flag_fails_when_file_drifts(self) -> None:
        import tempfile

        with tempfile.TemporaryDirectory() as folder:
            target = Path(folder) / "mcp.md"
            with patch.object(self.mcp, "OUTPUT", target):
                err = io.StringIO()
                with redirect_stderr(err):
                    self.assertEqual(self.mcp.main(["--check"]), 1)  # chưa có tệp
                self.assertIn("gen_mcp_docs.py", err.getvalue())
                self.assertEqual(self.mcp.main([]), 0)
                self.assertEqual(self.mcp.main(["--check"]), 0)
                target.write_text(target.read_text(encoding="utf-8") + "sửa tay\n", encoding="utf-8")
                with redirect_stderr(io.StringIO()):
                    self.assertEqual(self.mcp.main(["--check"]), 1)

    def test_handwritten_docs_do_not_carry_parameter_tables(self) -> None:
        """Tài liệu viết tay chỉ dẫn tới tham chiếu sinh, không lặp bảng `| Tham số |` của tool."""
        for name in ("README.md", "docs/specs/X-Enterprise.md", "docs/adr/0004-xe-project.md"):
            self.assertNotIn("| Tham số |", (ROOT / name).read_text(encoding="utf-8"), name)


if __name__ == "__main__":
    unittest.main()
