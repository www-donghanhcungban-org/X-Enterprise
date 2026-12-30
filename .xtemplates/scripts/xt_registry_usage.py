"""Mức dùng thật trong sổ đăng ký (T-5797): blueprint hay chỉ harness, số bản và số ngày tụt, MUST `[x]` có lệnh kiểm.

Hai khoá tuỳ chọn mở rộng schema 1 (tệp cũ không có chúng vẫn hợp lệ): `usage` ở mỗi sản phẩm — dữ kiện đọc từ repo
đích ở ngày `checked` — và `max_behind` ở gốc — số bản được tụt trước khi `--strict` đỏ. Số bản/ngày tụt tính từ tag
`vX.Y.Z` của kho khung lúc chạy, không lưu vào tệp. T-5874 đọc clone tại SHA đã ghim. `core` là mô-đun `xt` do nơi gọi truyền vào.
"""

from __future__ import annotations

import argparse
import datetime as _dt
import json
import re
import sys
import tempfile
from pathlib import Path
from typing import Any, Callable, Dict, List, Optional, Tuple

Version = Tuple[int, ...]
Releases = Dict[Version, _dt.date]
Behind = Tuple[Optional[int], Optional[int]]  # (số bản, số ngày); None = không xác định được
TAG_RE = re.compile(r"v((?:0|[1-9][0-9]{0,8})(?:\.(?:0|[1-9][0-9]{0,8})){2}) ([0-9]{4}-[0-9]{2}-[0-9]{2})")
TOLERABLE = ("patch", "minor")  # `major` luôn đỏ: một bản major không phải "tụt một bản"


def _count(value: Any) -> bool:
    return type(value) is int and value >= 0  # `True`/`1.0` không phải số đếm


def _fields(core: Any, kind: str) -> Dict[str, Tuple[Callable[[Any], bool], str]]:
    spec: Dict[str, Tuple[Callable[[Any], bool], str]] = {
        "kind": (lambda v: v == kind, "phải là blueprint|harness"),
        "checked": (lambda v: core._reg_date(v) is not None, "phải là YYYY-MM-DD có thật"),
    }
    if kind == "harness":
        spec["reason"] = (core._reg_text, "phải là chuỗi không rỗng")
    else:
        for key in ("must_done", "must_checked"):
            spec[key] = (_count, "phải là số nguyên không âm")
    return spec


def _branch(value: Any) -> bool:
    return bool(
        isinstance(value, str)
        and value != "HEAD"
        and ".." not in value
        and re.fullmatch(r"[A-Za-z0-9_][A-Za-z0-9_./-]*", value)
        and all(part and not part.startswith(".") and not part.endswith((".", ".lock")) for part in value.split("/"))
    )


def usage_errors(core: Any, usage: Any, where: str) -> List[str]:
    if usage is None:
        return []
    if not isinstance(usage, dict):
        return [f"{where}: phải là object hoặc null"]
    kind = usage.get("kind")
    if kind not in ("blueprint", "harness"):
        return [f"{where}.kind: phải là blueprint|harness"]
    fields = _fields(core, kind)
    if "branch" in usage or "revision" in usage:
        fields["branch"] = (_branch, "tên nhánh nhận không hợp lệ")
        fields["revision"] = (core._reg_match(core.COMMIT_SHA_RE), "cần SHA đầy đủ")
    errs: List[str] = core._reg_fields(usage, where, fields)
    if not errs and kind == "blueprint" and usage["must_checked"] > usage["must_done"]:
        return [f"{where}.must_checked: không được lớn hơn must_done"]
    return errs


def split_extensions(core: Any, data: Dict[str, Any], products: List[Any]) -> Tuple[List[str], List[Any]]:
    """(lỗi của `max_behind`/`usage`, sản phẩm đã bỏ `usage`) để schema gốc kiểm phần còn lại; không sửa `data`."""
    errs: List[str] = []
    if "max_behind" in data and not _count(data["max_behind"]):
        errs.append("max_behind: phải là số nguyên không âm")
    rest: List[Any] = []
    for i, product in enumerate(products):
        if isinstance(product, dict) and "usage" in product:
            errs += usage_errors(core, product["usage"], f"products[{i}].usage")
            product = {k: v for k, v in product.items() if k != "usage"}
        rest.append(product)
    return errs, rest


def _read(core: Any, clone: Path, *args: str) -> str:
    env = {**core._go_git_env(), "GIT_NO_LAZY_FETCH": "1", "GIT_ALLOW_PROTOCOL": ""}
    result = core._git(clone, *args, env=env)
    if result.returncode or "\ufffd" in result.stdout:
        raise ValueError(f"không đọc được {args[-1]} từ clone cục bộ")
    return str(result.stdout)


def _blob(core: Any, clone: Path, sha: str, name: str) -> Optional[str]:
    entry = _read(core, clone, "--literal-pathspecs", "ls-tree", sha, "--", name)
    if not entry:
        return None
    if not entry.startswith(("100644 blob ", "100755 blob ")):
        raise ValueError(f"{name} phải là tệp thường")
    return _read(core, clone, "cat-file", "blob", f"{sha}:{name}")


def _snapshot_usage(core: Any, clone: Path, sha: str) -> Dict[str, Any]:
    raw = _blob(core, clone, sha, "BLUEPRINT.md")
    if raw is None:
        return {"kind": "harness", "reason": "không có BLUEPRINT.md ở gốc nhánh nhận"}
    with tempfile.TemporaryDirectory() as temp:
        bp = Path(temp) / "BLUEPRINT.md"
        bp.write_text(raw, encoding="utf-8")
        if backlog := core.blueprint_backlog(Path("BLUEPRINT.md"), raw):
            if backlog.is_absolute() or ".." in backlog.parts or backlog == Path(bp.name):
                raise ValueError("đường dẫn backlog không hợp lệ")
            text = _blob(core, clone, sha, backlog.as_posix())
            if text is not None:
                dest = bp.parent / backlog
                dest.parent.mkdir(parents=True, exist_ok=True)
                dest.write_text(text, encoding="utf-8")
        status = core.blueprint_status(bp)
        checks = core.blueprint_checks(bp)["checks"]
    if status["bad_lines"] or status["empty_checks"] or any(not check["cmd"] for check in checks):
        raise ValueError("blueprint hoặc backlog không hợp lệ")
    counts = status["unchecked_must_ratio"]
    return {"kind": "blueprint", "must_done": counts["total"], "must_checked": counts["total"] - counts["count"]}


def update(core: Any, args: argparse.Namespace, product: Dict[str, Any], clone: Path) -> str:
    """Cả hai lệnh dùng cùng khoá và ghi một lần khi toàn bộ lô hợp lệ (ADR-0198)."""
    if args.registry_cmd == "pull":
        return str(core._reg_pull_product(product, clone))
    if not _branch(args.branch):
        raise ValueError("tên nhánh nhận không hợp lệ")
    try:
        ref = f"refs/remotes/origin/{args.branch}"
        sha = _read(core, clone, "show-ref", "--verify", "--hash", ref).strip()
        raw = _blob(core, clone, sha, ".xtemplates/VERSION") or ""
        version = re.sub(r" \([0-9a-f]{4,64}(?: \d{4}-\d\d-\d\d)?\)$", "", raw.strip())
        if not core.REGISTRY_SEMVER_RE.fullmatch(version):
            raise ValueError("thiếu hoặc sai .xtemplates/VERSION")
        usage = _snapshot_usage(core, clone, sha)
    except ValueError as exc:
        raise ValueError(f"{product['repo']} ({args.branch}): {exc}") from exc
    previous = product.get("usage") or {}
    if usage["kind"] == previous.get("kind") == "harness":
        usage["reason"] = previous["reason"]
    product["core"] = version
    product["usage"] = dict(usage, branch=args.branch, revision=sha, checked=_dt.date.today().isoformat())
    return ""


def releases(core: Any, root: Path) -> Releases:
    """Bản đã phát hành theo tag `vX.Y.Z` của kho khung. `root` không phải gốc kho git (khung cài ở `.xtemplates/`: tag
    xung quanh là của dự án) hoặc git lỗi → rỗng."""
    if not (root / ".git").exists():
        return {}
    fmt = "--format=%(refname:short) %(creatordate:short)"
    run = core._git(root, "for-each-ref", fmt, "refs/tags/v*", env=core._go_git_env())
    if run.returncode != 0:
        return {}
    matches = (TAG_RE.fullmatch(line) for line in run.stdout.splitlines())
    return {_version(m[1]): _dt.date.fromisoformat(m[2]) for m in matches if m}


def _version(text: str) -> Version:
    return tuple(int(part) for part in text.split("."))


def behind(have: Optional[str], version: Optional[str], tags: Releases, today: _dt.date) -> Behind:
    """Số bản đã phát hành sau `have` tới `VERSION` khung, và số ngày kể từ bản đầu tiên bị lỡ. Không có tag của chính
    `have` (clone nông, không git) → không xác định. `VERSION` chưa gắn tag vẫn tính là một bản. Thiếu tag ở giữa thì
    số bản minor lệch là cận dưới: clone thiếu tag không được báo tụt ít hơn thật."""
    if have is None or version is None:
        return None, None
    mine, latest = _version(have), _version(version.split("-")[0].split("+")[0])
    if mine >= latest:
        return 0, 0
    if mine not in tags:
        return None, None
    missed = {v for v in tags if mine < v <= latest} | {latest}
    dates = [tags[v] for v in missed if v in tags]
    count = max(len(missed), latest[1] - mine[1] if latest[0] == mine[0] else 0)
    return count, max((today - min(dates)).days, 0) if dates else 0


def _over(drift: Optional[str], count: Optional[int], limit: int) -> bool:
    if drift in (None, "current"):
        return False
    return drift not in TOLERABLE or count is None or count > limit


def over_limit(report: Dict[str, Any], limit: int, tags: Releases, today: _dt.date) -> List[str]:
    """Khung hoặc gói vượt ngưỡng, mỗi mục một câu ngắn."""
    out: List[str] = []
    for row in report["products"]:
        pack = row["pack"]["version"] if row["pack"] else None
        for name, drift, have in (("khung", row["core_drift"], row["core"]), ("gói", row["pack_drift"], pack)):
            count = behind(have, report["version"], tags, today)[0]
            if _over(drift, count, limit):
                out.append(
                    f"{row['repo']} ({name}: {drift}, {'không đếm được' if count is None else f'tụt {count} bản'})"
                )
    return out


def strict_exit(report: Dict[str, Any], limit: Optional[int], tags: Releases, today: _dt.date) -> int:
    """Không khai `max_behind`: hợp đồng cũ (mọi lệch đều đỏ). Có khai: chỉ đỏ khi quá ngưỡng hoặc không đếm được, và
    nêu tên dự án vượt. Ngoại lệ hết hạn luôn đỏ."""
    if limit is None:
        return 1 if report["expired"] or report["drift"] else 0
    over = over_limit(report, limit, tags, today)
    if over:
        print(f"✗ quá ngưỡng tụt {limit} bản: {', '.join(over)}", file=sys.stderr)
    return 1 if over or report["expired"] else 0


def usage_report(data: Dict[str, Any], report: Dict[str, Any], tags: Releases, today: _dt.date) -> Dict[str, Any]:
    """Báo cáo gốc thêm `usage`, `releases_behind`, `days_behind` mỗi dòng và `max_behind` ở gốc."""
    rows = []
    for product, row in zip(data["products"], report["products"], strict=True):
        count, days = behind(row["core"], report["version"], tags, today)
        rows.append({**row, "usage": product.get("usage"), "releases_behind": count, "days_behind": days})
    return {**report, "products": rows, "max_behind": data.get("max_behind")}


def _must_text(usage: Optional[Dict[str, Any]]) -> str:
    if usage is None:
        return "—"
    if usage["kind"] == "harness":
        return f"—  {usage['reason']}"
    done, checked = usage["must_done"], usage["must_checked"]
    return f"{checked}/{done} ({round(100 * checked / done)} %)" if done else f"{checked}/{done}"


def usage_text(out: Dict[str, Any], file: str) -> str:
    lines = [f"mức dùng {file} — khung {out['version'] or 'không rõ VERSION'}"]
    lines.append(f"  {'repo':<48} {'mức dùng':<10} {'bản tụt':<8} {'ngày tụt':<9} MUST [x] có lệnh kiểm")
    kinds: List[str] = []
    for row in out["products"]:
        usage = row["usage"]
        kind = usage["kind"] if usage else "—"
        kinds.append(kind)
        count, days = ("—" if v is None else str(v) for v in (row["releases_behind"], row["days_behind"]))
        lines.append(f"  {row['repo']:<48} {kind:<10} {count:<8} {days:<9} {_must_text(usage)}")
    lines.append(
        f"{len(kinds)} sản phẩm · blueprint {kinds.count('blueprint')} · chỉ harness {kinds.count('harness')}"
        f" · chưa ghi {kinds.count('—')}"
    )
    return "\n".join(lines)


def finish(core: Any, args: argparse.Namespace, data: Dict[str, Any], report: Dict[str, Any], today: _dt.date) -> int:
    """In báo cáo của `xt.py registry` (`--usage`: bảng mức dùng) và trả mã thoát."""
    limit = data.get("max_behind")
    tags = releases(core, args.framework.resolve().parent) if args.usage or limit is not None else {}
    out = usage_report(data, report, tags, today) if args.usage else report
    text = usage_text if args.usage else core._registry_text
    print(json.dumps(out, ensure_ascii=False) if args.json else text(out, args.file))
    return strict_exit(report, limit, tags, today) if args.strict else 0
