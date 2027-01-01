import json
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch
from uuid import uuid4

from xmcp import xdata


class ProjectSessionTest(unittest.TestCase):
    def test_bound_projects_detect_config_change_at_return(self) -> None:
        with tempfile.TemporaryDirectory() as temp:
            base = Path(temp).resolve()
            root = base / "X-Data"
            project = root / "Projects" / "A"
            project.mkdir(parents=True)
            (root / "Office").mkdir()
            config = base / "location.json"
            data = dict(Path=str(root), Generation=1, Id=str(uuid4()), Identity=xdata.identity(root))
            with patch.object(xdata, "location_file", return_value=config):
                with self.assertRaises(ValueError), xdata.project_root():
                    self.fail("Missing configuration")
                config.write_text(json.dumps(data))
                with xdata.project_root() as projects:
                    self.assertEqual(projects, project.parent)
                initial = xdata.configured_root()
                changed = (root, "changed", initial[2])
                with (
                    patch.object(xdata, "configured_root", side_effect=[initial, changed]),
                    self.assertRaises(ValueError),
                    xdata.project_root() as opened,
                ):
                    self.assertEqual(opened, project.parent)
                config.write_text(json.dumps({**data, "Identity": "wrong"}))
                with self.assertRaises(ValueError), xdata.project_root():
                    self.fail("Wrong vault")
