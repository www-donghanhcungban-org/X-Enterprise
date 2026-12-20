from mep_verify import *
import tempfile
from xml.etree import ElementTree

source = Path("xt-verify.dxf")
with tempfile.TemporaryDirectory() as tmp:
    folder = Path(tmp)
    a = verify(source)
    assert a["bridge"] == {"XT-TAG": 3} and not a["errors"]
    report(a, folder)
    for p in folder.glob("*.svg"):
        ElementTree.parse(p)
    b = verify(source, Path("check.csv"))
    assert all(not r["issue"] for r in b["data"])
    c = verify(source, Path("errors.csv"))
    assert [bool(r["issue"]) for r in c["data"]] == [False, True, True]
    shifted = folder / "shift.csv"
    shifted.write_text(Path("check.csv").read_text().replace("200,100", "210,100"))
    s = verify(source, shifted)
    assert s["data"][1]["issue"] == "Sai vị trí"
    report(s, folder)
    assert (folder / "3.svg").read_text().count("#ffd568") == 3
    demo = folder / "geometry.dxf"
    demo.write_text(
        "0\nSECTION\n2\nENTITIES\n0\nLINE\n10\n0\n20\n0\n11\n3\n21\n4\n0\nLINE\n10\n3\n20\n4\n11\n0\n21\n0\n0\nLWPOLYLINE\n90\n2\n10\n0\n20\n0\n42\n1\n10\n2\n20\n0\n0\nARC\n10\n2\n20\n1\n40\n2\n50\n0\n51\n90\n0\nENDSEC\n0\nEOF\n"
    )
    g = verify(demo)["data"]
    assert len(g) == 4 and all(r["issue"] and r["length"] == 5 for r in g[:2])
    assert all(math.isclose(r["length"], math.pi) for r in g[2:])
    print("PASS counts XML matched missing repeated reverse-line bulge arc")
