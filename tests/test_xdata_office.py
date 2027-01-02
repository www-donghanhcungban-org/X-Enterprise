"""T-143: launcher, Office and agent reads stay inside the granted x-workspaces scope. Synthetic vaults only."""

import importlib
import io
import json
import os
import subprocess
import sys
import tempfile
import threading
import unittest
import zipfile
import zlib
from collections.abc import Callable
from contextlib import redirect_stderr, redirect_stdout
from pathlib import Path
from typing import Any
from unittest.mock import AsyncMock, patch
from uuid import uuid4

from pypdf import PdfWriter
from pypdf.generic import DecodedStreamObject, NameObject, TextStringObject

from xmcp import memory, repo_reader, xdata
from xmcp import snapshot as snapshots
from xmcp.cad_bridge import BridgeError
from xmcp.dxf_bridge import DxfBridge
from xmcp.memory import Memory
from xmcp.project_search import search
from xmcp.repo_reader import snapshot
from xmcp.repos import RepoError
from xmcp.store import Store

# launcher.delegate reads LOCALAPPDATA while it loads; the Linux gate has none.
with patch.dict(os.environ, {"LOCALAPPDATA": os.environ.get("LOCALAPPDATA", tempfile.gettempdir())}):
    knowledge: Any = importlib.import_module("launcher.knowledge")
    records: Any = importlib.import_module("launcher.records")
connect_qwen: Any = importlib.import_module("launcher.connect_qwen")
openpyxl: Any = importlib.import_module("openpyxl")
media: Any = importlib.import_module("launcher.media")
office: Any = importlib.import_module("office.extract")
# The launcher loads the hub as src.xmcp, so its copy of the module needs the same synthetic configuration.
launcher_xdata: Any = importlib.import_module("src.xmcp.xdata")

CASES = json.loads((Path(__file__).parent / "fixtures/xdata/scope.json").read_text(encoding="utf8"))
WINDOWS = sys.platform == "win32"
READER = "qwen-local"

opened: list[str] | None = None


def watch(event: str, args: tuple[object, ...]) -> None:
    if opened is not None and event == "open":
        opened.append(str(args[0]))


sys.addaudithook(watch)  # Python has no way to remove a hook, so it only records while a test asks.


class VaultTest(unittest.TestCase):
    """Dự án A được cấp quyền đọc, B đã đăng ký nhưng chưa cấp."""

    def setUp(self) -> None:
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.base = Path(temp.name).resolve()
        self.root = self.base / "Công việc" / "x-workspaces"
        self.projects = self.root / "Projects"
        self.project = self.projects / "A"
        for name in ("Projects/A/Hồ sơ", "Projects/B", "Office", "Library", "Exports/A", "Exports/B", "Temp"):
            (self.root / name).mkdir(parents=True)
        self.bait = self.base / "moi-bi-mat.txt"
        self.bait.write_text("LEAK-99", encoding="utf-8")
        self.config = self.base / "location.json"
        self.data = dict(
            Path=str(self.root), Generation=1, Id=str(uuid4()), Identity=xdata.identity(self.root)
        )
        self.config.write_text(json.dumps(self.data), encoding="utf-8")
        self.enterContext(patch.object(xdata, "location_file", return_value=self.config))
        self.enterContext(patch.object(launcher_xdata, "location_file", return_value=self.config))
        self.enterContext(patch.dict(os.environ, {"XMCP_HOME": str(self.base / "home")}))
        self.owner = Memory(self.base / "home" / "memory", restrict_xdata=True)
        self.owner.register("global")
        self.owner.register("office", self.root / "Office")
        for name in ("A", "B"):
            self.owner.register(f"projects/{name}", self.projects / name)
        self.owner.grant("projects/A", READER, "read")
        self.notes = self.project / "DU-AN.md"
        self.notes.write_text("## Ống\nD21 âm dài 10 m\nD21 nổi dài 13 m", encoding="utf-8")

    def revoke(self) -> None:
        self.owner.grant("projects/A", READER, "none")

    def move_root(self) -> None:
        """Đổi cấu hình như ứng dụng desktop: ghi tệp mới rồi thay tệp cũ."""
        fresh = self.base / "new.json"
        fresh.write_text(json.dumps({**self.data, "Generation": 2}), encoding="utf-8")
        fresh.replace(self.config)

    def restore(self) -> None:
        self.config.write_text(json.dumps(self.data), encoding="utf-8")
        self.owner.grant("projects/A", READER, "read")

    def book(self, name: str, value: object = "D21") -> Path:
        path = self.root / name
        book = openpyxl.Workbook()
        book.active["A1"] = value
        book.save(path)
        book.close()
        return path

    def linked(self) -> dict[str, Path]:
        """Tài liệu trong A trỏ tới tệp mồi bằng những cách mà định dạng cho phép."""
        target = self.bait.as_uri()
        rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships"
        package = "http://schemas.openxmlformats.org/package/2006/relationships"

        def rels(kind: str) -> str:
            return (
                f'<Relationships xmlns="{package}"><Relationship Id="x1" Type="{rel}/{kind}" '
                f'Target="{target}" TargetMode="External"/></Relationships>'
            )

        plain = self.book("Projects/A/gốc.xlsx", "=[1]S!A1")
        sheet = self.project / "liên kết ngoài.xlsx"
        with zipfile.ZipFile(plain) as source, zipfile.ZipFile(sheet, "w") as made:
            for name in source.namelist():
                data = source.read(name).decode()
                if name == "xl/_rels/workbook.xml.rels":
                    data = data.replace(
                        "</Relationships>",
                        f'<Relationship Id="x9" Type="{rel}/externalLink" '
                        'Target="externalLinks/externalLink1.xml"/></Relationships>',
                    )
                made.writestr(name, data)
            made.writestr("xl/externalLinks/externalLink1.xml", "<externalLink/>")
            made.writestr("xl/externalLinks/_rels/externalLink1.xml.rels", rels("externalLinkPath"))
        word = self.project / "a.docx"
        space = "http://schemas.openxmlformats.org/wordprocessingml/2006/main"
        with zipfile.ZipFile(word, "w") as made:
            made.writestr(
                "word/document.xml",
                f'<w:document xmlns:w="{space}" xmlns:r="{rel}"><w:body><w:altChunk r:id="x1"/>'
                "<w:p><w:r><w:t>D21</w:t></w:r></w:p></w:body></w:document>",
            )
            made.writestr("word/_rels/document.xml.rels", rels("aFChunk"))
        slide = self.project / "a.pptx"
        with zipfile.ZipFile(slide, "w") as made:
            made.writestr(
                "ppt/presentation.xml",
                f'<p xmlns:r="{rel}"><sldIdLst><sldId r:id="x1"/></sldIdLst></p>',
            )
            made.writestr("ppt/_rels/presentation.xml.rels", rels("slide"))
        pdf = self.project / "a.pdf"
        writer = PdfWriter()
        page = writer.add_blank_page(100, 100)
        stream = DecodedStreamObject()
        stream.set_data(b"BT ET")
        stream[NameObject("/F")] = TextStringObject(str(self.bait))
        page[NameObject("/Contents")] = stream
        writer.write(pdf)
        return {"xlsx": sheet, "docx": word, "pptx": slide, "pdf": pdf}


class PinTest(VaultTest):
    def test_pinned_items_cannot_be_swapped_while_in_use(self) -> None:
        other = self.project / "khác.md"
        other.write_text("sai", encoding="utf-8")
        attempts: list[Callable[[], object]] = [
            lambda: self.notes.write_text("sai", encoding="utf-8"),
            lambda: self.notes.rename(self.project / "moved.md"),
            lambda: other.replace(self.notes),
            lambda: self.project.rename(self.projects / "C"),
        ]
        with xdata.pin(self.notes):
            self.assertIn("D21", self.notes.read_text(encoding="utf-8"))
            if WINDOWS:  # Khoá chia sẻ tệp chỉ có trên Windows, nơi x-workspaces hoạt động.
                for attempt in attempts:
                    with self.assertRaises(OSError):
                        attempt()
        with xdata.pin(self.project, directory=True):
            if WINDOWS:
                with self.assertRaises(OSError):
                    self.project.rename(self.projects / "C")
            # Người dùng vẫn lưu được tài liệu khác trong dự án đang tra.
            other.rename(self.project / "đã lưu.md")
        self.notes.write_text("xong", encoding="utf-8")

    def test_busy_source_hides_only_its_own_fact(self) -> None:
        for topic, source in (("ống", "file:DU-AN.md#2"), ("van", "Biên bản 01")):
            number = self.owner.propose("projects/A", topic, "dài 10 m", source)
            self.owner.review("projects/A", number, "approve")
        reader = Memory(self.owner.root, READER, restrict_xdata=True)
        self.assertEqual(len(reader.recall("projects/A")), 2)
        self.notes.unlink()
        self.notes.hardlink_to(self.bait)
        self.assertEqual(["van" in line for line in reader.recall("projects/A")], [True])
        if WINDOWS:
            self.notes.unlink()
            with self.notes.open("w"):
                self.assertEqual(["van" in line for line in reader.recall("projects/A")], [True])


class BusySearchTest(VaultTest):
    """Một mục đang bận chỉ làm thiếu chính nó, và kết quả nói rõ là còn thiếu."""

    def setUp(self) -> None:
        super().setUp()
        self.reader = Memory(self.owner.root, READER, restrict_xdata=True)
        (self.project / "Hồ sơ" / "trong.pdf").touch()
        (self.project / "ngoài.pdf").touch()

    def find(self) -> dict[str, Any]:
        # Không hỏi D21: có mã thì chỉ nhận tệp mang đúng mã đó.
        found: dict[str, Any] = json.loads(search(self.reader, "A", "pdf dài"))
        return found

    def busy(self, target: Path) -> Any:
        real = xdata.pin

        def pin(path: Path, *, directory: bool = False) -> Any:
            if path == target:
                raise ValueError("Không thể giữ phạm vi x-workspaces.")
            return real(path, directory=directory)

        return pin

    def test_note_being_written_does_not_hide_the_files(self) -> None:
        with patch("xmcp.project_search.pin", self.busy(self.notes)):
            found = self.find()
        self.assertEqual((found["notes"], len(found["files"]), found["more"]), ([], 2, True))
        if WINDOWS:
            with self.notes.open("a", encoding="utf-8"):
                found = self.find()
            self.assertEqual((found["notes"], len(found["files"]), found["more"]), ([], 2, True))
        found = self.find()
        self.assertEqual((len(found["notes"]), found["more"]), (2, False))

    def test_busy_folder_is_skipped_and_reported(self) -> None:
        with patch.object(xdata, "pin", self.busy(self.project / "Hồ sơ")):
            found = self.find()
        self.assertEqual((found["files"], len(found["notes"]), found["more"]), (["ngoài.pdf"], 2, True))

    def test_unreadable_folder_is_skipped_and_reported(self) -> None:
        real = Path.iterdir

        def listing(path: Path) -> Any:
            if path.name == "Hồ sơ":
                raise PermissionError
            return real(path)

        with patch.object(Path, "iterdir", listing):
            found = self.find()
        self.assertEqual((found["files"], found["more"]), (["ngoài.pdf"], True))

    def test_busy_project_folder_still_stops(self) -> None:
        with patch.object(xdata, "pin", self.busy(self.project)), self.assertRaises(ValueError):
            self.find()

    def test_vault_moved_while_a_folder_is_busy_still_stops(self) -> None:
        pin = self.busy(self.project / "Hồ sơ")

        def late(path: Path, *, directory: bool = False) -> Any:
            if path.name == "Hồ sơ":
                self.move_root()
            return pin(path, directory=directory)

        with patch.object(xdata, "pin", late), self.assertRaises(ValueError):
            self.find()


class NameTest(VaultTest):
    def test_shared_cases_never_resolve_to_a_granted_scope(self) -> None:
        for name in CASES["deny"]:
            with self.subTest(name=name):
                try:
                    scope = xdata.scope_of(xdata.parts(name))
                except ValueError:
                    continue
                self.assertEqual(scope, "projects/B")
        for name in (*CASES["allow"]["read"], *CASES["allow"]["write"]):
            self.assertEqual(xdata.scope_of(xdata.parts(name)), "projects/A")
        self.assertEqual(xdata.scope_of(["Office", "a.pdf"]), "office")

    def test_ambiguous_names_are_refused(self) -> None:
        for name in (
            "",
            ".ẩn",
            "~$a.xlsx",
            "con",
            "a/LPT1.pdf",
            "COM¹.txt",
            "a/b.url",
            "a\x00b",
            "a?b",
            "a/",
        ):
            with self.subTest(name=name), self.assertRaises(ValueError):
                xdata.parts(name)
        self.assertEqual(xdata.parts("Hồ sơ\\console.pdf"), ["Hồ sơ", "console.pdf"])

    def test_attachment_uses_the_same_names(self) -> None:
        for name in ("a.pdf:x", "../B/x.pdf", "Hồ sơ/./a.pdf", "Hồ sơ//a.pdf", "NUL.png", "a.lnk", ""):
            with self.subTest(name=name), self.assertRaises(ValueError):
                media.attachment(self.projects, "A", name)


class OfficeTest(VaultTest):
    def extract(self, file: object) -> tuple[int, str, str]:
        out, err = io.StringIO(), io.StringIO()
        with (
            redirect_stdout(out),
            redirect_stderr(err),
            patch.object(sys, "argv", ["extract.py", "--", str(file)]),
        ):
            code = office.main()
        for text in (out.getvalue(), err.getvalue()):
            self.assertNotIn(self.base.name, text)  # Không lộ nơi đặt kho.
            self.assertNotIn("LEAK-99", text)
        return code, out.getvalue(), err.getvalue()

    def refused(self, file: object) -> str:
        code, out, err = self.extract(file)
        self.assertEqual((code, out), (1, ""), file)
        return err

    def test_reads_a_granted_file_by_either_path(self) -> None:
        path = self.book("Projects/A/Hồ sơ/bảng.xlsx")
        for name in (path, "Projects/A/Hồ sơ/bảng.xlsx"):
            code, out, err = self.extract(name)
            self.assertEqual((code, err), (0, ""))
            found = json.loads(out)
            self.assertEqual(found["file"], "Projects/A/Hồ sơ/bảng.xlsx")
            self.assertEqual(found["items"][0]["value"], "D21")
        self.book("Exports/A/xuất.xlsx")
        self.assertEqual(self.extract("Exports/A/xuất.xlsx")[0], 0)

    @unittest.skipUnless(WINDOWS, "so tên không phân biệt hoa thường là của Windows")
    def test_reads_through_a_lowercase_area(self) -> None:
        self.book("Projects/A/bảng.xlsx")
        self.projects.rename(self.root / "tạm")
        (self.root / "tạm").rename(self.root / "projects")
        for name in ("projects/A/bảng.xlsx", "Projects/A/bảng.xlsx"):
            self.assertEqual(self.extract(name)[0], 0)
        self.refused("projects/B/kín.xlsx")

    def test_everything_else_gets_one_answer(self) -> None:
        for name in (
            "Projects/B/kín.xlsx",
            "Exports/B/x.xlsx",
            "Office/chung.xlsx",
            "Library/m.xlsx",
            "g.xlsx",
        ):
            self.book(name)
        (self.project / "liên kết.xlsx").hardlink_to(self.root / "Projects/B/kín.xlsx")
        names = [
            *CASES["deny"],
            self.bait,
            self.root,
            self.root / "Projects/B/kín.xlsx",
            self.project / "../B/kín.xlsx",
            self.project / "liên kết.xlsx",
            "Projects/A/không có.xlsx",
            "Projects/B/không có.xlsx",
            "Projects/Z/x.xlsx",
            "Exports/B/x.xlsx",
            "Office/chung.xlsx",
            "Library/m.xlsx",
            "g.xlsx",
        ]
        self.assertEqual(len({self.refused(name) for name in names}), 1)
        self.owner.grant("office", READER, "read")
        self.assertEqual(self.extract("Office/chung.xlsx")[0], 0)

    def test_redirected_folder_is_refused_everywhere(self) -> None:
        self.book("Projects/B/kín.xlsx")
        link = self.project / "nối"
        if WINDOWS:
            winapi: Any = importlib.import_module("_winapi")
            winapi.CreateJunction(str(self.projects / "B"), str(link))
        else:
            link.symlink_to(self.projects / "B", target_is_directory=True)
        self.assertTrue((link / "kín.xlsx").is_file())
        self.refused("Projects/A/nối/kín.xlsx")
        self.refused(link / "kín.xlsx")
        self.assertRaises(ValueError, media.attachment, self.projects, "A", "nối/kín.xlsx")
        with self.assertRaises(ValueError), xdata.pin(link / "kín.xlsx"):
            self.fail("Junction")
        self.assertFalse(knowledge.valid(link))
        reader = Memory(self.owner.root, READER, restrict_xdata=True)
        self.assertEqual(json.loads(search(reader, "A", "xlsx"))["files"], [])

    def test_revoked_or_moved_while_extracting(self) -> None:
        self.book("Projects/A/bảng.xlsx")
        for change in (self.revoke, self.move_root):
            self.restore()

            def late(
                path: Path, limit: int, change: Callable[[], None] = change
            ) -> tuple[list[object], bool]:
                change()
                return [{"text": "D21"}], False

            with self.subTest(change=change.__name__), patch.object(office, "extract", late):
                self.refused("Projects/A/bảng.xlsx")

    def test_without_a_vault_nothing_is_read(self) -> None:
        self.book("Projects/A/bảng.xlsx")
        self.config.unlink()
        self.refused("Projects/A/bảng.xlsx")

    def test_io_errors_do_not_name_the_vault(self) -> None:
        path = self.book("Projects/A/bảng.xlsx")
        with patch.object(office, "extract", side_effect=PermissionError(13, "denied", str(path))):
            self.refused(path)

    def test_library_errors_do_not_name_the_vault(self) -> None:
        plain = self.book("Projects/A/gốc.xlsx")
        path = self.project / "hỏng.xlsx"  # Ghi lại được mỗi vòng thì lượt trước đã đóng tệp.
        for part, old, new in (
            ("xl/styles.xml", 'patternType="gray125"', 'patternType="la"'),
            ("xl/styles.xml", 'numFmtId="0"', 'numFmtId="abc"'),
            ("xl/workbook.xml", 'visibility="visible"', 'visibility="bad"'),
        ):
            with zipfile.ZipFile(plain) as source, zipfile.ZipFile(path, "w") as made:
                for name in source.namelist():
                    data = source.read(name).decode()
                    if name == part:
                        self.assertIn(old, data)
                        data = data.replace(old, new)
                    made.writestr(name, data)
            with self.subTest(new=new):
                self.assertIn("nội dung", self.refused(path))

    def test_any_reader_failure_gets_fixed_words(self) -> None:
        for suffix in ("pdf", "docx", "pptx", "xlsx"):
            path = self.project / f"hỏng.{suffix}"
            path.write_bytes(b"%PDF-1.4 hong")
            self.refused(path)
        named = f"lỗi ở {path}"
        for problem in (
            ValueError(named),
            TypeError(named),
            KeyError(named),
            AttributeError(named),
            RuntimeError(named),
            RecursionError(named),
            zipfile.BadZipFile(named),
            zlib.error(named),
            SyntaxError(named),
            ImportError(named, name="openpyxl", path=str(path)),
        ):
            with (
                self.subTest(problem=type(problem).__name__),
                patch.object(office, "extract", side_effect=problem),
            ):
                self.refused(path)

    def test_readers_share_one_file(self) -> None:
        self.book("Projects/A/bảng.xlsx")
        ready = threading.Barrier(2, timeout=20)
        results = []

        def work() -> None:
            with office.permitted("Projects/A/bảng.xlsx") as (path, _, check):
                ready.wait()
                rows, _ = office.extract(path, 5)
                check()
                results.append(rows[0]["value"])

        threads = [threading.Thread(target=work) for _ in range(2)]
        for thread in threads:
            thread.start()
        for thread in threads:
            thread.join(30)
        self.assertEqual(results, ["D21", "D21"])

    def test_references_outside_the_vault_are_never_opened(self) -> None:
        global opened
        codes = {}
        for kind, path in self.linked().items():
            seen = opened = []
            try:
                codes[kind], out, err = self.extract(path)
            finally:
                opened = None
            self.assertTrue(any(name.endswith(path.name) for name in seen), kind)
            self.assertFalse([name for name in seen if self.bait.name in name], kind)
            self.assertNotIn(self.bait.name, out + err)
        # Trang chiếu nằm ngoài tệp thì từ chối, không trả bản thiếu trang như đã đủ.
        self.assertEqual(codes, {"xlsx": 0, "docx": 0, "pptx": 1, "pdf": 0})


class LauncherTest(VaultTest):
    def ask(self, question: str, source: str | None = None, project: str = "A") -> Any:
        with knowledge.project_session() as projects:
            return knowledge.assist(projects, project, question, source=source)

    def lookup(self) -> AsyncMock:
        return AsyncMock(return_value={"notes": [], "files": ["Hồ sơ/a.pdf"], "more": False})

    def test_projects_detect_config_change_at_return(self) -> None:
        with self.assertRaises(ValueError), xdata.project_root() as projects:
            self.assertEqual(projects, self.projects)
            self.move_root()  # Phiên đang mở không được cản chủ máy đổi nơi lưu.
        self.config.write_text(json.dumps({**self.data, "Identity": "wrong"}), encoding="utf-8")
        with self.assertRaises(ValueError), xdata.project_root():
            self.fail("Wrong vault")
        self.config.unlink()
        with self.assertRaises(ValueError), xdata.project_root():
            self.fail("Missing configuration")

    def test_late_answers_are_dropped(self) -> None:
        for change in (self.revoke, self.move_root):
            self.restore()

            def late(*args: object, change: Callable[[], None] = change, **kwargs: object) -> str:
                change()
                return "A"

            with (
                self.subTest(change=change.__name__),
                patch.object(knowledge.reader, "lookup", self.lookup()),
                patch.object(knowledge, "run", side_effect=late) as model,
            ):
                with self.assertRaises(ValueError):
                    self.ask("D21 âm", "notes")
                model.assert_called_once()

    def test_direct_question_checks_the_grant_again(self) -> None:
        def late(*args: object, **kwargs: object) -> str:
            self.revoke()
            return "A"

        with patch.object(knowledge, "run", return_value="A"):
            self.assertIn("10 m", knowledge.ask("A", "D21 âm"))
        with patch.object(knowledge, "run", side_effect=late), self.assertRaises(ValueError):
            knowledge.ask("A", "D21 âm")

    def test_files_and_drawings_need_a_live_grant(self) -> None:
        drawing, lookup = AsyncMock(return_value="Tổng: 3"), self.lookup()
        with (
            patch.object(knowledge.reader, "lookup", lookup),
            patch.object(knowledge.reader, "drawing", drawing),
        ):
            self.assertEqual(self.ask("pdf", "files").files, ("Hồ sơ/a.pdf",))
            self.assertEqual(self.ask("layer", "autocad"), "Tổng: 3")
            for mock, source in ((lookup, "files"), (drawing, "autocad")):
                self.restore()

                def late(*args: object, mock: AsyncMock = mock, **kwargs: object) -> object:
                    self.revoke()
                    return mock.return_value

                mock.side_effect = late
                with self.subTest(source=source), self.assertRaises(ValueError):
                    self.ask("pdf", source)
            drawing.reset_mock()
            with self.assertRaises(ValueError):
                self.ask("layer", "autocad")
            drawing.assert_not_called()

    def test_document_read_is_dropped_after_revocation(self) -> None:
        self.book("Projects/A/bảng.xlsx")
        self.assertIn("D21", self.ask("/doc bảng.xlsx | D21"))

        def late(path: Path, limit: int) -> tuple[list[object], bool]:
            self.revoke()
            return [{"text": "D21"}], False

        with patch.object(office, "extract", late), self.assertRaises(ValueError):
            self.ask("/doc bảng.xlsx | D21")

    def test_document_references_outside_the_vault_are_never_opened(self) -> None:
        global opened
        for kind, path in self.linked().items():
            seen = opened = []
            try:
                if kind == "pptx":  # Trang chiếu nằm ngoài tệp thì từ chối.
                    with self.assertRaises(ValueError) as caught:
                        self.ask(f"/doc {path.name}")
                    said = str(caught.exception)
                else:
                    said = str(self.ask(f"/doc {path.name}"))
            finally:
                opened = None
            self.assertTrue(any(name.endswith(path.name) for name in seen), kind)
            self.assertFalse([name for name in seen if self.bait.name in name], kind)
            self.assertNotIn("LEAK-99", said, kind)
            self.assertNotIn(self.base.name, said, kind)

    def test_document_name_outside_the_project_is_refused(self) -> None:
        self.book("Projects/B/kín.xlsx")
        (self.project / "cứng.xlsx").hardlink_to(self.root / "Projects/B/kín.xlsx")
        for name in (str(self.bait), "../B/kín.xlsx", "../../../moi-bi-mat.txt", "cứng.xlsx", ""):
            with self.subTest(name=name), self.assertRaises(ValueError) as caught:
                self.ask(f"/doc {name}")
            self.assertNotIn(self.base.name, str(caught.exception))

    def table(self, external: bool = False) -> Path:
        path = self.project / "A - Tra cứu ống.xlsx"
        book = openpyxl.Workbook()
        sheet = book.active
        sheet.title = "Vật tư"
        for row in (["Bảng"], [], ["Mã", "Vị trí", "Dài"], ["D22", "âm", "7 m"], ["D23", "nổi", "=[1]S!A1"]):
            sheet.append(row)
        book.save(path)
        book.close()
        if external:
            rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships"
            package = "http://schemas.openxmlformats.org/package/2006/relationships"
            with zipfile.ZipFile(path) as source:
                parts = {name: source.read(name).decode() for name in source.namelist()}
            parts["xl/_rels/workbook.xml.rels"] = parts["xl/_rels/workbook.xml.rels"].replace(
                "</Relationships>",
                f'<Relationship Id="x9" Type="{rel}/externalLink" '
                'Target="externalLinks/externalLink1.xml"/></Relationships>',
            )
            parts["xl/externalLinks/externalLink1.xml"] = "<externalLink/>"
            parts["xl/externalLinks/_rels/externalLink1.xml.rels"] = (
                f'<Relationships xmlns="{package}"><Relationship Id="x1" Type="{rel}/externalLinkPath" '
                f'Target="{self.bait.as_uri()}" TargetMode="External"/></Relationships>'
            )
            with zipfile.ZipFile(path, "w") as made:
                for name, data in parts.items():
                    made.writestr(name, data)
        return path

    def test_lookup_table_never_follows_references_outside_the_vault(self) -> None:
        global opened
        path = self.table(external=True)
        seen = opened = []
        try:
            with patch.object(knowledge.reader, "lookup", self.lookup()):
                said = str(self.ask("D22 âm dài", "notes"))
        finally:
            opened = None
        self.assertIn("7 m", said)
        self.assertTrue(any(name.endswith(path.name) for name in seen))
        self.assertFalse([name for name in seen if self.bait.name in name])
        self.assertNotIn("LEAK-99", said)

    def test_lookup_table_linked_to_another_project_is_not_read(self) -> None:
        other = self.projects / "B" / "kín.xlsx"
        self.table().replace(other)
        (self.project / "A - Tra cứu ống.xlsx").hardlink_to(other)
        with (
            patch.object(knowledge.reader, "lookup", self.lookup()),
            self.assertRaises(ValueError) as caught,
        ):
            self.ask("D22 âm dài", "notes")
        self.assertNotIn(self.base.name, str(caught.exception))

    def test_unknown_and_forbidden_projects_look_the_same(self) -> None:
        said = set()
        for project in ("B", "Z"):
            for question in ("D21", "/doc a.pdf", "/tep dwg", "/cad layer"):
                with self.assertRaises(ValueError) as caught:
                    self.ask(question, project=project)
                said.add(str(caught.exception))
        self.assertEqual(len(said), 1, said)

    def test_command_line_hides_paths_in_io_errors(self) -> None:
        typed = io.TextIOWrapper(io.BytesIO(b"D21"), encoding="utf-8")
        err = io.StringIO()
        with (
            patch.object(sys, "argv", ["knowledge", "A"]),
            patch.object(sys, "stdin", typed),
            patch.object(knowledge, "assist", side_effect=PermissionError(13, "denied", str(self.notes))),
            redirect_stderr(err),
            self.assertRaises(SystemExit),
        ):
            knowledge.main()
        self.assertIn("Không đọc được", err.getvalue())
        self.assertNotIn(self.base.name, err.getvalue())


class RecordsTest(VaultTest):
    """`python -m launcher.records` trên kho giả: trang desktop chỉ đọc stdout."""

    def run_records(self, *argv: str, question: str = "D21 âm") -> tuple[int, str]:
        stdin = io.TextIOWrapper(io.BytesIO(question.encode()), encoding="utf-8")
        out, err = io.StringIO(), io.StringIO()
        code = 0
        with patch.object(sys, "stdin", stdin), redirect_stdout(out), redirect_stderr(err):
            try:
                records.main(["--json", *argv])
            except SystemExit as exc:
                code = int(exc.code or 0)
        for text in (out.getvalue(), err.getvalue()):
            self.assertNotIn(self.base.name, text)
        return code, out.getvalue()

    def found(self) -> AsyncMock:
        return AsyncMock(return_value={"notes": [], "files": [], "more": False})

    def denied(self, *argv: str, question: str = "D21 âm") -> None:
        code, out = self.run_records(*argv, question=question)
        self.assertEqual(code, 1, out)
        self.assertEqual(list(json.loads(out)), ["error"], out)
        for secret in ("10 m", "13 m", "LEAK-99"):
            self.assertNotIn(secret, out)

    def test_ask_reads_only_a_granted_project(self) -> None:
        with patch.object(knowledge.reader, "lookup", self.found()):
            code, out = self.run_records("ask", "A", "--source", "notes", "--search")
            self.assertEqual(code, 0, out)
            self.assertIn("10 m", out)
            for project in ("B", "Z", "../A", ""):
                with self.subTest(project=project):
                    self.denied("ask", project, "--source", "notes", "--search")
            for question in ("", "x" * 601):
                self.denied("ask", "A", "--source", "notes", "--search", question=question)

    def test_ask_drops_the_answer_when_access_ends_midway(self) -> None:
        for change in (self.revoke, self.move_root):
            self.restore()

            def late(*args: object, change: Callable[[], None] = change, **kwargs: object) -> str:
                change()
                return "A"

            with (
                self.subTest(change=change.__name__),
                patch.object(knowledge.reader, "lookup", self.found()),
                patch.object(knowledge, "run", side_effect=late) as model,
            ):
                self.denied("ask", "A", "--source", "notes")
                model.assert_called_once()

    def test_read_returns_a_granted_document_only(self) -> None:
        self.book("Projects/A/bảng.xlsx")
        self.book("Projects/B/kín.xlsx")
        code, out = self.run_records("read", "A", "--file", "bảng.xlsx", question="D21")
        self.assertEqual(code, 0, out)
        self.assertIn("D21", out)
        for project, name in (
            ("B", "kín.xlsx"),
            ("A", "../B/kín.xlsx"),
            ("A", str(self.bait)),
            ("A", "không có.xlsx"),
        ):
            with self.subTest(project=project, name=name):
                self.denied("read", project, "--file", name, question="")

    def test_read_drops_the_answer_when_access_ends_midway(self) -> None:
        self.book("Projects/A/bảng.xlsx")
        for change in (self.revoke, self.move_root):
            self.restore()

            def late(
                path: Path, limit: int, change: Callable[[], None] = change
            ) -> tuple[list[object], bool]:
                change()
                return [{"text": "10 m"}], False

            with self.subTest(change=change.__name__), patch.object(office, "extract", late):
                self.denied("read", "A", "--file", "bảng.xlsx", question="")

    def test_without_a_vault_nothing_is_answered(self) -> None:
        self.config.unlink()
        self.denied("ask", "A", "--source", "notes", "--search")
        self.denied("read", "A", "--file", "DU-AN.md")


class DxfTest(VaultTest):
    """`XMCP_DXF_DIR` không được thành đường đọc kho."""

    DRAWING = "0\nSECTION\n2\nENTITIES\n0\nTEXT\n8\n0\n1\nLEAK-99\n0\nENDSEC\n0\nEOF\n"

    def setUp(self) -> None:
        super().setUp()
        self.drawings = self.base / "bản vẽ"
        self.drawings.mkdir()
        self.inside = self.project / "kín.dxf"
        self.inside.write_text(self.DRAWING, encoding="utf-8")

    def forbidden(self, call: Callable[[], object]) -> None:
        with self.assertRaises(BridgeError) as caught:
            call()
        self.assertEqual(caught.exception.kind, "forbidden")
        for secret in (self.base.name, "Projects", "LEAK-99"):
            self.assertNotIn(secret, str(caught.exception))

    def refused_folder(self, folder: Path) -> None:
        bridge = DxfBridge(folder)
        for call in (bridge.health, lambda: bridge.query("text"), lambda: bridge.query("stats")):
            self.forbidden(call)

    def test_folder_overlapping_the_vault_is_refused(self) -> None:
        for folder in (self.root, self.project, self.base):
            with self.subTest(folder=folder.name):
                self.refused_folder(folder)
        self.config.write_text("{", encoding="utf-8")  # Không biết kho ở đâu thì không đoán.
        self.refused_folder(self.drawings)
        self.config.unlink()
        self.assertEqual(DxfBridge(self.drawings).health()["files"], 0)

    def test_folder_link_into_the_vault_is_refused(self) -> None:
        link = self.base / "lối tắt"
        if sys.platform == "win32":  # mypy trên Linux bỏ qua nhánh này
            import _winapi

            _winapi.CreateJunction(str(self.project), str(link))
            self.addCleanup(os.rmdir, link)  # Gỡ trước, để dọn thư mục tạm không xuyên vào kho.
        else:
            link.symlink_to(self.project, target_is_directory=True)
        self.refused_folder(link)

    def test_hardlink_to_a_vault_drawing_is_refused(self) -> None:
        (self.drawings / "cứng.dxf").hardlink_to(self.inside)
        bridge = DxfBridge(self.drawings)
        self.forbidden(lambda: bridge.query("text", document_id="cứng.dxf"))
        self.forbidden(lambda: bridge.query("text"))  # Không document_id cũng đi qua phép kiểm.

    def test_symlink_to_a_vault_drawing_is_refused(self) -> None:
        try:
            (self.drawings / "mềm.dxf").symlink_to(self.inside)
        except OSError:
            self.skipTest("không tạo được symlink trên máy này")
        self.forbidden(lambda: DxfBridge(self.drawings).query("text"))

    def test_plain_drawing_outside_the_vault_is_read(self) -> None:
        (self.drawings / "thường.dxf").write_text(self.DRAWING, encoding="utf-8")
        self.assertEqual(DxfBridge(self.drawings).query("text")["count"], 1)


class EnrolmentTest(VaultTest):
    def setUp(self) -> None:
        super().setUp()
        self.store = Store.open(self.base / "khác" / "hub.db")
        self.addCleanup(self.store.close)

    def register(self, restrict: bool) -> None:
        self.store.restrict_xdata = restrict
        mem = self.store.memory()
        mem.register("global")
        mem.register("office", self.root / "Office")
        for name in ("A", "B"):
            mem.register(f"projects/{name}", self.projects / name)

    def denied(self, scope: str) -> None:
        with self.assertRaises(ValueError):
            self.store.memory(READER).check_read(scope)

    def test_scopes_registered_before_x_data_are_not_granted(self) -> None:
        self.register(False)
        with self.assertRaises(ValueError):
            connect_qwen.allow(self.store, ["A"])
        self.store.restrict_xdata = False
        self.denied("projects/A")

    def test_owner_is_told_when_a_scope_predates_the_vault(self) -> None:
        old = self.base / "cũ" / "A"
        old.mkdir(parents=True)
        mem = self.store.memory()
        mem.register("office", self.root / "Office")
        mem.register("projects/A", old)
        for scope in ("office", "projects/A"):
            mem.grant(scope, READER, "propose")
        self.store.restrict_xdata = True
        owner, agent = self.store.memory(), self.store.memory(READER)
        calls: list[Callable[[], object]] = [
            lambda: owner.history("projects/A"),
            lambda: owner.history("office"),
            lambda: owner.recall("office"),
            lambda: owner.register("projects/A", self.project),
            lambda: owner.register("office", self.root / "Office"),
        ]
        for number, call in enumerate(calls):
            with (
                self.subTest(number),
                self.assertRaisesRegex(ValueError, "trước khi có kho x-workspaces") as caught,
            ):
                call()
            self.assertNotIn(self.base.name, str(caught.exception))
        answers = set()
        for scope in ("office", "projects/A", "projects/Z"):  # AI vẫn chỉ nhận một câu chung.
            with self.assertRaises(ValueError) as refused:
                agent.check_read(scope)
            answers.add(str(refused.exception))
        self.assertEqual(answers, {"Phạm vi chưa đăng ký hoặc bạn không có quyền."})
        with self.assertRaisesRegex(ValueError, "Chưa đăng ký"):
            owner.history("projects/Z")

    def test_owner_is_told_when_the_vault_changed(self) -> None:
        self.owner.history("projects/A")
        self.move_root()
        with self.assertRaisesRegex(ValueError, "đổi kho"):
            self.owner.history("projects/A")

    def test_owner_is_told_when_the_vault_is_only_away(self) -> None:
        """Kho tạm vắng thì mở lại được khi kho về, nên không được khuyên chuyển phạm vi."""
        away = self.root.with_name("tạm vắng")
        agent = Memory(self.owner.root, READER, restrict_xdata=True)

        def refused() -> None:
            for scope in ("office", "projects/A"):
                with self.assertRaisesRegex(ValueError, "tạm thời") as caught:
                    self.owner.history(scope)
                self.assertNotIn("chuyển phạm vi", str(caught.exception))
                self.assertNotIn(self.base.name, str(caught.exception))
                with self.assertRaisesRegex(ValueError, "chưa đăng ký hoặc bạn không có quyền"):
                    agent.check_read(scope)

        self.root.rename(away)
        refused()
        self.root.mkdir()  # thư mục khác đứng vào chỗ của kho
        refused()
        self.root.rmdir()
        away.rename(self.root)
        self.config.rename(self.config.with_suffix(".cũ"))
        refused()
        self.config.with_suffix(".cũ").rename(self.config)
        self.assertEqual(self.owner.history("projects/A"), [])
        agent.check_read("projects/A")

    def test_owner_is_not_told_to_register_again_when_the_folder_is_busy(self) -> None:
        with (
            patch.object(memory, "pin", side_effect=ValueError("bận")),
            self.assertRaisesRegex(ValueError, "tạm thời"),
        ):
            self.owner.history("projects/A")

    @unittest.skipUnless(sys.platform == "win32", "chỉ Windows coi hai cách viết hoa thường là một thư mục")
    def test_register_again_with_another_case_is_the_same_folder(self) -> None:
        other = self.root / "projects" / "a"
        self.owner.register("projects/A", other)
        plain = Memory(self.base / "khác" / "memory")
        plain.register("projects/A", self.project)
        plain.register("projects/A", other)
        with self.assertRaisesRegex(ValueError, "nơi khác"):
            elsewhere = self.base / "nơi khác" / "A"
            elsewhere.mkdir(parents=True)
            plain.register("projects/A", elsewhere)

    def test_one_bad_scope_grants_nothing(self) -> None:
        self.register(True)
        with self.assertRaises(ValueError):
            connect_qwen.allow(self.store, ["A", "Z"])
        self.denied("projects/A")
        for _ in range(2):
            connect_qwen.allow(self.store, ["A"])
        self.store.memory(READER).check_read("projects/A")
        self.denied("projects/B")


class RepositoryTest(VaultTest):
    def test_repository_tools_do_not_list_the_vault(self) -> None:
        outside = self.base / "repo"
        outside.mkdir()
        self.assertFalse(snapshot(outside).progress.exists)
        for path in (self.project, self.root, self.base):
            with self.subTest(path=path.name), self.assertRaises(RepoError) as caught:
                snapshot(path)
            self.assertNotIn(self.base.name, str(caught.exception))
        for text in ("{", "{}", '{"Path": "x-workspaces"}'):  # Không biết kho ở đâu thì không đoán.
            self.config.write_text(text, encoding="utf-8")
            self.assertRaises(RepoError, snapshot, outside)
        self.config.unlink()
        self.assertFalse(snapshot(outside).progress.exists)
        with patch.object(xdata, "location_file", side_effect=ValueError):
            self.assertFalse(snapshot(outside).progress.exists)

    def test_overlap_is_found_when_the_spelling_differs(self) -> None:
        # Cùng thư mục viết bằng hai cách, như //localhost/C$, thì so chữ không nhận ra.
        inside = self.root / "Projects"
        outside = self.base / "repo"
        outside.mkdir()
        with patch.object(Path, "is_relative_to", return_value=False):
            for path in (self.root, inside, inside / "chưa" / "có", self.base):
                with self.subTest(path=path.name):
                    self.assertTrue(xdata.overlaps(path))
            self.assertFalse(xdata.overlaps(outside))
            with patch.object(Path, "lstat", side_effect=PermissionError):
                self.assertTrue(xdata.overlaps(outside))  # Không xem được thì không đoán.

    @unittest.skipUnless(os.name == "nt", "đường UNC là của Windows")
    def test_admin_share_spelling_of_the_vault_is_refused(self) -> None:
        drive, rest = os.path.splitdrive(str(self.project))
        share = Path(f"//localhost/{drive[0]}${rest}")
        if not share.is_dir():
            self.skipTest("máy này không mở được ổ chia sẻ quản trị")
        self.assertTrue(xdata.overlaps(share))

    def git(self, *args: str) -> None:
        subprocess.run(["git", "-C", str(self.repo), *args], check=True, capture_output=True, timeout=30)

    def test_repository_whose_work_tree_is_the_vault(self) -> None:
        self.repo = self.base / "repo"
        (self.repo / "con").mkdir(parents=True)
        self.git("init", "-q")
        self.assertTrue(snapshot(self.repo).git.is_repo)
        for target in (self.project, self.base):
            self.git("config", "core.worktree", target.as_posix())
            for folder in (self.repo, self.repo / "con"):
                with self.subTest(target=target.name, folder=folder.name), self.assertRaises(RepoError):
                    snapshot(folder)
        self.git("config", "core.worktree", self.repo.as_posix())
        self.assertTrue(snapshot(self.repo).git.is_repo)
        unsure = repo_reader.GitState(True, dirty=("kín.dwg",))
        with (
            patch.object(repo_reader, "_git", return_value=None),
            patch.object(repo_reader, "read_git", return_value=unsure),
            self.assertRaises(RepoError),
        ):
            snapshot(self.repo)

    def test_clone_that_holds_the_vault_is_closed_to_repository_tools(self) -> None:
        """ADR-0013: đặt kho trong một clone thì công cụ đọc repo và chụp nhánh của clone đó đóng lại."""
        self.repo = self.root.parent
        self.git("init", "-q")
        (self.repo / ".gitignore").write_text("/x-workspaces/\n", encoding="utf-8")
        (self.repo / "src").mkdir()
        self.assertTrue(xdata.overlaps(self.repo))
        for folder in (self.repo, self.repo / "src"):
            with self.subTest(folder=folder.name), self.assertRaises(RepoError):
                snapshot(folder)
        with self.assertRaises(snapshots.SnapshotError):
            snapshots.create(self.repo, 1)
        # Clone khác nằm cạnh vẫn đọc được.
        self.repo = self.base / "clone-khác"
        self.repo.mkdir()
        self.git("init", "-q")
        self.assertTrue(snapshot(self.repo).git.is_repo)

    def test_link_inside_a_repository_does_not_carry_vault_files_out(self) -> None:
        self.repo = self.base / "repo"
        self.repo.mkdir()
        self.git("init", "-q")
        self.git(
            "-c", "user.name=t", "-c", "user.email=t@localhost", "commit", "-q", "--allow-empty", "-m", "goc"
        )
        (self.project / "bi-mat.dwg").write_text("kín", encoding="utf-8")
        link = self.repo / "link"
        if sys.platform == "win32":  # mypy trên Linux bỏ qua nhánh này
            import _winapi

            _winapi.CreateJunction(str(self.project), str(link))
            self.addCleanup(os.rmdir, link)  # Gỡ junction trước, để dọn thư mục tạm không đi xuyên vào kho.
        else:
            link.symlink_to(self.project, target_is_directory=True)
        for take in (lambda: snapshot(self.repo), lambda: snapshots.create(self.repo, 1)):
            with self.assertRaises((RepoError, snapshots.SnapshotError)) as caught:
                take()
            self.assertNotIn("bi-mat", str(caught.exception))
        self.assertFalse(snapshots.exists(self.repo, snapshots.ref_for(1)))

    def test_link_is_found_when_the_repository_is_registered_at_a_subfolder(self) -> None:
        """`git status` ghi đường dẫn từ gốc cây làm việc, không phải từ thư mục đã đăng ký."""
        self.repo = self.base / "repo"
        folder = self.repo / "phần" / "sâu"
        folder.mkdir(parents=True)
        self.git("init", "-q")
        (folder / "a.txt").write_text("gốc", encoding="utf-8")
        self.git("add", ".")
        self.git("-c", "user.name=t", "-c", "user.email=t@localhost", "commit", "-q", "-m", "goc")
        (folder / "a.txt").write_text("đã sửa", encoding="utf-8")
        self.assertEqual(snapshot(folder).git.dirty, ("phần/sâu/a.txt",))
        self.assertTrue(snapshots.create(folder, 1)[1])
        (self.project / "bi-mat.dwg").write_text("kín", encoding="utf-8")
        link = folder / "link"
        if sys.platform == "win32":  # mypy trên Linux bỏ qua nhánh này
            import _winapi

            _winapi.CreateJunction(str(self.project), str(link))
            self.addCleanup(os.rmdir, link)  # Gỡ junction trước, để dọn thư mục tạm không đi xuyên vào kho.
        else:
            link.symlink_to(self.project, target_is_directory=True)
        with self.subTest("đọc"), self.assertRaises(RepoError):
            snapshot(folder)
        with self.subTest("chụp"), self.assertRaises(snapshots.SnapshotError):
            snapshots.create(folder, 2)
        self.assertFalse(snapshots.exists(folder, snapshots.ref_for(2)))

    def test_renamed_file_cannot_smuggle_vault_content_through_its_old_name(self) -> None:
        self.repo = self.base / "repo"
        folder = self.repo / "hs"
        folder.mkdir(parents=True)
        self.git("init", "-q")
        (folder / "bi-mat.dwg").write_text("cũ", encoding="utf-8")
        self.git("add", ".")
        (self.repo / ".gitignore").write_text("hs/\n", encoding="utf-8")
        self.git("add", ".gitignore")
        self.git("-c", "user.name=t", "-c", "user.email=t@localhost", "commit", "-q", "-m", "goc")
        self.git("mv", "hs/bi-mat.dwg", "moi.dwg")
        folder.rmdir()
        (self.project / "bi-mat.dwg").write_text("kín", encoding="utf-8")
        if sys.platform == "win32":  # mypy trên Linux bỏ qua nhánh này
            import _winapi

            _winapi.CreateJunction(str(self.project), str(folder))
            self.addCleanup(os.rmdir, folder)
        else:
            folder.symlink_to(self.project, target_is_directory=True)
        with self.assertRaises(snapshots.SnapshotError):
            snapshots.create(self.repo, 1)
        self.assertFalse(snapshots.exists(self.repo, snapshots.ref_for(1)))

    def test_hardlink_in_a_repository_is_not_captured(self) -> None:
        self.repo = self.base / "repo"
        self.repo.mkdir()
        self.git("init", "-q")
        (self.repo / "cứng.md").hardlink_to(self.notes)
        with self.assertRaises(snapshots.SnapshotError) as caught:
            snapshots.create(self.repo, 1)
        self.assertNotIn("cứng", str(caught.exception))
        self.assertFalse(snapshots.exists(self.repo, snapshots.ref_for(1)))
        (self.repo / "cứng.md").unlink()
        (self.repo / "thường.md").write_text("việc", encoding="utf-8")
        self.assertTrue(snapshots.create(self.repo, 1)[1])

    def test_hardlink_hidden_by_an_index_flag_is_not_captured(self) -> None:
        """`git status` thường bỏ qua tệp mang hai cờ này, nhưng `git add -A` trên chỉ mục tạm vẫn đọc nó."""
        self.repo = self.base / "repo"
        self.repo.mkdir()
        self.git("init", "-q")
        file = self.repo / "sổ.md"
        file.write_text("gốc", encoding="utf-8")
        self.git("add", ".")
        self.git("-c", "user.name=t", "-c", "user.email=t@localhost", "commit", "-q", "-m", "goc")
        file.unlink()
        file.hardlink_to(self.notes)
        for number, flag in enumerate(("assume-unchanged", "skip-worktree"), 1):
            with self.subTest(flag):
                self.git("update-index", f"--{flag}", "sổ.md")
                self.assertEqual(snapshot(self.repo).git.dirty, ())
                with self.assertRaisesRegex(snapshots.SnapshotError, "hard link"):
                    snapshots.create(self.repo, number)
                self.assertFalse(snapshots.exists(self.repo, snapshots.ref_for(number)))
                self.git("update-index", f"--no-{flag}", "sổ.md")

    def test_snapshot_stops_when_the_work_tree_is_unknown(self) -> None:
        self.repo = self.base / "repo"
        self.repo.mkdir()
        self.git("init", "-q")
        with patch.object(repo_reader, "_git", return_value=None), self.assertRaises(snapshots.SnapshotError):
            snapshots.create(self.repo, 1)

    def test_work_tree_inside_wsl_is_compared_as_a_windows_path(self) -> None:
        root = Path(r"\\wsl.localhost\Ubuntu\home\u\x")
        for top, seen in (
            ("/mnt/c/Kho\n", "C:\\Kho"),
            ("/home/u/x\n", str(root)),
        ):
            with (
                patch.object(repo_reader, "_git", return_value=top),
                patch.object(repo_reader, "overlaps", side_effect=lambda path, seen=seen: str(path) == seen),
                self.subTest(top=top),
                self.assertRaises(RepoError),
            ):
                repo_reader.refuse_vault(root)
        with patch.object(repo_reader, "_git", return_value="C:/lạ\n"), self.assertRaises(RepoError):
            repo_reader.refuse_vault(root)  # Không đổi được đường dẫn thì không đoán.

    def test_progress_file_linked_to_the_vault_is_not_read(self) -> None:
        repo = self.base / "repo"
        repo.mkdir()
        progress = repo / "PROGRESS.md"
        progress.write_text("## Đang làm\nviệc", encoding="utf-8")
        self.assertTrue(snapshot(repo).progress.exists)
        progress.unlink()
        self.notes.write_text("## Đang làm\nLEAK-99", encoding="utf-8")
        progress.hardlink_to(self.notes)
        self.assertEqual(snapshot(repo).progress, repo_reader.ProgressInfo(exists=False))
