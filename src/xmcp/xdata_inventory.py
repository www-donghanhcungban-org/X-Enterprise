"""Read-only inventory before moving records into the current vault. Copies and writes nothing."""

import hashlib
import re
import shutil
import sqlite3
from collections.abc import Iterator
from contextlib import closing
from pathlib import Path
from typing import Any

from .memory import Memory
from .xdata import _within, binding, configured_root, identity, parts, pin, plain

AREAS = ("Projects", "Office", "Library", "Exports")
_CODE = re.compile(r"[\w-]{1,64}")


def _files(
    folder: Path, shown: str, problems: list[dict[str, str]], folders: set[str]
) -> Iterator[dict[str, Any]]:
    """Yield every file under `folder`. Anything that cannot be copied faithfully is a problem, never skipped."""
    try:
        with pin(folder, directory=True):
            folders.add(shown.casefold())
            children = sorted(folder.iterdir())
            for child in children:
                name = f"{shown}/{child.name}"
                if child.name.startswith("~$"):
                    problems.append({"path": name, "reason": "Tài liệu đang mở. Đóng rồi kiểm kê lại."})
                    continue
                try:
                    parts(child.name)
                except ValueError:
                    problems.append({"path": name, "reason": "Tên không hợp lệ trong kho."})
                    continue
                if plain(child, directory=True):
                    yield from _files(child, name, problems, folders)
                    continue
                try:
                    with pin(child), child.open("rb") as stream:
                        digest = hashlib.file_digest(stream, "sha256").hexdigest()
                        size = child.stat().st_size
                except (OSError, ValueError):
                    reason = "Liên kết hoặc tệp không đọc được, có thể đang mở."
                    problems.append({"path": name, "reason": reason})
                    continue
                yield {"path": name, "bytes": size, "sha256": digest}
    except (OSError, ValueError):
        problems.append({"path": shown, "reason": "Không đọc được thư mục."})


def _registered(memory: Memory) -> list[dict[str, Any]]:
    """Old sources are only the folders the hub itself recorded. No path is accepted from the caller."""
    if not memory.catalog.is_file():
        return []
    with closing(sqlite3.connect(f"{memory.catalog.as_uri()}?mode=ro", uri=True, timeout=5)) as db:
        tables = {row[0] for row in db.execute("SELECT name FROM sqlite_master WHERE type='table'")}
        found = []
        for scope, uid, folder in db.execute(
            "SELECT name,uid,folder FROM scopes WHERE folder<>'' ORDER BY name"
        ).fetchall():
            stamps = (
                {row[0] for row in db.execute("SELECT stamp FROM xdata_bindings WHERE uid=?", (uid,))}
                if "xdata_bindings" in tables
                else set()
            )
            grants = [
                {"agent": agent, "role": role}
                for agent, role in db.execute(
                    "SELECT agent,role FROM access WHERE uid=? ORDER BY agent", (uid,)
                )
            ]
            found.append({"scope": scope, "folder": Path(folder), "stamps": stamps, "grants": grants})
    return found


def _target_state(entry: dict[str, Any], vault: dict[str, str], folders: set[str]) -> str:
    key = entry["path"].casefold()
    if key in vault:
        return "same" if vault[key] == entry["sha256"] else "different"
    above = key.split("/")
    if key in folders or any("/".join(above[:n]) in vault for n in range(1, len(above))):
        return "different"
    return "absent"


def inventory(memory: Memory) -> dict[str, Any]:
    memory.owner()
    root, stamp, expected = configured_root()
    problems: list[dict[str, str]] = []
    folders: set[str] = set()
    with pin(root, directory=True):
        if identity(root) != expected:
            raise ValueError("Kho x-workspaces không khớp.")
        vault_files = [
            entry
            for area in AREAS
            if (root / area).exists()
            for entry in _files(root / area, area, problems, folders)
        ]
        vault = {entry["path"].casefold(): entry["sha256"] for entry in vault_files}
        scopes: list[dict[str, Any]] = []
        legacy: list[dict[str, Any]] = []
        codes: set[str] = set()
        for row in _registered(memory):
            scope, source = row["scope"], row["folder"]
            target = "Office" if scope.casefold() == "office" else f"Projects/{scope[9:]}"
            codes.add(target.casefold())
            try:
                current = f"{stamp}:{identity(root)}:{identity(root / target)}"
                bound = current in row["stamps"] and binding(scope, source) == current
            except (OSError, ValueError):
                bound = False
            item = {"scope": scope, "bound": bound, "grants": row["grants"]}
            scopes.append(item)
            if (
                plain(source, directory=True)
                and (root / target).exists()
                and identity(source) == identity(root / target)
            ):
                item["state"] = "current"
                continue
            item["source"] = str(source)
            if not plain(source, directory=True):
                item["state"] = "missing"
                problems.append({"path": target, "reason": "Không thấy nguồn cũ hoặc nguồn là liên kết."})
            elif _within(source, root) or _within(root, source):
                item["state"] = "overlap"
                problems.append({"path": target, "reason": "Nguồn cũ lồng với kho hiện tại."})
            else:
                item["state"] = "legacy"
                for entry in _files(source, target, problems, set()):
                    state = _target_state(entry, vault, folders)
                    legacy.append({"scope": scope, **entry, "target": state})
                    if state == "different":
                        reason = "Đích đã có nội dung khác."
                        problems.append({"path": entry["path"], "reason": reason})
        unregistered = []
        projects = root / "Projects"
        for child in sorted(projects.iterdir()) if projects.is_dir() else []:
            if not plain(child, directory=True):
                continue
            if not _CODE.fullmatch(child.name):
                problems.append({"path": f"Projects/{child.name}", "reason": "Mã dự án không hợp lệ."})
            elif f"projects/{child.name}".casefold() not in codes:
                unregistered.append(child.name)
        copy_bytes = sum(entry["bytes"] for entry in legacy if entry["target"] == "absent")
        required = copy_bytes + copy_bytes // 10
        free = shutil.disk_usage(root).free
        if free < required:
            problems.append({"path": "", "reason": "Không đủ chỗ trống trên ổ chứa kho."})
    if configured_root() != (root, stamp, expected):
        raise ValueError("Kho x-workspaces đã thay đổi.")
    return {
        "generation": int(stamp.rsplit(":", 1)[1]),
        "scopes": scopes,
        "unregistered_projects": unregistered,
        "vault_files": vault_files,
        "legacy_files": legacy,
        "problems": problems,
        "copy_bytes": copy_bytes,
        "required_bytes": required,
        "free_bytes": free,
        "copy_allowed": not problems,
    }
