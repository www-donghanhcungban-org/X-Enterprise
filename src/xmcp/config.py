"""Cấu hình chạy của hub: thư mục dữ liệu, cổng, địa chỉ nghe (K-04, K-14)."""

from __future__ import annotations

import ipaddress
import os
from pathlib import Path

DEFAULT_PORT = 8930
DEFAULT_HOST = "127.0.0.1"
ENV_HOME = "XMCP_HOME"
ENV_TOKEN = "XMCP_TOKEN"  # noqa: S105 - tên biến môi trường, không phải bí mật


class ConfigError(ValueError):
    """Cấu hình không hợp lệ."""


def data_dir(*, windows: bool | None = None) -> Path:
    """Thư mục dữ liệu của hub, nằm ngoài mọi repo. `XMCP_HOME` ghi đè."""
    override = os.environ.get(ENV_HOME)
    if override:
        return Path(override)
    if os.name == "nt" if windows is None else windows:
        base = os.environ.get("LOCALAPPDATA") or str(Path.home() / "AppData" / "Local")
        return Path(base) / "xmcp"
    base = os.environ.get("XDG_DATA_HOME") or str(Path.home() / ".local" / "share")
    return Path(base) / "xmcp"


def db_path() -> Path:
    return data_dir() / "hub.db"


def validate_listen(host: str, port: int) -> tuple[str, int]:
    """Hub chỉ nghe loopback; từ chối mọi địa chỉ khác, kể cả `0.0.0.0` và tên miền."""
    try:
        loopback = ipaddress.ip_address(host).is_loopback
    except ValueError:
        loopback = False
    if not loopback:
        raise ConfigError(f"hub chỉ được nghe loopback (127.0.0.1 hoặc ::1), không phải {host!r}")
    if not 1 <= port <= 65535:
        raise ConfigError(f"cổng không hợp lệ: {port}")
    return host, port
