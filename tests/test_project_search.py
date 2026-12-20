import json
import tempfile
import unittest
from pathlib import Path

from xmcp.memory import Memory
from xmcp.project_search import search


class ProjectSearchTests(unittest.TestCase):
    def test_ranking_limits_and_revocation(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp).resolve()
            folder = root / "Demo"
            folder.mkdir()
            owner = Memory(root / "vault")
            owner.register("projects/Demo", folder)
            owner.grant("projects/Demo", "reader", "read")
            reader = Memory(root / "vault", "reader")
            (folder / "D21.dwg").touch()
            (folder / "D21.5.dwg").touch()
            self.assertEqual(json.loads(search(reader, "Demo", "D21.dwg"))["files"], ["D21.dwg"])
            (folder / "DU-AN.md").write_text("Ø21,5 15 mm\nDN20-1 19 mm\nD21 5 mm", encoding="utf8")
            self.assertEqual(json.loads(search(reader, "Demo", "D21"))["notes"], [["DU-AN.md:3", "D21 5 mm"]])
            self.assertFalse(json.loads(search(reader, "Demo", "DN20"))["notes"])
            (folder / "DU-AN.md").write_text("Biên bản\n" * 7 + "Biên bản nghiệm thu", encoding="utf8")
            for i in range(20):
                (folder / f"Biên bản nghiệm thu {i}.docx").touch()
            (folder / "B2").mkdir()
            (folder / "B2" / "BB.pdf").touch()
            data = json.loads(search(reader, "Demo", "biên bản nghiệm thu PDF"))
            self.assertEqual(data["files"][0], "B2/BB.pdf")
            self.assertEqual(data["notes"][0][0], "DU-AN.md:8")
            self.assertEqual((len(data["files"]), len(data["notes"]), data["more"]), (15, 5, True))
            self.assertEqual(json.loads(search(reader, "Demo", "B2"))["files"], ["B2/BB.pdf"])
            owner.grant("projects/Demo", "reader", "none")
            with self.assertRaises(ValueError):
                search(reader, "Demo", "B2")
