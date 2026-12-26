"""Exercise the handoff without requiring WSL or Bloodshot in CI."""

import json
import subprocess
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

from launcher import bloodshot
from launcher.voice import VoiceError


class BloodshotTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)
        self.video = self.root / "Bài & ví dụ.mp4"
        self.video.write_bytes(b"original")
        cli = patch.object(bloodshot, "executable", return_value=["bloodshot"])
        cli.start()
        self.addCleanup(cli.stop)

    def test_portable_portrait_and_repeat(self):
        def fake(folder, command):
            self.assertNotIn(str(self.video), command)
            if command[1] == "sheet":
                (folder / "sheet.png").write_bytes(b"\x89PNG\r\n\x1a\n")
                return ""
            if command[2] == "probe":
                return json.dumps(
                    {"ok": True, "sources": [{"video": True, "display_size": [360, 640], "rate": "30/1"}]}
                )
            if command[2] == "init":
                self.assertEqual(
                    command[3:], ["video.mp4", "--size", "360x640", "--rate", "30/1", "--out", "film.json"]
                )
                (folder / "film.json").write_text("{}")
                return '{"ok":true}'
            self.assertEqual(command[2:], ["validate", "film.json"])
            return '{"ok":true, "size":[360,640], "frames":30}'

        with patch.object(bloodshot, "run", side_effect=fake):
            first = Path(bloodshot.package(self.video)["project"])
            first.write_text("edited")
            second = Path(bloodshot.package(self.video)["sheet"])
        self.assertNotEqual(first.parent, second.parent)
        self.assertEqual(first.read_text(), "edited")
        self.assertEqual((second.parent / "video.mp4").read_bytes(), b"original")

    def test_errors_leave_only_original(self):
        for error in (OSError("missing"), subprocess.TimeoutExpired("bloodshot", 300), ValueError()):
            with (
                self.subTest(error=error),
                patch.object(bloodshot, "run", side_effect=error),
                self.assertRaises(VoiceError),
            ):
                bloodshot.package(self.video)
            self.assertEqual(list(self.root.iterdir()), [self.video])
            self.assertEqual(self.video.read_bytes(), b"original")

    def test_reject_non_video(self):
        with self.assertRaises(VoiceError):
            bloodshot.package(self.root / "missing.mp4")
        with (
            patch.object(bloodshot, "run", return_value='{"ok":true,"sources":[{"video":false}]}'),
            self.assertRaises(VoiceError),
        ):
            bloodshot.package(self.video)
