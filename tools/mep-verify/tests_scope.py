from pathlib import Path
import tempfile
from mep_verify import verify, report
from strict import audit

src = Path("xt-verify.dxf").read_text()


def insert(n):
    return f"0\nINSERT\n2\n{n}\n5\n123\n10\n0\n20\n0\n"


def block(n, child=""):
    return f"0\nBLOCK\n2\n{n}\n70\n0\n" + (insert(child) if child else "") + "0\nENDBLK\n"


def make(extra="", child=""):
    return src.replace("0\nENDBLK\n", (insert(child) if child else "") + "0\nENDBLK\n" + extra, 1)


with tempfile.TemporaryDirectory() as temp:
    p = Path(temp) / "test.dxf"

    def check(label, s, expected):
        p.write_text(s, encoding="utf8")
        out = Path(temp) / label
        out.mkdir()
        result = verify(p)
        assert result["blocked"] == expected, (label, result["policy"])
        report(result, out)
        if expected:
            assert not list(out.glob("*.csv"))
        print(label, "BLOCKED" if expected else "ALLOWED")
        return result

    arch = make(block("A-DOOR"), "A-DOOR")
    check("architecture", arch, False)
    check("flat", src.replace("XT-TAG", "PCCC-01"), False)
    check("parent", arch.replace("XT-TAG", "HVAC-FAN"), True)
    check("child", make(block("E-LIGHT"), "E-LIGHT"), True)
    check("layer", arch.replace("XT-ATT", "M-HVAC-DUCT"), True)
    check("anonymous", make(block("*U1", "M-PIPE") + block("M-PIPE"), "*U1"), True)
    check("cycle", make(block("P-WATER", "XT-TAG"), "P-WATER"), True)
    check("unused", make(block("MEP-1", "XT-TAG")), True)
    check("missing", make("", "UNKNOWN"), True)
    check("truncated", src.split("0\nEOF")[0], True)
    for flag in (4, 8):
        ext = block("HVAC-X", "M-OTHER").replace("70\n0", "70\n" + str(flag))
        x = make(ext).replace("2\nENTITIES\n", "2\nENTITIES\n" + insert("HVAC-X"))
        result = check("xref" + str(flag), x, False)
        assert len(result["data"]) == 3 and result["policy"]["excluded"] == ["123"]
        check("inside" + str(flag), make(ext, "HVAC-X").replace("XT-TAG", "PCCC-1"), False)
        check("mixed" + str(flag), make(ext + block("M-PIPE"), "M-PIPE"), True)
    check("bad_flag", arch.replace("2\nA-DOOR\n70\n0", "2\nA-DOOR\n70\nbad"), True)
    check(
        "fake_xref",
        arch.replace("3\nXT-TAG\n1\n\n", "3\nXT-TAG\n1\nfake.dwg\n").replace("A-DOOR", "M-PIPE"),
        True,
    )
