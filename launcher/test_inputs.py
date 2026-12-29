"""Đầu vào xấu ở dòng lệnh của launcher phải thành một câu báo lỗi, và không làm hỏng tệp của người dùng."""

import io
import json
import os
import subprocess
import sys
import tempfile
import unittest
from contextlib import redirect_stderr, redirect_stdout
from pathlib import Path
from unittest.mock import patch

from PIL import Image

from launcher import tutorial, tutorial_render, voice, voice_worker
from launcher.voice import VoiceError

REPO = Path(__file__).resolve().parents[1]


class WorkerInputTests(unittest.TestCase):
    def test_invalid_jobs_and_stills_are_rejected_before_processing(self):
        for worker, data in (
            (voice_worker, {"task": "read", "device": "cpu", "words": {}, "jobs": [{"id": 1}]}),
            (tutorial_render, {"root": ".", "kind": "huong-dan", "scenes": [{}], "stills": [None]}),
        ):
            with (
                self.subTest(worker=worker.__name__),
                patch("sys.stdin", io.TextIOWrapper(io.BytesIO(json.dumps(data).encode()))),
                self.assertRaisesRegex(SystemExit, "không hợp lệ"),
            ):
                worker.main()

    def test_bad_envelopes_fail_before_loading_models_or_rendering(self):
        for worker in (tutorial_render, voice_worker):
            for data in (b"{", b"null", b"[]", b'{"jobs":[null],"scenes":[false]}'):
                with (
                    self.subTest(worker=worker.__name__, data=data),
                    patch("sys.stdin", io.TextIOWrapper(io.BytesIO(data))),
                    self.assertRaisesRegex(SystemExit, "không hợp lệ"),
                ):
                    worker.main()


class Temporary(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name).resolve()

    def command(self, module, *args, stdin=b""):
        """Mã thoát và các dòng JSON của một lượt chạy trong tiến trình này."""
        out, code = io.StringIO(), 0
        with (
            redirect_stdout(out),
            redirect_stderr(io.StringIO()),
            patch.object(sys, "argv", [module.__name__, "--json", *map(str, args)]),
            patch.object(sys, "stdin", io.TextIOWrapper(io.BytesIO(stdin), encoding="utf-8")),
        ):
            try:
                module.main()
            except SystemExit as stop:
                code = stop.code
        return code, [json.loads(line) for line in out.getvalue().splitlines()]

    def refused(self, module, *args, stdin=b""):
        code, lines = self.command(module, *args, stdin=stdin)
        self.assertEqual((code, len(lines)), (1, 1), lines)
        return lines[0]["error"]


class DelegateInputs(Temporary):
    def test_a_long_text_with_a_byte_order_mark_is_refused_not_cut(self):
        # LOCALAPPDATA trỏ vào thư mục rỗng nên không có model nào được gọi.
        env = {**os.environ, "LOCALAPPDATA": str(self.root), "PYTHONUTF8": "1"}
        for text, refused in ((b"a" * 3200, False), (b"a" * 3201, True), (b"a" * 5000, True)):
            for mark in (b"", b"\xef\xbb\xbf"):
                done = subprocess.run(  # noqa: S603 - mô-đun của repo, dữ liệu giả
                    [sys.executable, "-m", "launcher.delegate", "summary"],
                    input=mark + text,
                    capture_output=True,
                    cwd=REPO,
                    env=env,
                    timeout=60,
                )
                with self.subTest(length=len(text), mark=bool(mark)):
                    self.assertEqual(done.returncode, 1)
                    self.assertEqual("3200 byte" in done.stderr.decode(), refused, done.stderr)


class VoiceInputs(Temporary):
    def setUp(self):
        super().setUp()
        for name, value in (
            ("HOME", self.root),
            ("VOICES", self.root / "voices"),
            ("require", lambda: None),
            ("presets", lambda: [{"id": "Adam", "about": ""}]),
        ):
            patcher = patch.object(voice, name, value)
            patcher.start()
            self.addCleanup(patcher.stop)

    def profile(self, name, text):
        folder = self.root / "voices" / name
        folder.mkdir(parents=True)
        (folder / "sample.wav").write_bytes(b"mau")
        (folder / "profile.json").write_text(text, encoding="utf-8")

    def test_a_damaged_profile_hides_only_itself(self):
        good = {"id": "tot", "owner": "Lan", "sample_sha256": voice.digest(Path(__file__))}
        damaged = (
            "[]",
            "5",
            "{",
            "{}",
            "[" * 100_000,
            '{"id": "hong", "owner": "A"}',
            '{"id": 5, "owner": "A", "sample_sha256": "x"}',
            '{"id": "tot", "owner": "A", "sample_sha256": "x"}',
        )
        self.profile("tot", json.dumps(good))
        for number, text in enumerate(damaged):
            self.profile(f"hong-{number}", text)
        code, lines = self.command(voice, "voices")
        self.assertEqual((code, [line["id"] for line in lines]), (0, ["tot", "Adam"]))
        for number in range(len(damaged)):
            with self.subTest(damaged=damaged[number][:40]):
                self.assertIn("bị hỏng", self.refused(voice, "try", f"hong-{number}"))

    def test_a_missing_sample_is_explained(self):
        self.profile("toi", '{"id": "toi", "owner": "A", "sample_sha256": "x"}')
        (self.root / "voices/toi/sample.wav").unlink()
        self.assertIn("bị hỏng", self.refused(voice, "try", "toi"))

    def test_standard_input_is_read_up_to_a_limit(self):
        out = self.root / "a.mp3"
        with patch.object(voice, "read", return_value=iter([])) as read:
            for text in ("ế" * voice.MOST_TEXT, "😀" * voice.MOST_TEXT):
                code, _ = self.command(voice, "read", "--out", out, stdin=b"\xef\xbb\xbf" + text.encode())
                self.assertEqual((code, read.call_args.args[0]), (0, text))
            read.reset_mock()
            self.assertIn("tối đa", self.refused(voice, "read", "--out", out, stdin=b"a" * 1_000_000))
            read.assert_not_called()


class TutorialInputs(Temporary):
    def setUp(self):
        super().setUp()
        Image.new("RGB", (200, 100), "white").save(self.root / "a.png")
        scene = {"title": "Tiêu đề", "tip": "Làm thử", "say": "Một câu ngắn."}
        lesson = {"title": "Bài", "lang": "vi", "size": [200, 100]}
        lesson["scenes"] = [{**scene, "image": "a.png"}, scene, scene]
        self.lesson = self.root / "bai.json"
        self.lesson.write_text(json.dumps(lesson), encoding="utf-8")
        patcher = patch.object(tutorial, "render", self.render)
        patcher.start()
        self.addCleanup(patcher.stop)
        self.asked = []

    def render(self, request):
        self.asked.append(request["stills"])
        Image.new("RGB", (8, 8), "red").save(Path(request["root"]) / "still-0.png")
        yield {"progress": 1.0, "note": "xong"}

    def test_a_moment_outside_the_scene_is_refused(self):
        out = self.root / "thu.png"
        for at in ("nan", "inf", "-inf", "-5", "1e300", "20.1"):
            with self.subTest(at=at):
                error = self.refused(tutorial, "preview", self.lesson, f"--at={at}", "--out", out)
                self.assertIn("--at", error)
        self.assertEqual((self.asked, out.exists()), ([], False))
        for at in ("0", "3.2", "20"):
            self.assertEqual(self.command(tutorial, "preview", self.lesson, "--at", at, "--out", out)[0], 0)

    def test_a_preview_never_replaces_another_kind_of_file(self):
        for name in ("ban-ve.dwg", "ghi-chu.txt", "khong-duoi", "gia.png", "bai.json"):
            path = self.root / name
            if not path.exists():
                path.write_bytes(b"cua nguoi dung")
            before = path.read_bytes()
            with self.subTest(name=name):
                self.refused(tutorial, "preview", self.lesson, "--out", path)
                self.assertEqual(path.read_bytes(), before)
        (self.root / "thu-muc.png").mkdir()
        self.refused(tutorial, "preview", self.lesson, "--out", self.root / "thu-muc.png")
        self.assertEqual(self.asked, [])

    def test_a_preview_never_replaces_a_picture_of_the_lesson(self):
        picture = self.root / "a.png"
        before = picture.read_bytes()
        self.assertIn("ảnh của bài", self.refused(tutorial, "preview", self.lesson, "--out", picture))
        self.assertEqual(picture.read_bytes(), before)

    def test_preview_preserves_an_unrelated_valid_png(self):
        out = self.root / "photo.png"
        Image.new("RGB", (8, 8), "blue").save(out)
        original = out.read_bytes()
        self.assertIn("ảnh khác", self.refused(tutorial, "preview", self.lesson, "--out", out))
        self.assertEqual(out.read_bytes(), original)

    def test_a_preview_may_be_drawn_again(self):
        out = self.root / "moi/THU.PNG"
        for _ in range(2):
            self.assertEqual(self.command(tutorial, "preview", self.lesson, "--out", out)[0], 0)
        with Image.open(out) as made:
            self.assertEqual(made.size, (8, 8))

    def test_a_deeply_nested_lesson_is_a_message(self):
        self.lesson.write_text("[" * 100_000, encoding="utf-8")
        with self.assertRaisesRegex(VoiceError, "Không đọc được bài bai.json"):
            tutorial.load(self.lesson)


if __name__ == "__main__":
    unittest.main()
