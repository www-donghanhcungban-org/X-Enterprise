import json
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

from scripts import sync_xtyping as sync


class TypingSyncTest(unittest.TestCase):
    def setUp(self) -> None:
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)
        self.enterContext(patch.object(sync, "CORE", self.root))
        self.enterContext(patch.object(sync, "SOURCE", self.root / "SOURCE.json"))
        self.files = {name: b"first\r\n" for name in sync.FILES}
        sync.write_core("a" * 40, self.files)
        self.commit = "b" * 40

    def fetch(self, path: str) -> bytes:
        if path == "commits/HEAD":
            return json.dumps({"sha": self.commit}).encode()
        name = path.split("/")[-1].split("?")[0]
        self.assertEqual(path, f"contents/src/{name}?ref={self.commit}")
        return self.files[name]

    def test_only_core_changes_update_the_pin(self) -> None:
        with patch.object(sync, "upstream", side_effect=self.fetch) as request:
            sync.sync_upstream()
            self.assertEqual(json.loads(sync.SOURCE.read_text())["commit"], "a" * 40)
            self.files["Telex.cs"] = b"changed\r\n"
            sync.sync_upstream()
            self.assertEqual(json.loads(sync.SOURCE.read_text())["commit"], self.commit)
            self.assertEqual((self.root / "engine/Telex.cs").read_bytes(), b"changed\n")
            self.assertEqual(sync.check(), [])
            request.reset_mock()
            sync.sync_upstream()
            request.assert_called_once_with("commits/HEAD")

    def test_bad_input_does_not_partially_replace_core(self) -> None:
        self.files["Telex.cs"] = b"changed"
        self.files["syllables.txt"] = b""
        with patch.object(sync, "upstream", side_effect=self.fetch):
            with self.assertRaises(SystemExit):
                sync.sync_upstream()
            self.assertEqual(sync.check(), [])
            self.commit = "../untrusted"
            with self.assertRaises(SystemExit):
                sync.sync_upstream()
            self.assertEqual(sync.check(), [])

    def test_local_edits_stop_before_network(self) -> None:
        (self.root / "engine/Telex.cs").write_bytes(b"local")
        with patch.object(sync, "upstream") as request, self.assertRaises(SystemExit):
            sync.sync_upstream()
        request.assert_not_called()
        self.assertEqual(sync.check(), ["Telex.cs"])

    def test_invalid_head_stops_before_file_requests(self) -> None:
        for response in (b"null", b"{}", b"not json", b'{"sha":42}'):
            with (
                self.subTest(response=response),
                patch.object(sync, "upstream", return_value=response) as get,
            ):
                with self.assertRaises(SystemExit):
                    sync.sync_upstream()
                get.assert_called_once_with("commits/HEAD")
                self.assertEqual(sync.check(), [])

    def test_concurrent_edit_survives_download(self) -> None:
        target = self.root / "engine/Telex.cs"

        def fetch(path: str) -> bytes:
            if "syllables.txt" in path:
                target.write_bytes(b"edited during download")
            return self.fetch(path)

        self.files["Telex.cs"] = b"upstream"
        with patch.object(sync, "upstream", side_effect=fetch), self.assertRaises(SystemExit):
            sync.sync_upstream()
        self.assertEqual(target.read_bytes(), b"edited during download")
        self.assertEqual(json.loads(sync.SOURCE.read_bytes())["commit"], "a" * 40)

    def test_edit_during_noop_check_is_reported(self) -> None:
        target = self.root / "engine/Telex.cs"
        for head in ("a" * 40, "b" * 40):
            self.commit = head
            target.write_bytes(b"first\n")

            def changed(path: str) -> bytes:
                target.write_bytes(b"editing")
                return self.fetch(path)

            with self.subTest(head=head), patch.object(sync, "upstream", side_effect=changed):
                with self.assertRaises(SystemExit):
                    sync.sync_upstream()
                self.assertEqual(target.read_bytes(), b"editing")

    def test_unfinished_transaction_blocks_verified_build_and_download(self) -> None:
        (self.root / ".sync-xtyping").mkdir()
        self.assertIn(".sync-xtyping", sync.check())
        with patch.object(sync, "upstream") as request, self.assertRaises(SystemExit):
            sync.sync_upstream()
        request.assert_not_called()

    def test_failed_replace_rolls_back_engine_and_manifest(self) -> None:
        original = Path.replace
        self.files["Bilingual.cs"] = b"new"
        self.files["Telex.cs"] = b"new"
        before = sync.SOURCE.read_bytes()
        for destination in (self.root / "engine/Telex.cs", sync.SOURCE):

            def fail_once(path: Path, target: Path, blocked: Path = destination) -> Path:
                if target == blocked:
                    raise PermissionError("busy")
                return original(path, target)

            with self.subTest(destination=destination):
                with patch.object(Path, "replace", fail_once), self.assertRaises(PermissionError):
                    sync.write_core(self.commit, self.files)
                self.assertEqual(sync.SOURCE.read_bytes(), before)
                self.assertEqual(sync.check(), [])
        sync.write_core(self.commit, self.files)
        self.assertEqual(sync.check(), [])

    def test_untrusted_clone_is_rejected_before_reading_source(self) -> None:
        with patch.object(sync, "git", return_value="https://example.org/X-typing") as query:
            with self.assertRaises(SystemExit):
                sync.sync(self.root)
        self.assertIn("remote.origin.url", query.call_args.args)

    def test_clone_preserves_dirty_destination(self) -> None:
        (self.root / "engine/Telex.cs").write_bytes(b"local")
        with patch.object(sync, "git") as query, self.assertRaises(SystemExit):
            sync.sync(self.root)
        query.assert_not_called()
        self.assertEqual(sync.check(), ["Telex.cs"])

    def test_clone_reads_only_blobs_from_the_default_branch_commit(self) -> None:
        src = self.root / "src"
        src.mkdir()
        self.files["Telex.cs"] = b"updated\n"
        for name, data in self.files.items():
            (src / name).write_bytes(data)

        def blob(clone: Path, *args: str) -> bytes:
            name = args[-1].split("/")[-1]
            self.assertEqual(clone, self.root)
            self.assertEqual(args, ("cat-file", "blob", f"{self.commit}:src/{name}"))
            return self.files[name]

        refs = [sync.REPO + ".git", self.commit, self.commit]
        with patch.object(sync, "git", side_effect=refs), patch.object(sync, "git_bytes", side_effect=blob):
            sync.sync(self.root)
        self.assertEqual(sync.check(), [])
        self.assertEqual((self.root / "engine/Telex.cs").read_bytes(), b"updated\n")
        (src / "Telex.cs").write_bytes(b"uncommitted")
        with (
            patch.object(sync, "git", side_effect=refs),
            patch.object(sync, "git_bytes", side_effect=blob),
            self.assertRaises(SystemExit),
        ):
            sync.sync(self.root)
        self.assertEqual(sync.check(), [])
        with patch.object(sync, "git", side_effect=[sync.REPO, self.commit, "d" * 40]):
            with self.assertRaises(SystemExit):
                sync.sync(self.root)

    def test_overlapping_sync_leaves_recovery_files_intact(self) -> None:
        stage = self.root / ".sync-xtyping"
        stage.mkdir()
        backup = stage / "Telex.cs.old"
        backup.write_bytes(b"backup")
        with self.assertRaises(SystemExit):
            sync.write_core(self.commit, self.files)
        self.assertEqual(backup.read_bytes(), b"backup")
        self.assertEqual(sync.check(), [".sync-xtyping"])
        self.assertEqual(sync._check_files(), [])

    def test_failed_rollback_keeps_backups(self) -> None:
        original = Path.replace

        def blocked(path: Path, target: Path) -> Path:
            if target == sync.SOURCE or path.suffix == ".old":
                raise PermissionError("busy")
            return original(path, target)

        self.files["Telex.cs"] = b"new"
        with patch.object(Path, "replace", blocked), self.assertRaisesRegex(SystemExit, "hoàn tác"):
            sync.write_core(self.commit, self.files)
        self.assertEqual((self.root / ".sync-xtyping/Telex.cs.old").read_bytes(), b"first\n")
        self.assertEqual(sync.check(), ["Telex.cs", ".sync-xtyping"])

    def test_workflow_tests_the_patch_without_granting_write(self) -> None:
        workflow = Path(__file__).resolve().parents[1] / ".github/workflows/sync-xtyping.yml"
        text = workflow.read_text(encoding="utf-8")
        self.assertIn("github.ref_type == 'branch'", text)
        self.assertIn("contents: read", text)
        self.assertNotIn(": write", text)
        self.assertNotIn("git push", text)
        self.assertIn("persist-credentials: false", text)
        self.assertIn("python scripts/sync_xtyping.py --upstream", text)
        self.assertIn("python scripts/sync_xtyping.py --check", text)
        self.assertIn("path: xtyping.patch", text)
        self.assertLess(text.index("actions/upload-artifact@"), text.index("python scripts/test_desktop.py"))

    def test_bad_manifest_cannot_be_treated_as_a_clean_checkout(self) -> None:
        for invalid in (b"{}", b"null", b"broken"):
            sync.SOURCE.write_bytes(invalid)
            with self.subTest(invalid=invalid):
                self.assertEqual(sync.check(), ["SOURCE.json"])
