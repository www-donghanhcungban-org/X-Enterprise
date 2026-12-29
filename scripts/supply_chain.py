"""Kiểm chuỗi cung ứng: license phụ thuộc, ngoại lệ lỗ hổng còn hạn, vòng đời runtime (BASE-DEP-003/004/005).

Lệnh:
  licenses    mọi gói cài trong môi trường hiện tại phải nằm trong allowlist hoặc có ngoại lệ còn hạn
  exceptions  kiểm file ngoại lệ lỗ hổng; in các cờ `--ignore-vuln` cho pip-audit
  eol         phiên bản Python ghim trong `.python-version` phải còn hỗ trợ ≥ 90 ngày (endoflife.date)
  newdeps     gói Python và NuGet mới trong tệp khoá phải được nêu trong mô tả PR (biến PR_BODY)
"""

from __future__ import annotations

import argparse
import json
import os
import re
import subprocess
import sys
import urllib.request
from collections.abc import Callable, Iterable
from datetime import UTC, date, datetime, timedelta
from importlib import metadata
from pathlib import Path
from typing import Any

ROOT = Path(__file__).resolve().parents[1]
LICENSE_POLICY = ROOT / "license-policy.json"
VULN_EXCEPTIONS = ROOT / "security-exceptions.json"
EOL_URL = "https://endoflife.date/api/python.json"
EOL_MARGIN_DAYS = 90
FIELDS = ("reason", "approved_by", "expires")


def _expired(entry: dict[str, Any], today: date) -> bool:
    return date.fromisoformat(str(entry["expires"])) < today


# Dùng `fullmatch` (không phải `match` + `$`, vì `$` khớp cả trước dấu xuống dòng cuối) và chỉ nhận chữ số ASCII.
VULN_ID = re.compile(r"CVE-\d{4}-\d{4,}|GHSA(-[0-9a-z]{4}){3}|PYSEC-\d{4}-\d+", re.ASCII)
MAX_VULN_EXCEPTION_DAYS = 366  # ngoại lệ lỗ hổng chỉ miễn tối đa một năm, hết hạn phải xét lại


def _check_entries(entries: Any, key: str, today: date, *, max_days: int | None = None) -> list[str]:
    """Mỗi ngoại lệ có đủ trường, ngày hợp lệ, chưa quá hạn và (nếu có) không vượt trần thời gian."""
    if not isinstance(entries, list):
        return [f"'{key}' phải là danh sách"]
    problems = []
    for entry in entries:
        label = str(entry.get(key, "?")) if isinstance(entry, dict) else "?"
        if not isinstance(entry, dict) or any(not str(entry.get(f, "")).strip() for f in (key, *FIELDS)):
            problems.append(f"{label}: thiếu một trong {key}, {', '.join(FIELDS)}")
            continue
        try:
            if _expired(entry, today):
                problems.append(f"{label}: ngoại lệ đã quá hạn {entry['expires']}")
            elif max_days is not None and date.fromisoformat(str(entry["expires"])) > today + timedelta(
                days=max_days
            ):
                problems.append(f"{label}: expires vượt trần {max_days} ngày")
        except ValueError:
            problems.append(f"{label}: expires phải là YYYY-MM-DD")
    return problems


def package_licenses() -> dict[str, set[str]]:
    """SPDX/ghi chú license của từng gói cài; rỗng nghĩa là không rõ."""
    found: dict[str, set[str]] = {}
    for dist in metadata.distributions():
        md = dist.metadata
        values = {md.get("License-Expression") or ""}
        values |= {
            c.split("::")[-1].strip() for c in md.get_all("Classifier") or [] if c.startswith("License ::")
        }
        license_field = (md.get("License") or "").strip()
        if license_field and "\n" not in license_field and len(license_field) < 80:
            values.add(license_field)
        found[str(md["Name"]).lower()] = {v for v in values if v}
    return found


def check_licenses(policy: dict[str, Any], packages: dict[str, set[str]], today: date) -> list[str]:
    allow = set(policy.get("allow", []))
    problems = _check_entries(policy.get("exceptions", []), "package", today)
    excepted: set[tuple[str, str]] = set()
    entries = policy.get("exceptions", [])
    if isinstance(entries, list):
        for entry in entries:
            if not isinstance(entry, dict) or "package" not in entry:
                continue
            license_id = entry.get("license")
            if not isinstance(license_id, str) or not license_id.strip():
                problems.append(f"{entry['package']}: thiếu license của ngoại lệ")
                continue
            excepted.add((str(entry["package"]).lower(), license_id))
    aliases = {"Mozilla Public License 2.0 (MPL 2.0)": "MPL-2.0"}
    for name, licenses in sorted(packages.items()):
        if name == "pywin32" and "Python Software Foundation License" in licenses:
            licenses = licenses - {"PSF"}
        if licenses and all((name, aliases.get(item, item)) in excepted for item in licenses):
            continue
        if not licenses:
            problems.append(f"{name}: không rõ license")
        elif not licenses <= allow:
            problems.append(f"{name}: {sorted(licenses)} không nằm trong allowlist")
    return problems


def check_nuget_inventory(locks: Iterable[Path], inventory: dict[str, Any]) -> list[str]:
    """Đối chiếu giấy phép đã ghi từ nuspec với đúng nội dung gói trong mọi tệp khóa."""
    policy = _load(LICENSE_POLICY, {})
    allowed = set(policy.get("allow", []))
    scoped = policy.get("nuget_package_allow", {})
    seen: set[str] = set()
    problems: list[str] = []
    for path in locks:
        for group in json.loads(path.read_text(encoding="utf-8-sig"))["dependencies"].values():
            for name, package in group.items():
                if package["type"].lower() == "project":
                    continue
                key = f"{name}@{package['resolved']}".lower()
                seen.add(key)
                record = inventory.get(key, {})
                if (
                    not isinstance(record, dict)
                    or not isinstance(record.get("license"), str)
                    or not record["license"].strip()
                    or (record["license"] not in allowed and scoped.get(key) != record["license"])
                    or not package.get("contentHash")
                    or record.get("contentHash") != package["contentHash"]
                ):
                    problems.append(f"{path.name}: cần rà giấy phép NuGet {key}")
    problems.extend(f"NuGet không còn trong tệp khóa: {key}" for key in sorted(inventory.keys() - seen))
    if not seen:
        problems.append("Không tìm thấy gói NuGet")
    return problems


def ignore_flags(exceptions: Any, today: date) -> tuple[list[str], list[str]]:
    problems = _check_entries(exceptions, "cve", today, max_days=MAX_VULN_EXCEPTION_DAYS)
    if not problems:
        problems = [
            f"{e['cve']!r}: định dạng không phải CVE/GHSA/PYSEC"
            for e in exceptions
            if not VULN_ID.fullmatch(str(e["cve"]))
        ]
    flags: list[str] = []
    if not problems:
        for entry in exceptions:
            flags += ["--ignore-vuln", str(entry["cve"])]
    return flags, problems


def check_eol(pinned: str, cycles: Iterable[dict[str, Any]], today: date) -> list[str]:
    cycle = ".".join(pinned.strip().split(".")[:2])
    for item in cycles:
        if item.get("cycle") == cycle:
            eol = item.get("eol")
            if eol is False:
                return []
            if isinstance(eol, str) and date.fromisoformat(eol) > today + timedelta(days=EOL_MARGIN_DAYS):
                return []
            return [f"Python {cycle} hết hỗ trợ bảo mật vào {eol} (< {EOL_MARGIN_DAYS} ngày nữa hoặc đã qua)"]
    return [f"Python {cycle} không có trong endoflife.date"]


_PINNED = re.compile(r"^\+([A-Za-z0-9][A-Za-z0-9_.-]*)==", re.MULTILINE)
_REMOVED = re.compile(r"^-([A-Za-z0-9][A-Za-z0-9_.-]*)==", re.MULTILINE)
# packages.lock.json: tên gói là khoá thụt đúng 6 dấu cách. Mục kiểu Project là mã của chính repo, không phải gói.
_NUGET_PINNED = re.compile(r'^\+ {6}"([^"]+)": \{$(?!\n[+ ] {8}"type": "Project")', re.MULTILINE)
_NUGET_REMOVED = re.compile(r'^- {6}"([^"]+)": \{$', re.MULTILINE)


def added_packages(diff: str) -> set[str]:
    """Gói mới xuất hiện ở lockfile (có dòng `+gói==ver` mà trước đó chưa có dòng `-gói==`), gồm cả gói NuGet."""
    names = lambda pattern, text: {_canonical(n) for n in pattern.findall(text)}  # noqa: E731 - lambda cục bộ ngắn
    # Chỉ đọc khoá JSON trong packages.lock.json: voice-models.json cũng có tên tệp thụt 6 dấu cách.
    files = re.split(r"^diff --git ", diff, flags=re.MULTILINE)
    added: set[str] = set()
    for part in files:
        # Xóa ở tệp khác không miễn rà soát gói vừa thêm vào tệp này.
        added.update(names(_PINNED, part) - names(_REMOVED, part))
        if part.partition("\n")[0].endswith("packages.lock.json"):
            added.update(names(_NUGET_PINNED, part) - names(_NUGET_REMOVED, part))
    return added


def _canonical(name: str) -> str:
    """Tên gói theo PEP 503: chữ thường, mọi dãy `-`, `_`, `.` thành một dấu `-`."""
    return re.sub(r"[-_.]+", "-", name.lower())


def check_pr_dependencies(added: set[str], body: str) -> list[str]:
    """Mục "Phụ thuộc mới" trong mô tả PR phải nêu tên từng gói mới (template nhắc thêm license, lý do, phương án
    thay thế; máy chỉ kiểm tên gói, phần còn lại do người duyệt PR đọc)."""
    if not added:
        return []
    match = re.search(
        r"^#{1,6}\s*Phụ thuộc mới\s*$(.*?)(?=^#{1,6}\s|\Z)", body or "", re.MULTILINE | re.DOTALL
    )
    section = re.sub(r"<!--.*?-->", "", match.group(1) if match else "", flags=re.DOTALL)  # bỏ chú thích mẫu
    # Chỉ gộp dấu phân cách nằm GIỮA hai ký tự chữ-số (zope.interface → zope-interface); dấu chấm cuối câu giữ nguyên.
    section = re.sub(r"(?<=[a-z0-9])[-_.]+(?=[a-z0-9])", "-", section.lower())
    # Khớp nguyên tên gói: `attrs` không được tính là đã nêu khi chỉ có `cattrs`; dấu chấm cuối câu không làm lệch.
    missing = sorted(
        name
        for name in added
        if not re.search(rf"(?<![a-z0-9]-)(?<![a-z0-9]){re.escape(name)}(?!-?[a-z0-9])", section)
    )
    return [f"mục 'Phụ thuộc mới' thiếu gói: {', '.join(missing)}"] if missing else []


def _load(path: Path, default: Any) -> Any:
    return json.loads(path.read_text(encoding="utf-8")) if path.is_file() else default


def _fetch_cycles(url: str = EOL_URL) -> list[dict[str, Any]]:
    if not url.startswith("https://"):
        raise ValueError("chỉ nhận HTTPS")
    with urllib.request.urlopen(url, timeout=20) as response:  # noqa: S310 - HTTPS cố định, đã kiểm lược đồ
        data = json.load(response)
    if not isinstance(data, list):
        raise ValueError("endoflife.date trả dữ liệu không phải danh sách")
    return data


def main(argv: list[str] | None = None, *, fetch: Callable[[], list[dict[str, Any]]] = _fetch_cycles) -> int:
    parser = argparse.ArgumentParser(
        description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter
    )
    parser.add_argument("command", choices=["licenses", "exceptions", "eol", "newdeps"])
    parser.add_argument("--base", default="origin/main", help="nhánh đích để so lockfile (newdeps)")
    options = parser.parse_args(argv)
    command = options.command
    today = datetime.now(UTC).date()
    if command == "newdeps":
        diff = subprocess.run(  # noqa: S603 - tham số cố định, không qua shell
            [  # noqa: S607 - git có trong PATH của runner
                "git",
                "diff",
                f"{options.base}...HEAD",
                "--",
                "requirements/",
                "pyproject.toml",
                "*packages.lock.json",
            ],
            capture_output=True,
            text=True,
            cwd=ROOT,
            check=True,
            timeout=60,
        ).stdout
        problems = check_pr_dependencies(added_packages(diff), os.environ.get("PR_BODY", ""))
    elif command == "licenses":
        problems = check_licenses(_load(LICENSE_POLICY, {}), package_licenses(), today)
        locks = [path for tree in ("desktop", "addin") for path in (ROOT / tree).rglob("packages.lock.json")]
        problems.extend(check_nuget_inventory(locks, _load(ROOT / "docs/ops/nuget-licenses.json", {})))
    elif command == "exceptions":
        flags, problems = ignore_flags(_load(VULN_EXCEPTIONS, []), today)
        if flags:
            print("\n".join(flags))  # mỗi tham số một dòng để workflow nạp vào mảng, không bị tách từ
    else:
        problems = check_eol((ROOT / ".python-version").read_text(encoding="utf-8"), fetch(), today)
    for problem in problems:
        print(problem, file=sys.stderr)
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
