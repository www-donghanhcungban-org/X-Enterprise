"""T-137: shared scope fixtures and checks against the existing search endpoint."""

import json
import tempfile
import unittest
from pathlib import Path

from xmcp.memory import Memory
from xmcp.project_search import search

CASES = json.loads((Path(__file__).parent / "fixtures/xdata/scope.json").read_text(encoding="utf8"))


class ContractTests(unittest.TestCase):
    def test_scope_fixture(self) -> None:
        positive = CASES["allow"]
        negative = set(CASES["deny"])
        self.assertEqual(set(positive), {"list", "read", "write"})
        self.assertEqual(positive["list"][0], "")
        for operation in positive.values():
            self.assertTrue(operation)
            self.assertTrue(negative.isdisjoint(operation))
        self.assertEqual(set(CASES["files"]) - negative, set(positive["read"]))
        self.assertTrue(all(name.startswith("Exports/A/") for name in positive["write"]))

    def test_project_search_is_scoped_and_read_only(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            base = Path(tmp).resolve()
            root = base / CASES["root"]
            for i, name in enumerate(CASES["files"]):
                path = (root / name).resolve()
                self.assertTrue(path.is_relative_to(base))
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_bytes(bytes([i]))
            owner = Memory(base / "vault")
            for project in ("A", "B"):
                owner.register("projects/" + project, root / "Projects" / project)
            owner.grant("projects/A", "reader", "read")
            reader = Memory(base / "vault", "reader")

            def snapshot() -> dict[Path, bytes]:
                return {p: p.read_bytes() for p in root.parent.rglob("*") if p.is_file()}

            before = snapshot()
            self.assertEqual(json.loads(search(reader, "A", "dwg"))["files"], ["Bản vẽ/ống.dwg"])
            for denied in ("B", "../B", "A/../B"):
                with self.subTest(denied), self.assertRaises(ValueError):
                    search(reader, denied, "dwg")
            owner.grant("projects/A", "reader", "none")
            with self.assertRaises(ValueError):
                search(reader, "A", "dwg")
            self.assertEqual(before, snapshot())
