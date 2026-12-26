"""Khoá idempotency cho thao tác ghi có thể bị gửi lại (BASE-DATA-008, ARC-INT-001).

AI client thử lại khi mất kết nối, nên `msg_send`, `handoff_write` và `claim acquire` nhận thêm `idempotency_key`.
Cùng khoá và cùng nội dung → trả đúng kết quả lần đầu, không tạo bản ghi thứ hai. Cùng khoá nhưng nội dung khác → lỗi
(không âm thầm trả kết quả của yêu cầu khác). Khoá thuộc về từng AI, AI khác không thấy và không đụng được.

Kiểm tra và ghi nhớ nằm TRONG transaction của chính thao tác ghi (`BEGIN IMMEDIATE` tuần tự hoá các yêu cầu đồng thời),
nên không có khoảng hở giữa "đã thấy chưa có" và "ghi". Khoá hết hạn sau `RETENTION_DAYS` ngày.
"""

from __future__ import annotations

import hashlib
import json
import re
from datetime import UTC, datetime, timedelta
from typing import Any

from .store import Store

KEY_PATTERN = re.compile(r"[A-Za-z0-9._:-]{8,128}")
RETENTION_DAYS = 7


class IdempotencyError(ValueError):
    """Khoá không hợp lệ hoặc đã dùng cho yêu cầu khác."""


def check_key(key: str | None) -> str | None:
    """`None` = không dùng idempotency; chuỗi rỗng hay sai định dạng là lỗi, không coi như "không có"."""
    if key is None:
        return None
    if not KEY_PATTERN.fullmatch(key):
        raise IdempotencyError("idempotency_key gồm 8-128 ký tự chữ, số, . _ : -")
    return key


def fingerprint(payload: dict[str, Any]) -> str:
    """Băm nội dung yêu cầu (không gồm khoá) để phát hiện khoá bị dùng lại cho việc khác."""
    canonical = json.dumps(payload, ensure_ascii=False, sort_keys=True, separators=(",", ":"), default=str)
    return hashlib.sha256(canonical.encode("utf-8")).hexdigest()


def _cutoff(moment: datetime) -> str:
    return (moment.astimezone(UTC) - timedelta(days=RETENTION_DAYS)).strftime("%Y-%m-%dT%H:%M:%SZ")


def lookup(store: Store, agent_id: int, tool: str, key: str, fp: str, moment: datetime) -> str | None:
    """Gọi TRONG transaction. Trả kết quả đã lưu nếu khoá đã dùng với đúng nội dung này, `None` nếu chưa dùng."""
    row = store.conn.execute(
        "SELECT fingerprint, result, created_at FROM idempotency WHERE agent_id = ? AND tool = ? AND key = ?",
        (agent_id, tool, key),
    ).fetchone()
    # Kho ít ghi có thể chưa dọn khóa cũ. Kiểm hạn trước khi so nội dung.
    if row is None or row["created_at"] <= _cutoff(moment):
        return None
    if row["fingerprint"] != fp:
        raise IdempotencyError("idempotency_key này đã dùng cho một yêu cầu khác; hãy sinh khoá mới")
    return str(row["result"])


def remember(
    store: Store, agent_id: int, tool: str, key: str, fp: str, result: str, moment: datetime
) -> None:
    """Gọi TRONG cùng transaction với thao tác ghi, sau khi thao tác đã thành công."""
    stamp = moment.astimezone(UTC).strftime("%Y-%m-%dT%H:%M:%SZ")
    store.conn.execute("DELETE FROM idempotency WHERE created_at <= ?", (_cutoff(moment),))
    store.conn.execute(
        "INSERT INTO idempotency(agent_id, tool, key, fingerprint, result, created_at) VALUES (?, ?, ?, ?, ?, ?)",
        (agent_id, tool, key, fp, result, stamp),
    )
