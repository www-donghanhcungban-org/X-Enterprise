"""Kiểm tra đường đọc REST của merge-check bằng GitHub giả."""

import sys
import threading
import unittest
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / ".xtemplates" / "scripts"))
import xt  # noqa: E402 - xt nằm trong thư mục công cụ riêng vừa thêm vào sys.path.


class PrReads(unittest.TestCase):
    def test_same_base_checked_once_and_clean_chain_preserved(self):
        with (
            patch.object(xt, "_CHAIN_CACHE", {}),
            patch.object(xt, "_commit_parents", side_effect=[["old", "base"], []]),
            patch.object(xt, "_pr_change_set", return_value={("demo", "", "modified", "blob")}),
            patch.object(xt, "_base_touches", return_value=False) as touches,
            ThreadPoolExecutor(max_workers=2) as pool,
        ):
            self.assertEqual(xt._base_merge_chain("repo", "base", "head", pool.submit), ["old"])
            touches.assert_called_once_with("repo", "old", "base", {"demo"})

    def test_chain_compares_both_bases_concurrently_and_rejects_conflict(self):
        pair = threading.Barrier(2, timeout=3)

        def touches(repo, old, base, names):
            self.assertEqual(names, {"demo"})
            pair.wait()
            return base == "parent"

        with (
            patch.object(xt, "_CHAIN_CACHE", {}),
            patch.object(xt, "_commit_parents", return_value=["old", "parent"]),
            patch.object(xt, "_pr_change_set", return_value={("demo", "", "modified", "blob")}),
            patch.object(xt, "_base_touches", touches),
            ThreadPoolExecutor(max_workers=2) as pool,
        ):
            self.assertEqual(xt._base_merge_chain("repo", "main", "head", pool.submit), [])

    def read(self, api):
        pr = {"head": {"sha": "abc"}, "base": {"ref": "main"}, "mergeable": True}
        token = xt.PR_READ_HOST.set("enterprise.example")
        self.addCleanup(xt.PR_READ_HOST.reset, token)
        with (
            patch.object(xt, "_gh_api", api),
            patch.object(xt, "_required_specs", return_value=([], False)),
            patch.object(xt, "_pr_policy_ref", return_value=None),
            patch.object(xt, "review_config", return_value={}),
            patch.object(xt, "_published_marks", return_value=[]),
        ):
            return xt._pr_rest_details("repos/a/b", "177", False, pr, None)

    def test_overlapping_reads_keep_host_and_results(self):
        pair = threading.Barrier(2, timeout=3)

        def api(path, *args, **kwargs):
            self.assertEqual(xt.PR_READ_HOST.get(), "enterprise.example")
            if "/reviews?" in path or "/check-runs?" in path:
                pair.wait()
            if "/files?" in path:
                return [[{"filename": "src/demo.py"}]]
            return [{}]

        result = self.read(api)
        self.assertEqual(result["files"][0]["path"], "src/demo.py")
        self.assertEqual(result["headRefOid"], "abc")

    def test_missing_checks_propagate_error(self):
        def api(path, *args, **kwargs):
            if "/check-runs?" in path:
                raise xt.PrInputError("offline")
            return [{}]

        with self.assertRaisesRegex(xt.PrInputError, "offline"):
            self.read(api)


if __name__ == "__main__":
    unittest.main()
