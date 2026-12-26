"""Lessons, layouts and effects, checked without X-Studio, FFmpeg or a voice."""

import json
import tempfile
import unittest
import wave
from contextlib import redirect_stderr
from io import StringIO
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

    def test_a_value_of_the_wrong_type_is_a_message_not_a_crash(self):
        for wrong in (None, 7, -1.5, True, "x", [], ["vi"], {}, {"a": 1}, [None] * 4, [[1], 2, 3, 4]):
            for field in ("title", "lang", "kind", "size", "scenes"):
                with self.subTest(field=field, wrong=wrong):
                    path = self.write(**{"scenes": [scene(), scene(), scene()], field: wrong})
                    try:
                        tutorial.load(path)
                    except VoiceError:
                        pass
            for field in ("title", "tip", "say", "image", "after", "focus", "click", "points", "transition"):
                with self.subTest(field=field, wrong=wrong):
                    path = self.write([scene(), scene(), scene(image="a.png") | {field: wrong}])
                    try:
                        tutorial.load(path)
                    except VoiceError:
                        pass

    def test_one_broken_lesson_does_not_hide_the_others(self):
        for name, lang in (("hong", ["vi"]), ("tot", "vi")):
            folder = self.root / "bai-hoc/rieng"
            folder.mkdir(parents=True, exist_ok=True)
            lesson = {"title": name, "lang": lang, "size": [200, 100], "scenes": [scene()] * 3}
            (folder / f"{name}.json").write_text(json.dumps(lesson), encoding="utf-8")
        with (
            patch.object(tutorial, "OWN", self.root / "bai-hoc"),
            patch.object(tutorial, "LESSONS", self.root / "khong-co"),
            redirect_stderr(StringIO()) as said,
        ):
            found = tutorial.lessons()
        self.assertEqual([lesson["title"] for lesson in found], ["tot"])
        self.assertIn("hong.json", said.getvalue())

    def test_a_picture_of_another_shape_is_refused_before_reading(self):
        Image.new("RGB", (200, 80), "white").save(self.root / "thap.png")
        Image.new("RGB", (400, 200), "white").save(self.root / "net.png")
        (self.root / "hong.png").write_bytes(b"khong phai anh")
        rest = [scene(), scene()]
        tutorial.load(self.write([scene(image="a.png", after="net.png"), *rest]))
        for bad, message in (("thap.png", "khác tỷ lệ"), ("hong.png", "không mở được ảnh")):
            with self.assertRaisesRegex(VoiceError, f"cảnh 1: .*{message}|cảnh 1: {message}"):
                tutorial.load(self.write([scene(image="a.png", after=bad), *rest]))

    def build(self, duration=2.0, errors=0.0, fail=False, out="ra/video.mp4", bloodshot=False):
        path = self.write([scene(image="a.png"), scene(), scene()], kind="meo")
        out = self.root / out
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
            lines = list(tutorial.build(path, "Ngọc Huyền", out, bloodshot=bloodshot))
        return lines, sent, out

    def test_optional_film_after_delivery(self):
        with patch(
            "launcher.bloodshot.package", return_value={"project": "film.json", "sheet": "sheet.png"}
        ) as export:
            self.build()
            export.assert_not_called()
            lines, _, video = self.build(bloodshot=True)
            export.assert_called_once_with(video)
        self.assertEqual(lines[-1]["project"], "film.json")
        self.assertEqual(lines[-1]["video"], str(video))
        self.assertEqual(lines[-2]["progress"], 0.95)
        self.assertTrue(lines[-2]["indeterminate"])
        self.assertEqual(lines[-2]["saved"]["video"], str(video))
        self.assertNotIn("project", lines[-2]["saved"])

    def test_film_failure_keeps_video(self):
        with patch("launcher.bloodshot.package", side_effect=VoiceError("Thiếu FFmpeg")):
            lines, _, video = self.build(bloodshot=True)
        self.assertTrue(video.is_file())
        self.assertIn("Thiếu FFmpeg", lines[-1]["warning"])
        self.assertEqual(lines[-1]["video"], str(video))
        self.assertNotIn("project", lines[-1])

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
        record = json.loads((out.parent / "video.mp4.json").read_text(encoding="utf-8"))
        self.assertTrue(record["ai_generated"])
        made = {name: voice.digest(out.parent / name) for name in ("video.mp4", "video.srt", "video.jpg")}
        self.assertEqual(record["files"], made)
        self.assertEqual({path.suffix for path in out.parent.iterdir()}, {".mp4", ".srt", ".jpg", ".json"})

    def test_a_video_beside_its_lesson_never_replaces_the_lesson(self):
        _, _, out = self.build(out="bai.mp4")
        self.assertTrue(out.is_file())
        self.assertEqual(tutorial.load(self.root / "bai.json")["title"], "Bài")
        # Dựng lại thì được ghi đè chính video của mình.
        self.build(out="bai.mp4")

    def test_files_from_elsewhere_are_never_replaced(self):
        for name in ("anh.jpg", "anh.srt", "anh.mp4"):
            photo = self.root / name
            photo.write_bytes(b"cua nguoi dung")
            with self.subTest(name=name), self.assertRaisesRegex(VoiceError, f"Đã có tệp {name}"):
                self.build(out="anh.mp4")
            self.assertEqual(photo.read_bytes(), b"cua nguoi dung")
            photo.unlink()

    def test_a_corrected_subtitle_is_never_replaced(self):
        for name in ("phim.srt", "phim.jpg", "phim.mp4"):
            _, _, out = self.build(out="phim.mp4")
            made = (self.root / name).read_bytes()
            (self.root / name).write_bytes(b"da sua tay")
            with self.subTest(name=name), self.assertRaisesRegex(VoiceError, f"Đã có tệp {name}"):
                self.build(out="phim.mp4")
            self.assertEqual((self.root / name).read_bytes(), b"da sua tay")
            (self.root / name).write_bytes(made)

    def test_a_lesson_named_like_the_record_is_never_replaced(self):
        lesson = self.write([scene(image="a.png"), scene(), scene()], kind="meo")
        lesson = lesson.rename(self.root / "la.mp4.json")
        before = lesson.read_bytes()
        with self.assertRaisesRegex(VoiceError, "Đã có tệp la.mp4.json"):
            self.build(out="la.mp4")
        self.assertEqual(lesson.read_bytes(), before)

    def test_listing_works_without_pillow(self):
        lesson = self.write([scene(image="a.png"), scene(), scene()])
        with patch.dict("sys.modules", {"PIL": None}):
            self.assertEqual(tutorial.load(lesson)["title"], "Bài")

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
            self.build(duration=18.6)
        self.build(duration=18.5)

    def test_too_little_speech_for_the_scenes_is_explained(self):
        with self.assertRaisesRegex(VoiceError, "chỉ dài 3.0 giây cho 3 cảnh"):
            self.build(duration=1.0)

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

    def test_a_scene_that_has_settled_looks_exactly_as_if_drawn_again(self):
        # Ảnh có hoa văn, để máy quay dịch một chút cũng thấy khác.
        across, around = Image.linear_gradient("L"), Image.radial_gradient("L")
        for name, bands in (("a", (across, around, across.rotate(90))), ("b", (around, across, around))):
            Image.merge("RGB", bands).resize((1180, 780)).save(self.root / f"{name}.png")
        after = {"after": str(self.root / "b.png")}
        for kind in draw.KINDS:
            for extra in ({}, after):
                for slot in (1.0, 14.0):
                    lesson = self.lesson(kind, focus=[60, 60, 400, 260], click=[90, 80], **extra)
                    lesson["scenes"][1]["slot"] = slot
                    view = draw.Scene(lesson, 1)
                    # Người gọi vẽ phụ đề lên khung nhận được; khung giữ lại không được dính.
                    view.frame(view.calm).paste((255, 0, 0), (0, 0, 400, 400))
                    late = max(view.calm, slot) + draw.CHANGE
                    with self.subTest(kind=kind, extra=sorted(extra), slot=slot):
                        self.assertEqual(view.frame(late).tobytes(), view.draw(late).tobytes())
                        self.assertNotEqual(view.draw(0.9).tobytes(), view.draw(late).tobytes())

    def test_the_camera_never_leaves_the_screenshot(self):
        for kind in draw.KINDS:
            for focus in ([0, 0, 40, 40], [1140, 740, 1180, 780], [0, 0, 1180, 780]):
                view = draw.Scene(self.lesson(kind, focus=focus), 1)
                for t in (0.0, 1.0, 1.8, 6.0):
                    left, top, right, bottom = view.window(t)
                    self.assertGreaterEqual(min(left, top), 0)
                    self.assertLessEqual(right, 1180.001)
                    self.assertLessEqual(bottom, 780.001)

    def test_a_highlight_at_the_edge_draws_at_every_moment(self):
        corners = (
            [1150, 2, 1178, 30],
            [1168, 60, 1180, 780],
            [0, 768, 1180, 780],
            [0, 0, 6, 6],
            [1160, 760, 1180, 780],
        )
        for kind in draw.KINDS:
            for focus in corners:
                view = draw.Scene(self.lesson(kind, focus=focus, click=focus[:2]), 1)
                for tick in range(10, 38, 2):
                    with self.subTest(kind=kind, focus=focus, t=tick / 10):
                        view.picture(tick / 10)

    def test_the_new_picture_may_have_another_size(self):
        Image.new("RGB", (2360, 1562), "#c0b0a0").save(self.root / "lon.png")
        view = draw.Scene(self.lesson("so-sanh", after=str(self.root / "lon.png")), 1)
        self.assertEqual(view.frame(5.0).getpixel((view.view[0] + 40, view.view[1] + 40)), (192, 176, 160))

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
