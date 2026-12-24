"""Luật chung cho đầu vào từ ngoài (BASE-SEC-001): một chỗ cho CLI, tool MCP và sổ, để các bên không lệch nhau.

Luôn so khớp trọn chuỗi (`fullmatch`): `$` của `re` bỏ qua một dấu xuống dòng ở cuối, `\\d` nhận chữ số của mọi hệ chữ.
"""

from __future__ import annotations

import re
from collections.abc import Iterable
from typing import Any

MAX_INT = 2**63 - 1  # số nguyên lớn nhất SQLite lưu được
MAX_NAME = 64
MAX_SLUG = 200
MAX_PATH = 4096
MAX_DEPTH = 100

_TASK_REF = re.compile(r"T-[0-9]{1,6}")
_SLUG = re.compile(r"[a-z0-9][a-z0-9._/-]{0,199}")
_NAME = re.compile(r"\w[\w .@+-]{0,63}")
_BREAK = re.compile(r"[\t\r\n\u2028\u2029]")
# Ký tự điều khiển (trừ tab, xuống dòng), ký tự đảo chiều chữ và nửa cặp surrogate: không thấy được trên màn hình nhưng
# đổi được thứ người đọc thấy, hoặc không ghi được thành UTF-8.
_HIDDEN = re.compile(r"[\x00-\x08\x0b\x0c\x0e-\x1f\x7f-\x9f\u202a-\u202e\u2066-\u2069\ud800-\udfff]|\r(?!\n)")


def is_task_ref(value: str) -> bool:
    return bool(_TASK_REF.fullmatch(value))


def is_slug(value: str) -> bool:
    return bool(_SLUG.fullmatch(value)) and ".." not in value


def is_name(value: str) -> bool:
    return bool(_NAME.fullmatch(value))


def is_line(value: str, limit: int) -> bool:
    """Một dòng không rỗng, không ký tự ẩn, dài tối đa `limit`."""
    return bool(value.strip()) and len(value) <= limit and not (_BREAK.search(value) or _HIDDEN.search(value))


def check_text(text: str) -> str:
    """Chữ nhiều dòng do người hay AI viết: chỉ từ chối ký tự ẩn."""
    if found := _HIDDEN.search(text):
        raise ValueError(
            f"có ký tự điều khiển U+{ord(found[0]):04X} ở vị trí {found.start()}; hãy bỏ ký tự đó"
        )
    return text


def check_depth(value: Any) -> None:
    """JSON lồng quá sâu thì đọc vào được nhưng lúc ghi ra lại vượt trần đệ quy của Python."""
    level = [value]
    for _ in range(MAX_DEPTH):
        inner = (x.values() if isinstance(x, dict) else x for x in level if isinstance(x, (dict, list)))
        level = [child for group in inner for child in group if isinstance(child, (dict, list))]
        if not level:
            return
    raise ValueError(f"JSON lồng quá sâu (trên {MAX_DEPTH} tầng)")


def check_values(value: Any) -> None:
    """Kiểm độ sâu, và mọi chữ và số ở mọi tầng của một giá trị JSON."""
    check_depth(value)
    pending = [value]
    while pending:
        item = pending.pop()
        if isinstance(item, str):
            check_text(item)
        elif isinstance(item, int) and not -MAX_INT <= item <= MAX_INT:
            raise ValueError("số nguyên quá lớn")
        elif isinstance(item, dict):
            pending += [*item, *item.values()]
        elif isinstance(item, list):
            pending += item


def _takes(schema: dict[str, Any], kind: str) -> bool:
    return schema.get("type") == kind or any(_takes(s, kind) for s in schema.get("anyOf", ()))


def check_names(properties: dict[str, dict[str, Any]], arguments: dict[str, Any]) -> None:
    """Việc SDK không làm: từ chối tham số không có trong lược đồ (SDK lặng lẽ bỏ qua, nên gõ sai `to` là gửi cho mọi
    AI) và `true`/`false` ở chỗ cần số nguyên (SDK đổi thành 1/0)."""
    if unknown := [name for name in arguments if name not in properties]:
        raise ValueError(f"tham số lạ: {_shown(unknown)}. Tool này nhận: {', '.join(properties)}")
    for name, value in arguments.items():
        if isinstance(value, bool) and _takes(properties[name], "integer"):
            raise ValueError(f"{name} phải là số nguyên")


def _shown(names: Iterable[str]) -> str:
    return ", ".join(repr(name[:40]) for name in list(names)[:5])
