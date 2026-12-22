"""Chép lõi ghép chữ của X-Typing vào desktop/XTyping.Core/engine, ghim theo commit.

python scripts/sync_xtyping.py ../../X-typing/X-typing   cập nhật từ một bản clone sạch
python scripts/sync_xtyping.py --check                   kiểm các tệp chưa bị sửa tay
"""

import argparse
import hashlib
import json
import subprocess
from pathlib import Path

CORE = Path(__file__).resolve().parents[1] / "desktop/XTyping.Core"
SOURCE = CORE / "SOURCE.json"
REPO = "https://github.com/www-donghanhcungban-org/X-typing"
# Phần không phụ thuộc WinForms hay Windows API.
FILES = (
    "Bilingual.cs",
    "Context.cs",
    "Correction.cs",
    "Doubt.cs",
    "Foreign.cs",
    "Legacy.cs",
    "Lexicon.cs",
    "Sentence.cs",
    "Spelling.cs",
    "Suggestions.cs",
    "Telex.cs",
    "english.txt",
    "syllables.txt",
)


def normal(data: bytes) -> bytes:
    """Git trên Windows có thể đổi LF thành CRLF khi checkout."""
    return data.replace(b"\r\n", b"\n")


def digest(data: bytes) -> str:
    return hashlib.sha256(normal(data)).hexdigest()


def git(clone: Path, *args: str) -> str:
    return subprocess.run(  # noqa: S603 - fixed git queries on a folder the owner names
        ["git", "-C", str(clone), *args],  # noqa: S607 - git nằm trên PATH của người chạy
        capture_output=True,
        text=True,
        check=True,
    ).stdout.strip()


def sync(clone: Path) -> None:
    if git(clone, "status", "--porcelain", "--", "src"):
        raise SystemExit(
            "Bản clone X-typing có thay đổi chưa commit ở src/. Commit trước để ghim được nguồn."
        )
    (CORE / "engine").mkdir(parents=True, exist_ok=True)
    hashes = {}
    for name in FILES:
        data = normal((clone / "src" / name).read_bytes())
        (CORE / "engine" / name).write_bytes(data)
        hashes[name] = digest(data)
    record = {"repo": REPO, "commit": git(clone, "rev-parse", "HEAD"), "sha256": hashes}
    SOURCE.write_text(json.dumps(record, indent=2) + "\n", encoding="utf-8")
    print("X-Typing", record["commit"])


def check() -> list[str]:
    expected = json.loads(SOURCE.read_text(encoding="utf-8"))["sha256"]
    actual = {path.name: digest(path.read_bytes()) for path in (CORE / "engine").iterdir()}
    return sorted(name for name in expected.keys() | actual.keys() if expected.get(name) != actual.get(name))


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("clone", type=Path, nargs="?")
    parser.add_argument("--check", action="store_true")
    args = parser.parse_args()
    if args.check:
        changed = check()
        if changed:
            raise SystemExit("Khác bản X-Typing đã ghim: " + ", ".join(changed))
        print("Lõi X-Typing khớp SOURCE.json")
    elif args.clone:
        sync(args.clone)
    else:
        parser.error("Cần đường dẫn bản clone X-typing hoặc --check")


if __name__ == "__main__":
    main()
