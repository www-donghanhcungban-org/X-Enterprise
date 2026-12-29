"""Kiểm sổ repo (T-012)."""

from __future__ import annotations

import json
import tempfile
import unittest
from pathlib import Path
from unittest import mock

from xmcp.client_config import agents_snippet
from xmcp.repos import (
    RepoError,
    add_repo,
    detect_xt,
    find_repo,
    get_repo,
    import_ai_launch,
    launcher_checkout,
    list_repos,
    make_slug,
    windows_to_wsl,
    wsl_to_windows,
)
from xmcp.store import Store


class PathMappingTest(unittest.TestCase):
    def test_launcher_checkout_requires_main_clone(self) -> None:
        with self.assertRaisesRegex(RepoError, "Thiếu tên"):
            launcher_checkout("/", "Ubuntu")
        with (
            tempfile.TemporaryDirectory() as tmp,
            mock.patch("xmcp.repos.wsl_to_windows", return_value=tmp) as convert,
        ):
            marker = Path(tmp) / ".git"
            marker.write_text("gitdir: elsewhere")
            with self.assertRaisesRegex(RepoError, "clone chính"):
                launcher_checkout("/home/u/demo", "Ubuntu")
            convert.assert_called_once_with("/home/u/demo/demo", "Ubuntu")
            marker.unlink()
            marker.mkdir()
            self.assertEqual(launcher_checkout("/home/u/demo/demo", "Ubuntu"), "/home/u/demo/demo")
            convert.assert_called_with("/home/u/demo/demo", "Ubuntu")

    def test_unreadable_directory_does_not_claim_xt(self) -> None:
        with mock.patch.object(Path, "is_dir", side_effect=PermissionError):
            self.assertFalse(detect_xt(Path("private")))

    def test_wsl_to_windows(self) -> None:
        self.assertEqual(wsl_to_windows("/mnt/c/Users/a b", None), "C:\\Users\\a b")
        self.assertEqual(wsl_to_windows("/mnt/d", None), "D:\\")
        self.assertEqual(wsl_to_windows("/home/u/x/", "Ubuntu"), "\\\\wsl.localhost\\Ubuntu\\home\\u\\x")
        self.assertEqual(wsl_to_windows("/", "Ubuntu"), "\\\\wsl.localhost\\Ubuntu")
        self.assertIsNone(wsl_to_windows("/home/u", None))
        self.assertIsNone(wsl_to_windows("/home/u", "a\\b"))

    def test_wsl_to_windows_rejects_bad_paths(self) -> None:
        for bad in ("relative/x", "/a/../b", "C:\\x", "/a\x00b"):
            with self.assertRaises(RepoError, msg=bad):
                wsl_to_windows(bad, "U")

    def test_windows_to_wsl(self) -> None:
        self.assertEqual(windows_to_wsl("C:\\Users\\a"), ("/mnt/c/Users/a", None))
        self.assertEqual(windows_to_wsl("d:/"), ("/mnt/d", None))
        self.assertEqual(windows_to_wsl("\\\\wsl.localhost\\Ubuntu\\home\\u"), ("/home/u", "Ubuntu"))
        self.assertEqual(windows_to_wsl("\\\\wsl$\\Ubuntu"), ("/", "Ubuntu"))
        with self.assertRaises(RepoError):
            windows_to_wsl("/home/u")
        with self.assertRaises(RepoError):
            windows_to_wsl("C:\\a\\..\\b")

    def test_windows_paths_must_be_one_line(self) -> None:
        for path in (r"C:\Users\a", r"\\wsl.localhost\Ubuntu\home", r"\\wsl$\Ubuntu"):
            for ending in ("\n", "\r", "\r\n"):
                with self.subTest(path=path, ending=ending), self.assertRaises(RepoError):
                    windows_to_wsl(path + ending)

    def test_backslash_cannot_hide_dot_dot(self) -> None:
        # Trước đây `/mnt/c/a\..\..\Windows` qua phép kiểm '..' rồi thành `C:\a\..\..\Windows` = `C:\Windows`.
        with self.assertRaises(RepoError):
            wsl_to_windows("/mnt/c/a\\..\\..\\Windows", None)
        with self.assertRaises(RepoError):
            wsl_to_windows("/home/u\\x", "Ubuntu")

    def test_distro_name_is_validated(self) -> None:
        for bad in ("..", ".", "a b", "a:b", "", "x\\y"):
            self.assertIsNone(wsl_to_windows("/home/u", bad), bad)
        with self.assertRaises(RepoError):
            windows_to_wsl("\\\\wsl.localhost\\..\\etc")
        self.assertEqual(windows_to_wsl("\\\\wsl.localhost\\Ubuntu-22.04\\home"), ("/home", "Ubuntu-22.04"))

    def test_drive_relative_path_is_not_absolute(self) -> None:
        with self.assertRaises(RepoError):
            windows_to_wsl("a:b")  # `a:b` là tương đối theo ổ A, không phải `A:\b`
        self.assertEqual(windows_to_wsl("C:"), ("/mnt/c", None))

    def test_round_trip(self) -> None:
        for path, distro in (("/home/u/p", "Ubuntu"), ("/mnt/c/x/y", None)):
            win = wsl_to_windows(path, distro)
            assert win is not None
            self.assertEqual(windows_to_wsl(win)[0], path)

    def test_make_slug(self) -> None:
        self.assertEqual(make_slug("  Dhcb Tools! "), "dhcb-tools")
        with self.assertRaises(RepoError):
            make_slug("!!!")


class RepoBookTest(unittest.TestCase):
    def setUp(self) -> None:
        self.store = Store.open(":memory:")
        self.addCleanup(self.store.close)
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)

    def test_add_get_list(self) -> None:
        repo = add_repo(self.store, "own/x-mcp", "/home/u/x-mcp/", distro="Ubuntu")
        self.assertEqual(repo.path, "/home/u/x-mcp")
        self.assertEqual(repo.win_path, "\\\\wsl.localhost\\Ubuntu\\home\\u\\x-mcp")
        self.assertEqual(repo.source, "thu-cong")
        self.assertEqual(get_repo(self.store, repo.id), repo)
        self.assertEqual(find_repo(self.store, "own/x-mcp"), repo)
        self.assertIsNone(find_repo(self.store, "khac"))
        add_repo(self.store, "a/b", "/mnt/c/b")
        self.assertEqual([r.slug for r in list_repos(self.store)], ["a/b", "own/x-mcp"])
        with self.assertRaises(RepoError):
            get_repo(self.store, 999)

    def test_add_accepts_windows_paths(self) -> None:
        drive = add_repo(self.store, "w/drive", "C:\\Users\\u\\X-MCP")
        self.assertEqual((drive.path, drive.win_path), ("/mnt/c/Users/u/X-MCP", "C:\\Users\\u\\X-MCP"))
        slash = add_repo(self.store, "w/slash", "D:/dev/repo/")
        self.assertEqual((slash.path, slash.win_path), ("/mnt/d/dev/repo", "D:\\dev\\repo"))
        unc = add_repo(self.store, "w/unc", "\\\\wsl.localhost\\Ubuntu\\home\\u\\x")
        self.assertEqual((unc.path, unc.distro), ("/home/u/x", "Ubuntu"))
        with self.assertRaises(RepoError):
            add_repo(self.store, "w/bad", "C:\\a\\..\\b")

    def test_add_rejects_duplicates_and_bad_input(self) -> None:
        add_repo(self.store, "a", "/x")
        with self.assertRaises(RepoError):
            add_repo(self.store, "a", "/y")
        with self.assertRaises(RepoError):
            add_repo(self.store, "Bad Slug", "/y")
        with self.assertRaises(RepoError):
            add_repo(self.store, "", "/y")
        with self.assertRaises(RepoError):
            add_repo(self.store, "b", "/y", source="lạ")

    def test_add_repo_detects_xtemplates_unless_told(self) -> None:
        root = Path(self.tmp.name)
        (root / ".xtemplates").mkdir()
        self.assertTrue(add_repo(self.store, "co-xt", str(root)).has_xt)
        self.assertFalse(add_repo(self.store, "ep-khong", str(root), has_xt=False).has_xt)
        with tempfile.TemporaryDirectory() as plain:
            self.assertFalse(add_repo(self.store, "khong-xt", plain).has_xt)

    def test_detect_xt(self) -> None:
        root = Path(self.tmp.name)
        self.assertFalse(detect_xt(root))
        (root / ".xtemplates").mkdir()
        self.assertTrue(detect_xt(root))
        self.assertFalse(detect_xt(root / "không-có"))

    def _config(self, payload: object) -> Path:
        path = Path(self.tmp.name) / "config.json"
        path.write_text(json.dumps(payload), encoding="utf-8")
        return path

    def test_import_ai_launch(self) -> None:
        cfg = self._config(
            {
                "version": 1,
                "projects": [
                    {
                        "name": "X MCP",
                        "path": "/home/u/x-mcp",
                        "distro": "Ubuntu",
                        "commands": [{"secret": "t"}],
                    },
                    {"name": "X MCP", "path": "/home/u/other", "distro": "Ubuntu"},  # trùng tên, khác path
                    {"name": "Dhcb", "path": "/mnt/c/dhcb"},
                    {"name": "hỏng", "path": "tương-đối"},
                    {"path": "/thiếu/tên"},
                    "không-phải-object",
                    {"name": "x", "path": "/a", "distro": 5},
                ],
            }
        )
        self.assertEqual(import_ai_launch(self.store, cfg), {"added": 3, "skipped": 0, "invalid": 4})
        self.assertEqual([r.slug for r in list_repos(self.store)], ["dhcb", "x-mcp", "x-mcp-2"])
        self.assertTrue(all(r.source == "ai-launch" for r in list_repos(self.store)))
        # chạy lại: không thêm trùng
        self.assertEqual(import_ai_launch(self.store, cfg), {"added": 0, "skipped": 3, "invalid": 4})

    def test_import_failures(self) -> None:
        with self.assertRaises(RepoError):
            import_ai_launch(self.store, Path(self.tmp.name) / "không-có.json")
        bad = Path(self.tmp.name) / "bad.json"
        bad.write_text("{không phải json", encoding="utf-8")
        with self.assertRaises(RepoError):
            import_ai_launch(self.store, bad)
        payloads: list[object] = [[], {"projects": "x"}, {}]
        for payload in payloads:
            with self.assertRaises(RepoError):
                import_ai_launch(self.store, self._config(payload))

    def test_import_keeps_every_slug_usable(self) -> None:
        """Slug sinh ra phải qua đúng luật mà `xmcp hook` và `agents-snippet` kiểm."""
        names = ["_ẩn", "A..B", "z" * 500, "z" * 500]
        projects = [{"name": name, "path": f"/p/{i}"} for i, name in enumerate(names)]
        self.assertEqual(import_ai_launch(self.store, self._config({"projects": projects}))["added"], 4)
        for repo in list_repos(self.store):
            self.assertIn(repo.slug, agents_snippet(repo.slug))

    def test_add_rejects_meaningless_records(self) -> None:
        bad: list[tuple[str, str, str | None]] = [
            ("a/../b", "/x", None),
            ("_a", "/x", None),
            ("z" * 201, "/x", None),
            ("b", "/x\n\x1b[31m", None),
            ("b", "C:\\x\ty", None),
            ("b", "/" + "z" * 5000, None),
            ("b", "/x", "bad name!/.."),
            ("b", "/x", ""),
            ("b", "/x", "Ubuntu\n"),
        ]
        for slug, path, distro in bad:
            with self.subTest(ascii((slug[:20], path[:20], distro))), self.assertRaises(RepoError):
                add_repo(self.store, slug, path, distro=distro)
        self.assertEqual(list_repos(self.store), [])

    def test_import_caps_at_200(self) -> None:
        projects = [{"name": f"p{i}", "path": f"/p/{i}"} for i in range(250)]
        counts = import_ai_launch(self.store, self._config({"projects": projects}))
        self.assertEqual(counts["added"], 200)
        self.assertEqual(counts["cut"], 50)  # phần bị bỏ phải thấy được, không im lặng


if __name__ == "__main__":
    unittest.main()
