"""Kiểm báo cáo DEMO, không cần máy chủ hoặc CAD."""

import json
import unittest
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
from tempfile import TemporaryDirectory

from mep_demo import export_sample
from test_mep_sample import EXPECTED


class DemoTest(unittest.TestCase):
    def test_m1_saved_order_and_evidence(self):
        with TemporaryDirectory() as tmp:
            path = Path(tmp) / "đơn hàng.json"
            export_sample(path)
            report = json.loads(path.read_bytes())
            self.assertEqual([(r["handle"], r["line"]) for r in report["rows"]], list(EXPECTED))
            self.assertEqual(report["counts"], {"matched": 1, "cad_only": 1, "order_only": 1, "review": 0})
            self.assertEqual(report["rows"][0]["rule"], "DEMO-FAD-1")
            self.assertIsNone(report["confirmed_by"])
            before = path.read_bytes()
            with self.assertRaises(FileExistsError):
                export_sample(path)
            self.assertEqual(path.read_bytes(), before)

    def test_cancel_before_publish_leaves_no_files(self):
        with TemporaryDirectory() as tmp:
            root = Path(tmp)
            with self.assertRaises(InterruptedError):
                export_sample(root / "result.json", cancelled=lambda: True)
            self.assertEqual(list(root.iterdir()), [])

    def test_two_writers_publish_only_one_complete_report(self):
        with TemporaryDirectory() as tmp:
            root = Path(tmp)
            path = root / "result.json"
            with ThreadPoolExecutor(max_workers=2) as pool:
                jobs = [pool.submit(export_sample, path) for _ in range(2)]
            self.assertCountEqual([type(job.exception()) for job in jobs], [type(None), FileExistsError])
            self.assertEqual(len(json.loads(path.read_bytes())["rows"]), 3)
            self.assertEqual(list(root.iterdir()), [path])
