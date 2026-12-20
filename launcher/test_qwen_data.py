"""Check generated examples without a model, GPU or NumPy."""

import unittest

from launcher import qwen_data


class TrainingDataTest(unittest.TestCase):
    def test_split_labels_and_bounds(self):
        examples = qwen_data.dataset()
        self.assertEqual(len(examples), 160)
        self.assertEqual(len(set(q for _, q, _, _ in examples)), 20)
        self.assertFalse({r[1] for r in examples[:128]} & {r[1] for r in examples[128:]})
        for domain in ("MEP", "AutoCAD", "Revit", "Excel"):
            self.assertEqual(sum(r[0] == domain for r in examples[:128]), 32)
            self.assertEqual(sum(r[0] == domain for r in examples[128:]), 8)
        for _, q, rows, answer in examples:
            self.assertLessEqual(len(qwen_data.render(q, rows).encode()), 3200)
            expected = next(group[2] for group in qwen_data.TRAIN + qwen_data.DEV if group[1] == q)
            if answer != "X":
                self.assertEqual(rows["ABCD".index(answer)], expected)
        self.assertEqual(examples, qwen_data.dataset())
