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
_SECRET_KEY = re.compile(
    r"password|passwd|passphrase|pwd|token|authorization|cookie|secret|key|credential", re.IGNORECASE
)
# Khối PEM dài nhiều dòng. Bị cắt mất dòng kết thì che tới hết chữ.
_PEM = re.compile(
    r"-----BEGIN [A-Z ]{0,40}PRIVATE KEY-----.*?(?:-----END [A-Z ]{0,40}PRIVATE KEY-----|\Z)", re.DOTALL
)
_SECRET_TEXT = re.compile(r"(?i)(bearer|basic)\s+[A-Za-z0-9._~+/=-]{8,}")
# Không đòi ranh giới từ: qua `repr` hay JSON, xuống dòng thành chữ `\\n` dính liền ngay trước token.
_TOKEN_TEXT = re.compile(r"xmcp_[A-Za-z0-9_-]{20,}")  # token của hub đứng riêng, không có chữ Bearer
# Giá trị trong nháy che tới nháy đóng, kể cả khoảng trắng và xuống dòng. Thiếu nháy đóng thì che hết dòng.
# Nháy có `\\` đứng trước là JSON nằm trong chuỗi khác: nháy đóng phải có cùng số `\\`.
# Thân trong nháy không được đi qua một khoá bí mật khác, kẻo nháy mở của nó bị coi là nháy đóng và lộ giá trị.
_NAME = (
    r"""(?:password|passwd|passphrase|pwd|token|secret(?:[_-]?(?:access[_-]?)?key)?"""
    r"""|(?:api|access|private)[ _-]?key|m(?:ậ|\\+u1ead)t[ ]kh(?:ẩ|\\+u1ea9)u)"""
)
_KEY = rf"""{_NAME}(?:\\*["'])?\s*[:=]"""
# Khoá nằm giữa giá trị không có nháy. Chỉ dừng khi giá trị của nó cần đọc riêng, tức có nháy hoặc khoảng trắng.
_NEXT = rf"""{_NAME}(?:\\*["']\s*[:=]|\s+[:=]|[:=]{{1,2}}>?(?:\s+\S|\\*["']))"""


def _quoted(name: str, char: str) -> str:
    """Nháy mở, thân rồi nháy đóng. Không có nháy đóng thì lấy hết dòng. `char` là ký tự thân được phép chứa."""
    plain, nested = f"{name}_plain", f"{name}_nested"
    return rf"""(?:
        (?P<{plain}>\"\"\"|\'\'\'|["\']) (?: (?: (?!{_KEY}) (?: \\{char} | (?!\\|(?P={plain})){char} ) )*+ (?P={plain}) | [^\r\n]* )
      | (?P<{nested}>(?:\\"){{3}}|(?:\\\'){{3}}|\\+["\']) (?: (?: (?!{_KEY}) (?!(?<!\\)(?P={nested})) {char} )*+ (?P={nested}) | [^\r\n]* ) )"""


# Phần dính liền sau giá trị vẫn thuộc giá trị: `"a""b"`, `a,b;c`, `a'b c'`. Dấu ngăn ở cuối (`)`, `,`) và nháy đóng
# của chuỗi bao ngoài thì không. Các nhánh không lùi lại (`++`, `*+`) nên thời gian tăng tuyến tính.
_GLUED = r"""(?= \\*["'] (?:\\*["']\\*["'])? [^\s,;:.)}\]"'\\] )"""
_CHUNK = rf"""(?: (?!{_NEXT})
      (?: [^\s"'\\,;)}}\]]
        | \\++ (?!["'])
        | [,;)}}\]]++ (?!{_NEXT}) (?= [^\s"'\\,;)}}\]] | \\++[^\s"'\\] ) ) )"""
_SECRET_PAIR = re.compile(
    rf"""(?isx)
    ({_KEY}[:=]?>?\s*)
    (?: (?:[bruf]{{1,2}}{_GLUED})? {_quoted("open", ".")} | \[REDACTED\] | {_CHUNK} )
    (?: {_CHUNK} | {_GLUED} {_quoted("more", r"[^\r\n]")} )*+"""
)
_CONTROL = re.compile(r"[\x00-\x1f\x7f-\x9f\u2028\u2029]")
_STANDARD = set(logging.LogRecord("", 0, "", 0, "", (), None).__dict__) | {"message", "asctime", "taskName"}


def clean(text: str) -> str:
    """Thay CR/LF và ký tự điều khiển bằng dạng escape để một bản ghi luôn là một dòng."""
    return _CONTROL.sub(lambda m: f"\\x{ord(m.group()):02x}", text)


def _hide(match: re.Match[str]) -> str:
    quote = match["open_plain"] or match["open_nested"] or ""
    _, _, body = match[0][len(match[1]) :].partition(quote) if quote else ("", "", "")
    return match[1] + quote + REDACTED + (quote if quote in body else "")


def mask(text: str) -> str:
    """Che token trong chữ tự do."""
    text = _PEM.sub(REDACTED, text)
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
