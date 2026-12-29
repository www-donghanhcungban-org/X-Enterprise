"""Tạo hai nguồn giả M1 trong thư mục riêng cho từng lần chạy."""

import hashlib
import json
from contextlib import contextmanager
from pathlib import Path
from tempfile import TemporaryDirectory

from openpyxl import Workbook


@contextmanager
def sample():
    with TemporaryDirectory(prefix="xe-mep-") as folder:
        cad = Path(folder) / "FAD.json"
        order = Path(folder) / "DonHang.xlsx"
        scope = ["DEMO", "F1", "FAD", "mm"]
        parts = [
            dict(handle=handle, idx=1, group="FAD", width=400, height=200, length=length)
            for handle, length in (("H1", 1000), ("H2", 1200))
        ]
        snapshot = dict(version=1, scope=scope, tolerance=5, parts=parts)
        cad.write_text(json.dumps(snapshot, indent=2), encoding="utf-8")
        book = Workbook()
        try:
            sheet = book.active
            sheet.title = "DonHang"
            sheet.append(scope)
            sheet.append([])
            sheet.append([])
            sheet.append(["Width", "Height", "Length", "System", "Qty"])
            for length in (1000, 1500):
                sheet.append([400, 200, length, "FAD", 1])
            book.save(order)
        finally:
            book.close()
        for path in (cad, order):
            digest = hashlib.sha256(path.read_bytes()).hexdigest()
            path.with_suffix(".sha256").write_text(digest + "\n", encoding="ascii")
        yield cad, order
