"""Log JSON một dòng mỗi bản ghi: che bí mật, chống chèn dòng, ghi đủ chuỗi nguyên nhân của ngoại lệ."""

from __future__ import annotations

import json
import logging
import re
import sys
import traceback
import uuid
from datetime import UTC, datetime
from typing import Any

LOGGER = "xmcp"
REDACTED = "[REDACTED]"
_SECRET_KEY = re.compile(r"password|passwd|token|authorization|cookie|secret|key|credential", re.IGNORECASE)
_SECRET_TEXT = re.compile(r"(?i)(bearer|basic)\s+[A-Za-z0-9._~+/=-]{8,}")
# Không đòi ranh giới từ: qua `repr` hay JSON, xuống dòng thành chữ `\\n` dính liền ngay trước token.
_TOKEN_TEXT = re.compile(r"xmcp_[A-Za-z0-9_-]{20,}")  # token của hub đứng riêng, không có chữ Bearer
# Giá trị trong nháy che tới nháy đóng, kể cả khoảng trắng và xuống dòng. Thiếu nháy đóng thì che hết dòng.
# Nháy có `\\` đứng trước là JSON nằm trong chuỗi khác: nháy đóng phải có cùng số `\\`.
# Thân trong nháy không được đi qua một khoá bí mật khác, kẻo nháy mở của nó bị coi là nháy đóng và lộ giá trị.
_KEY = (
    r"""(?:password|passwd|token|secret(?:[_-]?(?:access[_-]?)?key)?|api[_-]?key|mật[ ]khẩu)"""
    r"""(?:\\*["'])?\s*[:=]"""
)
_SECRET_PAIR = re.compile(
    rf"""(?isx)
    ({_KEY}\s*)
    (?: (?P<bare>["'])      (?: (?:(?!{_KEY})(?:\\.|(?!(?P=bare))[^\\]))*+ (?P=bare) | [^\r\n]* )
      | (?P<nested>\\+["']) (?: (?:(?!{_KEY})(?!(?<!\\)(?P=nested)).)*+ (?P=nested) | [^\r\n]* )
      | [^\s"',;)}}\]]+ )"""
)
_CONTROL = re.compile(r"[\x00-\x1f\x7f-\x9f\u2028\u2029]")
_STANDARD = set(logging.LogRecord("", 0, "", 0, "", (), None).__dict__) | {"message", "asctime", "taskName"}


def clean(text: str) -> str:
    """Thay CR/LF và ký tự điều khiển bằng dạng escape để một bản ghi luôn là một dòng."""
    return _CONTROL.sub(lambda m: f"\\x{ord(m.group()):02x}", text)


def _hide(match: re.Match[str]) -> str:
    quote = match["bare"] or match["nested"] or ""
    return match[1] + quote + REDACTED + (quote if quote and match[0].endswith(quote) else "")


def mask(text: str) -> str:
    """Che token trong chữ tự do."""
    text = _SECRET_TEXT.sub(lambda m: f"{m.group(1)} {REDACTED}", text)
    return _SECRET_PAIR.sub(_hide, _TOKEN_TEXT.sub(REDACTED, text))


def redact(value: Any, key: str = "") -> Any:
    if key and _SECRET_KEY.search(key):
        return REDACTED
    if isinstance(value, dict):
        return {str(k): redact(v, str(k)) for k, v in value.items()}
    if isinstance(value, list | tuple | set):
        return [redact(v) for v in value]
    if isinstance(value, str):
        return clean(mask(value))
    if value is None or isinstance(value, bool | int | float):
        return value
    return clean(mask(repr(value)))


def _causes(exc: BaseException) -> list[dict[str, str]]:
    chain: list[dict[str, str]] = []
    seen: set[int] = set()
    current: BaseException | None = exc
    while current is not None and id(current) not in seen:
        seen.add(id(current))
        chain.append(
            {"exception.type": type(current).__qualname__, "exception.message": redact(str(current))}
        )
        current = current.__cause__ or (None if current.__suppress_context__ else current.__context__)
    return chain


class JsonFormatter(logging.Formatter):
    def format(self, record: logging.LogRecord) -> str:
        body: dict[str, Any] = {
            "time": datetime.fromtimestamp(record.created, UTC).isoformat().replace("+00:00", "Z"),
            "level": record.levelname,
            "logger": record.name,
            "message": redact(record.getMessage()),
        }
        for key, value in record.__dict__.items():
            if key not in _STANDARD:
                body[key] = redact(value, key)
        if record.exc_info and record.exc_info[1] is not None:
            exc = record.exc_info[1]
            body["exception.type"] = type(exc).__qualname__
            body["exception.message"] = redact(str(exc))
            # Giữ xuống dòng cho dễ đọc: JSON đã escape nên vẫn là một dòng log.
            stack = "".join(traceback.format_exception(exc))
            body["exception.stacktrace"] = mask(stack)
            body["exception.causes"] = _causes(exc)
        return json.dumps(body, ensure_ascii=False, default=str)


def get_logger(name: str = LOGGER) -> logging.Logger:
    log = logging.getLogger(name)
    if not log.handlers:
        handler = logging.StreamHandler(sys.stderr)
        handler.setFormatter(JsonFormatter())
        log.addHandler(handler)
        log.setLevel(logging.INFO)
        log.propagate = False
    return log


def report_unexpected(exc: BaseException, where: str) -> str:
    """Ghi lỗi chưa lường trước kèm stack và trả mã tham chiếu để đưa cho người dùng; phản hồi không chứa chi tiết."""
    trace_id = uuid.uuid4().hex[:12]
    get_logger().error("lỗi chưa lường trước", exc_info=exc, extra={"trace_id": trace_id, "where": where})
    return trace_id
