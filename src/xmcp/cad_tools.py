"""Lớp logic của tool CAD chỉ đọc (T-032): `cad_status`, `cad_catalog`, `cad_query`. Trả văn bản có trần ký tự.

Chỉ dùng `/health`, `/tools`, `/query` của bridge; `/query` là đường chỉ đọc (ghi đi qua `/execute`, xem `cad_write`). `limit` bắt buộc ở cả hai lớp: gửi cho bridge qua `params.limit` (đã xác minh trên AutoCAD thật với
query `layers`, 2026-12-19; bridge còn có `offset`) và hub tự cắt danh sách trả về theo `limit`, nên dù bridge bỏ
qua tham số ở một query khác, đầu ra vẫn bị chặn.
"""

from __future__ import annotations

import json
import re
from collections.abc import Mapping
from importlib.resources import files
from typing import Any

from .cad_bridge import Bridge, BridgeError, as_list, load_token
from .tools import DEFAULT_MAX_CHARS as DEFAULT_MAX_CHARS
from .tools import HARD_MAX_CHARS as HARD_MAX_CHARS
from .tools import MIN_MAX_CHARS as MIN_MAX_CHARS
from .tools import cap, fit

MAX_LIMIT = 500
MAX_PARAMS_BYTES = 64 * 1024
_QUERY_NAME = re.compile(r"[a-z_][a-z0-9_]{0,63}")


class CadToolError(ValueError):
    """Đầu vào tool CAD sai."""


def _has_token(client: Bridge) -> bool:
    if client.token:
        return True
    try:
        load_token()
    except BridgeError:
        return False
    return True


def status(clients: Mapping[str, Bridge]) -> str:
    """Mỗi ứng dụng: có đang mở không (qua `/health`, không cần token), phiên bản, và có token để truy vấn không."""
    lines = []
    for app, client in clients.items():
        try:
            info = client.health()
        except BridgeError as exc:
            lines.append(f"{app}: không nối được ({exc.kind}) — {exc.message}")
            continue
        origin = ""
        if getattr(client, "needs_token", True):
            origin = " (add-in X-MCP)"
            auth_note = "có token" if _has_token(client) else "THIẾU token bridge (không truy vấn được)"
        else:
            auth_note = "chỉ đọc, không cần khoá"
        lines.append(f"{app}: đang chạy{origin}, phiên bản {info.get('version', '?')}, {auth_note}")
    return "\n".join(lines) if lines else "(không có ứng dụng nào được cấu hình)"


def _params_summary(schema: Any) -> str:
    props = schema.get("properties") if isinstance(schema, dict) else None
    if not isinstance(props, dict):
        return ""
    return ", ".join(f"{name}:{p.get('type', '?')}" for name, p in props.items() if isinstance(p, dict))


def catalog(
    client: Bridge, *, search: str | None = None, limit: int = 20, max_chars: int = DEFAULT_MAX_CHARS
) -> str:
    """Tìm lệnh/truy vấn theo từ khoá. Lệnh ghi mô hình đánh dấu [GHI], gọi qua `cad_preview`."""
    limit = max(1, min(limit, 100))
    data = client.tools()
    tools = data.get("tools")
    if not isinstance(tools, list):
        raise CadToolError("bridge trả về danh mục không đúng dạng")
    needle = (search or "").strip().lower()
    matched = []
    for tool in tools:
        if not isinstance(tool, dict):
            continue
        haystack = " ".join(
            [
                str(tool.get("name", "")),
                str(tool.get("description", "")),
                *map(str, as_list(tool.get("aliases"))),
            ]
        )
        if not needle or needle in haystack.lower():
            matched.append(tool)
    shown = matched[:limit]
    rows = [
        f"- {t.get('name')}{' [GHI]' if t.get('writesModel') else ''}: "
        f"{' '.join(str(t.get('description', '')).split())} ({_params_summary(t.get('inputSchema'))})"
        for t in shown
    ]
    head = f"{client.app}: {len(matched)}/{len(tools)} mục khớp" + (f" «{search}»" if needle else "")
    budget = cap(max_chars)
    # Cảnh báo thường nằm cuối mô tả, nên mục nào không vừa thì bỏ cả dòng và nêu tên, không cắt giữa chừng.
    for named in (True, False):  # trần quá chật cho cả danh sách tên thì chỉ báo số mục
        for count in range(len(rows), 0, -1):
            text = "\n".join([head, *rows[:count]])
            if count < len(rows):
                text += f"\n… còn {len(rows) - count} mục chưa hiện, tìm theo tên để đọc đủ"
                text += ": " + ", ".join(str(t.get("name")) for t in shown[count:]) if named else ""
            if len(text) <= budget:
                return text
    return fit("\n".join([head, *rows]), budget)


MAX_CLIP_DEPTH = 20  # sâu hơn nữa thì để trần ký tự chặn
MAX_COORDINATE = 4


def _clip_lists(value: Any, limit: int, notes: list[str], path: str = "", depth: int = 0) -> Any:
    """Cắt mọi danh sách (ở mọi tầng của object/list lồng nhau) về `limit` phần tử, ghi chú nơi đã cắt."""
    if depth >= MAX_CLIP_DEPTH:
        return value
    if isinstance(value, list):
        # Toạ độ `[x,y]`, `[x,y,z]`, đỉnh `[x,y,bulge]` là MỘT giá trị: cắt nó làm kết quả vô nghĩa.
        if len(value) <= MAX_COORDINATE and all(type(v) in (int, float) for v in value):
            return value
        if len(value) > limit:
            notes.append(f"{path or 'gốc'}: {len(value)} mục, chỉ giữ {limit}")
        return [_clip_lists(v, limit, notes, f"{path}[]", depth + 1) for v in value[:limit]]
    if isinstance(value, dict):
        return {
            k: _clip_lists(v, limit, notes, f"{path}.{k}" if path else str(k), depth + 1)
            for k, v in value.items()
        }
    return value


def run_query(
    client: Bridge,
    query: str,
    *,
    limit: int,
    params: dict[str, Any] | None = None,
    document_id: str | None = None,
    max_chars: int = DEFAULT_MAX_CHARS,
) -> str:
    """Chạy truy vấn chỉ đọc. `limit` bắt buộc trong [1, 500]."""
    if isinstance(limit, bool) or not isinstance(limit, int) or not 1 <= limit <= MAX_LIMIT:
        raise CadToolError(f"limit bắt buộc, là số nguyên trong [1, {MAX_LIMIT}]")
    if document_id is not None and not document_id.strip():
        raise CadToolError("document_id trống; bỏ hẳn nếu muốn dùng bản vẽ đang mở")
    if not _QUERY_NAME.fullmatch(query):
        raise CadToolError("tên truy vấn chỉ gồm chữ thường, số, '_' (tra bằng cad_catalog)")
    sent = dict(params or {})
    # Truy vấn đổi trạng thái giao diện (chọn đối tượng, zoom) không phải đọc thuần, không bridge nào được nhận: lệnh
    # ERASE kế tiếp của người dùng sẽ xoá đúng thứ AI đã chọn sẵn.
    if query == "show_entities" or (query == "selection" and sent.get("handles")):
        raise CadToolError(f"{query!r} đổi vùng chọn/khung nhìn trên giao diện nên không chạy qua cad_query")
    try:
        encoded = json.dumps(sent, ensure_ascii=False).encode("utf-8")
    except (TypeError, ValueError) as exc:
        raise CadToolError("params phải là JSON hợp lệ") from exc
    if (
        len(encoded) > MAX_PARAMS_BYTES
    ):  # ngoài khối try: CadToolError là ValueError nên không được để except nuốt
        raise CadToolError("params quá lớn")
    sent["limit"] = limit
    result = client.query(query, params=sent, document_id=document_id)
    notes: list[str] = []
    clipped = _clip_lists(result, limit, notes)
    text = json.dumps(clipped, ensure_ascii=False, separators=(",", ":"))
    if notes:
        text += "\n[hub đã cắt: " + "; ".join(notes) + "]"
    return fit(text, cap(max_chars))


def mep_catalog(term: str, limit: int, max_chars: int) -> str:
    """Tên lệnh nhập bằng tay trong AutoCAD. Không chuyển nội dung tìm kiếm tới bridge."""
    if type(limit) is not int or not 1 <= limit <= 100:
        raise CadToolError("Giới hạn danh mục X-MEP phải từ 1 đến 100.")
    needle = term.strip().casefold()
    data = files("xmcp").joinpath("data/xmep.txt").read_text(encoding="utf8")
    rows = [r for r in data.splitlines() if needle in r.casefold()]
    shown = rows[:limit]
    budget = cap(max_chars)
    # Luôn giữ nguyên tên lệnh và mô tả cùng dòng.
    while True:
        header = (
            f"X-MEP · {len(rows)} kết quả · Hiện {len(shown)} · Chỉ tra cứu. Lệnh thủ công có thể sửa bản vẽ."
        )
        result = "\n".join([header, *shown])
        if len(result) <= budget:
            return result
        shown.pop()
