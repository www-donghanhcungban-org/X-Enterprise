"""Search only registered project notes and relative document names."""

from __future__ import annotations

import json
import re
from bisect import insort
from contextlib import nullcontext
from pathlib import Path

from .memory import Memory, identifiers, normalize
from .xdata import pin, plain, walk

FORMATS = {
    ".pdf",
    ".xlsx",
    ".xlsm",
    ".docx",
    ".pptx",
    ".dwg",
    ".rvt",
    ".dxf",
    ".png",
    ".jpg",
    ".jpeg",
    ".csv",
    ".md",
}


STOP_WORDS = frozenset(
    "tim kiem tep file du an ho so cho xem cua co dung gi nao trong o dau va hay la".split()
)


def keywords(text: str) -> set[str]:
    return set(re.findall(r"[a-z0-9]+", normalize(text))) - STOP_WORDS


def search(mem: Memory, project: str, query: str) -> str:
    if not re.fullmatch(r"[\w-]{1,64}", project) or not query.strip() or len(query.encode()) > 600:
        raise ValueError("Sai mã hoặc câu hỏi.")
    terms = keywords(query) - {normalize(project)}
    codes = identifiers(query)
    if not terms:
        raise ValueError("Cần từ khóa hoặc đuôi tệp.")
    extensions = FORMATS.intersection("." + word for word in terms)
    with mem.open("projects/" + project) as (_, row):
        root = Path(row["folder"])
        if not row["folder"] or not root.is_dir() or root.resolve() != root.absolute():
            raise ValueError("Thư mục chưa sẵn sàng.")
        notes: list[tuple[int, str, str]] = []
        files: list[tuple[bool, int, str]] = []
        missed: list[Path] = []  # Mục đang bận: bỏ qua riêng nó và báo là kết quả còn thiếu.
        path = root / "DU-AN.md"
        content = b""
        try:
            if plain(path) and path.resolve() == path and path.stat().st_size <= 2_000_000:
                with pin(path) if mem.restrict_xdata else nullcontext():
                    content = path.read_bytes()
        except (OSError, ValueError):
            missed.append(path)
        if content:
            archived = False
            for i, line in enumerate(content.decode("utf-8-sig").splitlines(), 1):
                if line.startswith(("# ", "## ")):
                    archived = "ho so cu" in normalize(line)
                if archived or line.startswith(("#", "|")) or len(line) > 1600:
                    continue
                score = len(terms & keywords(line))
                if score and (not codes or codes.intersection(identifiers(line))):
                    insort(notes, (-score, f"DU-AN.md:{i}", line))
                    del notes[6:]
        scanned = 0
        for base, dirs, names in walk(root, missed) if mem.restrict_xdata else root.walk():
            dirs[:] = sorted(d for d in dirs if not d.startswith(".") and plain(base / d, directory=True))
            if base.resolve() != base:
                dirs.clear()
                continue
            relative = base.relative_to(root)
            if len(relative.parts) >= 10:
                dirs.clear()
            folder_terms = keywords(relative.as_posix())
            for name in sorted(names):
                scanned += 1
                if scanned > 5000:
                    break
                item = base / name
                if name.startswith((".", "~$")) or item.suffix.lower() not in FORMATS or item.is_symlink():
                    continue
                rel = (relative / name).as_posix()
                if mem.restrict_xdata and not plain(item):
                    continue
                name_terms = keywords(name)
                score = len(terms & (folder_terms | name_terms)) + 2 * len(terms & name_terms)
                if (
                    score
                    and len(rel) <= 420
                    and (not codes or codes.intersection(identifiers(str(relative / item.stem))))
                ):
                    # Prioritize the requested format before truncating the result list.
                    insort(files, (item.suffix.lower() not in extensions, -score, rel))
                    del files[16:]
            if scanned > 5000:
                break
        return json.dumps(
            {
                "notes": [[ref, line] for _, ref, line in notes[:5]],
                "files": [rel for _, _, rel in files[:15]],
                "more": bool(missed) or scanned > 5000 or len(files) > 15 or len(notes) > 5,
            },
            ensure_ascii=False,
        )
