"""Kiểm liên kết trong tài liệu Markdown của repo (BASE-DOC-006).

internal   liên kết tương đối phải trỏ tới tệp/thư mục có thật (chặn merge, chạy trong bộ test)
external   liên kết http(s) còn sống (chạy theo lịch, chỉ cảnh báo)
"""

from __future__ import annotations

import argparse
import http.client
import re
import subprocess
import sys
import urllib.error
import urllib.request
from collections.abc import Callable
from pathlib import Path
from urllib.parse import unquote, urlsplit

ROOT = Path(__file__).resolve().parents[1]
SKIP_DIRS = {".xtemplates", ".build", ".venv", "node_modules", ".claude", ".agents", ".codex"}
LINK = re.compile(r"(?<!!)\[[^\]]*\]\(([^)\s]+)(?:\s+\"[^\"]*\")?\)")
FENCE = re.compile(r"^```.*?^```", re.MULTILINE | re.DOTALL)
CODE = re.compile(r"`[^`\n]*`")


def markdown_files() -> list[Path]:
    out = subprocess.run(  # noqa: S603 - tham số cố định
        ["git", "ls-files", "-z", "*.md"],  # noqa: S607 - git có trong PATH của môi trường phát triển
        cwd=ROOT,
        capture_output=True,
        text=True,
        check=True,
        timeout=60,
    ).stdout
    return [ROOT / n for n in out.split("\0") if n and not set(Path(n).parts) & SKIP_DIRS]


def links(text: str) -> list[str]:
    """Liên kết nằm ngoài khối mã và mã nội dòng."""
    return LINK.findall(CODE.sub("", FENCE.sub("", text)))


def broken_internal(path: Path, text: str) -> list[str]:
    problems = []
    for target in links(text):
        parts = urlsplit(target)
        if parts.scheme or target.startswith(("#", "mailto:", "//")) or not parts.path:
            continue
        location = (
            path.parent / unquote(parts.path)
            if not parts.path.startswith("/")
            else ROOT / parts.path.lstrip("/")
        )
        if not location.exists():
            problems.append(f"{path.relative_to(ROOT)}: {target}")
    return problems


def dead_external(text: str, probe: Callable[[str], bool]) -> list[str]:
    return sorted({t for t in links(text) if urlsplit(t).scheme in ("http", "https") and not probe(t)})


def probe(url: str, *, method: str = "HEAD") -> bool:
    request = urllib.request.Request(url, method=method, headers={"User-Agent": "link-check"})  # noqa: S310 - http(s) đã lọc
    try:
        with urllib.request.urlopen(request, timeout=20) as response:  # noqa: S310 - URL http(s) do mã dựng, không nhận file:
            return bool(response.status < 400)
    except urllib.error.HTTPError as exc:
        exc.close()
        if exc.code == 404 and method == "HEAD":
            return probe(url, method="GET")  # Chỉ đọc trạng thái, không tải nội dung.
        return exc.code in (
            401,
            403,
            405,
            429,
        )  # máy chủ có phản hồi nhưng chặn HEAD/robot: không coi là chết
    except (OSError, http.client.HTTPException, ValueError):
        # Gồm cả URLError, hết giờ và máy chủ ngắt kết nối giữa chừng.
        return False


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(
        description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter
    )
    parser.add_argument("mode", choices=["internal", "external"])
    mode = parser.parse_args(argv).mode
    problems: list[str] = []
    for path in markdown_files():
        text = path.read_text(encoding="utf-8")
        if mode == "internal":
            problems += broken_internal(path, text)
        else:
            problems += [f"{path.relative_to(ROOT)}: {u}" for u in dead_external(text, probe)]
    for problem in problems:
        print(problem, file=sys.stderr)
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
