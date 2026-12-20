"""Read-only check for patched X-MCP. No BOQ output."""

from collections import Counter
from pathlib import Path
import json
from xmcp.cad_bridge import pick_bridge


def check(b):
    info = b.query("drawing_info")
    if not info.get("filename"):
        raise ValueError("Thiếu tên bản vẽ")

    def read(q):
        return b.query(q, document_id=info["filename"], params={"limit": 500, "offset": 0})

    def require_flat():
        r = read("nested_block_audit")
        if r.get("violations") != [] or r.get("hasMore") is not False or r.get("count") != 0:
            return dict(
                status="BLOCKED" if r.get("violations") else "UNVERIFIED",
                first_page=r.get("violations", []),
                more=r.get("hasMore"),
                info=info,
            )

    def pages(q, k):
        rows = []
        while True:
            page = b.query(q, document_id=info["filename"], params={"limit": 500, "offset": len(rows)})
            if len(page[k]) != page["count"]:
                raise ValueError("Lệch số dòng")
            rows.extend(page[k])
            if page["hasMore"] is False:
                return rows
            if not page[k] or page["nextOffset"] != len(rows):
                raise ValueError("Lỗi phân trang")

    blocked = require_flat()
    if blocked:
        return blocked
    stats = read("stats")
    groups = pages("block_quantity", "groups")
    attrs = pages("block_attributes", "blocks")
    if any(not isinstance(r.get("isXref"), bool) for r in attrs):
        raise ValueError("Thiếu hoặc sai cờ Xref")
    actual = Counter(r["block"] for r in attrs)
    ids = {r["handle"] for r in attrs}
    expected = {g["block"]: g["count"] for g in groups}
    count = sum(t["count"] for t in stats["byType"] if t["type"] == "BlockReference")
    if (
        not attrs
        or len(ids) != len(attrs)
        or len(attrs) != count
        or len(groups) != len(expected)
        or actual != expected
        or info != b.query("drawing_info")
        or stats != read("stats")
    ):
        raise ValueError("Sai số lượng, handle hoặc bản vẽ đã thay đổi")
    blocked = require_flat()
    if blocked:
        return blocked
    external = [r for r in attrs if r["isXref"]]
    local = [r for r in attrs if not r["isXref"]]
    return dict(
        status="BLOCK_COUNTS_MATCH",
        info=info,
        raw_groups=groups,
        xrefs=external,
        local_counts=dict(Counter(r["block"] for r in local)),
        references=local,
    )


if __name__ == "__main__":
    try:
        result = check(pick_bridge("autocad"))
    except Exception as e:
        result = dict(status="UNVERIFIED", error=type(e).__name__)
    with Path("audit-live.json").open("x", encoding="utf8") as f:
        json.dump(result, f, ensure_ascii=False, indent=2)
    print(result["status"])
    raise SystemExit(0 if result["status"] == "BLOCK_COUNTS_MATCH" else 2)
