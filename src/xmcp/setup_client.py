"""`xmcp setup <client>`: cấp token cho một AI rồi lưu thẳng vào chỗ client đọc, KHÔNG in token.

AI điều phối chạy lệnh này thay người dùng mà không bao giờ nhìn thấy token (K-13). Hai client:
- codex: token vào biến môi trường người dùng `XMCP_TOKEN_CODEX`; `~/.codex/config.toml` chỉ trỏ tới biến đó.
- antigravity: token nằm trong `~/.gemini/config/mcp_config.json` (chưa xác minh Antigravity có đọc biến môi trường
  trong `headers` không, nên file chứa bí mật; thuộc hồ sơ người dùng, không nằm trong repo).
Cấp lại cho AI đã có = đổi token (token cũ hết hiệu lực). Thứ tự an toàn: ghi nơi nhận trước, đổi kho sau, nên lỗi giữa
chừng không làm mất token đang dùng được.
"""

from __future__ import annotations

import json
import os
import re
import sys
from collections.abc import Callable
from dataclasses import dataclass, field
from pathlib import Path

from .auth import hash_token, new_token, set_cad_write
from .client_config import ClientConfigError, token_env
from .config import DEFAULT_HOST, DEFAULT_PORT, ConfigError, validate_listen
from .store import Store

SETUP_CLIENTS = ("codex", "antigravity")
SERVERS = (("xmcp", ""), ("xmcp-cad", "/cad"))  # (tên máy chủ, hậu tố đường dẫn sau /mcp)
BACKUP_SUFFIX = ".xmcp-bak"

SetEnv = Callable[[str, str], None]


@dataclass
class SetupResult:
    client: str
    created: bool
    cad_write: bool
    dry_run: bool
    env_var: str | None = None
    files: list[Path] = field(default_factory=list)

    def describe(self) -> str:
        """Mô tả an toàn để in: không có token."""
        head = "[thử, chưa đổi gì] " if self.dry_run else ""
        what = "tạo AI mới" if self.created else "đổi token (token cũ của AI này hết hiệu lực)"
        lines = [f"{head}{self.client}: {what}, cad_write={'bật' if self.cad_write else 'tắt'}."]
        if self.env_var:
            lines.append(f"  biến môi trường người dùng: {self.env_var} (mở lại terminal để nhận)")
        lines.extend(f"  cấu hình: {path}" for path in self.files)
        return "\n".join(lines)


def _urls(host: str, port: int) -> dict[str, str]:
    host, port = validate_listen(host, port)
    shown = f"[{host}]" if ":" in host else host
    return {name: f"http://{shown}:{port}/mcp{suffix}" for name, suffix in SERVERS}


def _backup_once(path: Path) -> None:
    backup = path.with_name(path.name + BACKUP_SUFFIX)
    if path.exists() and not backup.exists():
        backup.write_bytes(path.read_bytes())


def _atomic_write(path: Path, text: str) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    tmp = path.with_name(path.name + ".tmp")
    # Cấu hình có thể chứa token: tạo thẳng với quyền 0600 (POSIX; Windows dựa vào ACL hồ sơ người dùng).
    with open(tmp, "w", encoding="utf-8", opener=lambda p, flags: os.open(p, flags, 0o600)) as stream:
        stream.write(text)
    os.chmod(tmp, 0o600)  # nếu tmp đã tồn tại từ lần trước thì quyền cũ vẫn được siết lại
    os.replace(tmp, path)


_TABLE = re.compile(r"^\s*\[+\s*([^\]]+?)\s*\]+\s*(?:#.*)?$")


def _drop_our_tables(text: str) -> str:
    """Bỏ các bảng `[mcp_servers.xmcp…]` và `[mcp_servers.xmcp-cad…]` (và bảng con) của chính X-MCP, giữ phần còn lại."""
    ours = tuple(f"mcp_servers.{name}" for name, _ in SERVERS)
    kept: list[str] = []
    skipping = False
    for line in text.splitlines():
        match = _TABLE.match(line)
        if match:
            key = match.group(1).replace(" ", "").replace('"', "")
            skipping = any(key == o or key.startswith(o + ".") for o in ours)
        if not skipping:
            kept.append(line)
    return "\n".join(kept).rstrip("\n")


def codex_config_text(existing: str, env_var: str, urls: dict[str, str]) -> str:
    base = _drop_our_tables(existing)
    blocks = "\n\n".join(
        f'[mcp_servers.{name}]\nurl = "{url}"\nbearer_token_env_var = "{env_var}"'
        for name, url in urls.items()
    )
    return (base + "\n\n" if base else "") + blocks + "\n"


def antigravity_config_text(existing: str, token: str, urls: dict[str, str]) -> str:
    if existing.strip():
        try:
            data = json.loads(existing)
        except json.JSONDecodeError as exc:
            raise ConfigError(
                f"mcp_config.json hiện có không phải JSON hợp lệ, không ghi đè ({exc})"
            ) from exc
        if not isinstance(data, dict) or not isinstance(data.get("mcpServers", {}), dict):
            raise ConfigError("mcp_config.json hiện có không có dạng {'mcpServers': {...}}, không ghi đè")
    else:
        data = {}
    servers = data.setdefault("mcpServers", {})
    for name, url in urls.items():
        servers[name] = {"serverUrl": url, "headers": {"Authorization": f"Bearer {token}"}}
    return json.dumps(data, indent=2, ensure_ascii=False) + "\n"


def config_path(client: str, home: Path) -> Path:
    if client == "codex":
        return home / ".codex" / "config.toml"
    return home / ".gemini" / "config" / "mcp_config.json"


def set_user_env(name: str, value: str) -> None:  # pragma: no cover - ghi registry Windows thật
    """Đặt biến môi trường mức người dùng (không cần quyền quản trị) và báo cho các cửa sổ đang mở."""
    if sys.platform != "win32":
        raise ConfigError("đặt biến môi trường người dùng chỉ hỗ trợ Windows; tự đặt biến rồi chạy lại")
    import ctypes
    import winreg

    with winreg.CreateKey(winreg.HKEY_CURRENT_USER, "Environment") as key:
        winreg.SetValueEx(key, name, 0, winreg.REG_SZ, value)
    ctypes.windll.user32.SendMessageTimeoutW(0xFFFF, 0x001A, 0, "Environment", 0x0002, 5000, None)


def _register(store: Store, client: str, token: str, cad_write: bool) -> bool:
    """Ghi băm token vào kho. Trả True nếu tạo AI mới, False nếu đổi token của AI đã có."""
    row = store.conn.execute("SELECT 1 FROM agent WHERE name = ?", (client,)).fetchone()
    if row is None:
        store.conn.execute(
            "INSERT INTO agent(name, program, token_hash, cad_write) VALUES (?, ?, ?, ?)",
            (client, client, hash_token(token), int(cad_write)),
        )
        return True
    store.conn.execute("UPDATE agent SET token_hash = ? WHERE name = ?", (hash_token(token), client))
    if cad_write:
        set_cad_write(store, [client], True)
    return False


def setup(
    store: Store,
    client: str,
    *,
    cad_write: bool = False,
    home: Path | None = None,
    set_env: SetEnv = set_user_env,
    host: str = DEFAULT_HOST,
    port: int = DEFAULT_PORT,
    dry_run: bool = False,
) -> SetupResult:
    if client not in SETUP_CLIENTS:
        raise ClientConfigError(
            f"setup chỉ hỗ trợ {SETUP_CLIENTS}; client khác dùng `xmcp token create` + `xmcp config`"
        )
    urls = _urls(host, port)
    path = config_path(client, home or Path.home())
    exists = store.conn.execute("SELECT cad_write FROM agent WHERE name = ?", (client,)).fetchone()
    effective_write = cad_write or bool(exists and exists["cad_write"])
    result = SetupResult(
        client,
        created=exists is None,
        cad_write=effective_write,
        dry_run=dry_run,
        env_var=token_env(client) if client == "codex" else None,
        files=[path],
    )
    token = new_token()
    # Dựng nội dung trước khi đụng gì: file hiện có hỏng thì dừng, chưa đổi gì.
    old = path.read_text(encoding="utf-8") if path.exists() else ""
    if client == "codex":
        text = codex_config_text(old, token_env(client), urls)
    else:
        text = antigravity_config_text(old, token, urls)
    if dry_run:
        return result
    if client == "codex":
        set_env(token_env(client), token)
    _backup_once(path)
    _atomic_write(path, text)
    _register(store, client, token, cad_write)
    return result
