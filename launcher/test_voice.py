"""Voice rules that must hold without a GPU, a model or FFmpeg: consent, device choice, retries, timing."""

import hashlib
import importlib
import io
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import unittest
import wave
import zipfile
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
    def test_unavailable_cuda_before_loading_models(self):
        torch = MagicMock()
        torch.cuda.is_available.return_value = False
        with patch.dict(sys.modules, {"torch": torch}), patch.object(voice_worker, "reader") as reader:
            self.assertEqual(
                list(voice_worker.run({"device": "gpu", "task": "read", "jobs": []})),
                [{"cuda_unavailable": True}],
            )
            reader.assert_not_called()

    def test_auto_retries_on_cpu_when_driver_cannot_load_cuda(self):
        jobs = [{"id": "1"}]
        for task in ("read", "listen"):
            with self.subTest(task=task), patch.object(voice, "free_vram", return_value=6000):
                with patch.object(
                    voice, "worker", side_effect=[[{"cuda_unavailable": True}], jobs]
                ) as worker:
                    result = list(voice.perform(task, jobs))
                    self.assertEqual([call.args[1] for call in worker.call_args_list], ["gpu", "cpu"])
                    self.assertEqual(result[-2]["device"], "cpu")
                    self.assertEqual(result[-1], jobs[0])
                with patch.object(voice, "worker", return_value=[{"cuda_unavailable": True}]):
                    with self.assertRaisesRegex(VoiceError, "CUDA"):
                        list(voice.perform(task, jobs, "gpu"))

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
            ("seconds", lambda path: self.length if path == self.sample else self.kept),
            ("presets", lambda: [{"id": "Ngọc Huyền", "about": ""}]),
        ):
            patcher = patch.object(voice, name, value)
            patcher.start()
            self.addCleanup(patcher.stop)
        self.length, self.kept = 10.0, 8.5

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
        self.length, self.volume, self.kept = 10, "mean_volume: -20 dB", 1.0
        with self.assertRaisesRegex(VoiceError, "chỉ còn 1.0 giây"):
            voice.enroll("toi", self.sample, "Tôi", None)
        self.assertFalse((self.root / "voices").exists())

    def test_stopping_midway_never_leaves_the_sample_in_the_collection(self):
        proof = self.root / "dong-y.txt"
        proof.write_text("đồng ý", encoding="utf-8")
        with (
            patch.object(shutil, "copyfile", side_effect=KeyboardInterrupt),
            self.assertRaises(KeyboardInterrupt),
        ):
            voice.enroll("chi-lan", self.sample, "Nguyễn Lan", proof)
        self.assertFalse((self.root / "voices").exists())

    def test_a_temporary_folder_on_another_drive_still_works(self):
        real = Path.rename

        def rename(path, target):
            if path.parent.parent != self.root / "voices":
                raise OSError(18, "khác ổ đĩa")
            return real(path, target)

        with patch.object(Path, "rename", rename):
            voice.enroll("toi", self.sample, "Tôi", None)
        self.assertEqual([path.name for path in (self.root / "voices").iterdir()], ["toi"])
        self.assertIn("sample", voice.speaker("toi"))

    def test_leftovers_of_a_killed_run_are_removed(self):
        voice.enroll("toi", self.sample, "Tôi", None)
        old, new = self.root / "voices/.tao-cu", self.root / "voices/.tao-moi"
        for folder in (old, new):
            folder.mkdir()
            (folder / "sample.wav").write_bytes(b"giong")
        os.utime(old, (0, 0))
        voice.forget("toi")
        # Lượt khác có thể đang tạo giọng, nên chỉ dọn phần đã cũ.
        self.assertEqual([path.name for path in (self.root / "voices").iterdir()], [".tao-moi"])

    def test_a_damaged_profile_can_still_be_forgotten(self):
        voice.enroll("toi", self.sample, "Tôi", None)
        (self.root / "voices/toi/profile.json").unlink()
        voice.forget("toi")
        self.assertEqual(list((self.root / "voices").iterdir()), [])

    def test_a_failed_withdrawal_loses_nothing(self):
        proof = self.root / "dong-y.txt"
        proof.write_text("đồng ý", encoding="utf-8")
        voice.enroll("chi-lan", self.sample, "Nguyễn Lan", proof)
        folder = self.root / "voices/chi-lan"
        before = {path.name: path.read_bytes() for path in folder.iterdir()}
        with (
            patch.object(Path, "rename", side_effect=PermissionError(13, "đang mở")),
            self.assertRaisesRegex(VoiceError, "đang phát hoặc đang mở"),
        ):
            voice.forget("chi-lan")
        self.assertEqual({path.name: path.read_bytes() for path in folder.iterdir()}, before)

    @unittest.skipUnless(sys.platform == "win32", "chỉ Windows khoá tệp đang mở")
    def test_a_voice_being_played_is_kept_whole(self):
        voice.enroll("toi", self.sample, "Tôi", None)
        folder = self.root / "voices/toi"
        (folder / "nghe-thu-1.mp3").write_bytes(b"am thanh")
        before = {path.name for path in folder.iterdir()}
        with (
            (folder / "sample.wav").open("rb"),
            self.assertRaisesRegex(VoiceError, "đang phát hoặc đang mở"),
        ):
            voice.forget("toi")
        self.assertEqual({path.name for path in folder.iterdir()}, before)
        voice.forget("toi")
        self.assertEqual(list((self.root / "voices").iterdir()), [])

    def test_what_a_withdrawal_could_not_delete_is_reported_hidden_and_swept(self):
        voice.enroll("toi", self.sample, "Tôi", None)
        with (
            patch.object(shutil, "rmtree", side_effect=PermissionError(13, "đang mở")),
            self.assertRaisesRegex(VoiceError, "chưa xoá hết"),
        ):
            voice.forget("toi")
        self.assertEqual(voice.profiles(), [])
        with self.assertRaisesRegex(VoiceError, "Không có giọng"):
            voice.speaker("toi")
        self.assertEqual(len(list((self.root / "voices").iterdir())), 1)
        voice.sweep()
        self.assertEqual(list((self.root / "voices").iterdir()), [])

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


class WorkerTests(unittest.TestCase):
    def test_model_code_runs_from_a_new_empty_folder_each_time(self):
        with tempfile.TemporaryDirectory() as folder:
            script = Path(folder) / "worker.py"
            script.write_text(
                "import json, os, sys\n"
                "sys.stdin.read()\n"
                "cache = os.environ['HF_MODULES_CACHE']\n"
                "print(json.dumps({'cache': cache, 'inside': os.listdir(cache)}))\n"
                "open(os.path.join(cache, 'ma.py'), 'w').close()\n",
                encoding="utf-8",
            )
            with (
                patch.object(voice, "PYTHON", Path(sys.executable)),
                patch.object(voice, "WORKER", script),
                patch.object(voice, "HOME", Path(folder)),
                patch.dict(os.environ, {"HF_MODULES_CACHE": "cua-nguoi-khac"}),
            ):
                seen = [line for _ in range(2) for line in voice.worker("read", "cpu", [])]
        self.assertEqual([line["inside"] for line in seen], [[], []])
        self.assertNotEqual(seen[0]["cache"], seen[1]["cache"])
        self.assertFalse(Path(seen[0]["cache"]).exists())


class ReadTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)

    def sound(self, path, seconds, value=1000):
        with wave.open(str(path), "wb") as made:
            made.setparams((1, 2, 48_000, 0, "NONE", ""))
            made.writeframes(value.to_bytes(2, "little", signed=True) * round(seconds * 48_000))

    def speak(self, jobs, _device):
        yield {"device": "cpu", "reason": "thử"}
        for job in jobs:
            count = len(job["sentences"])
            for n in range(1, count + 1):
                yield {"job": job["id"], "said": n, "of": count}
            self.sound(job["out"], 1.5)
            marks = [
                {"text": text, "start": 0.5 * n, "duration": 0.4} for n, text in enumerate(job["sentences"])
            ]
            yield {"id": job["id"], "out": job["out"], "duration": 1.5, "sentences": marks}

    def test_reading_reports_progress_and_only_the_finished_file(self):
        out = self.root / "doc.mp3"
        with patch.object(voice, "speak", self.speak), patch.object(voice, "publish") as publish:
            lines = list(voice.read("Một. Hai.", "v", out))
        self.assertEqual([line.get("progress") for line in lines], [None, 0.5, 1.0, None])
        self.assertEqual(lines[-1], {"file": str(out), "duration": 1.5})
        publish.assert_called_once()

    def test_a_long_text_is_checked_passage_by_passage(self):
        text = " ".join(f"Đây là câu số {n} trong một văn bản dài." for n in range(60))
        read = []

        def speak(jobs, device):
            read.append([job["id"] for job in jobs])
            yield from self.speak(jobs, device)

        def perform(_task, jobs, _device, _need):
            for job in jobs:
                # Đoạn thứ hai sai ở lần đọc đầu.
                wrong = 0.5 if Path(job["wav"]).name == "1-0.wav" else 0.0
                yield {"id": job["id"], "heard": "nghe", "errors": wrong, "words": [{}] * 10}

        with (
            patch.object(voice, "speak", speak),
            patch.object(voice, "perform", perform),
            patch.object(voice, "publish") as publish,
        ):
            lines = list(voice.read(text, "v", self.root / "dai.mp3", check="vi"))
        groups = voice.passages(voice.sentences(text))
        self.assertGreater(len(groups), 2)
        self.assertTrue(all(sum(map(len, group)) <= voice.PASSAGE for group in groups))
        self.assertEqual(read, [[str(n) for n in range(len(groups))], ["1"]])
        shares = [line["progress"] for line in lines if "progress" in line]
        self.assertEqual(shares, sorted(shares))
        self.assertLess(shares[-1], 1)
        length = round(1.5 * len(groups) + voice.PAUSE * (len(groups) - 1), 3)
        self.assertEqual((lines[-1]["duration"], lines[-1]["errors"]), (length, 0.0))
        marks = publish.call_args.args[3]["sentences"]
        self.assertEqual([mark["text"] for mark in marks], voice.sentences(text))
        self.assertAlmostEqual(marks[len(groups[0])]["start"], 1.5 + voice.PAUSE, places=3)

    def test_passages_keep_every_sentence_in_order(self):
        long = "a" * (voice.PASSAGE + 50)
        self.assertEqual(voice.passages(["một", long, "hai"]), [["một"], [long], ["hai"]])
        self.assertEqual(voice.passages(["một", "hai"]), [["một", "hai"]])

    def test_errors_weigh_by_length(self):
        for name in ("a", "b"):
            self.sound(self.root / f"{name}.wav", 0.5)
        takes = [
            {"out": self.root / "a.wav", "sentences": [], "heard": "x", "errors": 0.1, "words": [{}] * 90},
            {"out": self.root / "b.wav", "sentences": [], "heard": "y", "errors": 1.0, "words": [{}] * 10},
        ]
        whole = voice.join(takes, self.root / "ca.wav")
        self.assertEqual(whole["errors"], 0.19)
        # Tỷ lệ chung thấp vẫn chỉ ra được đoạn hỏng hẳn nằm ở đâu.
        self.assertEqual(whole["passages"], [{"start": 0.0, "errors": 0.1}, {"start": 0.82, "errors": 1.0}])

    def test_a_stopped_encoder_leaves_no_file(self):
        out = self.root / "ra/doc.mp3"
        out.parent.mkdir()

        def ffmpeg(*args):
            Path(args[-1]).write_bytes(b"do dang")
            raise KeyboardInterrupt

        with (
            patch.object(voice, "speak", self.speak),
            patch.object(voice, "ffmpeg", ffmpeg),
            self.assertRaises(KeyboardInterrupt),
        ):
            list(voice.read("Một câu.", "v", out))
        self.assertEqual(list(out.parent.iterdir()), [])

    def test_a_finished_reading_has_its_record_and_may_be_made_again(self):
        out = self.root / "doc.mp3"
        with (
            patch.object(voice, "speak", self.speak),
            patch.object(voice, "ffmpeg", lambda *args: Path(args[-1]).write_bytes(b"am thanh")),
        ):
            list(voice.read("Một câu.", "v", out))
            list(voice.read("Một câu.", "v", out))
        record = json.loads((self.root / "doc.mp3.json").read_text(encoding="utf-8"))
        self.assertTrue(record["ai_generated"])
        self.assertEqual(record["files"], {"doc.mp3": voice.digest(out)})
        self.assertEqual({path.name for path in self.root.iterdir()}, {"doc.mp3", "doc.mp3.json"})

    def test_a_recording_of_the_user_is_never_replaced(self):
        out = self.root / "ghi-am.wav"
        out.write_bytes(b"cua nguoi dung")
        with self.assertRaisesRegex(VoiceError, "Đã có tệp ghi-am.wav"):
            list(voice.read("Một câu.", "v", out))
        self.assertEqual(out.read_bytes(), b"cua nguoi dung")

    def deliver(self, text, *names):
        folder = self.root / "tam"
        folder.mkdir(exist_ok=True)
        (folder / "chinh").write_text(text, encoding="utf-8")
        (folder / "kem").write_text(text + " kèm", encoding="utf-8")
        out, beside = (self.root / name for name in names)
        voice.deliver(folder / "chinh", out, {"voice": "v"}, {beside: folder / "kem"})
        return out, beside

    def test_delivery_leaves_unrelated_temporary_names_alone(self):
        for name in ("a.mp3", "a.mp4"):
            other = self.root / (".xmcp-" + name)
            other.write_bytes(b"private")
            self.deliver("một", name, name + ".srt")
            self.assertEqual(other.read_bytes(), b"private")

    def test_interrupted_copy_removes_only_its_own_files(self):
        other = self.root / ".xmcp-a.mp4"
        other.write_bytes(b"private")
        active = self.root / ".xe-export-other"
        active.mkdir()
        (active / "a.mp4").write_bytes(b"active")
        with (
            patch.object(shutil, "copyfile", side_effect=KeyboardInterrupt),
            self.assertRaises(KeyboardInterrupt),
        ):
            self.deliver("một", "a.mp4", "a.srt")
        self.assertEqual(other.read_bytes(), b"private")
        self.assertEqual((active / "a.mp4").read_bytes(), b"active")
        self.assertEqual(list(self.root.glob(".xe-export-*")), [active])

    def test_conflict_during_copy_keeps_new_or_edited_output(self):
        out = self.root / "a.mp4"
        copy = shutil.copyfile

        def edit(source, target):
            out.write_bytes(b"user")
            return copy(source, target)

        for existing in (False, True):
            if existing:
                out.unlink()
                self.deliver("old", "a.mp4", "a.srt")
            with self.subTest(existing=existing), patch.object(shutil, "copyfile", edit):
                with self.assertRaises(VoiceError):
                    self.deliver("new", "a.mp4", "a.srt")
                self.assertEqual(out.read_bytes(), b"user")

    def test_desktop_stage_is_exclusive(self):
        stage = self.root / (".xe-export-" + "a" * 32)
        stage.mkdir()
        busy = stage / "a.mp4"
        busy.write_bytes(b"busy")
        with patch.dict(os.environ, XE_EXPORT_STAGE=stage.name):
            with self.assertRaises(VoiceError):
                self.deliver("new", "a.mp4", "a.srt")
            self.assertEqual(busy.read_bytes(), b"busy")
            busy.unlink()
            stage.rmdir()
            self.deliver("new", "a.mp4", "a.srt")
            self.assertFalse(stage.exists())

    def test_failure_at_each_step_restores_all_files(self):
        names = ("a.mp4", "a.srt")
        self.deliver("old", *names)
        before = {p: p.read_bytes() for p in self.root.glob("a.*")}
        publish = voice._publish

        def fail(src, dst):
            if dst == blocked and src.parent.name != "old":
                raise PermissionError("locked")
            return publish(src, dst)

        for blocked in before:
            with self.subTest(blocked=blocked):
                with patch.object(voice, "_publish", fail), self.assertRaises(VoiceError):
                    self.deliver("new", *names)
                self.assertEqual({p: p.read_bytes() for p in self.root.glob("a.*")}, before)
                self.assertFalse(list(self.root.glob(".xe-export-*")))
        self.deliver("retry", *names)

    def test_new_file_at_publish_keeps_both_user_file_and_recovery_copy(self):
        names = ("a.mp4", "a.srt")
        out, side = self.deliver("old", *names)
        publish = voice._publish

        def race(src, dst):
            if dst == out and src.parent.name != "old":
                dst.write_bytes(b"user")
            return publish(src, dst)

        with patch.object(voice, "_publish", race), self.assertRaises(VoiceError) as error:
            self.deliver("new", *names)
        (saved,) = self.root.glob(".xe-export-*")
        self.assertIn(str(saved), str(error.exception))
        self.assertEqual((saved / "old" / out.name).read_bytes(), b"old")
        self.assertEqual(out.read_bytes(), b"user")
        self.assertEqual(side.read_text(encoding="utf-8"), "old kèm")

    def test_only_unchanged_files_of_our_own_are_replaced(self):
        names = ("a.mp4", "a.srt")
        out, beside = self.deliver("một", *names)
        self.deliver("hai", *names)
        self.assertEqual(
            (out.read_text(encoding="utf-8"), beside.read_text(encoding="utf-8")), ("hai", "hai kèm")
        )
        for path in (out, beside):
            kept = path.read_bytes()
            path.write_bytes(b"da sua tay")
            with self.assertRaisesRegex(VoiceError, f"Đã có tệp {path.name}"):
                self.deliver("ba", *names)
            self.assertEqual(path.read_bytes(), b"da sua tay")
            path.write_bytes(kept)

    def test_a_record_that_is_not_ours_protects_everything(self):
        out, record = self.root / "x.mp4", self.root / "x.mp4.json"
        for other in (
            "{}",
            "[]",
            "khong phai json",
            '{"ai_generated": true}',
            '{"ai_generated": true, "files": 7}',
        ):
            record.write_text(other, encoding="utf-8")
            with self.subTest(record=other), self.assertRaisesRegex(VoiceError, "Đã có tệp x.mp4.json"):
                voice.fresh(out)

    def test_a_failure_midway_changes_nothing(self):
        names = ("a.mp4", "a.srt")
        self.deliver("một", *names)
        before = {path.name: path.read_bytes() for path in self.root.glob("a.*")}
        copy = shutil.copyfile

        def full(source, target):
            if Path(target).name == "a.mp4":
                copy(source, target)
                raise OSError(28, "hết chỗ")
            return copy(source, target)

        with (
            patch.object(shutil, "copyfile", full),
            self.assertRaisesRegex(VoiceError, "Không ghi được a.mp4"),
        ):
            self.deliver("hai", *names)
        self.assertEqual(
            {path.name: path.read_bytes() for path in self.root.iterdir() if path.is_file()}, before
        )

    def test_a_read_only_file_changes_nothing(self):
        names = ("a.mp4", "a.srt")
        for path in self.deliver("một", *names):
            before = {found.name: found.read_bytes() for found in self.root.glob("a.*")}
            path.chmod(0o444)
            with (
                self.subTest(path=path.name),
                self.assertRaisesRegex(VoiceError, f"Không ghi được {path.name}"),
            ):
                self.deliver("hai", *names)
            path.chmod(0o644)
            found = {found.name: found.read_bytes() for found in self.root.iterdir() if found.is_file()}
            self.assertEqual(found, before)

    def test_other_files_in_the_folder_are_left_alone(self):
        folder = self.root / ".tao-nhap"
        folder.mkdir()
        (folder / "ghi-chu.txt").write_text("của người dùng", encoding="utf-8")
        for path in (folder / "ghi-chu.txt", folder):
            os.utime(path, (0, 0))
        self.deliver("một", "a.mp4", "a.srt")
        self.assertTrue((folder / "ghi-chu.txt").is_file())

    @unittest.skipUnless(sys.platform == "win32", "Windows không phân biệt chữ hoa trong tên tệp")
    def test_the_same_name_in_capitals_is_the_same_file(self):
        self.deliver("một", "a.mp4", "a.srt")
        out, _ = self.deliver("hai", "A.mp4", "A.srt")
        self.assertEqual(out.read_text(encoding="utf-8"), "hai")

    @unittest.skipUnless(sys.platform == "win32", "chỉ Windows khoá tệp đang mở")
    def test_a_file_open_elsewhere_changes_nothing(self):
        names = ("a.mp4", "a.srt")
        out, _ = self.deliver("một", *names)
        before = {path.name: path.read_bytes() for path in self.root.glob("a.*")}
        with out.open("rb"), self.assertRaisesRegex(VoiceError, "Không ghi được a.mp4. Tệp có thể"):
            self.deliver("hai", *names)
        self.assertEqual(
            {path.name: path.read_bytes() for path in self.root.iterdir() if path.is_file()}, before
        )

    def test_a_broken_trial_is_made_again(self):
        def ffmpeg(*args):
            Path(args[-1]).write_bytes(b"am thanh")

        with (
            patch.object(voice, "HOME", self.root),
            patch.object(voice, "speaker", return_value={"voice": "v"}),
            patch.object(voice, "speak", self.speak),
            patch.object(voice, "ffmpeg", ffmpeg),
        ):
            made = Path(list(voice.trial("v"))[-1]["file"])
            made.write_bytes(b"")
            list(voice.trial("v"))
            self.assertEqual(made.read_bytes(), b"am thanh")
            # Đã có bản nghe thử thì không đọc lại.
            self.assertEqual(list(voice.trial("v")), [{"file": str(made)}])

    def test_limits(self):
        for text, name, message in (
            ("  ", "a.mp3", "Chưa có nội dung"),
            ("a" * (voice.MOST_TEXT + 1), "a.mp3", "tối đa"),
            ("Một câu.", "a.ogg", "phải là .wav"),
        ):
            with self.assertRaisesRegex(VoiceError, message):
                list(voice.read(text, "v", self.root / name))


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

    def test_any_pipe_size_and_units_written_against_the_number(self):
        words = {"m3/h": "mét khối trên giờ", "m/s": "mét trên giây", "DN50": "phi sáu mươi"}
        text = "Ống DN400, DN 25, DN50, PN16; 5m3/h, 1.200,5m/s, 7 m3/h, xDN40."
        found = {
            key: said for key, said in voice_worker.readings(text, words, "vi").items() if key not in words
        }
        self.assertEqual(
            found,
            {
                "DN400": "đê en 400",
                "DN 25": "đê en 25",
                "PN16": "pê en 16",
                "5m3/h": "5 mét khối trên giờ",
                "1.200,5m/s": "1.200,5 mét trên giây",
            },
        )
        # Từ điển của người dùng thắng quy tắc chung.
        self.assertEqual(voice_worker.readings(text, words, "vi")["DN50"], "phi sáu mươi")
        self.assertEqual(voice_worker.readings("DN40", {}, "vi"), {"DN40": "đê en 40"})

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
        for name in (
            "vieneu",
            "torch",
            "torchaudio",
            "transformers",
            "cuda-pathfinder",
            "cuda-toolkit",
            "nvidia-cudnn-cu13",
            "nvidia-cusparselt-cu13",
            "nvidia-cuda-runtime",
        ):
            self.assertTrue(re.search(rf"^{name}==[^\n]*\\\n\s+--hash=sha256:", lock, re.M), name)

    def test_windows_cuda_pins_match_the_installer(self):
        lock = setup_voice.LOCK.read_text(encoding="utf-8")
        source = (setup_voice.REQUIREMENTS / "voice.in").read_text(encoding="utf-8")
        for name in ("torch", "torchaudio"):
            pin = re.search(rf"^{name}==([0-9.]+)\+(cu\d+)$", source, re.M)
            self.assertIsNotNone(pin)
            self.assertIn(pin[0] + " ", lock)
            self.assertEqual(pin[2], setup_voice.CUDA_INDEX)
            if name == "torch":
                self.assertGreaterEqual(tuple(map(int, pin[1].split("."))), (2, 13, 0))

    def test_the_unused_web_interface_stays_out(self):
        lock = setup_voice.LOCK.read_text(encoding="utf-8")
        for name in ("gradio", "pillow", "fastapi"):
            self.assertNotRegex(lock, rf"(?m)^{name}==")

    def test_an_old_or_changed_installation_is_refused(self):
        with tempfile.TemporaryDirectory() as folder:
            home = Path(folder)
            code = b"print(1)"
            blob = hashlib.sha1(b"blob 8\0" + code, usedforsecurity=False).hexdigest()
            models = home / "models.json"
            models.write_text(
                json.dumps(
                    {"a/b": {"revision": "r1", "files": {"m.py": {"size": 8, "hash": f"git:{blob}"}}}}
                ),
                encoding="utf-8",
            )
            snapshot = home / "models/hub/models--a--b/snapshots/r1"
            for path, content in (
                (home / "python.exe", b""),
                (home / "ffmpeg.exe", b"fake"),
                (home / "ffprobe.exe", b"fake"),
                (home / "goi.txt", f"{setup_voice.FFMPEG[1]} 4 4".encode()),
                (home / "khoa.txt", setup_voice.lock_id().encode()),
                (home / "models/hub/models--a--b/refs/main", b"r1"),
                (snapshot / "m.py", code),
            ):
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_bytes(content)
            with (
                patch.object(setup_voice, "HOME", home),
                patch.object(voice, "MODELS", models),
                patch.object(voice, "PYTHON", home / "python.exe"),
                patch.object(voice, "FFMPEG", home / "ffmpeg.exe"),
                patch.object(voice, "INSTALLED", home / "khoa.txt"),
            ):
                voice.require()
                (snapshot / "m.py").write_bytes(b"print(2)")
                with self.assertRaisesRegex(VoiceError, "m.py của model đã bị thay đổi"):
                    voice.require()
                for path in (home / "khoa.txt", home / "models/hub/models--a--b/refs/main"):
                    kept = path.read_bytes()
                    path.write_bytes(b"ban cu")
                    with self.assertRaisesRegex(VoiceError, "đã cũ"):
                        voice.require()
                    path.write_bytes(kept)

    def test_an_interrupted_ffmpeg_is_installed_again(self):
        box = io.BytesIO()
        with zipfile.ZipFile(box, "w") as made:
            for name in ("ffmpeg.exe", "ffprobe.exe", "LICENSE"):
                made.writestr(f"ban/bin/{name}", f"day du {name}")
        source = ("https://example.invalid/a.zip", hashlib.sha256(box.getvalue()).hexdigest())

        with (
            tempfile.TemporaryDirectory() as folder,
            patch.object(setup_voice, "HOME", Path(folder)),
            patch.object(setup_voice, "FFMPEG", source),
            patch("urllib.request.urlopen", side_effect=lambda *_, **__: io.BytesIO(box.getvalue())) as fetch,
        ):
            made = Path(folder) / "ffmpeg"
            made.mkdir()
            # Bản cụt do lượt cài cũ để lại, đủ tên tệp nhưng thiếu ruột.
            for name in ("ffmpeg.exe", "ffprobe.exe"):
                (made / name).write_bytes(b"cut")
            write = Path.write_bytes

            def torn(path, data):
                write(path, data[:3])
                raise KeyboardInterrupt

            with patch.object(Path, "write_bytes", torn), self.assertRaises(KeyboardInterrupt):
                setup_voice.ffmpeg()
            # Bị dừng giữa chừng thì tệp đang dùng còn nguyên như trước.
            self.assertEqual(
                [(made / name).read_bytes() for name in ("ffmpeg.exe", "ffprobe.exe")], [b"cut"] * 2
            )
            for _ in range(2):
                setup_voice.ffmpeg()
                for name in ("ffmpeg.exe", "ffprobe.exe", "LICENSE"):
                    self.assertEqual((made / name).read_text(encoding="utf-8"), f"day du {name}")
            self.assertEqual(fetch.call_count, 2)
            for name in ("ffmpeg.exe", "ffprobe.exe"):
                (made / name).write_bytes(b"cut")
                self.assertFalse(setup_voice.ffmpeg_ready(made))
                setup_voice.ffmpeg()
                self.assertTrue(setup_voice.ffmpeg_ready(made))
            self.assertEqual(fetch.call_count, 4)
            self.assertEqual([*made.glob("*.part"), *made.glob("*.zip")], [])

    def test_model_weights_are_never_pickles(self):
        for model in json.loads(setup_voice.MODELS.read_text(encoding="utf-8")).values():
            for name in model["files"]:
                self.assertNotIn(Path(name).suffix, {".bin", ".pt", ".pth", ".pkl", ".ckpt"}, name)

    def test_own_words_are_kept_and_win_over_the_shipped_ones(self):
        with tempfile.TemporaryDirectory() as folder, patch.object(voice, "HOME", Path(folder) / "voice"):
            shipped = voice.words()["BOQ"]
            self.assertEqual(
                voice.teach("  BOQ ", "bảng  khối\nlượng"), {"word": "BOQ", "say": "bảng khối lượng"}
            )
            voice.teach("Bảo An", "bảo an")
            self.assertEqual(voice.words()["BOQ"], "bảng khối lượng")
            self.assertEqual(set(voice.own_words()), {"BOQ", "Bảo An"})
            voice.unteach("BOQ")
            self.assertEqual(voice.words()["BOQ"], shipped)
            with self.assertRaisesRegex(VoiceError, "không có “BOQ”"):
                voice.unteach("BOQ")
            self.assertEqual({path.name for path in voice.HOME.iterdir()}, {"words.json", "words.lock"})

    def test_second_studio_reads_the_dictionary_after_the_first_writer_finishes(self):
        child = """
import sys
from pathlib import Path
from launcher import voice
voice.HOME = Path(sys.argv[1])
print("ready", flush=True)
input()
voice.unteach("BOQ")
voice.teach("BIM", "model")
"""
        with tempfile.TemporaryDirectory() as folder, patch.object(voice, "HOME", Path(folder)):
            voice.teach("BOQ", "quantity")
            with subprocess.Popen(  # noqa: S603 - mã kiểm thử cố định, thư mục tạm riêng
                [sys.executable, "-c", child, folder], stdin=subprocess.PIPE, stdout=subprocess.PIPE
            ) as other:
                self.assertEqual(other.stdout.readline().strip(), b"ready")
                with voice.dictionary_lock():
                    table = voice.own_words()
                    other.stdin.write(b"go\n")
                    other.stdin.flush()
                    with self.assertRaises(subprocess.TimeoutExpired):
                        other.wait(timeout=0.3)
                    voice.keep_words(table | {"MEP": "services"})
                self.assertEqual(other.wait(timeout=15), 0)
            self.assertEqual(voice.own_words(), {"MEP": "services", "BIM": "model"})

    def test_failed_dictionary_replace_keeps_old_words_and_releases_lock(self):
        with tempfile.TemporaryDirectory() as folder, patch.object(voice, "HOME", Path(folder)):
            voice.teach("BOQ", "quantity")
            with patch.object(Path, "replace", side_effect=PermissionError), self.assertRaises(VoiceError):
                voice.unteach("BOQ")
            self.assertEqual(voice.own_words(), {"BOQ": "quantity"})
            self.assertEqual(list(voice.HOME.glob("*.tam")), [])
            voice.unteach("BOQ")
            self.assertEqual(voice.own_words(), {})

    def test_words_that_would_spoil_every_sentence_are_refused(self):
        with tempfile.TemporaryDirectory() as folder, patch.object(voice, "HOME", Path(folder)):
            for word, say in (
                ("", "a"),
                (".", "chấm"),
                ("...", "ba chấm"),
                ("a" * 41, "a"),
                ("BOQ", " "),
                ("BOQ", "…"),
                ("BOQ", "a" * 121),
                ("BO\x00Q", "a"),
            ):
                with self.subTest(word=word, say=say), self.assertRaises(VoiceError):
                    voice.teach(word, say)
            voice.teach("↑", "mũi tên lên")
            self.assertEqual(voice.own_words(), {"↑": "mũi tên lên"})

    def test_a_damaged_dictionary_is_reported_and_left_alone(self):
        with tempfile.TemporaryDirectory() as folder, patch.object(voice, "HOME", Path(folder)):
            path = Path(folder) / "words.json"
            for damaged in ('{"BOQ": ', '["BOQ"]', '{"": "x"}', '{"BOQ": 5}', '{"BOQ": " "}'):
                path.write_text(damaged, encoding="utf-8")
                with self.subTest(damaged=damaged):
                    for work in (voice.words, lambda: voice.teach("AHU", "a hát u")):
                        with self.assertRaisesRegex(VoiceError, "ừ điển riêng"):
                            work()
                    self.assertEqual(path.read_text(encoding="utf-8"), damaged)
            # Notepad có thể ghi thêm dấu BOM ở đầu tệp.
            path.write_text('{"AHU": "a hát u"}', encoding="utf-8-sig")
            self.assertEqual(voice.own_words(), {"AHU": "a hát u"})

    def test_a_word_can_be_tried_without_touching_the_greeting(self):
        with (
            tempfile.TemporaryDirectory() as folder,
            patch.object(voice, "HOME", Path(folder)),
            patch.object(voice, "speaker", return_value={"voice": "Adam"}),
            patch.object(voice, "read", return_value=iter([])) as read,
        ):
            for asked in ({}, {"text": "bê ô cu"}, {"text": "a hát u"}):
                list(voice.trial("Adam", **asked))
            texts = [call.args[0] for call in read.call_args_list]
            files = {call.args[2] for call in read.call_args_list}
            self.assertEqual(texts, [voice.TRIAL, "bê ô cu", "a hát u"])
            self.assertEqual(len(files), 3)
            self.assertIn(hashlib.sha256(b"Adam").hexdigest()[:12], read.call_args_list[0].args[2].name)

    def test_shipped_pronunciations_are_words(self):
        table = json.loads(voice.WORDS.read_text(encoding="utf-8"))
        self.assertTrue(table)
        for written, said in table.items():
            self.assertTrue(written.strip() and re.search(r"\w", said), written)


if __name__ == "__main__":
    unittest.main()
