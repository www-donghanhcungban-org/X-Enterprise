"""Đường đọc riêng X-MEP Revit. Không chuyển dự phòng sang bridge khác."""

import re
from pathlib import Path
from typing import Any

from . import cad_tools
from .cad_bridge import BridgeClient, BridgeError
from .config import env
from .tools import cap, fit

QUERIES = {
    "status": "Phiên và view hiện hành. Lấy documentId trước khi đọc mô hình.",
    "selection": "Phần tử đang chọn, cần document_id.",
    "routes": "Các đoạn MEP, chiều dài mm, cần document_id.",
    "open_ducts": "Ống gió có đầu trống, cần document_id.",
    "supports": "Các giá đỡ XMEP_GD_, cần document_id.",
}


def catalog(term: str, limit: int, max_chars: int) -> str:
    rows = [f"xmep:{k} — {v}" for k, v in QUERIES.items() if term.strip().casefold() in k]
    if term.strip().casefold() in EXTEND.casefold():
        rows.append(f"{EXTEND} [GHI] — cad_preview, document_id và ductId, thêm 300 mm mỗi đầu trống.")
    if term.strip().casefold() in CHECK.casefold():
        rows.append(f"{CHECK} [GHI] — thử tuyến và giá đỡ trên ống tạm rồi tự hoàn tác, cần ductId mẫu.")
    if term.strip().casefold() in CHECK_UNDO.casefold():
        rows.append(f"{CHECK_UNDO} [GHI] — thử dời tuyến và giá, gửi Undo, kiểm lại xmep:status.")
    return fit("\n".join(rows[:limit]) or "Không có truy vấn phù hợp.", cap(max_chars))


EXTEND = "XMEP_ExtendDuct"
CHECK = "XMEP_CheckDuct"
CHECK_UNDO = "XMEP_CheckUndo"
WRITES = (EXTEND, CHECK, CHECK_UNDO)


def validate_write(command: str, cfg: dict[str, Any], document_id: str | None) -> None:
    if command not in WRITES or not document_id or not re.fullmatch("[a-f0-9]{32}", document_id):
        raise cad_tools.CadToolError("Cần lệnh ghi X-MEP hợp lệ và document_id từ xmep:status")
    duct = cfg.get("ductId")
    if (
        set(cfg) != {"ductId", "dryRun"}
        or cfg["dryRun"] is not True
        or type(duct) is not int
        or not 0 < duct < 2**63
    ):
        raise cad_tools.CadToolError("Chỉ nhận ductId là số nguyên dương")


def client() -> BridgeClient:
    base = env("LOCALAPPDATA")
    if base:
        try:
            key = (Path(base) / "X-Enterprise/MEP/Bridge/session.key").read_text("ascii")
        except (OSError, UnicodeError):
            key = ""
        if re.fullmatch(r"[A-Za-z0-9+/]{43}=", key):
            return BridgeClient("revit", port=8775, token=key)
    raise BridgeError("no_token", "chưa có phiên X-MEP Revit, kiểm tra Bridge/enabled và mở lại Revit")


def read(name: str, limit: int, document_id: str | None, max_chars: int) -> str:
    if name not in QUERIES:
        raise cad_tools.CadToolError("Truy vấn X-MEP không hợp lệ")
    if name == "status":
        if document_id is not None:
            raise cad_tools.CadToolError("xmep:status không nhận document_id")
    elif not document_id or not re.fullmatch("[a-f0-9]{32}", document_id):
        raise cad_tools.CadToolError("Cần document_id từ xmep:status")
    return cad_tools.run_query(client(), name, limit=limit, document_id=document_id, max_chars=max_chars)
