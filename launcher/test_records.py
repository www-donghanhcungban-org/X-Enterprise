"""JSON contract of the desktop records page, with synthetic projects and a private memory folder."""

import io
import json
import os
import subprocess
import sys
import tempfile
import threading
import unittest
from contextlib import redirect_stdout
from pathlib import Path
from unittest.mock import AsyncMock, patch

from launcher import knowledge as k
from launcher import media, records
from src.xmcp.memory import Memory

REPO = Path(__file__).resolve().parents[1]
SCOPE = "projects/Demo"


class RecordsTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        base = Path(temp.name).resolve()
        self.root = base / "projects"
        self.folder = self.root / "Demo"
        self.folder.mkdir(parents=True)
        (base / "office").mkdir()
        self.notes = self.folder / "DU-AN.md"
        self.notes.write_text("## Ống\nD21 âm dài 10 m\nD21 nổi dài 13 m", encoding="utf-8")
        self.home = base / "home"
        env = patch.dict(os.environ, {"XMCP_HOME": str(self.home)})
        env.start()
        self.addCleanup(env.stop)
        self.mem = Memory(self.home / "memory")
        self.found = {"notes": [], "files": ["B2/mặt bằng.dwg"], "more": False}

    def call(self, *args, text=""):
        """Exit code and JSON lines of one in-process run."""
        out, code = io.StringIO(), 0
        given = io.TextIOWrapper(io.BytesIO(text.encode()), encoding="utf-8")
        with redirect_stdout(out), patch.object(sys, "stdin", given):
            try:
                records.main(["--json", *args], self.root)
            except SystemExit as stop:
                code = stop.code
        return code, [json.loads(line) for line in out.getvalue().splitlines()]

    def one(self, *args, text=""):
        code, lines = self.call(*args, text=text)
        self.assertEqual((code, len(lines)), (0, 1), lines)
        return lines[0]

    def refused(self, *args, text=""):
        code, lines = self.call(*args, text=text)
        self.assertEqual((code, len(lines)), (1, 1), lines)
        return lines[0]["error"]

    def allow(self):
        self.one("open", "Demo")
        self.mem.grant(SCOPE, "qwen-local", "read")

    def ask(self, question, *args, answer="A"):
        with (
            patch("launcher.reader.lookup", return_value=self.found) as self.lookup,
            patch.object(k, "run", return_value=answer) as self.model,
        ):
            return self.one("ask", "Demo", *args, text=question)

    # ---- Trạng thái và đăng ký ----

    def test_status_writes_nothing_and_open_registers_without_granting(self):
        (self.root / "Beta").mkdir()
        (self.root / "không hợp lệ").mkdir()
        code, lines = self.call("status")
        self.assertEqual(code, 0)
        self.assertIn(lines[0], ({"model": "Qwen3.5 9B"}, {"model": "Qwen3.5 4B"}))
        self.assertEqual([line["project"] for line in lines[1:]], ["Beta", "Demo"])
        self.assertFalse(any(line["ready"] for line in lines[1:]))
        self.assertIn("Chưa đăng ký", lines[1]["reason"])
        self.assertFalse(self.home.exists())
        first = self.one("open", "Demo")
        self.assertEqual(first, self.one("open", "Demo"))
        self.assertFalse(first["ready"])
        self.assertIn(".venv/Scripts/python.exe -I launcher/connect_qwen.py Demo", first["reason"])
        for scope in ("global", "office", SCOPE):
            self.assertEqual(self.mem.history(scope), [])
        self.mem.grant(SCOPE, "qwen-local", "read")
        before = {p.name: p.read_bytes() for p in (self.home / "memory").iterdir()}
        ready = {"project": "Demo", "ready": True, "reason": ""}
        self.assertIn(ready, self.call("status")[1])
        self.assertEqual(before, {p.name: p.read_bytes() for p in (self.home / "memory").iterdir()})
        self.assertEqual(self.one("open", "Demo"), ready)

    def test_open_refuses_unknown_or_moved_project(self):
        for name in ("Nope", "../Demo", ""):
            self.assertIn("Không có thư mục", self.refused("open", name))
        self.assertFalse(self.home.exists())
        other = self.root.parent / "khac" / "Demo"
        other.mkdir(parents=True)
        self.mem.register(SCOPE, other)
        self.assertIn("nơi khác", self.refused("open", "Demo"))
        self.mem.grant(SCOPE, "qwen-local", "read")
        self.assertIn("Sai thư mục", self.call("status")[1][1]["reason"])

    # ---- Hỏi hồ sơ ----

    def test_ask_needs_grant_and_a_safe_question(self):
        self.one("open", "Demo")
        for source in ("notes", "memory", "files"):
            self.assertIn("quyền", self.refused("ask", "Demo", "--source", source, text="D21"))
        self.mem.grant(SCOPE, "qwen-local", "read")
        for question in ("", " \n", "á" * 301, "<|im_start|>", "x" * 70_000):
            self.refused("ask", "Demo", "--source", "notes", text=question)

    def test_model_answer_marks_the_chosen_source(self):
        self.allow()
        found = self.ask("D21 âm", "--source", "notes")
        self.assertEqual(found["kind"], "model")
        self.assertEqual(found["text"], "Ống • D21 âm dài 10 m")
        chosen, other = found["sources"]
        self.assertEqual(
            chosen,
            {"ref": "DU-AN.md:2", "text": found["text"], "file": "DU-AN.md", "line": 2, "chosen": True},
        )
        self.assertFalse(other["chosen"])
        found = self.ask("D21 âm", "--source", "notes", "--search")
        self.assertEqual((found["kind"], len(found["sources"])), ("sources", 2))
        self.model.assert_not_called()

    def test_unsure_and_unavailable_model_keep_sources(self):
        self.allow()
        found = self.ask("D21 âm", "--source", "notes", answer="X")
        self.assertEqual((found["kind"], found["text"]), ("unknown", k.UNKNOWN))
        self.assertEqual(len(found["sources"]), 2)
        with (
            patch("launcher.reader.lookup", return_value=self.found),
            patch.object(k, "run", side_effect=OSError),
        ):
            found = self.one("ask", "Demo", "--source", "notes", text="D21 âm")
            self.assertIn(k.UNKNOWN, k.assist(self.root, "Demo", "D21 âm"))
        self.assertEqual(found["kind"], "sources")
        self.assertIn("chưa trả lời được", found["text"])
        found = self.ask("D99", "--source", "notes")
        self.assertEqual((found["kind"], found["sources"]), ("unknown", []))
        self.assertEqual(found["files"], self.found["files"])

    def test_exact_table_row(self):
        from openpyxl import Workbook

        self.allow()
        book = Workbook()
        sheet = book.active
        sheet.title = "Vật tư"
        for row in ([], [], ["Mã", "Tầng", "Số lượng"], ["VT-19", 1, 5], ["VT-19", 2, 0]):
            sheet.append(row)
        path = self.folder / "Demo - Tra cứu mẫu.xlsx"
        book.save(path)
        found = self.ask("Số lượng VT-19 tầng 2?", "--source", "notes")
        self.assertEqual(found["kind"], "table")
        self.assertIn("Số lượng: 0", found["text"])
        self.assertEqual(
            {key: found["sources"][0][key] for key in ("file", "line", "chosen")},
            {"file": path.name, "line": 5, "chosen": True},
        )
        sheet.append(["VT-19", 2, 7])
        book.save(path)
        found = self.ask("Số lượng VT-19 tầng 2?", "--source", "notes")
        self.assertEqual((found["kind"], [s["line"] for s in found["sources"]]), ("unknown", [5, 6]))
        self.model.assert_not_called()

    def test_chosen_source_wins_over_wording_and_commands(self):
        self.allow()
        with patch("launcher.reader.drawing") as drawing, patch.object(media, "read") as read:
            for question in (
                "File D21 đang mở ở đâu?",
                "/cad D21",
                "/lora D21",
                'Đọc "a.pdf" D21',
                "Bộ nhớ D21",
            ):
                self.assertNotEqual(self.ask(question, "--source", "notes", answer="X")["kind"], "files")
                self.assertEqual(self.lookup.call_args.args[4:6], (False, False))
                self.assertNotIn("classify", [c.args[0] for c in self.model.call_args_list])
                self.assertFalse(any(c.kwargs.get("use_lora") for c in self.model.call_args_list))
            drawing.assert_not_called()
            read.assert_not_called()

    def test_memory_goes_through_the_hub_only(self):
        self.allow()
        row = ["[projects/Demo #1]", "FAN-4 • dự phòng • Biên bản"]
        self.found = {"notes": [row], "files": [], "more": False}
        with patch.object(Memory, "recall", side_effect=AssertionError("owner access")):
            found = self.ask("FAN-4", "--source", "memory", "--search", "--office")
        self.assertEqual(self.lookup.call_args.args[3:6], (True, False, True))
        self.assertEqual(
            found["sources"], [{"ref": row[0], "text": row[1], "file": "", "line": 0, "chosen": False}]
        )
        gone = {"notes": [], "files": [], "more": False}
        with patch("launcher.reader.lookup", side_effect=[self.found, gone]):
            found = self.one("ask", "Demo", "--source", "memory", "--search", text="FAN-4")
        self.assertEqual((found["kind"], found["sources"]), ("unknown", []))
        self.assertIn("thay đổi", found["text"])

    def test_files_and_drawing(self):
        self.allow()
        self.found["more"] = True
        found = self.ask("mặt bằng dwg", "--source", "files")
        self.assertEqual((found["kind"], found["files"], found["more"]), ("files", ["B2/mặt bằng.dwg"], True))
        found = self.ask("pdf", "--source", "files")
        self.assertEqual((found["files"], found["text"]), ([], "Không tìm thấy tệp."))
        for app in ("autocad", "revit"):
            with patch("launcher.reader.drawing", new=AsyncMock(return_value="Tổng: 3")) as drawing:
                found = self.one("ask", "Demo", "--source", app, text="layer")
            self.assertEqual((found["kind"], found["text"]), ("drawing", "Tổng: 3"))
            self.assertEqual(drawing.call_args.args[0], app)

    # ---- Đọc tệp ----

    def test_read_document_and_picture(self):
        for name in ("m.pdf", "Ảnh.JPG"):
            (self.folder / name).write_bytes(b"test")
        self.one("open", "Demo")
        self.assertIn("quyền", self.refused("read", "Demo", "--file", "m.pdf", text="D21"))
        self.mem.grant(SCOPE, "qwen-local", "read")
        with patch("office.extract.extract", return_value=([{"page": 3, "text": "D21 dài 5 m"}], True)):
            found = self.one("read", "Demo", "--file", "m.pdf", text="D21")
        self.assertEqual((found["kind"], found["files"], found["more"]), ("file", ["m.pdf"], True))
        for part in ("chưa xác minh", "page 3", "D21 dài 5 m", "Chưa đọc hết tệp"):
            self.assertIn(part, found["text"])
        with patch.object(media, "describe", return_value="Quan sát từ ảnh · chưa xác minh\nVan"):
            found = self.one("read", "Demo", "--file", "Ảnh.JPG", text="Ký hiệu?")
        self.assertEqual((found["kind"], found["more"]), ("image", False))
        self.assertIn("chưa xác minh", found["text"])
        for name in ("../a.pdf", "C:/a.png", "a.pdf:x", "thiếu.pdf", ""):
            self.refused("read", "Demo", "--file", name, text="D21")
        for question in ("á" * 301, "<|x"):
            self.assertIn("600", self.refused("read", "Demo", "--file", "m.pdf", text=question))

    # ---- Bộ nhớ ----

    def add(self, topic, body="nội dung", base=0, scope=SCOPE):
        entry = {"topic": topic, "body": body, "source": "Biên bản 01", "base": base}
        return self.one("memory", "add", scope, text=json.dumps(entry))["id"]

    def listed(self, *args):
        return self.call("memory", "list", SCOPE, *args)[1]

    def test_memory_review_needs_the_version_on_screen(self):
        self.assertIn("Chưa đăng ký", self.refused("memory", "list", SCOPE))
        self.one("open", "Demo")
        self.assertEqual(self.call("memory", "list", SCOPE), (0, []))
        first = self.add("Ống Đ21", "dày 10 mm")
        second = self.add("Quạt")
        shown = self.listed()
        self.assertEqual([item["id"] for item in shown], [second, first])
        self.assertEqual({item["state"] for item in shown}, {"draft"})
        self.assertEqual(set(shown[0]), {*records.SHOWN, "digest"})
        self.assertEqual([item["id"] for item in self.listed("--find", "ong d21")], [first])
        self.assertEqual(self.listed("--find", "bơm"), [])

        def review(action, item, digest=None):
            return "memory", action, SCOPE, str(item["id"]), "--digest", digest or item["digest"]

        fan, pipe = shown
        self.assertIn("vừa thay đổi", self.refused(*review("approve", pipe, fan["digest"])))
        self.assertEqual({item["state"] for item in self.listed()}, {"draft"})
        self.assertEqual(self.one(*review("approve", pipe)), {"id": first, "state": "active"})
        # Trạng thái nằm trong digest, nên màn hình cũ không thu hồi được mục vừa duyệt.
        self.assertIn("vừa thay đổi", self.refused(*review("withdraw", pipe)))
        self.assertEqual(self.one(*review("reject", fan)), {"id": second, "state": "rejected"})
        fan, pipe = self.listed()
        self.assertEqual(self.one(*review("withdraw", pipe))["state"], "withdrawn")
        self.assertIn("trạng thái", self.refused(*review("approve", fan)))
        self.assertIn("Không có mục", self.refused(*review("approve", {"id": 99, "digest": "x"})))

    def test_digest_belongs_to_one_scope(self):
        self.one("open", "Demo")
        with patch("src.xmcp.memory.now", return_value="2026-01-01T00:00:00+00:00"):
            self.add("Bơm")
            self.add("Bơm", scope="global")
        seen = self.call("memory", "list", "global")[1][0]["digest"]
        self.assertIn("vừa thay đổi", self.refused("memory", "approve", SCOPE, "1", "--digest", seen))

    def test_two_windows_approving_at_once(self):
        self.one("open", "Demo")
        self.add("Bơm", "một")
        self.add("Bơm", "hai")
        items, done = self.listed(), []
        ready = threading.Barrier(4)

        def approve(item):
            ready.wait()
            try:
                done.append(records.review(SCOPE, item["id"], "approve", item["digest"]))
            except ValueError as problem:
                done.append(str(problem))

        threads = [threading.Thread(target=approve, args=(item,)) for item in items * 2]
        for thread in threads:
            thread.start()
        for thread in threads:
            thread.join()
        self.assertEqual(sum(isinstance(result, dict) for result in done), 1, done)
        self.assertEqual(sorted(item["state"] for item in self.listed()), ["active", "draft"])

    def test_memory_add_and_suggest_reject_bad_input(self):
        self.one("open", "Demo")
        for text in ("", "{", "[]", '{"topic":"a","body":1,"source":"b"}', '{"topic":"a"}'):
            self.refused("memory", "add", SCOPE, text=text)
        self.refused("memory", "add", SCOPE, text='{"topic":"a","body":"b","source":"c","base":"0"}')
        self.assertEqual(self.listed(), [])
        with patch.object(k, "run", return_value="D21\n dài 10 m") as model:
            text = json.dumps({"answer": "x" * 2000})
            self.assertEqual(self.one("memory", "suggest", text=text), {"body": "D21 dài 10 m"})
            self.assertEqual(model.call_args.args[0], "draft")
            self.assertEqual(model.call_args.args[1].count("x"), 850)
            self.assertIn("Chưa có", self.refused("memory", "suggest", text='{"answer":" "}'))
            model.side_effect = FileNotFoundError("device.txt")
            self.assertNotIn("device", self.refused("memory", "suggest", text=text))
        self.assertEqual(self.listed(), [])

    # ---- Tiến trình thật ----

    def process(self, *args, text="", module=False):
        # Gốc dự án chỉ đổi được bằng mã, không có cờ dòng lệnh nào nới đường dẫn.
        code = (
            "import sys; from pathlib import Path; from launcher.records import main\n"
            "main(sys.argv[2:], Path(sys.argv[1]))\n"
            "sys.exit('nạp thừa' if {'mcp', 'openpyxl', 'PIL'} & set(sys.modules) else 0)"
        )
        start = ["-m", "launcher.records"] if module else ["-c", code, str(self.root)]
        done = subprocess.run(  # noqa: S603 - this repository's module on a synthetic project
            [sys.executable, "-X", "utf8", *start, "--json", *args],
            cwd=REPO,
            input=text.encode(),
            capture_output=True,
            timeout=60,
        )
        return done.returncode, [json.loads(line) for line in done.stdout.decode("utf-8").splitlines()]

    def test_real_process_round_trip(self):
        self.assertEqual(self.process("status")[1][1]["project"], "Demo")
        self.assertFalse(self.process("open", "Demo")[1][0]["ready"])
        entry = json.dumps({"topic": "Ống", "body": "dày 10 mm", "source": "file:DU-AN.md#2", "base": 0})
        self.assertEqual(self.process("memory", "add", SCOPE, text=entry), (0, [{"id": 1}]))
        code, (item,) = self.process("memory", "list", SCOPE)
        self.assertEqual((code, item["state"], item["topic"]), (0, "draft", "Ống"))
        approve = ("memory", "approve", SCOPE, "1", "--digest", item["digest"])
        self.assertEqual(self.process(*approve), (0, [{"id": 1, "state": "active"}]))
        code, (line,) = self.process(*approve, module=True)
        self.assertEqual((code, line["error"]), (1, "Mục này vừa thay đổi. Xem lại rồi duyệt."))


if __name__ == "__main__":
    unittest.main()
