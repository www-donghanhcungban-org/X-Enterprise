"""Máy chủ MCP điểm cuối `/mcp/cad` (T-032): 3 tool CAD chỉ đọc, tách khỏi `/mcp` để `tools/list` không phình (K-05).

Gọi bridge là I/O chặn nên chạy trong luồng riêng (`asyncio.to_thread`); các hàm này không đụng kho SQLite.
"""

from __future__ import annotations

import asyncio
import functools
from collections.abc import Awaitable, Callable
from typing import Any, Literal

from mcp.server.mcpserver import Context, MCPServer

from . import __version__, cad_tools
from .auth import Agent
from .cad_bridge import APP_PORTS, BridgeClient, BridgeError
from .server import ToolFailure, friendly, make_who
from .store import Store

INSTRUCTIONS = (
    "Đọc bản vẽ/mô hình đang mở trong AutoCAD hoặc Revit qua bridge Dhcb-Tools. Chỉ đọc. "
    "Bắt đầu bằng cad_status, tra truy vấn bằng cad_catalog, rồi cad_query (limit bắt buộc)."
)
App = Literal["autocad", "revit"]


def _bridge_failure(fn: Callable[..., Awaitable[str]]) -> Callable[..., Awaitable[str]]:
    @functools.wraps(fn)
    async def wrapper(*args: Any, **kwargs: Any) -> str:
        try:
            return await fn(*args, **kwargs)
        except BridgeError as exc:
            hint = ""
            if exc.kind == "timeout" and exc.job_id:
                hint = f" (job {exc.job_id} có thể vẫn đang chạy; KHÔNG gửi lại, hỏi tiến độ)"
            elif exc.kind == "unreachable":
                hint = " (ứng dụng chưa mở hoặc bridge chưa bật)"
            elif exc.kind in ("no_token", "unauthorized"):
                hint = " (kiểm token bridge ở phía máy chủ hub)"
            raise ToolFailure(f"{exc.kind}: {exc.message}{hint}") from exc

    return wrapper


def build_cad_server(
    store: Store,
    *,
    fixed_agent: Agent | None = None,
    bridge_factory: Callable[[str], BridgeClient] | None = None,
) -> MCPServer:
    server = MCPServer("xmcp-cad", version=__version__, instructions=INSTRUCTIONS)
    who = make_who(store, fixed_agent)
    factory = bridge_factory or (lambda app: BridgeClient(app))

    @server.tool(description="Ứng dụng CAD nào đang mở (AutoCAD/Revit), phiên bản, bridge có sẵn sàng không.")
    @friendly
    @_bridge_failure
    async def cad_status(ctx: Context, app: App | None = None) -> str:
        who(ctx)
        apps = [app] if app else list(APP_PORTS)
        return await asyncio.to_thread(cad_tools.status, {a: factory(a) for a in apps})

    @server.tool(
        description="Tìm lệnh/truy vấn của bridge theo từ khoá; [GHI] = sửa mô hình (chưa gọi được qua hub)."
    )
    @friendly
    @_bridge_failure
    async def cad_catalog(
        app: App,
        ctx: Context,
        search: str | None = None,
        limit: int = 20,
        max_chars: int = cad_tools.DEFAULT_MAX_CHARS,
    ) -> str:
        who(ctx)
        return await asyncio.to_thread(
            lambda: cad_tools.catalog(factory(app), search=search, limit=limit, max_chars=max_chars)
        )

    @server.tool(
        description="Chạy một truy vấn CHỈ ĐỌC trên tài liệu đang mở. limit (1-500) bắt buộc; kết quả bị cắt theo limit."
    )
    @friendly
    @_bridge_failure
    async def cad_query(
        app: App, query: str, limit: int, ctx: Context, params: dict[str, Any] | None = None,
        document_id: str | None = None, max_chars: int = cad_tools.DEFAULT_MAX_CHARS,
    ) -> str:  # fmt: skip
        who(ctx)
        return await asyncio.to_thread(
            lambda: cad_tools.run_query(
                factory(app), query, limit=limit, params=params, document_id=document_id, max_chars=max_chars
            )
        )

    return server
