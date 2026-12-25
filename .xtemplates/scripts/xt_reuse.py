"""`xt.py reuse-check` — giữ việc dùng lại component, token và mã chung bằng máy (T-5848, ADR-0191).

Có thư viện dùng chung chưa đủ: người viết (và agent) vẫn viết lại nếu không có gì chặn. Bộ kiểm đếm năm loại nợ theo
TỪNG TỆP rồi so với mốc đã commit; tệp nào tệ hơn mốc thì đỏ, tệp mới phải sạch, nợ cũ không chặn ai.

  RC-001 điều khiển HTML thô (`<button>`, `<table>`…) ngoài thư mục UI dùng chung
  RC-002 màu viết cứng (mã màu, lớp bảng màu Tailwind như `bg-zinc-800`) ngoài chỗ khai token
  RC-003 `style` viết thẳng trên phần tử (chỉ đặt biến CSS thì không tính)
  RC-004 số dòng vượt trần của một tệp giao diện
  RC-005 số dòng nằm trong khối trùng với nơi khác trong repo

Miễn một dòng (RC-001 tới RC-003): `reuse-ignore: RC-00N — <lý do>` ở dòng đó hoặc dòng liền trước; thiếu lý do thì không
miễn. `--against <nhánh gốc>` lấy mốc của nhánh đó và đỏ cả khi PR nới, xoá mốc đang có.

Exit: 0 = không tệ hơn mốc (chưa có mốc thì chỉ báo cáo, trừ `--strict`) · 1 = có tệp tệ hơn mốc · 2 = lỗi dùng.
"""

from __future__ import annotations

import argparse
import fnmatch
import json
import os
import re
import subprocess
import sys
from collections import Counter, defaultdict
from dataclasses import dataclass, field
from pathlib import Path
from typing import AbstractSet, Any, Dict, List, Optional, Sequence, Tuple

BASELINE = ".xt-reuse.json"
SCHEMA = 1
WINDOW = 12  # số dòng có nghĩa liên tiếp giống nhau thì coi là một khối trùng
MIN_LINE = 7  # dòng ngắn hơn (`}`, `);`) không mang nghĩa, bỏ khỏi khối so trùng
MAX_LINES = 500
MAX_BYTES = 2_000_000
SHOWN = 5
MARKUP = frozenset({".tsx", ".jsx", ".vue", ".svelte", ".astro"})
STYLED = MARKUP | {".css", ".scss"}
SOURCE = MARKUP | {".ts", ".js", ".mjs", ".py", ".cs", ".go", ".dart", ".kt", ".swift", ".rs"}
UI_HOME = ("*components/ui/*", "src/ui/*", "*/src/ui/*", "packages/ui/*", "packages/*-ui/*")
RULES = {
    "RC-001": "điều khiển HTML thô ngoài thư mục UI dùng chung",
    "RC-002": "màu viết cứng thay vì token",
    "RC-003": "style viết thẳng trên phần tử",
    "RC-004": "dòng vượt trần của một tệp giao diện",
    "RC-005": "dòng nằm trong khối trùng",
}
SKIP_RE = re.compile(
    r"(^|/)(\.xtemplates|\.claude|\.agents|\.codex|node_modules|dist|build|vendor|third_party|generated|coverage"
    r"|tests?|__tests__|e2e|tests_e2e|fixtures|migrations)/|\.(test|spec|stories|min|gen|d)\.\w+$|(^|/)test_[^/]*\.py$"
)
RAW_RE = re.compile(r"<(?:button|input|select|textarea|table|dialog)(?![\w-])")
HIDDEN_RE = re.compile(r"<input\b[^>]*type=\{?[\"']hidden[\"']")
PALETTE = (
    "slate|gray|zinc|neutral|stone|red|orange|amber|yellow|lime|green|emerald|teal|cyan|sky|blue|indigo|violet|purple"
    "|fuchsia|pink|rose"
)
HEX = r"#(?:[0-9a-fA-F]{8}|[0-9a-fA-F]{6}|[0-9a-fA-F]{3})(?![\w-])"
NAMED = (
    r"|\b(?:rgba?|hsla?|oklch)\(\s*[\d.]"
    rf"|(?<![\w-])(?:bg|text|border|ring|fill|stroke|from|via|to|outline|divide|decoration|shadow|accent|caret)"
    rf"-(?:{PALETTE})-\d{{2,3}}\b"
)
# Tệp CSS không có lời văn nên mã màu đứng đâu cũng tính. Tệp giao diện thì phải ở chỗ của giá trị: "Phòng #205" không phải màu.
CSS_COLOR_RE = re.compile(rf"(?<![\w&/-])(?<!url\(){HEX}{NAMED}")
COLOR_RE = re.compile(
    rf"(?:[\"'`\[,]\s*|(?<![\w-])[a-z-]+:\s*|(?<![\w-])(?!url\()[a-z-]+\(\s*"
    rf"|\b(?:solid|dashed|dotted|double|inset|0|\d+(?:px|r?em|%|deg))\s+){HEX}"
    rf"|^\s*{HEX}(?=\s*(?:[,;)]|\d+%|$)){NAMED}"
)
# Neo ở đầu dòng hoặc sau ngoặc: không neo thì một dòng dài (phông nhúng base64) tốn theo bình phương độ dài.
SELECTOR_RE = re.compile(r"(?:^|(?<=[{}]))[^{}]*\{")
LINK_RE = re.compile(r"(?:href|to)=[\"']#[^\"']*[\"']")
TOKEN_RE = re.compile(r"^\s*--[\w-]+\s*:")
STYLE_RE = re.compile(r"\bstyle=(?:\{\{(?!\s*[\"']--)|\"(?!\s*--))")
# Chuỗi khớp trước và được giữ nguyên: `/*` trong `accept="image/*"` không mở chú thích; `image/*` trong lời cũng vậy.
COMMENT_RE = re.compile(
    r'"(?:\\.|[^"\\\n])*"'
    r"|(?<!\w)'(?:\\.|[^'\\\n])*'"
    r"|`(?:\\.|[^`\\\n])*`"
    r"|(?<![\w*\[])/\*.*?\*/|<!--.*?-->|(?:(?<=\s)|^)//[^\n]*",
    re.DOTALL | re.MULTILINE,
)
WAIVABLE = ("RC-001", "RC-002", "RC-003")
WAIVER_RE = re.compile(r"reuse-ignore:\s*(RC-00[1-3])\s*[—–-]+\s*\S")
NOISE = ("import ", "from ", "export * ", "//", "#", "*", "/*", "using ", "package ")

Counts = Dict[str, Dict[str, int]]


class ReuseError(Exception):
    """Lỗi dùng: mốc hỏng, thư mục hay nhánh gốc không đọc được."""


@dataclass
class Settings:
    ui_home: Sequence[str] = UI_HOME
    ignore: Sequence[str] = ()
    max_lines: int = MAX_LINES
    counts: Optional[Counts] = None
    notes: List[str] = field(default_factory=list)
    known: Optional[AbstractSet[str]] = None  # tệp có ở nhánh gốc, chỉ khi so với nhánh gốc
    source: str = BASELINE


@dataclass
class Report:
    counts: Counts = field(default_factory=lambda: {rule: {} for rule in RULES})
    where: Dict[Tuple[str, str], List[str]] = field(default_factory=dict)
    files: int = 0

    def add(self, rule: str, path: str, amount: int, places: List[str]) -> None:
        if amount:
            self.counts[rule][path] = amount
            self.where[rule, path] = places


# ---------------------------------------------------------------- mốc


def _strings(data: Dict[str, Any], key: str, default: Sequence[str]) -> Sequence[str]:
    value = data.get(key, default)
    if not isinstance(value, (list, tuple)) or not all(isinstance(item, str) for item in value):
        raise ReuseError(f"`{key}` ở mốc phải là danh sách chuỗi")
    return value


def _is_count(value: object) -> bool:
    return isinstance(value, int) and not isinstance(value, bool) and value > 0


def parse_baseline(text: str) -> Settings:
    try:
        data = json.loads(text)
    except ValueError as exc:
        raise ReuseError(f"mốc không phải JSON: {exc}") from exc
    if not isinstance(data, dict) or data.get("schema") != SCHEMA or not isinstance(data.get("counts"), dict):
        raise ReuseError(f"mốc cần `schema: {SCHEMA}` và `counts`")
    counts: Counts = {rule: {} for rule in RULES}
    for rule, files in data["counts"].items():
        if rule not in RULES or not isinstance(files, dict) or not all(map(_is_count, files.values())):
            raise ReuseError(f"`counts.{rule}` ở mốc không hợp lệ")
        counts[rule] = files
    limit = data.get("max_lines", MAX_LINES)
    if not _is_count(limit):
        raise ReuseError("`max_lines` ở mốc phải là số nguyên dương")
    return Settings(
        _strings(data, "ui_home", UI_HOME),
        _strings(data, "ignore", ()),
        limit,
        counts,
        list(_strings(data, "notes", ())),
    )


def dump_baseline(settings: Settings, counts: Counts) -> bytes:
    data = {
        "schema": SCHEMA,
        "ui_home": list(settings.ui_home),
        "ignore": list(settings.ignore),
        "max_lines": settings.max_lines,
        "notes": settings.notes,
        "counts": {rule: dict(sorted(files.items())) for rule, files in counts.items()},
    }
    return (_json(data) + "\n").encode("utf-8")


def _json(data: object) -> str:
    return _printable(json.dumps(data, ensure_ascii=False, indent=1))


def _printable(text: str) -> str:
    """Tên tệp không phải UTF-8 thành `\\udcXX`, vừa in được vừa đúng cách viết của JSON nên đọc lại ra tên cũ."""
    return text.encode("utf-8", "backslashreplace").decode("utf-8")


def _git(root: Path, *args: str) -> "subprocess.CompletedProcess[bytes]":
    try:
        return subprocess.run(["git", "-C", str(root), *args], capture_output=True, timeout=60)
    except (OSError, subprocess.TimeoutExpired) as exc:
        raise ReuseError(f"không chạy được git: {exc}") from exc


def _tree(root: Path, ref: str, *paths: str) -> List[str]:
    """Tệp có ở `ref`, tính từ `root`. Lỗi git thì dừng: coi là "không có" sẽ lặng lẽ dùng mốc của chính PR."""
    done = _git(root, "ls-tree", "-r", "-z", "--name-only", ref, "--", *paths)
    if done.returncode:
        raise ReuseError(f"không đọc được cây của `{ref}`: {done.stderr.decode('utf-8', 'replace').strip()}")
    return [name for name in done.stdout.decode("utf-8", "surrogateescape").split("\0") if name]


def read_baseline(root: Path, name: str) -> Settings:
    path = root / name
    return parse_baseline(path.read_text(encoding="utf-8")) if path.is_file() else Settings()


def load_settings(root: Path, name: str, against: Optional[str]) -> Settings:
    """Mốc ở cây làm việc; có `--against` thì lấy mốc của nhánh gốc, để PR không tự nới mốc của mình."""
    if Path(name).is_absolute() or ".." in Path(name).parts:
        raise ReuseError("`--baseline` phải là đường dẫn tính từ gốc dự án, nằm trong dự án")
    if not against:
        return read_baseline(root, name)
    if _git(root, "rev-parse", "--verify", "--quiet", f"{against}^{{commit}}").returncode:
        raise ReuseError(f"không thấy `{against}`; chạy `git fetch` trước")
    if not _tree(root, against, name):
        settings = read_baseline(root, name)
        settings.source = f"{name} của cây làm việc ({against} chưa có mốc)"
        settings.known = frozenset(_tree(root, against))
        return settings
    shown = _git(root, "show", f"{against}:./{name}")
    if shown.returncode:
        raise ReuseError(f"không đọc được `{name}` ở `{against}`")
    settings = parse_baseline(shown.stdout.decode("utf-8", "replace"))
    settings.known, settings.source = frozenset(_tree(root, against)), f"{name} ở {against}"
    return settings


def baseline_problems(root: Path, name: str, base: Settings) -> List[str]:
    """PR làm mốc lỏng hơn nhánh gốc ở chỗ nào. Không bắt ở đây thì PR sau được hưởng mốc đã nới."""
    if base.known is None or base.counts is None:
        return []
    mine = read_baseline(root, name)
    if mine.counts is None:
        return [f"không thấy {name}; khôi phục tệp, hoặc gộp nhánh gốc vào nếu nhánh này tách ra trước khi có mốc"]
    out = [f"mốc bị nới: `{key}` thêm {extra}" for key in ("ui_home", "ignore") if (extra := _added(base, mine, key))]
    if mine.max_lines > base.max_lines:
        out.append(f"mốc bị nới: `max_lines` {base.max_lines} → {mine.max_lines}")
    # Siết cấu hình (bớt `ignore`, hạ `max_lines`) làm lộ nợ cũ: số ghi đúng bằng số đo theo cấu hình mới thì không phải nới.
    # Tệp PR này mới thêm thì không có nợ cũ nào để lộ.
    rows = worse(root, base, mine.counts)
    real = measure(root, mine).counts if rows else {}
    out += [
        f"mốc bị nới: {rule} {p}: {old} → {now}"
        for rule, p, old, now in rows
        if p not in base.known or now > real[rule].get(p, 0)
    ]
    # Để lại thì PR sau mượn được số nợ của tệp đã xoá.
    lost = sorted({path for files in mine.counts.values() for path in files if not (root / path).exists()})
    if lost:
        out.append(
            f"mốc còn ghi {len(lost)} tệp đã mất ({brief(lost)}): chạy `xt.py reuse-check --write-baseline` rồi commit"
        )
    return out


def brief(names: Sequence[str]) -> str:
    return ", ".join(names[:SHOWN]) + (f" và {len(names) - SHOWN} tệp khác" if len(names) > SHOWN else "")


def _added(base: Settings, mine: Settings, key: str) -> List[str]:
    """Mẫu thêm vào mà chưa mẫu nào ở nhánh gốc phủ: `legacy/a.tsx` nằm trong `legacy/*` thì là thu hẹp."""
    wide = [pattern for pattern in getattr(base, key) if not re.search(r"[?\[]", pattern)]
    return sorted(p for p in set(getattr(mine, key)) - set(getattr(base, key)) if not _matches(p, wide))


# ---------------------------------------------------------------- đo


def _matches(path: str, patterns: Sequence[str]) -> bool:
    return any(fnmatch.fnmatchcase(path, pattern) for pattern in patterns)


def list_files(root: Path, ignore: Sequence[str]) -> List[str]:
    done = _git(root, "ls-files", "-z", "--cached", "--others", "--exclude-standard")
    if done.returncode:
        raise ReuseError(f"`{root}` không phải repo git")
    names = sorted(set(done.stdout.decode("utf-8", "surrogateescape").split("\0")))
    wanted = SOURCE | STYLED
    return [n for n in names if Path(n).suffix in wanted and not SKIP_RE.search(n) and not _matches(n, ignore)]


def read_source(path: Path) -> Optional[str]:
    if path.is_symlink() or not path.is_file() or path.stat().st_size > MAX_BYTES:
        return None
    return path.read_text(encoding="utf-8", errors="replace")


def _blank(match: "re.Match[str]") -> str:
    found = match.group()
    return found if found[0] in "\"'`" else "\n" * found.count("\n")


def _clean(text: str) -> List[str]:
    return HIDDEN_RE.sub(_blank, COMMENT_RE.sub(_blank, text)).split("\n")


def _waived(raw: List[str], index: int, rule: str) -> bool:
    return any(rule in WAIVER_RE.findall(line) for line in raw[max(0, index - 1) : index + 1])


def _hits(rule: str, line: str, css: bool) -> int:
    if rule == "RC-001":
        return len(RAW_RE.findall(line))
    if rule == "RC-003":
        return len(STYLE_RE.findall(line))
    if TOKEN_RE.match(line):
        return 0
    return len(CSS_COLOR_RE.findall(SELECTOR_RE.sub("", line)) if css else COLOR_RE.findall(LINK_RE.sub("", line)))


def scan_lines(path: str, text: str, settings: Settings, report: Report) -> None:
    suffix = Path(path).suffix
    if suffix not in STYLED:
        return
    raw, clean = text.split("\n"), _clean(text)
    rules = ["RC-002"]
    if suffix in MARKUP:
        rules += ["RC-003"] if _matches(path, settings.ui_home) else ["RC-001", "RC-003"]
        total = len(raw) - (raw[-1] == "")
        report.add("RC-004", path, max(0, total - settings.max_lines), [f"{total} dòng, trần {settings.max_lines}"])
    for rule in rules:
        found = [(n, _hits(rule, line, suffix not in MARKUP)) for n, line in enumerate(clean)]
        kept = [(n, hits) for n, hits in found if hits and not _waived(raw, n, rule)]
        report.add(rule, path, sum(hits for _, hits in kept), [f"dòng {n + 1}: {raw[n].strip()[:90]}" for n, _ in kept])


def scan_duplicates(texts: Dict[str, str], report: Report) -> None:
    lines: Dict[str, List[Tuple[int, str]]] = {}
    seen: Dict[int, List[Tuple[str, int]]] = defaultdict(list)
    for path, text in texts.items():
        kept = [(n, line.strip()) for n, line in enumerate(text.split("\n"), 1)]
        lines[path] = [(n, line) for n, line in kept if len(line) >= MIN_LINE and not line.startswith(NOISE)]
        body = [line for _, line in lines[path]]
        for start in range(len(body) - WINDOW + 1):
            seen[hash(tuple(body[start : start + WINDOW]))].append((path, start))
    covered: Dict[str, set[int]] = defaultdict(set)
    partner: Dict[str, Counter[str]] = defaultdict(Counter)
    for spots in seen.values():
        # Chỗ trùng xếp theo tệp rồi theo dòng, nên xét đầu và cuối là đủ biết có chỗ khác không chồng lên chỗ này.
        for path, start in spots:
            other = next((o for o in (spots[0], spots[-1]) if o[0] != path or abs(o[1] - start) >= WINDOW), None)
            if other:
                covered[path].update(range(start, start + WINDOW))
                partner[path][f"{other[0]}:{lines[other[0]][other[1]][0]}"] += 1
    for path, indexes in covered.items():
        first = lines[path][min(indexes)][0]
        places = [f"từ dòng {first}, giống {other}" for other, _ in partner[path].most_common(SHOWN)]
        report.add("RC-005", path, len(indexes), places)


def measure(root: Path, settings: Settings) -> Report:
    report, texts = Report(), {}
    for name in list_files(root, settings.ignore):
        text = read_source(root / name)
        if text is None:
            continue
        report.files += 1
        scan_lines(name, text, settings, report)
        if Path(name).suffix in SOURCE:
            texts[name] = text
    scan_duplicates(texts, report)
    return report


# ---------------------------------------------------------------- so với mốc


def worse(root: Path, base: Settings, new: Counts) -> List[Tuple[str, str, int, int]]:
    """Tệp tệ hơn mốc: (luật, tệp, mốc, nay). Tệp đổi tên mang theo mốc nhỏ nhất đủ chứa của một tệp đã mất."""
    out = []
    old, known = base.counts or {}, base.known
    for rule in RULES:
        # Tệp còn đó mà đã dọn sạch thì không cho ai mượn mốc: dọn chỗ này không được đổi lấy viết ẩu chỗ khác.
        lost = {
            path: n for path, n in old.get(rule, {}).items() if path not in new[rule] and not (root / path).exists()
        }
        for path, count in sorted(new[rule].items()):
            before = old.get(rule, {}).get(path, 0)
            if count <= before:
                continue
            # Tệp mất trong chính PR này chỉ truyền mốc cho tệp PR này thêm; mất từ trước (mốc cũ chưa ghi lại) thì cho cả tệp đang có.
            heirs = [(n, p) for p, n in lost.items() if n >= count and not (known and p in known and path in known)]
            if before or not heirs:
                out.append((rule, path, before, count))
            else:
                del lost[min(heirs)[1]]
    return out


def tightened(old: Counts, new: Counts) -> Counts:
    """Mốc chỉ hạ: mỗi tệp lấy số nhỏ hơn giữa mốc và hiện tại."""
    return {
        rule: {path: min(count, old[rule].get(path, count)) for path, count in files.items()}
        for rule, files in new.items()
    }


def write_baseline(root: Path, name: str, settings: Settings, report: Report, reason: Optional[str]) -> int:
    old = settings.counts
    risen = worse(root, settings, report.counts) if old is not None else []
    if risen and not (reason or "").strip():
        print(f"reuse-check: {len(risen)} tệp tệ hơn mốc nên không ghi. Sửa, hoặc nêu lý do bằng `--accept-worse`.")
        return show_worse(risen, report)
    if risen:
        settings.notes.append(f"nới {len(risen)} tệp: {str(reason).strip()}")
    counts = report.counts if old is None or risen else tightened(old, report.counts)
    draft = root / f"{name}.tmp"
    draft.write_bytes(dump_baseline(settings, counts))
    os.replace(draft, root / name)
    print(f"reuse-check: đã ghi mốc {name} — {summary(counts)}")
    return 0


# ---------------------------------------------------------------- CLI


def summary(counts: Counts) -> str:
    return " · ".join(f"{rule} {sum(files.values())} ở {len(files)} tệp" for rule, files in counts.items())


def show_worse(rows: List[Tuple[str, str, int, int]], report: Report) -> int:
    for rule, path, before, now in rows:
        print(_printable(f"✗ {rule} {path}: {before} → {now} ({RULES[rule]})"))
        for place in report.where[rule, path][:SHOWN]:
            print(_printable(f"    {place}"))
    return 1


def judge(args: argparse.Namespace, base: Settings, report: Report, loose: List[str]) -> int:
    if base.counts is None and not args.strict:
        print(f"reuse-check: {report.files} tệp, chưa có mốc nên chỉ báo cáo — {summary(report.counts)}")
        print(f"Bật cổng: `xt.py reuse-check --write-baseline` rồi commit {args.baseline}.")
        return 0
    against = "đòi không còn nợ" if args.strict else f"so với {base.source}"
    print(f"reuse-check: {report.files} tệp, {against} — {summary(report.counts)}")
    for item in loose:
        print(_printable(f"✗ {item}"))
    rows = worse(Path(args.root), base, report.counts)
    if rows:
        waivable = any(rule in WAIVABLE for rule, *_ in rows)
        hint = "; có lý do thật thì `reuse-ignore: RC-00N — <lý do>` ở đúng dòng" if waivable else ""
        print(f"Dùng component/token/hàm sẵn có{hint}.")
        return show_worse(rows, report)
    return 1 if loose else 0


def as_json(args: argparse.Namespace, base: Settings, report: Report, loose: List[str], has_baseline: bool) -> int:
    rows = worse(Path(args.root), base, report.counts)
    keys = ("rule", "path", "before", "now")
    data = {"files": report.files, "has_baseline": has_baseline, "counts": report.counts, "baseline_problems": loose}
    print(_json({**data, "worse": [dict(zip(keys, row, strict=True)) for row in rows]}))
    return 1 if (rows or loose) and (args.strict or has_baseline) else 0


def run(args: argparse.Namespace) -> int:
    root = Path(args.root)
    try:
        settings = load_settings(root, args.baseline, args.against)
        report = measure(root, settings)
        loose = baseline_problems(root, args.baseline, settings)
    except (OSError, ReuseError) as exc:
        print(f"reuse-check: {exc}", file=sys.stderr)
        return 2
    base = Settings() if args.strict else settings
    if args.json:
        return as_json(args, base, report, loose, settings.counts is not None)
    if args.write_baseline:
        return write_baseline(root, args.baseline, settings, report, args.accept_worse)
    return judge(args, base, report, loose)


def register(sub: Any, _core: Any = None) -> None:
    parser = sub.add_parser("reuse-check", help="chặn viết lại component, màu cứng, tệp phình và mã trùng (so với mốc)")
    parser.add_argument("--root", default=".", help="gốc dự án cần đo")
    parser.add_argument("--baseline", default=BASELINE, metavar="FILE", help="tệp mốc, đường dẫn tính từ gốc dự án")
    parser.add_argument("--against", metavar="REF", help="so với mốc ở nhánh gốc (dùng trong CI, vd origin/main)")
    parser.add_argument("--write-baseline", action="store_true", help="ghi mốc; mốc đã có thì chỉ hạ, không nâng")
    parser.add_argument("--accept-worse", metavar="LÝ DO", help="cho ghi mốc cao hơn, lý do lưu vào `notes`")
    parser.add_argument("--strict", action="store_true", help="bỏ qua mốc: còn nợ là đỏ (dự án mới)")
    parser.add_argument("--json", action="store_true")
    parser.set_defaults(fn=run)
