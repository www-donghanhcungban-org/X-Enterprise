"""Xác thực theo AI và kiểm biên tin cậy cho hub (T-011).

- Mỗi AI có một token riêng; kho chỉ giữ băm SHA-256 (token ngẫu nhiên 256 bit nên băm nhanh là đủ).
- Token chỉ hiện đúng một lần lúc cấp; không in, không ghi log ở đây.
- `check_request` kiểm nguồn, Host và Origin theo địa chỉ lắng nghe.
"""

from __future__ import annotations

import hashlib
import hmac
import ipaddress
import re
import secrets
import sqlite3
import unicodedata
from collections.abc import Mapping
from dataclasses import dataclass
from datetime import UTC, datetime, timedelta

from .config import is_lan
from .inputs import is_name
from .store import Store

_ALLOWED_HOSTS = frozenset({"127.0.0.1", "localhost", "[::1]", "::1"})
LOCAL_READER = "qwen-local"
TOKEN_PREFIX = "xmcp_"  # noqa: S105 - tiền tố nhận dạng, không phải bí mật


class AuthError(Exception):
    """Yêu cầu bị từ chối; `status` là mã HTTP gợi ý, `reason` là lý do an toàn để trả về."""

    def __init__(self, status: int, reason: str) -> None:
        super().__init__(reason)
        self.status = status
        self.reason = reason


@dataclass(frozen=True)
class Agent:
    id: int
    name: str
    program: str
    cad_write: bool


def hash_token(token: str) -> str:
    return hashlib.sha256(token.encode("utf-8")).hexdigest()


def new_token() -> str:
    return TOKEN_PREFIX + secrets.token_urlsafe(32)


def _clean(value: str) -> str:
    """NFC: hai cách gõ dấu không được thành hai AI nhìn giống hệt nhau."""
    return unicodedata.normalize("NFC", value.strip())


def find_agent(store: Store, name: str) -> sqlite3.Row | None:
    """Tra AI (`id`, `name`) theo tên do người gõ. Đúng tên đang lưu thì ưu tiên: bản cũ từng lưu tên chưa chuẩn hoá."""
    row: sqlite3.Row | None = store.conn.execute(
        "SELECT id, name FROM agent WHERE name IN (?1, ?2) ORDER BY name = ?1 DESC LIMIT 1",
        (name, _clean(name)),
    ).fetchone()
    if row is None:  # tên lưu chưa chuẩn hoá mà gõ theo cách khác
        rows = store.conn.execute("SELECT id, name FROM agent ORDER BY id")
        row = next((r for r in rows if _clean(r["name"]) == _clean(name)), None)
    return row


def _need_agent(store: Store, name: str) -> sqlite3.Row:
    row = find_agent(store, name)
    if row is None:
        raise ValueError(f"không có AI tên {name!r}")
    return row


def issue_agent(store: Store, name: str, program: str, *, cad_write: bool = False) -> tuple[Agent, str]:
    """Tạo AI mới, trả `(agent, token)`. Token không lấy lại được: mất thì `rotate_token`."""
    name, program = _clean(name), _clean(program)
    if cad_write and name == LOCAL_READER:
        raise ValueError("Trợ lý cục bộ chỉ được đọc.")
    if not name or not program:
        raise ValueError("name và program không được rỗng")
    if not is_name(name) or not is_name(program):
        raise ValueError("name và program gồm chữ, số, dấu cách, . _ @ + - và dài tối đa 64 ký tự")
    # Bản cũ từng lưu tên chưa chuẩn hoá, nên ràng buộc UNIQUE không đủ để chặn hai AI nhìn giống hệt nhau.
    if any(_clean(row["name"]) == name for row in store.conn.execute("SELECT name FROM agent")):
        raise ValueError(f"AI tên {name!r} đã tồn tại")
    token = new_token()
    try:
        cur = store.conn.execute(
            "INSERT INTO agent(name, program, token_hash, cad_write) VALUES (?, ?, ?, ?)",
            (name, program, hash_token(token), int(cad_write)),
        )
    except sqlite3.IntegrityError as exc:
        raise ValueError(f"AI tên {name!r} đã tồn tại") from exc
    return Agent(int(cur.lastrowid or 0), name, program, cad_write), token


def rotate_token(store: Store, name: str) -> str:
    """Cấp token mới cho AI đã có; token cũ hết hiệu lực ngay."""
    token = new_token()
    row = _need_agent(store, name)
    store.conn.execute("UPDATE agent SET token_hash = ? WHERE id = ?", (hash_token(token), row["id"]))
    return token


def set_cad_write(store: Store, names: list[str] | None, allowed: bool) -> list[str]:
    """Cấp/thu hồi quyền ghi CAD cho AI đã có. `names=None` = mọi AI đang đăng ký. Trả tên các AI bị đổi.

    Token giữ nguyên. Không có AI nào trùng tên → ValueError (không đổi gì)."""
    if names is None:
        rows = store.conn.execute("SELECT name FROM agent ORDER BY name").fetchall()
        targets = [r["name"] for r in rows if not allowed or r["name"] != LOCAL_READER]
    else:
        if allowed and LOCAL_READER in map(_clean, names):
            raise ValueError("Trợ lý cục bộ chỉ được đọc.")
        found = {name: find_agent(store, name) for name in names}
        if missing := [name for name, row in found.items() if row is None]:
            raise ValueError(f"không có AI tên {', '.join(map(repr, missing))}")
        targets = sorted({row["name"] for row in found.values() if row is not None})
    for name in targets:
        store.conn.execute("UPDATE agent SET cad_write = ? WHERE name = ?", (int(allowed), name))
    return targets


def authenticate(store: Store, token: str | None, *, now: datetime | None = None) -> Agent:
    """Tra token → AI, cập nhật `last_seen`. Sai/thiếu → AuthError 401 (cùng một thông điệp)."""
    if not token or not token.startswith(TOKEN_PREFIX):
        raise AuthError(401, "token không hợp lệ")
    digest = hash_token(token)
    row = store.conn.execute(
        "SELECT id, name, program, cad_write, token_hash, last_seen FROM agent WHERE token_hash = ?",
        (digest,),
    ).fetchone()
    # So sánh hằng thời gian dù đã tra theo băm (phòng khi đổi cách tra về sau).
    if row is None or not hmac.compare_digest(row["token_hash"], digest):
        raise AuthError(401, "token không hợp lệ")
    moment = now or datetime.now(UTC)
    stamp, recent = (t.strftime("%Y-%m-%dT%H:%M:%SZ") for t in (moment, moment - timedelta(minutes=1)))
    if (
        not recent < (row["last_seen"] or "") <= stamp
    ):  # mỗi lần gọi tool xác thực hai lần, không cần ghi đĩa cả hai
        store.conn.execute("UPDATE agent SET last_seen = ? WHERE id = ?", (stamp, row["id"]))
    write = row["name"] != LOCAL_READER and bool(row["cad_write"])
    return Agent(row["id"], row["name"], row["program"], write)


def bearer_token(headers: Mapping[str, str]) -> str | None:
    """Lấy token từ `Authorization: Bearer …` (tên header không phân biệt hoa thường)."""
    for key, value in headers.items():
        if key.lower() == "authorization":
            scheme, _, rest = value.strip().partition(" ")
            if scheme.lower() == "bearer" and rest.strip():
                return rest.strip()
    return None


def _host_only(value: str) -> str:
    """Bỏ cổng khỏi `host[:port]`, giữ ngoặc của IPv6."""
    value = value.strip().lower()
    match = re.fullmatch(r"(\[::1\]|localhost|127\.0\.0\.1)(?::([0-9]{1,5}))?", value)
    if not match or (match[2] and not 1 <= int(match[2]) <= 65535):
        return ""
    return str(match[1])


def is_loopback(address: str) -> bool:
    try:
        return ipaddress.ip_address(address.strip("[]")).is_loopback
    except ValueError:
        return False


def _lan_host(value: str) -> bool:
    # Tên máy nội bộ có thể dùng hậu tố DNS riêng. Không tra DNS theo Host.
    name, sep, port = value.partition(":") if not value.startswith("[") else value.rpartition("]:")
    if value.startswith("["):
        if not sep:
            return value.endswith("]") and ":" in value and is_lan(value[1:-1])
        name = name[1:]
        valid = ":" in name and is_lan(name)
    else:
        valid = is_lan(name) or (
            len(name) <= 254
            and not re.fullmatch(r"[0-9.]+", name)
            and all(
                re.fullmatch(r"[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?", label)
                for label in name.removesuffix(".").split(".")
            )
        )
    return valid and (not sep or bool(re.fullmatch(r"[0-9]{1,5}", port) and 1 <= int(port) <= 65535))


def check_request(headers: Mapping[str, str], client_ip: str, *, lan: bool = False) -> None:
    """Kiểm nguồn socket thật. Gọi trước khi đọc thân yêu cầu."""
    if not is_loopback(client_ip) and not (lan and is_lan(client_ip)):
        raise AuthError(403, "nguồn kết nối ngoài phạm vi")
    lowered = {k.lower(): v for k, v in headers.items()}
    host = lowered.get("host")
    if host is None or (_host_only(host) not in _ALLOWED_HOSTS and not (lan and _lan_host(host))):
        raise AuthError(421, "Host không được phép")
    origin = lowered.get("origin")
    if origin is not None:
        # Client CLI không gửi Origin; trình duyệt thì có → chỉ nhận nếu cũng là loopback.
        scheme, _, authority = origin.partition("://")
        if scheme not in ("http", "https") or _host_only(authority) not in _ALLOWED_HOSTS:
            raise AuthError(403, "Origin không được phép")
