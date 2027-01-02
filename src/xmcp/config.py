"""Cấu hình chạy của hub: thư mục dữ liệu, cổng, địa chỉ nghe (K-04, K-14)."""

from __future__ import annotations

import ipaddress
import os
from collections.abc import Iterable, Mapping
from pathlib import Path

DEFAULT_PORT = 8930
DEFAULT_HOST = "127.0.0.1"
ENV_HOME = "XMCP_HOME"
ENV_TOKEN = "XMCP_TOKEN"  # noqa: S105 - tên biến môi trường, không phải bí mật


class ConfigError(ValueError):
    """Cấu hình không hợp lệ."""


def env(name: str, default: str = "") -> str:
    """Đọc một biến môi trường. Đây là chỗ DUY NHẤT trong `src/` được chạm `os.environ` (BASE-CFG-002).

    Giá trị thiếu trả `default`; không cắt khoảng trắng, nơi dùng tự quyết (có test canh)."""
    return os.environ.get(name, default)


def env_opt(name: str) -> str | None:
    """Như `env` nhưng phân biệt THIẾU (`None`) với RỖNG (`""`) (BASE-DATA-003)."""
    return os.environ.get(name)


def child_environ(**extra: str) -> dict[str, str]:
    """Bản sao môi trường để truyền cho tiến trình con, thêm/ghi đè `extra`."""
    return {**os.environ, **extra}


def environ_subset(names: Iterable[str]) -> dict[str, str]:
    """Chỉ các biến có trong `names` và đang được đặt (cho báo cáo chẩn đoán)."""
    return {name: os.environ[name] for name in names if name in os.environ}


def data_dir(*, windows: bool | None = None) -> Path:
    """Thư mục dữ liệu của hub, nằm ngoài mọi repo. `XMCP_HOME` ghi đè."""
    override = env(ENV_HOME).strip()
    if override:
        return Path(override)
    if os.name == "nt" if windows is None else windows:
        base = env("LOCALAPPDATA") or str(Path.home() / "AppData" / "Local")
        return Path(base) / "xmcp"
    base = env("XDG_DATA_HOME") or str(Path.home() / ".local" / "share")
    return Path(base) / "xmcp"


def db_path() -> Path:
    return data_dir() / "hub.db"


_LAN = tuple(
    ipaddress.ip_network(cidr) for cidr in ("10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "fc00::/7")
)


def is_lan(host: str) -> bool:
    """Chỉ RFC 1918 và IPv6 ULA, không gồm các dải đặc biệt khác."""
    try:
        address = ipaddress.ip_address(host)
    except ValueError:
        return False
    return "%" not in host and any(address in network for network in _LAN)


_ENV_SCHEMA: dict[str, tuple[str, ...] | str] = {
    # tên biến → tập giá trị hợp lệ, hoặc "dir" (thư mục có thật) / "path" (đường dẫn tuyệt đối)
    "XMCP_CAD_BRIDGE": (
        "auto",
        "xmcp",
    ),  # cả hai đều là add-in X-MCP; giữ để máy đã đặt biến vẫn chạy (ADR-0012)
    "XMCP_ALLOW_SNAPSHOTS": ("", "0", "1"),
    "XMCP_HOME": "path",
    "XMCP_DXF_DIR": "dir",
}


def validate_environment(environ: Mapping[str, str] | None = None) -> None:
    """Kiểm các biến cấu hình lúc khởi động. Sai thì nêu TÊN biến (không in giá trị) để không lộ dữ liệu nhạy cảm.

    Mọi biến đều tuỳ chọn; thiếu biến là hợp lệ và dùng mặc định."""
    env = os.environ if environ is None else environ
    bad = []
    for name, rule in _ENV_SCHEMA.items():
        value = env.get(name)
        if value is None or not value.strip():
            continue  # không đặt hoặc để trống = dùng mặc định, giống nơi dùng (data_dir, DxfBridge)
        value = value.strip()  # nơi dùng cũng cắt khoảng trắng
        if isinstance(rule, tuple):
            ok = value.lower() in rule
        elif rule == "dir":
            ok = Path(value).is_dir()
        else:
            ok = Path(value).is_absolute() and not Path(value).is_file()
        if not ok:
            bad.append(name)
    if bad:
        raise ConfigError("biến môi trường không hợp lệ: " + ", ".join(bad))


def validate_listen(host: str, port: int) -> tuple[str, int]:
    """Hub nghe loopback hoặc IP LAN cụ thể, từ chối mọi địa chỉ khác, kể cả `0.0.0.0` và tên miền."""
    try:
        loopback = ipaddress.ip_address(host).is_loopback
    except ValueError:
        loopback = False
    if not loopback and not is_lan(host):
        raise ConfigError(f"hub chỉ được nghe loopback hoặc IP LAN, không phải {host!r}")
    if not 1 <= port <= 65535:
        raise ConfigError(f"cổng không hợp lệ: {port}")
    return host, port
