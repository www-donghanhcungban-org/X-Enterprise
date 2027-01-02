import contextlib
import hashlib
import io
import json
import os
import sys
import tempfile
import unittest
from pathlib import Path
from typing import Any
from unittest.mock import patch
from uuid import uuid4

from xmcp import cli, xdata_inventory
from xmcp.store import Store
from xmcp.xdata import configured_root, identity


def tree(base: Path) -> dict[str, tuple[bytes, int]]:
    return {str(p): (p.read_bytes(), p.stat().st_mtime_ns) for p in sorted(base.rglob("*")) if p.is_file()}


class InventoryTests(unittest.TestCase):
    def setUp(self) -> None:
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.base = Path(tmp.name).resolve()
        self.root = self.base / "x-workspaces"
        (self.root / "Projects" / "B").mkdir(parents=True)
        (self.root / "Office").mkdir()
        self.old = self.base / "workspaces"
        self.project = self.old / "projects" / "A"
        self.office = self.old / "office"
        self.write(self.project / "bang" / "KL.csv", b"ong gio")
        self.write(self.office / "mau.txt", b"mau")
        self.write(self.root / "Projects" / "B" / "b.txt", b"b")
        self.config = self.base / "location.json"
        self.enterContext(patch("xmcp.xdata.location_file", return_value=self.config))
        self.data = dict(Path=str(self.root), Id=str(uuid4()), Identity=identity(self.root), Generation=3)
        self.config.write_text(json.dumps(self.data))
        self.store = Store.open(self.base / "hub.db")
        self.addCleanup(self.store.close)
        # Đăng ký như bản cũ: chưa gắn với kho x-workspaces.
        self.memory = self.store.memory()
        self.memory.register("projects/A", self.project)
        self.memory.register("office", self.office)
        self.memory.grant("projects/A", "reader", "read")

    @staticmethod
    def write(path: Path, data: bytes) -> None:
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(data)

    def run_inventory(self) -> dict[str, Any]:
        return xdata_inventory.inventory(self.store.memory())

    def reasons(self, report: dict[str, Any]) -> str:
        return "\n".join(f"{p['path']}: {p['reason']}" for p in report["problems"])

    def test_clean_inventory_maps_old_sources_without_writing(self) -> None:
        before = tree(self.base)
        report = self.run_inventory()
        self.assertEqual(tree(self.base), before)
        self.assertEqual(report["problems"], [])
        self.assertTrue(report["copy_allowed"])
        self.assertEqual(report["generation"], 3)
        self.assertEqual(
            [(f["scope"], f["path"], f["target"]) for f in report["legacy_files"]],
            [("office", "Office/mau.txt", "absent"), ("projects/A", "Projects/A/bang/KL.csv", "absent")],
        )
        self.assertEqual(report["legacy_files"][1]["sha256"], hashlib.sha256(b"ong gio").hexdigest())
        self.assertEqual([f["path"] for f in report["vault_files"]], ["Projects/B/b.txt"])
        self.assertEqual(report["copy_bytes"], 10)
        self.assertEqual(report["required_bytes"], 11)
        scopes = {s["scope"]: s for s in report["scopes"]}
        self.assertEqual(scopes["projects/A"]["state"], "legacy")
        self.assertFalse(scopes["projects/A"]["bound"])
        self.assertEqual(scopes["projects/A"]["grants"], [{"agent": "reader", "role": "read"}])
        self.assertEqual(scopes["projects/A"]["source"], str(self.project))
        self.assertEqual(report["unregistered_projects"], ["B"])

    def test_target_same_and_different(self) -> None:
        self.write(self.root / "Office" / "mau.txt", b"mau")
        self.write(self.root / "Projects" / "A" / "bang" / "kl.csv", b"khac")
        report = self.run_inventory()
        self.assertEqual([f["target"] for f in report["legacy_files"]], ["same", "different"])
        self.assertEqual(report["copy_bytes"], 0)
        self.assertFalse(report["copy_allowed"])
        self.assertIn("Projects/A/bang/KL.csv: Đích đã có nội dung khác", self.reasons(report))

    def test_file_where_a_folder_must_go_and_folder_where_a_file_must_go(self) -> None:
        self.write(self.root / "Projects" / "A" / "bang", b"tep")
        (self.root / "Office" / "mau.txt").mkdir()
        report = self.run_inventory()
        self.assertEqual([f["target"] for f in report["legacy_files"]], ["different", "different"])
        self.assertFalse(report["copy_allowed"])

    def test_names_links_and_office_locks_block_copy(self) -> None:
        self.write(self.project / "~$KL.xlsx", b"x")
        self.write(self.project / ".an", b"x")
        self.write(self.project / "lien.lnk", b"x")
        os.link(self.office / "mau.txt", self.project / "cung.txt")
        report = self.run_inventory()
        reasons = self.reasons(report)
        self.assertIn("Projects/A/~$KL.xlsx: Tài liệu đang mở", reasons)
        self.assertIn("Projects/A/.an: Tên không hợp lệ", reasons)
        self.assertIn("Projects/A/lien.lnk: Tên không hợp lệ", reasons)
        self.assertIn("Projects/A/cung.txt: Liên kết hoặc tệp không đọc được", reasons)
        self.assertFalse(report["copy_allowed"])

    @unittest.skipUnless(sys.platform == "win32", "khoá chia sẻ của Windows")
    def test_file_open_for_writing(self) -> None:
        with (self.project / "bang" / "KL.csv").open("ab"):
            report = self.run_inventory()
        self.assertIn("Projects/A/bang/KL.csv: Liên kết hoặc tệp không đọc được", self.reasons(report))
        self.assertFalse(report["copy_allowed"])

    def test_unreadable_folder_is_reported(self) -> None:
        real = Path.iterdir

        def iterdir(path: Path) -> Any:
            if path.name == "bang":
                raise PermissionError
            return real(path)

        with patch.object(Path, "iterdir", iterdir):
            report = self.run_inventory()
        self.assertIn("Projects/A/bang: Không đọc được thư mục", self.reasons(report))

    def test_missing_source_and_source_overlapping_vault(self) -> None:
        (self.office / "mau.txt").unlink()
        self.office.rmdir()
        inside = self.root / "Projects" / "B" / "C"
        inside.mkdir()
        self.memory.register("projects/C", inside)
        report = self.run_inventory()
        scopes = {s["scope"]: s for s in report["scopes"]}
        self.assertEqual(scopes["office"]["state"], "missing")
        self.assertEqual(scopes["projects/C"]["state"], "overlap")
        self.assertIn("Office: Không thấy nguồn cũ", self.reasons(report))
        self.assertIn("Projects/C: Nguồn cũ lồng với kho", self.reasons(report))

    def test_current_scope_is_not_copied(self) -> None:
        self.memory.register("projects/B", self.root / "Projects" / "B")
        report = self.run_inventory()
        scope = next(s for s in report["scopes"] if s["scope"] == "projects/B")
        self.assertEqual(scope["state"], "current")
        self.assertNotIn("source", scope)
        self.assertEqual(report["unregistered_projects"], [])

    def test_bound_scope_and_global_without_folder(self) -> None:
        self.memory.register("global")
        self.memory.restrict_xdata = True
        self.memory.register("projects/B", self.root / "Projects" / "B")
        report = self.run_inventory()
        scopes = {s["scope"]: s for s in report["scopes"]}
        self.assertNotIn("global", scopes)
        self.assertTrue(scopes["projects/B"]["bound"])

    def test_not_enough_space(self) -> None:
        with patch("shutil.disk_usage") as usage:
            usage.return_value.free = 10
            report = self.run_inventory()
        self.assertFalse(report["copy_allowed"])
        self.assertIn("Không đủ chỗ trống", self.reasons(report))

    def test_invalid_project_folder_in_vault(self) -> None:
        (self.root / "Projects" / "ma co cach").mkdir()
        self.assertIn("Projects/ma co cach: Mã dự án không hợp lệ", self.reasons(self.run_inventory()))

    def test_no_memory_catalog(self) -> None:
        self.memory.catalog.unlink()
        report = self.run_inventory()
        self.assertEqual(report["scopes"], [])
        self.assertTrue(report["copy_allowed"])

    def test_owner_only(self) -> None:
        with self.assertRaises(ValueError):
            xdata_inventory.inventory(self.store.memory("reader"))

    def test_moved_or_replaced_vault(self) -> None:
        self.config.write_text(json.dumps({**self.data, "Identity": "x"}))
        with self.assertRaises(ValueError):
            self.run_inventory()

    def test_vault_changed_during_run(self) -> None:
        real = configured_root
        calls: list[int] = []

        def changed() -> tuple[Path, str, str]:
            root, stamp, expected = real()
            calls.append(1)
            return root, stamp + "x" * (len(calls) > 1), expected

        with patch.object(xdata_inventory, "configured_root", changed), self.assertRaises(ValueError):
            self.run_inventory()

    def test_cli(self) -> None:
        args = ["--db", str(self.base / "hub.db"), "xdata", "inventory"]
        with contextlib.redirect_stdout(io.StringIO()) as out:
            self.assertEqual(cli.main(args), 0)
        self.assertTrue(json.loads(out.getvalue())["copy_allowed"])
        self.write(self.project / ".an", b"x")
        with contextlib.redirect_stdout(io.StringIO()):
            self.assertEqual(cli.main(args), 1)
        self.config.unlink()
        with contextlib.redirect_stderr(io.StringIO()):
            self.assertEqual(cli.main(args), 2)


if __name__ == "__main__":
    unittest.main()
