"""Bộ nối tới HTTP bridge của Dhcb-Tools (T-030, T-050): `/health`, `/tools`, `/query`, `/progress`, `/cancel`, `/execute`.

Bộ nối chỉ là ống dẫn: quyền ghi, bắt buộc xem trước và sổ kiểm toán nằm ở `cad_write`, không ở đây.

Giao thức theo mã nguồn Dhcb-Tools (đọc 2026-12-18): AutoCAD cổng 8766, Revit 8765, chỉ `127.0.0.1`; xác thực
`Authorization: Bearer <token>`; token từ biến `DHCB_BRIDGE_TOKEN` hoặc file `%APPDATA%\\DHCB\\bridge-token.txt`.
Quy tắc an toàn của bộ nối:
- Token chỉ đọc lúc gọi, không lưu vào lỗi/log/`repr`; lỗi luôn được lọc token.
- Không bao giờ gửi `Origin`/`Sec-Fetch-Site` (bridge trả 403 cho yêu cầu giống trình duyệt).
- Không đi theo chuyển hướng; trần kích thước trả lời; chỉ nói chuyện với loopback.
- Không có đường ghi ở đây (xem trước/ghi thuộc T-050), và không tự thử lại.
- 504: bridge có thể đã nhận việc; lỗi mang `job_id` để hỏi `/progress`, không gửi lại.
"""

from __future__ import annotations

import json
import re
import urllib.error
import urllib.request
from dataclasses import dataclass, field
from pathlib import Path
from typing import Any, Protocol

from .config import env
from .inputs import check_depth

APP_PORTS = {"autocad": 8766, "revit": 8765}  # bridge của Dhcb-Tools
XMCP_PORTS = {"autocad": 8776}  # add-in riêng của X-MCP (addin/autocad), độc lập với Dhcb-Tools
ENV_BRIDGE_TOKEN = "DHCB_BRIDGE_TOKEN"  # noqa: S105 - tên biến môi trường, không phải bí mật
ENV_XMCP_BRIDGE_TOKEN = "XMCP_AUTOCAD_BRIDGE_TOKEN"  # noqa: S105 - tên biến môi trường, không phải bí mật
ENV_CAD_BRIDGE = "XMCP_CAD_BRIDGE"  # auto (mặc định) | xmcp | dhcb
MAX_RESPONSE_BYTES = 8 * 1024 * 1024
MIN_TOKEN_CHARS = 32  # bridge đòi tối thiểu 32 ký tự (BridgeTokenStore)
DEFAULT_TIMEOUT = 30.0
MAX_TIMEOUT = 600.0
_JOB_ID = re.compile(r"[A-Za-z0-9-]{1,64}")


def as_list(value: Any) -> list[Any]:
    """Trường danh sách trong JSON của bridge: thiếu, `null` hay sai kiểu đều coi là rỗng."""
    return value if isinstance(value, list) else []


def check_job_id(job_id: str) -> None:
    """Mã này được ghép vào đường dẫn URL."""
    if not _JOB_ID.fullmatch(job_id):
        raise ValueError("job_id không hợp lệ")


class BridgeError(Exception):
    """Lỗi khi nói chuyện với bridge. `kind` ổn định để tầng tool quyết định; `message` đã lọc token."""

    def __init__(
        self,
        kind: str,
        message: str,
        *,
        status: int | None = None,
        job_id: str | None = None,
        detail: dict[str, Any] | None = None,
    ) -> None:
        super().__init__(f"{kind}: {message}")
        self.kind = kind
        self.status = status
        self.job_id = job_id
        self.message = message
        self.detail = detail or {}  # thân JSON của lỗi HTTP (đã parse), để lệnh ghi đọc success/errors


def token_file() -> Path:
    base = env("APPDATA") or str(Path.home() / ".config")
    return Path(base) / "DHCB" / "bridge-token.txt"


def load_token(path: Path | None = None) -> str:
    """Env `DHCB_BRIDGE_TOKEN` ưu tiên, sau đó file. Không in, không ghi log, không lưu lại."""
    value = env(ENV_BRIDGE_TOKEN).strip()
    if not value:
        try:
            value = (path or token_file()).read_text(encoding="utf-8").strip()
        except OSError as exc:
            raise BridgeError(
                "no_token", f"không đọc được token bridge (đặt {ENV_BRIDGE_TOKEN} hoặc tạo file token)"
            ) from exc
    if len(value) < MIN_TOKEN_CHARS or any(c.isspace() for c in value) or not value.isprintable():
        raise BridgeError("no_token", "token bridge không hợp lệ (quá ngắn hoặc có ký tự lạ)")
    return value


def xmcp_token_file() -> Path:
    base = env("APPDATA") or str(Path.home() / ".config")
    return Path(base) / "XMCP" / "autocad-bridge-token.txt"


def load_xmcp_token(path: Path | None = None) -> str:
    """Token của add-in riêng X-MCP (tạo lần chạy đầu của add-in). Env hoặc file; không in, không log."""
    value = env(ENV_XMCP_BRIDGE_TOKEN).strip()
    if not value:
        try:
            value = (path or xmcp_token_file()).read_text(encoding="utf-8").strip()
        except OSError as exc:
            raise BridgeError(
                "no_token",
                f"không đọc được token add-in X-MCP (mở AutoCAD một lần, hoặc đặt {ENV_XMCP_BRIDGE_TOKEN})",
            ) from exc
    if len(value) < MIN_TOKEN_CHARS or any(c.isspace() for c in value) or not value.isprintable():
        raise BridgeError("no_token", "token add-in X-MCP không hợp lệ (quá ngắn hoặc có ký tự lạ)")
    return value


class _NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, *args: Any, **kwargs: Any) -> None:
        return None  # trả lỗi 3xx nguyên trạng thay vì đi theo


@dataclass(frozen=True)
class BridgeClient:
    """Một bridge (một ứng dụng). `token` None → đọc lại mỗi lần gọi qua `load_token`."""

    app: str
    host: str = "127.0.0.1"
    port: int | None = None
    token: str | None = field(default=None, repr=False, metadata={"secret": True})
    flavor: str = (
        "dhcb"  # "dhcb" = bridge của Dhcb-Tools; "xmcp" = add-in riêng của X-MCP (cùng hợp đồng HTTP)
    )

    def __post_init__(self) -> None:
        if self.flavor not in ("dhcb", "xmcp"):
            raise ValueError("flavor phải là 'dhcb' hoặc 'xmcp'")
        ports = XMCP_PORTS if self.flavor == "xmcp" else APP_PORTS
        if self.app not in ports:
            raise ValueError(f"app phải là một trong {tuple(ports)}")
        if self.host != "127.0.0.1":
            raise ValueError("bridge chỉ nghe 127.0.0.1")

    def __repr__(self) -> str:  # không để token lọt vào log qua repr
        return f"BridgeClient(app={self.app!r}, flavor={self.flavor!r}, port={self.effective_port})"

    @property
    def effective_port(self) -> int:
        if self.port is not None:
            return self.port
        return (XMCP_PORTS if self.flavor == "xmcp" else APP_PORTS)[self.app]

    @property
    def base_url(self) -> str:
        return f"http://{self.host}:{self.effective_port}"

    def _request(
        self,
        method: str,
        path: str,
        *,
        body: dict[str, Any] | None = None,
        auth: bool = True,
        timeout: float = DEFAULT_TIMEOUT,
    ) -> dict[str, Any]:
        headers = {"Accept": "application/json"}
        data = None
        token = ""
        if auth:
            token = self.token or (load_xmcp_token() if self.flavor == "xmcp" else load_token())
            headers["Authorization"] = f"Bearer {token}"
        if body is not None:
            data = json.dumps(body, ensure_ascii=False).encode("utf-8")
            headers["Content-Type"] = "application/json"
        request = urllib.request.Request(self.base_url + path, data=data, headers=headers, method=method)  # noqa: S310 - URL http(s) do mã dựng, không nhận file:
        opener = urllib.request.build_opener(
            _NoRedirect, urllib.request.ProxyHandler({})
        )  # không qua proxy hệ thống
        try:
            with opener.open(request, timeout=max(1.0, min(timeout, MAX_TIMEOUT))) as response:
                return self._parse(response.status, response.read(MAX_RESPONSE_BYTES + 1), token)
        except urllib.error.HTTPError as exc:
            raw = exc.read(MAX_RESPONSE_BYTES + 1)
            exc.close()
            raise self._http_error(exc.code, raw, token) from None
        except TimeoutError:
            raise BridgeError("timeout", f"bridge {self.app} không trả lời kịp") from None
        except (urllib.error.URLError, OSError) as exc:
            reason = _scrub(str(getattr(exc, "reason", exc)), token)
            raise BridgeError(
                "unreachable", f"không nối được bridge {self.app} tại {self.base_url} ({reason})"
            ) from None

    @staticmethod
    def _parse(status: int, raw: bytes, token: str) -> dict[str, Any]:
        if len(raw) > MAX_RESPONSE_BYTES:
            raise BridgeError("protocol", "trả lời của bridge quá lớn", status=status)
        try:
            value = json.loads(raw.decode("utf-8"))
            check_depth(value)
        except (ValueError, RecursionError):
            raise BridgeError(
                "protocol", "bridge trả về không phải JSON hoặc JSON lồng quá sâu", status=status
            ) from None
        if not isinstance(value, dict):
            raise BridgeError("protocol", "bridge trả về JSON không phải object", status=status)
        return value

    @staticmethod
    def _http_error(status: int, raw: bytes, token: str) -> BridgeError:
        detail: dict[str, Any] = {}
        try:
            parsed = json.loads(raw.decode("utf-8")) if len(raw) <= MAX_RESPONSE_BYTES else {}
            check_depth(parsed)
            detail = parsed if isinstance(parsed, dict) else {}
        except (ValueError, RecursionError):
            pass
        message = _scrub(str(detail.get("error") or detail.get("message") or f"HTTP {status}"), token)[:500]
        job_id = detail.get("id") if isinstance(detail.get("id"), str) else None
        kinds = {400: "bad_request", 401: "unauthorized", 403: "forbidden", 404: "not_found", 405: "protocol",
                 413: "too_large", 415: "protocol", 429: "locked_or_busy", 503: "busy", 504: "timeout"}  # fmt: skip
        return BridgeError(kinds.get(status, "server"), message, status=status, job_id=job_id, detail=detail)

    def health(self, *, timeout: float = 3.0) -> dict[str, Any]:
        """Không cần token; dùng để biết ứng dụng có đang mở không."""
        return self._request("GET", "/health", auth=False, timeout=timeout)

    def tools(self) -> dict[str, Any]:
        return self._request("GET", "/tools")

    def query(
        self,
        query: str,
        *,
        params: dict[str, Any] | None = None,
        document_id: str | None = None,
        timeout_seconds: float = DEFAULT_TIMEOUT,
    ) -> dict[str, Any]:
        if not query.strip():
            raise ValueError("query rỗng")
        body: dict[str, Any] = {"query": query}
        if params:
            body["params"] = params
        if document_id:
            body["documentId"] = document_id
        # Không gửi timeoutSeconds: chưa xác minh /query có nhận trường này; chỉ đặt hạn ở phía socket.
        return self._request("POST", "/query", body=body, timeout=timeout_seconds + 5)

    def execute(
        self,
        command: str,
        config: dict[str, Any],
        *,
        document_id: str | None = None,
        preview_token: str | None = None,
        timeout_seconds: float = 120.0,
    ) -> dict[str, Any]:
        """POST /execute đồng bộ. `config["dryRun"]` do người gọi đặt (mặc định của bridge là true).

        Lỗi nghiệp vụ (E-PREVIEW-*, E-DOCUMENT-CHANGED…) bridge trả HTTP 500 kèm `success:false`: trả lại như kết quả
        thường để tầng trên ghi sổ. Lỗi giao thức/mạng/504 vẫn là BridgeError (504 mang `job_id`, không được gửi lại)."""
        if not command.strip():
            raise ValueError("command rỗng")
        body: dict[str, Any] = {"command": command, "config": config, "timeoutSeconds": int(timeout_seconds)}
        if document_id:
            body["documentId"] = document_id
        if preview_token:
            body["previewToken"] = preview_token
        try:
            return self._request("POST", "/execute", body=body, timeout=timeout_seconds + 5)
        except BridgeError as exc:
            if exc.status == 500 and "success" in exc.detail:
                return exc.detail
            raise

    def cancel(self, job_id: str) -> dict[str, Any]:
        """Chỉ huỷ được việc còn xếp hàng; việc đã nhận thì bridge giữ chạy (phía bridge quyết)."""
        check_job_id(job_id)
        try:
            return self._request("POST", f"/cancel/{job_id}", body={})
        except BridgeError as exc:
            if (
                exc.status == 409 and exc.detail
            ):  # việc đã nhận, đang chạy: không huỷ được; detail nói rõ trạng thái
                return exc.detail
            raise

    def progress(self, job_id: str) -> dict[str, Any]:
        check_job_id(job_id)
        return self._request("GET", f"/progress/{job_id}")


class Bridge(Protocol):
    """Giao diện chung của mọi bridge: Dhcb-Tools qua HTTP (`BridgeClient`) và bridge riêng (`DxfBridge`)."""

    @property
    def app(self) -> str: ...

    @property
    def token(self) -> str | None: ...

    def health(self, *, timeout: float = 3.0) -> dict[str, Any]: ...

    def tools(self) -> dict[str, Any]: ...

    def query(
        self,
        query: str,
        *,
        params: dict[str, Any] | None = None,
        document_id: str | None = None,
        timeout_seconds: float = DEFAULT_TIMEOUT,
    ) -> dict[str, Any]: ...

    def execute(
        self,
        command: str,
        config: dict[str, Any],
        *,
        document_id: str | None = None,
        preview_token: str | None = None,
        timeout_seconds: float = 120.0,
    ) -> dict[str, Any]: ...

    def cancel(self, job_id: str) -> dict[str, Any]: ...

    def progress(self, job_id: str) -> dict[str, Any]: ...


def _advertises_command(client: BridgeClient, command: str) -> bool:
    try:
        tools = client.tools().get("tools")
    except BridgeError:
        return False
    wanted = command.lower()
    return isinstance(tools, list) and any(
        isinstance(t, dict)
        and t.get("writesModel")
        and wanted in [str(t.get("name", "")).lower(), *(str(a).lower() for a in as_list(t.get("aliases")))]
        for t in tools
    )


def pick_bridge(app: str, *, write: bool = False, command: str | None = None) -> BridgeClient:
    """Chọn bridge cho `app`: add-in riêng của X-MCP nếu đang chạy, không thì Dhcb-Tools.

    `XMCP_CAD_BRIDGE` = `auto` (mặc định) | `xmcp` | `dhcb` để ép. Với việc GHI (`write=True`), chế độ auto chỉ chọn
    add-in riêng khi chính nó khai lệnh `command` (xem trước và ghi phải tới cùng một bridge vì previewToken nằm ở đó);
    không nêu lệnh (job, huỷ) thì đi Dhcb vì add-in riêng chưa có job."""
    mode = env(ENV_CAD_BRIDGE, "auto").strip().lower()
    dhcb = BridgeClient(app)
    if app not in XMCP_PORTS or mode == "dhcb":
        return dhcb
    own = BridgeClient(app, flavor="xmcp")
    if mode == "xmcp":
        return own
    try:
        own.health(timeout=0.5)
    except BridgeError:
        return dhcb
    if write and (command is None or not _advertises_command(own, command)):
        return dhcb
    return own


def _scrub(text: str, token: str) -> str:
    return text.replace(token, "[đã ẩn]") if token else text
