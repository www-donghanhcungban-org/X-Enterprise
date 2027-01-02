"""Bridge riêng của X-MCP: đọc bản vẽ DXF dạng văn bản, không cần AutoCAD, không cần Dhcb-Tools (app `dxf`).

Cùng giao diện với `BridgeClient` (`health`, `tools`, `query`) nên `cad_status`/`cad_catalog`/`cad_query` dùng nguyên
không đổi. Chỉ đọc: không có `execute`; mọi đường ghi bị từ chối.

An toàn:
- Chỉ mở file `.dxf` nằm trực tiếp trong một thư mục do người vận hành đặt bằng `XMCP_DXF_DIR`; `document_id` là tên
  file, không nhận đường dẫn (không `/`, `\\`, `..`), không đi theo symlink ra ngoài thư mục.
- Từ chối thư mục giao với kho X-Data (kể cả khi không đọc được cấu hình kho) và tệp là liên kết hoặc hardlink,
  vì không biết chúng có trỏ vào kho hay không.
- Trần kích thước file; phân tích dòng-theo-dòng, không chạy gì từ nội dung file.
- DXF nhị phân không hỗ trợ (báo rõ). DWG không hỗ trợ: xuất sang DXF từ AutoCAD trước.
"""

from __future__ import annotations

import codecs
import contextlib
import math
import re
from collections import Counter
from collections.abc import Iterator
from dataclasses import dataclass, field
from pathlib import Path
from typing import Any, ClassVar

from .cad_bridge import BridgeError
from .config import env
from .xdata import overlaps, plain

ENV_DXF_DIR = "XMCP_DXF_DIR"
MAX_FILE_BYTES = 100 * 1024 * 1024
DEFAULT_LIMIT = 2000
BRIDGE_VERSION = "xmcp-dxf-1"
_FILE_NAME = re.compile(r"[^/\\:*?\"<>|\x00-\x1f]{1,200}\.dxf", re.IGNORECASE)
_BINARY_MAGIC = b"AutoCAD Binary DXF"
# Bản ghi phụ thuộc phần tử cha (thuộc tính của INSERT, đỉnh và kết thúc của POLYLINE): AutoCAD không tính là phần tử riêng.
_NOT_ENTITIES = frozenset({"SECTION", "ENDSEC", "EOF", "ATTRIB", "VERTEX", "SEQEND"})

QUERIES = {
    "drawing_info": "Phiên bản DXF, đơn vị, phạm vi bản vẽ",
    "layers": "Danh sách layer (tắt/đóng băng/khoá, màu, linetype)",
    "blocks": "Tên các block đã định nghĩa",
    "inserts": "Số lần chèn của mỗi block (INSERT) trong không gian mô hình",
    "entities": "Số phần tử theo loại và theo layer",
    "text": "Nội dung TEXT/MTEXT kèm layer",
    "stats": "Tổng số layer, block, phần tử, chữ",
}


@dataclass
class DxfSummary:
    version: str = ""
    units: int | None = None
    extents_min: list[float] = field(default_factory=list)
    extents_max: list[float] = field(default_factory=list)
    layers: list[dict[str, Any]] = field(default_factory=list)
    blocks: list[str] = field(default_factory=list)
    by_type: Counter[str] = field(default_factory=Counter)
    by_layer: Counter[str] = field(default_factory=Counter)
    inserts: Counter[str] = field(default_factory=Counter)
    texts: list[dict[str, str]] = field(default_factory=list)
    total: int = 0


def _pairs(path: Path) -> Iterator[tuple[int, str]]:
    with path.open("rb") as raw:
        if raw.read(len(_BINARY_MAGIC)) == _BINARY_MAGIC:
            raise BridgeError(
                "bad_request", "DXF nhị phân chưa hỗ trợ; lưu lại dưới dạng DXF văn bản (ASCII)"
            )
    yield from _pairs_with(path, _detect_encoding(path))


def _decodes(path: Path, encoding: str) -> bool:
    decoder = codecs.getincrementaldecoder(encoding)(errors="strict")
    try:
        with path.open("rb") as handle:
            while chunk := handle.read(1 << 20):
                decoder.decode(chunk)
        decoder.decode(b"", final=True)
    except UnicodeDecodeError:
        return False
    return True


def _detect_encoding(path: Path) -> str:
    """Chọn bảng mã TRƯỚC khi đọc (đổi giữa chừng sẽ đếm trùng). DXF mới là UTF-8 (có thể có BOM), cũ là ANSI."""
    for encoding in ("utf-8-sig", "cp1252"):
        if _decodes(path, encoding):
            return encoding
    raise BridgeError("protocol", "không xác định được bảng mã của file DXF (chỉ hỗ trợ UTF-8 và cp1252)")


_INT = re.compile(r"-?[0-9]+", re.ASCII)


def _as_int(value: str) -> int | None:
    text = value.strip()
    return int(text) if _INT.fullmatch(text) else None


def _pairs_with(path: Path, encoding: str) -> Iterator[tuple[int, str]]:
    with path.open("r", encoding=encoding, newline=None) as handle:
        while True:
            code_line = handle.readline()
            value_line = handle.readline()
            if not value_line:
                return
            code = _as_int(code_line)
            if code is None:
                raise BridgeError("protocol", "file không đúng định dạng DXF văn bản")
            yield code, value_line.rstrip("\r\n")


def parse(path: Path) -> DxfSummary:
    """Một lượt qua file; chỉ gom thứ cần cho các truy vấn."""
    out = DxfSummary()
    section = ""
    header_var = ""
    kind = ""  # loại bản ghi hiện tại: tên bảng/phần tử
    layer_row: dict[str, Any] | None = None
    entity: dict[str, Any] | None = None
    expect_name = False
    seen_blocks: set[str] = set()
    ext: dict[str, dict[int, float]] = {"$EXTMIN": {}, "$EXTMAX": {}}

    def flush_entity() -> None:
        nonlocal entity
        if entity is None:
            return
        out.total += 1
        out.by_type[entity["type"]] += 1
        out.by_layer[entity.get("layer", "0")] += 1
        if entity["type"] == "INSERT" and entity.get("block") and not entity.get("paper"):
            # Mảng MINSERT: một phần tử, hàng × cột block.
            out.inserts[entity["block"]] += entity.get("cols", 1) * entity.get("rows", 1)
        if entity["type"] in ("TEXT", "MTEXT") and entity.get("text") is not None:
            out.texts.append({"layer": entity.get("layer", "0"), "text": entity["text"]})
        entity = None

    def flush_layer() -> None:
        nonlocal layer_row
        if layer_row is not None and layer_row.get("name"):
            out.layers.append(layer_row)
        layer_row = None

    for code, value in _pairs(path):
        if code == 0:
            flush_entity()
            flush_layer()
            kind = value
            expect_name = False
            if value == "SECTION":
                expect_name = True
            elif value == "ENDSEC":
                section = ""
            elif section == "TABLES" and value == "LAYER":
                layer_row = {"name": "", "isOff": False, "isFrozen": False, "isLocked": False,
                             "colorIndex": 7, "linetype": "Continuous"}  # fmt: skip
            elif section == "ENTITIES" and value not in _NOT_ENTITIES:
                entity = {"type": value}
            continue
        if expect_name and code == 2:
            section = value
            expect_name = False
            continue
        if section == "HEADER":
            if code == 9:
                header_var = value
            elif header_var == "$ACADVER" and code == 1:
                out.version = value
            elif header_var == "$INSUNITS" and code == 70:
                out.units = _as_int(value)
            elif header_var in ext and code in (10, 20, 30):
                with contextlib.suppress(ValueError):
                    number = float(value)
                    if math.isfinite(number):  # `nan`, `inf` không phải JSON hợp lệ
                        ext[header_var][code] = number
        elif section == "TABLES" and layer_row is not None:
            if code == 2:
                layer_row["name"] = value
            elif code == 70 and (flags := _as_int(value)) is not None:
                layer_row["isFrozen"] = bool(flags & 1)
                layer_row["isLocked"] = bool(flags & 4)
            elif code == 62 and (color := _as_int(value)) is not None:
                layer_row["isOff"] = color < 0
                layer_row["colorIndex"] = abs(color)
            elif code == 6:
                layer_row["linetype"] = value
        elif section == "BLOCKS" and kind == "BLOCK" and code == 2:
            if value not in seen_blocks:  # set: tra list là O(n²) với hàng chục nghìn block
                seen_blocks.add(value)
                out.blocks.append(value)
        elif section == "ENTITIES" and entity is not None:
            if code == 8:
                entity["layer"] = value
            elif code == 67:
                entity["paper"] = _as_int(value) == 1  # khung tên ở layout, không phải vật tư
            elif code == 2 and entity["type"] == "INSERT":
                entity["block"] = value
            elif code in (70, 71) and entity["type"] == "INSERT":
                entity["cols" if code == 70 else "rows"] = max(1, _as_int(value) or 1)
            elif code == 1 and entity["type"] in ("TEXT", "MTEXT"):
                entity["text"] = entity.get("text", "") + value if entity["type"] == "MTEXT" else value
            elif code == 3 and entity["type"] == "MTEXT":
                entity["text"] = entity.get("text", "") + value
    flush_entity()
    flush_layer()
    out.extents_min = [ext["$EXTMIN"].get(c, 0.0) for c in (10, 20, 30)] if ext["$EXTMIN"] else []
    out.extents_max = [ext["$EXTMAX"].get(c, 0.0) for c in (10, 20, 30)] if ext["$EXTMAX"] else []
    return out


class DxfBridge:
    """Cùng giao diện chỉ đọc với `BridgeClient`. Không cần token (không có gì để lộ)."""

    app = "dxf"
    needs_token: ClassVar[bool] = False
    token = None

    def __init__(self, directory: Path | None = None) -> None:
        # Giá trị từ biến môi trường được cắt khoảng trắng (validate_environment cũng cắt); đường dẫn truyền tường minh giữ nguyên.
        raw = env(ENV_DXF_DIR).strip() if directory is None else str(directory)
        self._dir = Path(raw) if raw.strip() else None

    def __repr__(self) -> str:
        return "DxfBridge()"

    def _root(self) -> Path:
        if self._dir is None:
            raise BridgeError("unreachable", f"chưa đặt thư mục bản vẽ (biến môi trường {ENV_DXF_DIR})")
        try:
            root = self._dir.resolve(strict=True)
        except OSError:
            raise BridgeError("unreachable", "thư mục bản vẽ DXF không tồn tại") from None
        if not root.is_dir():
            raise BridgeError("unreachable", "thư mục bản vẽ DXF không phải thư mục")
        if overlaps(root):
            raise BridgeError("forbidden", "thư mục bản vẽ DXF giao với kho X-Data; chọn thư mục khác")
        return root

    def _files(self) -> list[Path]:
        root = self._root()
        return sorted(p for p in root.iterdir() if p.is_file() and p.suffix.lower() == ".dxf")

    def health(self, *, timeout: float = 3.0) -> dict[str, Any]:
        return {"status": "ok", "app": "dxf", "version": BRIDGE_VERSION, "files": len(self._files())}

    def tools(self) -> dict[str, Any]:
        schema = {
            "type": "object",
            "properties": {"limit": {"type": "integer"}, "offset": {"type": "integer"}},
        }
        return {
            "app": "dxf",
            "tools": [
                {
                    "name": name,
                    "aliases": [],
                    "description": text,
                    "writesModel": False,
                    "inputSchema": schema,
                }
                for name, text in QUERIES.items()
            ],
        }

    def _resolve(self, document_id: str | None) -> Path:
        files = self._files()
        if document_id is None:
            if len(files) != 1:
                names = ", ".join(p.name for p in files[:20]) or "(thư mục trống)"
                raise BridgeError("bad_request", f"cần document_id là tên file DXF; hiện có: {names}")
            document_id = files[0].name  # một file duy nhất: vẫn đi qua các phép kiểm bên dưới
        if not _FILE_NAME.fullmatch(document_id) or document_id in (".", ".."):
            raise BridgeError("bad_request", "document_id phải là tên file .dxf, không có đường dẫn")
        for path in files:
            if path.name.lower() == document_id.lower():
                if not plain(path) or path.resolve().parent != self._root():
                    raise BridgeError("forbidden", "file là liên kết, hardlink hoặc nằm ngoài thư mục bản vẽ")
                if path.stat().st_size > MAX_FILE_BYTES:
                    raise BridgeError("too_large", "file DXF quá lớn")
                return path
        raise BridgeError("not_found", "không có file DXF này trong thư mục bản vẽ")

    def query(
        self,
        query: str,
        *,
        params: dict[str, Any] | None = None,
        document_id: str | None = None,
        timeout_seconds: float = 30.0,
    ) -> dict[str, Any]:
        if query not in QUERIES:
            return {"error": f"Query không xác định: {query!r}. Hợp lệ: {', '.join(QUERIES)}."}
        summary = parse(self._resolve(document_id))
        params = params or {}
        limit = _int(params.get("limit"), DEFAULT_LIMIT, 1, DEFAULT_LIMIT)
        offset = _int(params.get("offset"), 0, 0, 10**9)
        if query == "drawing_info":
            return {
                "filename": self._resolve(document_id).name,
                "dwgVersion": summary.version,
                "unitsValue": summary.units,
                "extentsMin": summary.extents_min,
                "extentsMax": summary.extents_max,
            }
        if query == "stats":
            return {
                "layers": len(summary.layers),
                "blocks": len(summary.blocks),
                "entities": summary.total,
                "texts": len(summary.texts),
            }
        rows: list[Any]
        if query == "layers":
            rows = summary.layers
        elif query == "blocks":
            rows = [{"name": n} for n in summary.blocks]
        elif query == "inserts":
            rows = [{"block": n, "count": c} for n, c in sorted(summary.inserts.items())]
        elif query == "text":
            rows = summary.texts
        else:
            rows = [{"type": t, "count": c} for t, c in sorted(summary.by_type.items())] + [
                {"layer": ly, "count": c} for ly, c in sorted(summary.by_layer.items())
            ]
        page = rows[offset : offset + limit]
        more = offset + limit < len(rows)
        return {
            "count": len(page),
            "limit": limit,
            "offset": offset,
            "hasMore": more,
            "nextOffset": offset + limit if more else None,
            query: page,
        }

    def execute(self, *args: Any, **kwargs: Any) -> dict[str, Any]:
        raise BridgeError("forbidden", "bridge dxf chỉ đọc; không có lệnh ghi")

    def cancel(self, job_id: str) -> dict[str, Any]:
        raise BridgeError("forbidden", "bridge dxf chỉ đọc; không có job")

    def progress(self, job_id: str) -> dict[str, Any]:
        raise BridgeError("not_found", "bridge dxf không có job")


def _int(value: Any, default: int, low: int, high: int) -> int:
    if isinstance(value, bool) or not isinstance(value, int):
        return default
    return max(low, min(value, high))
