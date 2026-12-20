from audit_live import check


class Bridge:
    def __init__(self, mode):
        self.mode = mode
        self.calls = 0

    def query(self, q, **kw):
        if q == "drawing_info":
            return {"filename": "test.dwg"}
        if q == "nested_block_audit":
            self.calls += 1
            if self.mode == "old":
                return {"error": "unknown"}
            v = [{"parent": "A", "child": "B"}] if self.mode == self.calls else []
            return dict(violations=v, count=len(v), hasMore=False)
        if q == "stats":
            return {"byType": [{"type": "BlockReference", "count": 2}]}
        if q == "block_quantity":
            return dict(groups=[dict(block="A", count=2)], count=1, hasMore=False)
        if q == "block_attributes":
            i = kw["params"]["offset"]
            return dict(
                blocks=[dict(isXref=(i == 1), handle="1" if self.mode == "dup" else str(i + 1), block="A")],
                count=1,
                hasMore=i == 0,
                nextOffset=i + 1,
            )


for mode, status in [("old", "UNVERIFIED"), (1, "BLOCKED"), (2, "BLOCKED"), ("valid", "BLOCK_COUNTS_MATCH")]:
    assert check(Bridge(mode))["status"] == status
try:
    check(Bridge("dup"))
except ValueError:
    pass
else:
    raise AssertionError("Duplicate handle")
print("PASS 5 simulated bridge scenarios")

r = check(Bridge("valid"))
assert len(r["xrefs"]) == len(r["references"]) == 1 and r["local_counts"] == {"A": 1}
print("PASS live Xref separation")


class InvalidFlag(Bridge):
    def query(self, q, **kw):
        page = super().query(q, **kw)
        if q == "block_attributes":
            page["blocks"][0]["isXref"] = "false"
        return page


try:
    check(InvalidFlag("valid"))
except ValueError:
    pass
else:
    raise AssertionError("Invalid Xref flag accepted")
