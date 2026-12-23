"""Lessons, layouts and effects, checked without X-Studio, FFmpeg or a voice."""

import json
import tempfile
import unittest
import wave
from pathlib import Path
from unittest.mock import patch

from PIL import Image, ImageChops

from launcher import tutorial, voice
from launcher import tutorial_render as draw
from launcher.voice import VoiceError


def scene(**extra):
    return {"title": "Tiêu đề", "tip": "Làm thử", "say": "Một câu ngắn.", **extra}


class LessonTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)
        Image.new("RGB", (200, 100), "white").save(self.root / "a.png")

    def write(self, scenes, **extra):
        path = self.root / "bai.json"
        lesson = {"title": "Bài", "lang": "vi", "size": [200, 100], "scenes": scenes, **extra}
        path.write_text(json.dumps(lesson), encoding="utf-8")
        return path

    def test_shipped_lessons_are_valid_and_use_every_picture(self):
        used, kinds = set(), set()
        paths = sorted(tutorial.LESSONS.glob("*/*.json"))
        for path in paths:
            lesson = tutorial.load(path)
            kinds.add(lesson["kind"])
            used |= {item[key] for item in lesson["scenes"] for key in ("image", "after") if item.get(key)}
        self.assertEqual(kinds, set(tutorial.KINDS))
        self.assertEqual(used, {path.name for path in tutorial.LESSONS.glob("*/*.webp")})

    def test_both_halves_agree_on_kinds_and_transitions(self):
        self.assertEqual(set(tutorial.KINDS), set(draw.KINDS))
        self.assertEqual(tutorial.TRANSITIONS, draw.TRANSITIONS)

    def test_mistakes_name_the_scene(self):
        good = [scene(), scene(), scene()]
        for broken, message in (
            (scene(image="../a.png"), "cảnh 3: “image”"),
            (scene(image="C:/a.png"), "cảnh 3: “image”"),
            (scene(image="a.svg"), "cảnh 3: “image”"),
            (scene(image="b.png"), "không thấy ảnh b.png"),
            (scene(after="a.png"), "cần “image”"),
            (scene(image="a.png", focus=[0, 0, 201, 50]), "“focus”"),
            (scene(image="a.png", focus=[50, 0, 20, 50]), "“focus”"),
            (scene(image="a.png", click=[-1, 5]), "“click”"),
            (scene(transition="boom"), "“transition”"),
            (scene(points=["a"] * 6), "“points”"),
            (scene(say=" … "), "“say”"),
            (scene(title=""), "“title”"),
        ):
            with self.subTest(message=message), self.assertRaisesRegex(VoiceError, message):
                tutorial.load(self.write([*good[:2], broken]))
        with self.assertRaisesRegex(VoiceError, "3 đến 30"):
            tutorial.load(self.write(good[:2]))
        with self.assertRaisesRegex(VoiceError, "“kind”"):
            tutorial.load(self.write(good, kind="phim"))
        with self.assertRaisesRegex(VoiceError, "“lang”"):
            tutorial.load(self.write(good, lang="fr"))

    def build(self, duration=2.0, errors=0.0, fail=False):
        path = self.write([scene(image="a.png"), scene(), scene()], kind="meo")
        out = self.root / "ra/video.mp4"
        sent = {}

        def narrate(jobs, _lang, _device):
            yield {"device": "cpu", "reason": "thử"}
            for job in jobs:
                yield {"id": job["id"], "out": job["out"]}
            for job in jobs:
                yield {"id": job["id"], "heard": "", "errors": errors}
            take = {"duration": duration, "errors": errors, "heard": "", "words": []}
            yield {"checked": {job["id"]: {**take, "out": job["out"]} for job in jobs}}

        def render(request):
            sent.update(request)
            root = Path(request["root"])
            yield {"progress": 0.5, "note": "Dựng hình"}
            if fail:
                raise VoiceError("hỏng")
            for name in ("tutorial.mp4", "tutorial.srt", "tutorial.jpg"):
                (root / name).write_bytes(name.encode())
            report = {"duration_s": 9.0, "width": 1080, "height": 1920, "kind": request["kind"]}
            (root / "tutorial-report.json").write_text(json.dumps(report), encoding="utf-8")

        def ffmpeg(*args):
            Path(args[-1]).write_bytes(b"video co nhan")
            self.marks = args

        with (
            patch.object(tutorial, "studio"),
            patch.object(voice, "require"),
            patch.object(voice, "narrate", narrate),
            patch.object(voice, "ffmpeg", ffmpeg),
            patch.object(tutorial, "render", render),
        ):
            lines = list(tutorial.build(path, "Ngọc Huyền", out))
        return lines, sent, out

    def test_a_finished_video_is_labelled_as_ai(self):
        lines, sent, out = self.build(errors=0.1)
        self.assertEqual(lines[-1]["video"], str(out))
        self.assertEqual(lines[-1]["errors"], 0.1)
        shares = [line["progress"] for line in lines if "progress" in line]
        self.assertEqual(shares, sorted(shares))
        self.assertEqual((shares[5], shares[-1]), (tutorial.VOICED, 0.7))
        self.assertEqual(sent["seconds"], 9)
        self.assertEqual(sent["kind"], "meo")
        self.assertIn(f"comment={voice.MARK}", self.marks)
        record = json.loads(out.with_suffix(".json").read_text(encoding="utf-8"))
        self.assertTrue(record["ai_generated"])
        self.assertEqual(record["sha256"], voice.digest(out))
        self.assertEqual({path.suffix for path in out.parent.iterdir()}, {".mp4", ".srt", ".jpg", ".json"})

    def test_a_failed_render_leaves_no_files(self):
        with self.assertRaisesRegex(VoiceError, "hỏng"):
            self.build(fail=True)
        self.assertEqual(list((self.root / "ra").iterdir()), [])

    def test_a_folder_that_cannot_be_written_stops_before_any_work(self):
        (self.root / "ra").write_text("đây là tệp, không phải thư mục", encoding="utf-8")
        with (
            patch.object(tutorial, "render", side_effect=AssertionError),
            self.assertRaisesRegex(VoiceError, "Không ghi được"),
        ):
            self.build()

    def test_a_scene_that_talks_too_long_must_be_split(self):
        with self.assertRaisesRegex(VoiceError, "Cảnh 1 .* Tách thành hai cảnh"):
            self.build(duration=19.5)

    def test_missing_studio_says_what_to_do(self):
        with (
            patch.dict("os.environ", {"XSTUDIO_HOME": str(self.root)}),
            self.assertRaisesRegex(VoiceError, "XSTUDIO_HOME"),
        ):
            tutorial.studio()


class DrawingTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)
        for name, color in (("a", "#304050"), ("b", "#c0b0a0")):
            Image.new("RGB", (1180, 780), color).save(self.root / f"{name}.png")

    def lesson(self, kind, **extra):
        item = scene(image=str(self.root / "a.png"), slot=6.0, **extra)
        opening = scene(slot=3.0)
        return {
            "kind": kind,
            "lang": "vi",
            "quality": "1080p",
            "size": [1180, 780],
            "seconds": 9.0,
            "scenes": [opening, item],
        }

    def test_every_kind_fills_its_own_frame(self):
        for kind, look in draw.KINDS.items():
            lesson = self.lesson(kind, focus=[900, 50, 1170, 90], click=[1000, 70], points=["Ý một", "Ý hai"])
            for index in (0, 1):
                with self.subTest(kind=kind, index=index):
                    made = draw.Scene(lesson, index).frame(2.2)
                    self.assertEqual(made.size, look.size)
                    self.assertIsNotNone(
                        ImageChops.difference(made, Image.new("RGB", made.size, draw.BACK)).getbbox()
                    )

    def test_the_camera_never_leaves_the_screenshot(self):
        for kind in draw.KINDS:
            for focus in ([0, 0, 40, 40], [1140, 740, 1180, 780], [0, 0, 1180, 780]):
                view = draw.Scene(self.lesson(kind, focus=focus), 1)
                for t in (0.0, 1.0, 1.8, 6.0):
                    left, top, right, bottom = view.window(t)
                    self.assertGreaterEqual(min(left, top), 0)
                    self.assertLessEqual(right, 1180.001)
                    self.assertLessEqual(bottom, 780.001)

    def test_before_and_after_show_each_side_whole(self):
        view = draw.Scene(self.lesson("so-sanh", after=str(self.root / "b.png")), 1)
        spots = [(view.view[0] + 40, view.view[1] + 40), (view.view[2] - 40, view.view[1] + 40)]
        for t, color in ((1.0, (48, 64, 80)), (5.0, (192, 176, 160))):
            made = view.frame(t)
            for spot in spots:
                self.assertEqual(made.getpixel(spot), color, t)

    def test_every_transition_starts_on_one_scene_and_ends_on_the_next(self):
        before, after = Image.new("RGB", (320, 180), "#ff0000"), Image.new("RGB", (320, 180), "#0000ff")
        for kind in draw.TRANSITIONS - {"none"}:
            with self.subTest(kind=kind):
                self.assertEqual(draw.change(kind, before, after, 0).getpixel((160, 90)), (255, 0, 0))
                self.assertEqual(
                    draw.change(kind, before, after, draw.CHANGE).getpixel((160, 90)), (0, 0, 255)
                )
                self.assertEqual(draw.change(kind, before, after, draw.CHANGE / 2).size, (320, 180))
        self.assertEqual(draw.change("none", before, after, 0).getpixel((160, 90)), (0, 0, 255))

    def test_captions_keep_every_word_and_never_overlap(self):
        text = "Xin chào các bạn. Đây là một câu dài hơn hẳn để buộc phải tách thành nhiều dòng phụ đề. Xong."
        words = [{"text": word, "start": n * 0.3, "duration": 0.28} for n, word in enumerate(text.split())]
        cues = draw.group(words, 5.0, 40)
        self.assertEqual(" ".join(word[0] for cue in cues for word in cue["words"]), text)
        self.assertEqual(cues[0]["start"], 5.0)
        for cue, following in zip(cues, cues[1:], strict=False):
            self.assertLessEqual(cue["end"], following["start"])
        for cue in cues:
            self.assertLessEqual(len(" ".join(word[0] for word in cue["words"])), 40)
        self.assertEqual(draw.group([], 0, 40), [])

    def test_a_long_sentence_is_cut_evenly(self):
        text = "Chào bạn. Chưa đầy một phút nữa, bạn sẽ quen với trình duyệt tệp nhiều tab của Explorer."
        words = [{"text": word, "start": n * 0.3, "duration": 0.28} for n, word in enumerate(text.split())]
        lines = [" ".join(word[0] for word in cue["words"]) for cue in draw.group(words, 0, 76)]
        self.assertEqual(" ".join(lines), text)
        self.assertEqual(len(lines), 2)
        self.assertTrue(all(len(line) > 25 for line in lines), lines)

    def test_sound_effects_fill_the_video_exactly(self):
        path = self.root / "tieng.wav"
        draw.effects(path, 1.5, [(0.2, "sweep"), (1.49, "click")])
        with wave.open(str(path)) as made:
            self.assertEqual((made.getframerate(), made.getnframes()), (48_000, 72_000))
            data = made.readframes(72_000)
        self.assertEqual(data[: 2 * 9_000], bytes(2 * 9_000))
        self.assertTrue(any(data[2 * 9_600 : 2 * 20_000]))


if __name__ == "__main__":
    unittest.main()
