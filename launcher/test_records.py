"""JSON contract of the desktop records page, with synthetic projects and a private memory folder."""

import io
import json
import os
import re
import sqlite3
import subprocess
import sys
import tempfile
import threading
import unittest
import zipfile
from contextlib import redirect_stderr, redirect_stdout
from pathlib import Path
from unittest.mock import AsyncMock, patch

from launcher import delegate, media, records
from launcher import knowledge as k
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
        self.log = self.home / "logs" / "records.log"
        env = patch.dict(os.environ, {"XMCP_HOME": str(self.home)})
        env.start()
        self.addCleanup(env.stop)
        self.mem = Memory(self.home / "memory")
        self.found = {"notes": [], "files": ["B2/mặt bằng.dwg"], "more": False}

    def call(self, *args, text=""):
        """Exit code and JSON lines of one in-process run."""
        out, code = io.StringIO(), 0
        data = text if isinstance(text, bytes) else text.encode()
        given = io.TextIOWrapper(io.BytesIO(data), encoding="utf-8")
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

    # ---- Mọi lỗi đều là một câu tiếng Việt ----

    def picture(self, name, data=None, size=(100, 100)):
        from PIL import Image

        path = self.folder / name
        if data is None:
            Image.new("RGB", size).save(path)
        else:
            path.write_bytes(data)
        return "read", "Demo", "--file", name

    def plain(self, message):
        """Không lộ đường dẫn máy hay chữ của thư viện."""
        self.assertNotIn(str(self.root.parent), message)
        for word in ("Errno", "cannot", "codec", "locked", "Error"):
            self.assertNotIn(word, message)
        return message

    def test_unreadable_pictures(self):
        from PIL import Image

        self.allow()
        with patch.object(Image, "MAX_IMAGE_PIXELS", 1000):
            found = self.refused(*self.picture("A0.png"), text="?")
        self.assertEqual(found, "Ảnh vượt 25 megapixel.")
        self.picture("to.png", size=(5001, 5000))
        self.assertEqual(self.refused("read", "Demo", "--file", "to.png", text="?"), found)
        self.picture("tot.png")
        half = (self.folder / "tot.png").read_bytes()[:60]
        for name, data in (("rong.jpg", b""), ("sai.png", b"khong phai anh"), ("cut.png", half)):
            message = self.plain(self.refused(*self.picture(name, data), text="?"))
            self.assertEqual(message, "Không mở được ảnh. Tệp hỏng hoặc sai định dạng.")

    def test_missing_model_files_while_reading_a_picture(self):
        self.allow()
        args = self.picture("tot.png")
        with patch.object(media, "use_nine", return_value=False), patch.object(media, "ROOT", self.root):
            self.assertEqual(self.plain(self.refused(*args, text="?")), records.NO_QWEN)

    def test_broken_model_reply_is_not_blamed_on_the_input(self):
        self.allow()
        args = self.picture("tot.png")
        answer = json.dumps({"answer": "D21 dày 10"})
        for reply in (b"", b"\xff\xfe{", b"[" * 100_000):
            done = subprocess.CompletedProcess([], 0, reply, b"")
            with (
                patch.object(media, "use_nine", return_value=True),
                patch.object(delegate, "use_nine", return_value=True),
                patch.object(delegate.subprocess, "run", return_value=done),
            ):
                self.assertEqual(self.refused("memory", "suggest", text=answer), records.NO_QWEN)
                self.assertEqual(self.refused(*args, text="?"), records.NO_QWEN)
        (self.root / "device.txt").write_text("Vulkan0", encoding="ascii")
        done = subprocess.CompletedProcess([], 0, b"\xff", b"")
        with (
            patch.object(delegate, "use_nine", return_value=False),
            patch.object(delegate, "ROOT", self.root),
            patch.object(delegate.subprocess, "run", return_value=done),
        ):
            self.assertIn("GPU", self.plain(self.refused("memory", "suggest", text=answer)))

    def test_wrong_encoding_is_reported_where_it_is(self):
        self.allow()
        ask = ("ask", "Demo", "--source", "notes", "--search")
        sent = "Nội dung gửi vào phải là UTF-8."
        self.assertEqual(self.refused(*ask, text="D21".encode("utf-16")), sent)
        self.assertEqual(self.refused("memory", "add", SCOPE, text=b"\xff"), sent)
        for name in ("topic", "body", "source"):
            entry = {"topic": "a", "body": "b", "source": "c", name: "a\ud800"}
            self.assertEqual(self.refused("memory", "add", SCOPE, text=json.dumps(entry)), sent)
        self.assertEqual(self.listed(), [])
        deep = self.refused("memory", "add", SCOPE, text="[" * 60_000)
        self.assertEqual(deep, "Nội dung gửi vào phải là một đối tượng JSON.")
        self.notes.write_text("## Ống\nD21 dài 10 m", encoding="utf-16")
        with patch("launcher.reader.lookup", return_value=self.found):
            self.assertEqual(self.refused(*ask, text="D21"), "DU-AN.md phải lưu bằng UTF-8.")

    def test_broken_lookup_workbook_is_named(self):
        from openpyxl import Workbook

        self.allow()
        path = self.folder / "Demo - Tra cứu a.xlsx"
        book = Workbook()
        book.active.title = "Vật tư"
        book.active.append(["Mã"])
        book.save(path)
        with zipfile.ZipFile(path) as source:
            parts = {name: source.read(name) for name in source.namelist()}

        def damaged(name, data):
            with zipfile.ZipFile(path, "w") as out:
                for part, content in {**parts, name: data}.items():
                    if content is not None:
                        out.writestr(part, content)

        def refusal():
            with patch("launcher.reader.lookup", return_value=self.found):
                return self.refused("ask", "Demo", "--source", "notes", "--search", text="D21")

        expected = f"Không đọc được bảng tra {path.name}. Tệp hỏng hoặc đang được ghi."
        for name in ("[Content_Types].xml", "xl/workbook.xml", "xl/worksheets/sheet1.xml"):
            damaged(name, None if name.startswith("[") else parts[name][: len(parts[name]) // 2])
            self.assertEqual(refusal(), expected, name)
        path.write_bytes(b"khong phai zip")
        self.assertEqual(refusal(), expected)

    def test_library_and_unforeseen_errors_stay_off_the_screen(self):
        hidden = str(self.root / "bí mật.sqlite")
        for problem in (
            OSError(13, "Permission denied", hidden),
            sqlite3.OperationalError("database is locked"),
            KeyError(hidden),
            RecursionError("maximum recursion depth exceeded"),
        ):
            log = io.StringIO()
            with patch.object(records, "register", side_effect=problem), redirect_stderr(log):
                message = self.plain(self.refused("open", "Demo"))
                self.assertIn("Không", message)
                with self.assertRaises(SystemExit) as stop:
                    records.main(["open", "Demo"], self.root)
            self.assertEqual(stop.exception.code, message)
            said = log.getvalue()
            for secret in ("Traceback", type(problem).__name__, self.root.parent.name):
                self.assertNotIn(secret, said)
            refs = re.findall(r"Mã tham chiếu: ([0-9a-f]{12})", said)
            self.assertEqual(len(refs), 2)
            lines = [json.loads(line) for line in self.log.read_text(encoding="utf-8").splitlines()][-2:]
            self.assertEqual([line["trace_id"] for line in lines], refs)
            self.assertIn(type(problem).__name__, lines[0]["exception.stacktrace"])

    def note(self, problem):
        with redirect_stderr(io.StringIO()) as said:
            records.explain(problem)
        self.assertNotIn("Traceback", said.getvalue())
        self.assertIn("Mã tham chiếu", said.getvalue())
        return said.getvalue()

    def test_log_keeps_the_hidden_cause_but_no_credentials(self):
        token = "xmcp_" + "a1" * 20
        problem = ValueError("Không đọc được bảng tra.")
        problem.__cause__ = RuntimeError(f"gốc {token} Authorization: Bearer {'b2' * 12} password=abc123xyz")
        self.note(problem)
        text = self.log.read_text(encoding="utf-8")
        self.assertIn("gốc", text)
        for secret in (token, "b2b2b2", "abc123xyz"):
            self.assertNotIn(secret, text)

    def test_log_has_a_size_limit(self):
        with patch.object(records, "MOST_LOG", 20_000):
            for _ in range(12):
                self.note(OSError("x" * 500_000))
        kept = list(self.log.parent.iterdir())
        self.assertEqual(len(kept), 2)
        self.assertLessEqual(sum(path.stat().st_size for path in kept), 40_000)
        for path in kept:
            for line in path.read_text(encoding="utf-8").splitlines():
                json.loads(line)

    def test_log_is_never_written_inside_the_vault_or_repository(self):
        def refused(folder):
            with patch.object(records, "data_dir", return_value=folder):
                self.assertIn("Không ghi được log", self.note(OSError("x")))
            self.assertFalse((folder / "logs").exists())

        refused(REPO / "khong-co-thu-muc-nay")
        with patch.object(records.xdata, "overlaps", return_value=True):
            refused(self.home)
        self.home.write_text("không phải thư mục")
        with patch.object(records, "data_dir", return_value=self.home):
            self.assertIn("Không ghi được log", self.note(OSError("x")))

    def test_log_does_not_follow_a_link(self):
        self.log.parent.mkdir(parents=True)
        self.log.hardlink_to(self.notes)
        before = self.notes.read_bytes()
        self.assertIn("Không ghi được log", self.note(OSError("x")))
        self.assertEqual(self.notes.read_bytes(), before)

    def test_bad_arguments_answer_in_json(self):
        self.one("open", "Demo")
        for args in (
            ("memory", "list", SCOPE, "--find", "-D21"),
            ("read", "Demo", "--file", "-a.txt"),
            ("memory", "approve", SCOPE, "một", "--digest", "x"),
            ("ask", "Demo"),
            ("xoa",),
            (),
        ):
            with redirect_stderr(io.StringIO()) as log:
                self.assertIn("Tham số", self.refused(*args), args)
            self.assertTrue(log.getvalue(), args)
        self.assertEqual(self.call("memory", "list", SCOPE, "--find=-D21"), (0, []))
        with redirect_stderr(io.StringIO()), self.assertRaises(SystemExit) as stop:
            records.main(["ask", "Demo"], self.root)
        self.assertEqual(stop.exception.code, 2)
        code, (line,) = self.process("memory", "list", SCOPE, "--find", "-D21", module=True)
        self.assertEqual(code, 1)
        self.assertIn("Tham số", line["error"])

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
        code, (line,) = self.process(*approve)
        self.assertEqual((code, line["error"]), (1, "Mục này vừa thay đổi. Xem lại rồi duyệt."))
        # The installed CLI must deny the legacy fixture before exposing even its review state.
        code, (line,) = self.process(*approve, module=True)
        self.assertEqual((code, line["error"]), (1, "Chưa xác minh được phạm vi x-workspaces."))


if __name__ == "__main__":
    unittest.main()
