"""MEP-only block audit. Model/paper layout containers are not user blocks."""

from collections import Counter, defaultdict
from xmcp.dxf_bridge import _pairs
import re

pattern = re.compile(
    r"(?:^|[^A-Z0-9])(?:MEP|HVAC|PCCC|FIRE|FP|ELV|ELEC|PLUMBING|DUCT|PIPE|SPRINKLER|SEAD|TEAD|FAD|RAD|SAD|EAD|CHWS|CHWR|FCU|AHU|CẤP NƯỚC|THOÁT NƯỚC|ĐIỆN)(?:$|[^A-Z0-9])|^(?:[0-9]+F[_-])?(?:VHT[_-])?(?:[MEP][_-]|(?:OG|NN|OD)[_-](?:PK|ONG)[_-])"
)


def mep(name):
    return bool(pattern.search(name.strip().upper().split(" - ")[0]))


def audit(path):
    xrefs = set()
    marked = set()
    definitions = set()
    edges = []
    errors = []
    roots = []
    section = parent = None
    end = False
    sections = set()

    def chunks():
        row = []
        for code, v in _pairs(path):
            if code == 0 and row:
                yield row
                row = []
            row.append((code, v))
        if row:
            yield row

    for row in chunks():
        if row[0][0] != 0:
            continue
        d = dict(row)
        t = row[0][1].strip().upper()
        name = d.get(2, "").strip().upper()
        handle = d.get(5, "?")
        if end:
            errors.append("Dữ liệu sau EOF")
        if t == "SECTION":
            if section or name in sections:
                errors.append("SECTION không hợp lệ")
            section = name
            sections.add(name)
        elif t == "ENDSEC":
            if not section or parent:
                errors.append("ENDSEC không hợp lệ")
            section = None
        elif t == "EOF":
            end = True
        elif t == "BLOCK":
            if section != "BLOCKS" or parent or not name or name in definitions:
                errors.append("BLOCK không hợp lệ " + name)
            definitions.add(name)
            parent = name
            try:
                flags = int(d.get(70, 0))
                if not 0 <= flags <= 127 or sum(k == 70 for k, v in row) > 1:
                    raise ValueError()
            except ValueError:
                errors.append("Cờ BLOCK không hợp lệ " + name)
                flags = 0
            if flags & (4 | 8 | 16):
                xrefs.add(name)
            elif d.get(1, "").strip():
                errors.append("Đường dẫn thiếu cờ Xref " + name)
            elif mep(name):
                marked.add(name)
        elif t == "ENDBLK":
            if not parent:
                errors.append("ENDBLK không hợp lệ")
            parent = None
        elif t in ("INSERT", "MINSERT"):
            if not name or sum(k == 2 for k, v in row) != 1:
                errors.append("Tên INSERT lỗi " + handle)
            if parent in xrefs:
                continue
            layer = d.get(8, "")
            if mep(layer) or mep(name):
                marked.add(name)
            if section == "BLOCKS" and parent:
                if not re.fullmatch(r"\*(MODEL_SPACE|PAPER_SPACE\d*)", parent):
                    edges.append([parent, name, handle])
                else:
                    roots.append([name, handle])
            elif section == "ENTITIES":
                roots.append([name, handle])
            else:
                errors.append("INSERT ngoài phạm vi " + handle)

        elif parent in xrefs:
            continue
        elif t in ("ACAD_PROXY_ENTITY", "ACAD_TABLE", "ACAD_PROXY_OBJECT"):
            errors.append("Không kiểm chứng được " + t + " " + handle)
        elif parent and mep(d.get(8, "")):
            marked.add(parent)
    if not end or section or parent or "ENTITIES" not in sections:
        errors.append("DXF thiếu cấu trúc")
    edges = [e for e in edges if e[0] not in xrefs and e[1] not in xrefs]
    unresolved = ({n for n, h in roots} | {n for p, n, h in edges}) - definitions
    errors.extend("Thiếu định nghĩa " + n for n in sorted(unresolved))
    all_edges = edges
    edges = [e for e in edges if e[0] in marked or e[1] in marked]
    parents = {p for p, n, h in edges}
    up = defaultdict(set)
    for p, n, h in all_edges:
        up[n].add(p)
    todo = list(parents)
    while todo:
        for p in up[todo.pop()] - parents:
            parents.add(p)
            todo.append(p)
    return dict(
        blocked=bool(edges or errors),
        definitions=len(definitions),
        nested=edges,
        xrefs=sorted(xrefs),
        other_edges=len(all_edges) - len(edges),
        affected=[h for n, h in roots if n in parents],
        errors=errors,
    )
