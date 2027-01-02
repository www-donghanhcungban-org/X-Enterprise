import json
import os
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch
from uuid import uuid4

from xmcp import cli
from xmcp.project_search import search
from xmcp.store import Store
from xmcp.xdata import binding, identity, project_root, scope_of


class ScopeTests(unittest.TestCase):
    def test_desktop_identity_uses_dword_volume(self) -> None:
        with patch.object(Path, "lstat") as info:
            info.return_value.st_dev = 0xABCD12345678
            info.return_value.st_ino = 0x1234ABCD00000001
            self.assertEqual(identity(Path(".")), "12345678-1234ABCD00000001")

    def setUp(self) -> None:
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.base = Path(tmp.name).resolve()
        self.root = self.base / "x-workspaces"
        self.folder = self.root / "Projects" / "A"
        self.folder.mkdir(parents=True)
        self.config = self.base / "location.json"
        self.enterContext(patch("xmcp.xdata.location_file", return_value=self.config))
        self.data = dict(Path=str(self.root), Id=str(uuid4()), Identity=identity(self.root), Generation=1)
        self.config.write_text(json.dumps(self.data))
        self.store = Store.open(self.base / "hub.db")
        self.addCleanup(self.store.close)
        self.store.restrict_xdata = True
        self.scope = "projects/A"
        self.owner = self.store.memory()
        self.agent = self.store.memory("reader")

    def test_denied_and_legacy(self) -> None:
        outside = self.base / "x-workspaces-old" / "Projects" / "A"
        outside.mkdir(parents=True)
        for folder in (None, outside, self.folder / "..", self.root):
            with self.assertRaises(ValueError):
                self.owner.register(self.scope, folder)
        self.store.restrict_xdata = False
        old = self.store.memory()
        old.register(self.scope, self.folder)
        old.grant(self.scope, "reader", "read")
        with self.assertRaises(ValueError):
            self.owner.register(self.scope, self.folder)
        with self.assertRaises(ValueError):
            self.agent.check_read(self.scope)

    def test_cli_binds_exact_project_and_blocks_outside_snapshot(self) -> None:
        args = ["--db", str(self.base / "hub.db"), "memory"]
        self.assertEqual(cli.main([*args, "init", self.scope, "--folder", str(self.folder)]), 0)
        self.owner.check_read(self.scope)
        outside = self.base / "other"
        self.assertEqual(cli.main([*args, "backup", self.scope, str(outside)]), 2)
        self.assertFalse(outside.exists())
        self.config.unlink()
        self.assertEqual(cli.main([*args, "history", self.scope]), 2)

    def test_http_factory_protects_legacy_scopes_without_cli(self) -> None:
        from xmcp.server import build_app

        self.store.restrict_xdata = False
        self.store.memory().register(self.scope, self.folder)
        self.store.memory().check_read(self.scope)
        build_app(self.store)
        with self.assertRaises(ValueError):
            self.store.memory().check_read(self.scope)

    def test_configuration(self) -> None:
        self.config.write_text('{"Generation":2,' + json.dumps(self.data)[1:])
        with self.assertRaises(ValueError):
            binding(self.scope, self.folder)
        for key, value in (("Generation", True), ("Id", "bad"), ("Path", "relative"), ("Schema", 2)):
            self.config.write_text(json.dumps({**self.data, key: value}))
            with self.assertRaises(ValueError):
                binding(self.scope, self.folder)
        self.config.unlink()
        with self.assertRaises(ValueError):
            self.owner.register(self.scope, self.folder)

    def test_vault_registered_under_the_old_name_still_opens(self) -> None:
        for name in ("X-Data", "khác"):
            root = self.base / "cũ" / name
            folder = root / "Projects" / "A"
            folder.mkdir(parents=True)
            self.config.write_text(json.dumps({**self.data, "Path": str(root), "Identity": identity(root)}))
            if name == "X-Data":
                self.assertTrue(binding(self.scope, folder))
            else:
                with self.assertRaises(ValueError):
                    binding(self.scope, folder)

    @unittest.skipUnless(os.name == "nt", "so tên không phân biệt hoa thường là của Windows")
    def test_lowercase_folders_the_owner_already_has(self) -> None:
        root = self.base / "có sẵn" / "x-workspaces"
        for name in ("projects/A", "office"):
            (root / name).mkdir(parents=True)
        self.config.write_text(json.dumps({**self.data, "Path": str(root), "Identity": identity(root)}))
        for folder in (root / "Projects" / "A", root / "projects" / "A"):
            self.assertTrue(binding(self.scope, folder))
        self.owner.register(self.scope, root / "projects" / "A")
        self.owner.register("office", root / "office")
        self.owner.grant(self.scope, "reader", "read")
        (root / "projects" / "A" / "ống.dwg").touch()
        self.assertEqual(json.loads(search(self.agent, "A", "dwg"))["files"], ["ống.dwg"])
        with project_root() as projects:
            self.assertEqual([p.name for p in projects.iterdir()], ["A"])
        for names in (["projects", "A", "x"], ["Projects", "A", "x"], ["exports", "A", "x"]):
            self.assertEqual(scope_of(names), "projects/A")
        self.assertEqual(scope_of(["office", "x"]), "office")
        for names in ([], ["temp", "x"], ["library", "x"], ["projects", "x"]):
            with self.assertRaises(ValueError):
                scope_of(names)

    def test_read_rebind_revoke(self) -> None:
        self.owner.register(self.scope, self.folder)
        self.owner.grant(self.scope, "reader", "read")
        (self.folder / "đúng.dwg").touch()
        outside = self.base / "secret"
        outside.write_text("private")
        (self.folder / "DU-AN.md").hardlink_to(outside)
        (self.folder / "secret.dwg").hardlink_to(outside)
        self.assertEqual(json.loads(search(self.agent, "A", "dwg"))["files"], ["đúng.dwg"])
        self.assertEqual(json.loads(search(self.agent, "A", "private"))["notes"], [])
        with self.assertRaises(ValueError), self.agent.open(self.scope):
            self.config.write_text(json.dumps({**self.data, "Generation": 2}))
        self.config.write_text(json.dumps(self.data))
        self.folder.rename(self.folder.with_name("old"))
        self.folder.mkdir()
        with self.assertRaises(ValueError):
            self.agent.check_read(self.scope)
