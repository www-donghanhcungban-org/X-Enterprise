"""Đối soát mẫu DEMO, mỗi đơn vị đơn hàng và thân ống chỉ xuất hiện một lần."""

from collections import defaultdict

from mep_orders import align
from mep_sample import read_sample

TOLERANCE_MM = 5


def _section(item):
    return item["group"], item["width"], item["height"]


def compare(cad, order, *, sheet=None):
    parts, rows = read_sample(cad, order, sheet=sheet)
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
