"""Exercise the handoff without requiring WSL or Bloodshot in CI."""

import json
import os
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

from PIL import Image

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
        self.env = patch.dict(os.environ, XE_FILM_TEMP=str(self.root / ".job"))
        self.env.start()
        self.addCleanup(self.env.stop)
        (self.root / ".job").mkdir()

    def test_child_environment_does_not_forward_credentials(self):
        keys = ("XMCP_TOKEN_CODEX", "LEGACY_BRIDGE_TOKEN", "LM_API_TOKEN", "WSLENV", "OTHER_KEY")
        probe = "import json,os;print(json.dumps(sorted(os.environ)))"
        with patch.dict(os.environ, dict.fromkeys(keys, "test-only")):
            names = json.loads(bloodshot.run(self.root, [sys.executable, "-c", probe]))
        self.assertFalse(set(keys).intersection(names))
        self.assertIn("PATH", names)

    def test_missing_tool_skips_copy(self):
        with (
            patch.object(bloodshot, "executable", side_effect=FileNotFoundError),
            patch.object(bloodshot.shutil, "copyfile") as copy,
            self.assertRaises(VoiceError),
        ):
            bloodshot.package(self.video)
        copy.assert_not_called()

    def test_cancel_before_publication(self):
        def cancel(folder, *args):
            self.assertTrue((folder / "video.mp4").is_file())
            self.assertIn(self.root / ".job", folder.parents)
            self.assertFalse(list(self.root.glob("bloodshot-*")))
            raise KeyboardInterrupt

        with (
            patch.object(bloodshot, "run", return_value="bloodshot 0.1.1"),
            patch.object(bloodshot, "export", side_effect=cancel),
            self.assertRaises(KeyboardInterrupt),
        ):
            bloodshot.package(self.video)
        self.assertFalse(list((self.root / ".job").iterdir()))
        self.assertEqual(self.video.read_bytes(), b"original")

    def test_portable_portrait_and_repeat(self):
        os.environ.pop("XE_FILM_TEMP")
        cut = 0

        def fake(folder, command):
            self.assertNotIn(str(self.video), command)
            if command[1] == "version":
                return "bloodshot 0.1.1"
            if command[1] == "sheet":
                sheet = folder / "sheet.png"
                Image.new("RGB", (32, 24)).save(sheet)
                if cut:
                    sheet.write_bytes(sheet.read_bytes()[:cut])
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
            for cut in (8, -1):
                with self.subTest(cut=cut), self.assertRaises(VoiceError):
                    bloodshot.package(self.video)
        self.assertEqual(len(list(self.root.glob("bloodshot-*"))), 2)
        self.assertNotEqual(first.parent, second.parent)
        self.assertEqual(first.read_text(), "edited")
        self.assertEqual((second.parent / "video.mp4").read_bytes(), b"original")

    def test_wsl_releases_folder_after_exit(self):
        busy = OSError("busy")
        busy.winerror = 32
        with (
            patch.object(bloodshot, "run", return_value="bloodshot 0.1.1"),
            patch.object(bloodshot, "export") as export,
            patch.object(Path, "rename", side_effect=[busy, self.root / "result"]),
            patch.object(bloodshot.time, "sleep") as pause,
        ):
            bloodshot.package(self.video)
        export.assert_called_once()
        pause.assert_called_once()

    def test_errors_leave_only_original(self):
        for error in (OSError("missing"), subprocess.TimeoutExpired("bloodshot", 300), ValueError()):
            with (
                self.subTest(error=error),
                patch.object(bloodshot, "run", side_effect=error),
                self.assertRaises(VoiceError),
            ):
                bloodshot.package(self.video)
            self.assertEqual(set(self.root.iterdir()), {self.video, self.root / ".job"})
            self.assertEqual(self.video.read_bytes(), b"original")

    def test_reject_non_video(self):
        with self.assertRaises(VoiceError):
            bloodshot.package(self.root / "missing.mp4")
        with (
            patch.object(bloodshot, "run", return_value='{"ok":true,"sources":[{"video":false}]}'),
            self.assertRaises(VoiceError),
        ):
            bloodshot.package(self.video)
