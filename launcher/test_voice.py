"""Voice rules that must hold without a GPU, a model or FFmpeg: consent, device choice, retries, timing."""

import importlib
import json
import re
import sys
import tempfile
import unittest
from contextlib import redirect_stderr
from io import StringIO
from pathlib import Path
from unittest.mock import MagicMock, patch

from launcher import setup_voice, voice
from launcher.voice import VoiceError

with patch.dict(sys.modules, {"numpy": MagicMock(), "soundfile": MagicMock()}):
    voice_worker = importlib.import_module("launcher.voice_worker")


class SentenceTests(unittest.TestCase):
    def test_abbreviations_and_decimals_stay_whole(self):
        self.assertEqual(
            voice.sentences("Họp ở TP. Hồ Chí Minh lúc 8 giờ. Ống dày 3.5 mm.\n\nQ. 7 gửi hồ sơ! Xong?"),
            [
                "Họp ở TP. Hồ Chí Minh lúc 8 giờ.",
                "Ống dày 3.5 mm.",
                "Q. 7 gửi hồ sơ!",
                "Xong?",
            ],
        )

    def test_nothing_to_say(self):
        self.assertEqual(voice.sentences(" \n … -- \n"), [])


class DeviceTests(unittest.TestCase):
    def test_choice_follows_free_memory(self):
        for free, asked, expected in (
            (6000, "auto", "gpu"),
            (voice.NEED_VRAM, "auto", "gpu"),
            (voice.NEED_VRAM - 1, "auto", "cpu"),
            (0, "auto", "cpu"),
            (None, "auto", "cpu"),
            (6000, "cpu", "cpu"),
        ):
            with self.subTest(free=free, asked=asked), patch.object(voice, "free_vram", return_value=free):
                self.assertEqual(voice.choose(asked)[0], expected)

    def test_asking_for_a_busy_gpu_is_an_error(self):
        with (
            patch.object(voice, "free_vram", return_value=100),
            self.assertRaisesRegex(VoiceError, "100 MiB"),
        ):
            voice.choose("gpu")

    def test_full_gpu_hands_the_rest_to_the_cpu_once(self):
        ran = []

        def worker(_task, device, jobs):
            for job in jobs:
                if device == "gpu" and job["id"] == "2":
                    raise VoiceError("OutOfMemoryError: CUDA out of memory")
                ran.append((device, job["id"]))
                yield {"id": job["id"]}

        jobs = [{"id": "1"}, {"id": "2"}, {"id": "3"}]
        with patch.object(voice, "free_vram", return_value=6000), patch.object(voice, "worker", worker):
            list(voice.perform("read", jobs))
            self.assertEqual(ran, [("gpu", "1"), ("cpu", "2"), ("cpu", "3")])
            with self.assertRaises(VoiceError):
                list(voice.perform("read", jobs, "gpu"))

    def test_other_errors_are_not_hidden(self):
        def worker(*_):
            raise VoiceError("ValueError: hỏng")
            yield

        with (
            patch.object(voice, "free_vram", return_value=6000),
            patch.object(voice, "worker", worker),
            self.assertRaisesRegex(VoiceError, "hỏng"),
        ):
            list(voice.perform("read", [{"id": "1"}]))


class PresetTests(unittest.TestCase):
    def test_the_default_voice_comes_first_then_featured_ones(self):
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "venv/Lib/site-packages/vieneu/assets/voices_v3_turbo.json"
            path.parent.mkdir(parents=True)
            found = {
                "Khác": {"description": "Nam"},
                voice.ENGLISH: {"description": "Nam", "featured": 2},
                "Nổi bật": {"description": "Nữ", "featured": 1},
                voice.DEFAULT: {"description": "Nữ", "featured": 8},
            }
            path.write_text(json.dumps({"presets": found}), encoding="utf-8")
            with patch.object(voice, "HOME", Path(folder)):
                listed = voice.presets()
        self.assertEqual([item["id"] for item in listed], [voice.DEFAULT, "Nổi bật", voice.ENGLISH, "Khác"])
        self.assertIn("tiếng Anh", listed[2]["about"])


class CloneTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)
        self.sample = self.root / "mau.wav"
        self.sample.write_bytes(b"mau")
        self.volume = "mean_volume: -21.0 dB"

        def ffmpeg(*args):
            if "volumedetect" in args:
                return self.volume
            Path(args[-1]).write_bytes(b"mau da cat")
            return ""

        for name, value in (
            ("VOICES", self.root / "voices"),
            ("require", lambda: None),
            ("ffmpeg", ffmpeg),
            ("seconds", lambda _: self.length),
            ("presets", lambda: [{"id": "Ngọc Huyền", "about": ""}]),
        ):
            patcher = patch.object(voice, name, value)
            patcher.start()
            self.addCleanup(patcher.stop)
        self.length = 10.0

    def test_owner_consent_is_recorded_and_can_be_withdrawn(self):
        proof = self.root / "dong-y.M4A"
        proof.write_bytes(b"toi dong y")
        made = voice.enroll("chi-lan", self.sample, "  Nguyễn   Lan ", proof)
        folder = self.root / "voices/chi-lan"
        self.assertEqual(made["owner"], "Nguyễn Lan")
        self.assertEqual(made["consent"]["sha256"], voice.digest(proof))
        self.assertEqual((folder / "consent.m4a").read_bytes(), b"toi dong y")
        self.assertEqual(voice.speaker("chi-lan"), {"sample": str(folder / "sample.wav")})
        self.assertEqual([profile["id"] for profile in voice.profiles()], ["chi-lan"])
        with self.assertRaisesRegex(VoiceError, "Đã có giọng"):
            voice.enroll("chi-lan", self.sample, "Người khác", None)
        voice.forget("chi-lan")
        self.assertEqual(list((self.root / "voices").iterdir()), [])
        with self.assertRaisesRegex(VoiceError, "Không có giọng"):
            voice.speaker("chi-lan")

    def test_a_swapped_sample_is_refused(self):
        voice.enroll("toi", self.sample, "Tôi", None)
        (self.root / "voices/toi/sample.wav").write_bytes(b"giong nguoi khac")
        with self.assertRaisesRegex(VoiceError, "đã bị thay"):
            voice.speaker("toi")

    def test_bad_input_leaves_nothing_behind(self):
        empty = self.root / "trong.txt"
        empty.touch()
        for name, owner, consent, length, volume, message in (
            ("../ra-ngoai", "A", None, 10, "-20", "Mã giọng"),
            ("Tôi", "A", None, 10, "-20", "Mã giọng"),
            ("a" * 41, "A", None, 10, "-20", "Mã giọng"),
            ("toi", "  ", None, 10, "-20", "tên chủ giọng"),
            ("toi", "A", empty, 10, "-20", "đồng ý"),
            ("toi", "A", self.root / "khong-co.txt", 10, "-20", "đồng ý"),
            ("toi", "A", None, 2.9, "-20", "2.9 giây"),
            ("toi", "A", None, 60.1, "-20", "60.1 giây"),
            ("toi", "A", None, 10, "-inf", "im lặng"),
        ):
            self.length, self.volume = length, f"mean_volume: {volume} dB"
            with self.subTest(message=message, name=name), self.assertRaisesRegex(VoiceError, message):
                voice.enroll(name, self.sample, owner, consent)
        self.assertFalse((self.root / "voices").exists())

    def test_command_line_demands_a_statement_of_consent(self):
        command = ["voice", "enroll", "toi", "--sample", str(self.sample), "--owner", "A"]
        with (
            patch.object(sys, "argv", command),
            redirect_stderr(StringIO()) as said,
            self.assertRaises(SystemExit),
        ):
            voice.main()
        self.assertIn("--consent", said.getvalue())


class NarrationTests(unittest.TestCase):
    def narrate(self, errors):
        """`errors` maps a job to the error rate of each attempt."""
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        seeds = []

        def speak(jobs, _device):
            for job in jobs:
                seeds.append((job["id"], job["seed"]))
                Path(job["out"]).write_text(job["out"], encoding="utf-8")
                yield {"id": job["id"], "out": job["out"], "duration": 1.0}

        def perform(_task, jobs, _device, _need):
            for job in jobs:
                attempt = int(Path(job["wav"]).stem.split("-")[1])
                yield {"id": job["id"], "heard": "", "errors": errors[job["id"]][attempt], "words": []}

        jobs = [
            {"id": name, "voice": "v", "sentences": ["a"], "out": str(Path(folder.name) / f"{name}.wav")}
            for name in errors
        ]
        with patch.object(voice, "speak", speak), patch.object(voice, "perform", perform):
            checked = list(voice.narrate(jobs, "vi"))[-1]["checked"]
        kept = {name: Path(take["out"]).read_text(encoding="utf-8")[-5] for name, take in checked.items()}
        return checked, seeds, kept

    def test_only_wrong_readings_are_read_again(self):
        checked, seeds, kept = self.narrate({"a": [0.0], "b": [0.5, 0.05]})
        self.assertEqual(seeds, [("a", 7), ("b", 7), ("b", 8)])
        self.assertEqual(kept, {"a": "0", "b": "1"})
        self.assertEqual(checked["b"]["errors"], 0.05)

    def test_expression_tags_stay_out_of_captions(self):
        heard = []

        def speak(jobs, _device):
            for job in jobs:
                Path(job["out"]).touch()
                yield {"id": job["id"], "out": job["out"]}

        def perform(_task, jobs, _device, _need):
            heard.extend(job["text"] for job in jobs)
            yield {"id": "a", "heard": "", "errors": 0.0, "words": []}

        with (
            tempfile.TemporaryDirectory() as folder,
            patch.object(voice, "speak", speak),
            patch.object(voice, "perform", perform),
        ):
            job = {
                "id": "a",
                "voice": "v",
                "sentences": ["Xong! [cười] Bạn thử nhé."],
                "out": f"{folder}/a.wav",
            }
            list(voice.narrate([job], "vi"))
        self.assertEqual(heard[0].split(), "Xong! Bạn thử nhé.".split())

    def test_the_best_of_three_wins_when_none_is_clean(self):
        checked, seeds, kept = self.narrate({"a": [0.6, 0.3, 0.4]})
        self.assertEqual(len(seeds), voice.ATTEMPTS)
        self.assertEqual((checked["a"]["errors"], kept["a"]), (0.3, "1"))


class ReadTests(unittest.TestCase):
    def test_reading_reports_progress_and_only_the_finished_file(self):
        with tempfile.TemporaryDirectory() as folder:
            out = Path(folder) / "doc.mp3"

            def speak(jobs, _device):
                yield {"device": "cpu", "reason": "thử"}
                for n in (1, 2):
                    yield {"job": "doc", "said": n, "of": 2}
                yield {"id": "doc", "out": jobs[0]["out"], "duration": 3.0, "sentences": []}

            with (
                patch.object(voice, "speak", speak),
                patch.object(voice, "publish") as publish,
            ):
                lines = list(voice.read("Một. Hai.", "v", out))
            self.assertEqual([line.get("progress") for line in lines], [None, 0.5, 1.0, None])
            self.assertEqual(lines[-1], {"file": str(out), "duration": 3.0})
            publish.assert_called_once()

    def test_limits(self):
        for text, message in (("  ", "Chưa có nội dung"), ("a" * (voice.MOST_TEXT + 1), "tối đa")):
            with self.assertRaisesRegex(VoiceError, message):
                list(voice.read(text, "v", Path("a.mp3")))


class TimingTests(unittest.TestCase):
    def heard(self, *words):
        return [{"text": text, "timestamp": (start, end)} for text, start, end in words]

    def test_words_heard_differently_share_the_gap(self):
        timed = voice_worker.timed(
            "Nhấn Ctrl+L, rồi dán.",
            self.heard(
                (" nhấn", 0.0, 0.4),
                (" control", 0.5, 0.9),
                (" lờ", 0.9, 1.2),
                (" rồi", 1.3, 1.5),
                (" dán", 1.5, 1.9),
            ),
            2.0,
        )
        self.assertEqual([word["text"] for word in timed], ["Nhấn", "Ctrl+L,", "rồi", "dán."])
        self.assertEqual((timed[1]["start"], timed[1]["duration"]), (0.4, 0.9))

    def test_tone_placement_is_not_a_reading_error(self):
        for new, old in (("xoá", "xóa"), ("Khoẻ,", "khỏe"), ("thuỷ", "thủy"), ("hoạ", "họa")):
            self.assertEqual(voice_worker.alike(new), voice_worker.alike(old))
        for one, other in (("xoá", "xoà"), ("tệp", "tiệp"), ("dấu", "giấu"), ("ma", "mà"), ("mơ", "mo")):
            self.assertNotEqual(voice_worker.alike(one), voice_worker.alike(other))

    def test_every_word_has_a_time_even_when_nothing_was_heard(self):
        timed = voice_worker.timed("một hai ba", [], 3.0)
        self.assertEqual(len(timed), 3)
        self.assertEqual(timed[0]["start"], 0.0)
        self.assertAlmostEqual(timed[-1]["start"] + timed[-1]["duration"], 3.0, places=2)

    def test_english_shortcuts_are_not_read_with_a_vietnamese_plus(self):
        words = {"Ctrl": "control"}
        read = voice_worker.readings("Press Ctrl+L, or Ctrl+Shift+N.", words, "en")
        self.assertEqual((read["Ctrl+L"], read["Ctrl+Shift+N"]), ("control L", "control Shift N"))
        self.assertEqual(voice_worker.readings("Nhấn Ctrl+L.", words, "vi"), words)

    def test_open_ended_last_word(self):
        timed = voice_worker.timed("xong", self.heard((" xong", 1.0, None)), 1.5)
        self.assertEqual(timed, [{"text": "xong", "start": 1.0, "duration": 0.2}])


class PinTests(unittest.TestCase):
    def test_models_are_pinned_by_commit_and_hash(self):
        pinned = json.loads(setup_voice.MODELS.read_text(encoding="utf-8"))
        self.assertEqual(len(pinned), 4)
        for repo, model in pinned.items():
            self.assertRegex(model["revision"], r"^[0-9a-f]{40}$", repo)
            for name, file in model["files"].items():
                self.assertRegex(file["hash"], r"^(sha256:[0-9a-f]{64}|git:[0-9a-f]{40})$", name)
                self.assertNotIn("..", name)

    def test_a_changed_file_does_not_match(self):
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "a.txt"
            path.write_bytes(b"hello\n")
            git = "git:ce013625030ba8dba906f756967f9e9ca394464a"
            sha = "sha256:5891b5b522d5df086d0ff0b110fbd9d21bb4fc7163af34d08286a2e846f6be03"
            self.assertTrue(setup_voice.matches(path, 6, git))
            self.assertTrue(setup_voice.matches(path, 6, sha))
            path.write_bytes(b"hellO\n")
            self.assertFalse(setup_voice.matches(path, 6, git))
            self.assertFalse(setup_voice.matches(path, 6, sha))

    def test_packages_are_locked_by_hash(self):
        lock = setup_voice.LOCK.read_text(encoding="utf-8")
        for name in ("vieneu", "torch", "transformers"):
            self.assertTrue(re.search(rf"^{name}==[^\n]*\\\n\s+--hash=sha256:", lock, re.M), name)

    def test_the_unused_web_interface_stays_out(self):
        lock = setup_voice.LOCK.read_text(encoding="utf-8")
        for name in ("gradio", "pillow", "fastapi"):
            self.assertNotRegex(lock, rf"(?m)^{name}==")

    def test_no_model_file_can_run_code_when_loaded(self):
        for model in json.loads(setup_voice.MODELS.read_text(encoding="utf-8")).values():
            for name in model["files"]:
                self.assertNotIn(Path(name).suffix, {".bin", ".pt", ".pth", ".pkl", ".ckpt"}, name)

    def test_shipped_pronunciations_are_words(self):
        table = json.loads(voice.WORDS.read_text(encoding="utf-8"))
        self.assertTrue(table)
        for written, said in table.items():
            self.assertTrue(written.strip() and re.search(r"\w", said), written)


if __name__ == "__main__":
    unittest.main()
