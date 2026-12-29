"""Đối soát mẫu DEMO, mỗi đơn vị đơn hàng và thân ống chỉ xuất hiện một lần."""

import hashlib
from collections import defaultdict
from copy import deepcopy
from dataclasses import dataclass
from io import BytesIO
from pathlib import Path

from mep_orders import align
from mep_sample import SCOPE, read_sample

TOLERANCE_MM = 5
RULE = "DEMO-FAD-1"
REASONS = {
    "matched": "Một cặp duy nhất cùng tiết diện, chênh chiều dài không quá 5 mm.",
    "order_only": "Không có thân ống phù hợp trên bản vẽ.",
    "cad_only": "Không có đơn vị phù hợp trong đơn hàng.",
    "review": "Có nhiều cách ghép, cần rà các ứng viên.",
}


@dataclass(frozen=True)
class _Snapshot:
    content: bytes

    def read_bytes(self):
        return self.content


def _digest(content):
    return hashlib.sha256(content).hexdigest()


@dataclass(frozen=True)
class Preview:
    cad: Path
    order: Path
    cad_sha256: str
    order_sha256: str
    _rows: list

    @property
    def rows(self):
        return deepcopy(self._rows)

    def confirm(self):
        for source, expected in ((self.cad, self.cad_sha256), (self.order, self.order_sha256)):
            if _digest(source.read_bytes()) != expected:
                raise ValueError(f"{source.name} đã thay đổi, cần chạy lại đối soát")
        return self.rows


def _section(item):
    return item["group"], item["width"], item["height"]


def compare(cad, order, *, sheet=None):
    return preview(cad, order, sheet=sheet).confirm()


def preview(cad, order, *, sheet=None):
    # Băm và phân tích cùng một bản chụp, kể cả khi đường dẫn đổi giữa lúc đọc.
    cad, order = Path(cad).absolute(), Path(order).absolute()
    drawing, workbook = cad.read_bytes(), order.read_bytes()
    parts, rows = read_sample(_Snapshot(drawing), BytesIO(workbook), sheet=sheet)
    cad_hash, order_hash = _digest(drawing), _digest(workbook)
    results = _match(parts, rows)
    for result in results:
        result.update(
            rule=RULE,
            scope=SCOPE,
            tolerance_mm=TOLERANCE_MM,
            sheet=rows[0]["sheet"],
            cad_sha256=cad_hash,
            order_sha256=order_hash,
            reason=REASONS[result["status"]],
        )
    return Preview(cad, order, cad_hash, order_hash, results)


def _match(parts, rows):
    if sum(row["qty"] for row in rows) > 100_000:
        raise ValueError("Kiểm lại số lượng đơn")
    drawn = defaultdict(list)
    for part in parts:
        drawn[_section(part)].append((part["length"], part["handle"], part["idx"]))
    orders = defaultdict(list)
    for row in rows:
        orders[_section(row)].extend((row["length"], row["line"], unit) for unit in range(1, row["qty"] + 1))

    results = []
    used = set()
    reverse = defaultdict(list)
    for section, left in orders.items():
        right = drawn[section]
        # Cùng giới hạn số cặp như bộ ghép đơn. Giữ cả hai chiều quan hệ
        # để phát hiện hai dòng đơn cùng đòi một thân ống.
        pairs = align(left, right, TOLERANCE_MM)
        options = {}
        for x in left:
            choices = sorted(y for y in right if abs(x[0] - y[0]) <= TOLERANCE_MM)
            options[x] = choices
            for y in choices:
                reverse[y].append(x[1:])
        for x in left:
            choices = options[x]
            status = "review" if choices else "order_only"
            handle = idx = None
            if len(choices) == 1 and len(reverse[choices[0]]) == 1:
                y = pairs[x]
                _, handle, idx = y
                used.add(y)
                status = "matched"
            results.append(
                dict(
                    status=status,
                    line=x[1],
                    unit=x[2],
                    handle=handle,
                    idx=idx,
                    candidates=[y[1:] for y in choices],
                )
            )

    results.sort(key=lambda r: (r["line"], r["unit"]))
    for y in sorted(y for group in drawn.values() for y in group if y not in used):
        results.append(
            dict(
                status="review" if reverse[y] else "cad_only",
                line=None,
                unit=None,
                handle=y[1],
                idx=y[2],
                candidates=reverse[y],
            )
        )
    return results
