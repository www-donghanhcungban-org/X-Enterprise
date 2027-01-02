"""Máy chủ MCP điểm cuối `/mcp/cad` (T-032, T-050, T-051): 4 tool đọc + 2 tool ghi có kiểm soát, tách khỏi `/mcp` (K-05).

Gọi bridge là I/O chặn nên chạy trong luồng riêng (`asyncio.to_thread`); kho SQLite chỉ đụng ở luồng của máy chủ
(xem `cad_write`: `prepare_*`/`record_*` ở luồng máy chủ, `run_*` trong luồng riêng).
"""

from __future__ import annotations

import asyncio
import functools
from collections.abc import Awaitable, Callable
from typing import Annotated, Any, Literal

from mcp.server.mcpserver import Context, MCPServer
from pydantic import Field

from . import __version__, cad_tools, cad_write, kho_block, xmep_revit
from .auth import Agent
from .cad_bridge import APP_PORTS, NO_REVIT, Bridge, BridgeError, pick_bridge
from .dxf_bridge import DxfBridge
from .server import HubServer, Term, ToolFailure, friendly, make_who, text_tool
from .store import Store

INSTRUCTIONS = (
    "Đọc/sửa bản vẽ đang mở trong AutoCAD qua add-in X-MCP; app=dxf đọc tệp DXF ngoại tuyến. "
    "Revit chỉ có X-MEP: cad_catalog(app=revit, search=xmep:), cad_query(app=revit, query=xmep:status, limit=1). "
    "Đọc: cad_status, cad_catalog, cad_query (limit bắt buộc), cad_block_catalog (kho block MEP). "
    "Tra danh mục X-MEP cục bộ qua cad_catalog(app=autocad, search=xmep:), thêm từ khóa sau dấu hai chấm. "
    "Ghi (cần quyền cad_write): cad_preview → người dùng duyệt → cad_commit; không bao giờ ghi khi chưa xem trước."
)
App = Literal["autocad", "revit", "dxf"]


def _bridge_failure(fn: Callable[..., Awaitable[str]]) -> Callable[..., Awaitable[str]]:
    @functools.wraps(fn)
    async def wrapper(*args: Any, **kwargs: Any) -> str:
        try:
            return await fn(*args, **kwargs)
        except BridgeError as exc:
            hint = ""
            if exc.kind == "timeout":  # đọc hoặc xem trước: chưa ghi gì (ghi quá hạn do cad_commit tự báo)
                hint = " (ứng dụng đang bận hoặc mở hộp thoại; chưa ghi gì, chờ xong rồi gọi lại)"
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
    bridge_factory: Callable[[str], Bridge] | None = None,
) -> MCPServer:
    server = HubServer("xmcp-cad", version=__version__, instructions=INSTRUCTIONS)
    tool = text_tool(server)
    who = make_who(store, fixed_agent, allow_reader=True)

    def factory(app: str, command: str | None = None) -> Bridge:
        """Mỗi ứng dụng một bridge, đọc và ghi cùng một nơi. Revit chỉ nhận lệnh ghi của X-MEP."""
        if app == "revit":
            if command in xmep_revit.WRITES:
                return xmep_revit.client()
            raise BridgeError("unsupported", NO_REVIT)
        if bridge_factory is not None:
            return bridge_factory(app)
        return DxfBridge() if app == "dxf" else pick_bridge(app)

    @tool(
        description="AutoCAD có đang mở không, phiên bản, add-in X-MCP có sẵn sàng không; kèm thư mục DXF. "
        "Revit: dùng cad_query xmep:status."
    )
    @friendly
    @_bridge_failure
    async def cad_status(ctx: Context, app: App | None = None) -> str:
        who(ctx)
        apps = [app] if app else [*APP_PORTS, "dxf"]
        return await asyncio.to_thread(cad_tools.status, {a: factory(a) for a in apps})

    @tool(
        description="Tìm lệnh/truy vấn của bridge theo từ khoá; [GHI] = sửa mô hình (đi qua cad_preview/cad_commit)."
    )
    @friendly
    @_bridge_failure
    async def cad_catalog(
        app: App,
        ctx: Context,
        search: Term | None = None,
        limit: Annotated[int, Field(ge=1, le=100)] = 20,
        max_chars: int = cad_tools.DEFAULT_MAX_CHARS,
    ) -> str:
        who(ctx)

        def build() -> str:
            if app == "revit" and search and search.casefold().startswith("xmep:"):
                return xmep_revit.catalog(search[5:], limit, max_chars)
            if app == "autocad" and search and search.casefold().startswith("xmep:"):
                return cad_tools.mep_catalog(search[5:], limit, max_chars)
            return cad_tools.catalog(factory(app), search=search, limit=limit, max_chars=max_chars)

        return await asyncio.to_thread(build)

    @tool(
        description="Tra kho block MEP (ống gió OG, nước ngưng NN, ống đồng OD; phụ kiện/ống): mã, nhóm, cỡ, đơn vị tính. "
        "Chỉ đọc, không cần AutoCAD mở. he=OG|NN|OD; include_rules kèm quy tắc nhận diện."
    )
    @friendly
    async def cad_block_catalog(
        ctx: Context,
        he: str | None = None,
        nhom: Term | None = None,
        search: Term | None = None,
        limit: int = 20,
        offset: int = 0,
        include_rules: bool = False,
    ) -> str:
        who(ctx)
        return kho_block.render(
            he=he, nhom=nhom, text=search, limit=limit, offset=offset, include_rules=include_rules
        )

    @tool(
        description="Chạy một truy vấn CHỈ ĐỌC trên tài liệu đang mở. limit (1-500) bắt buộc; kết quả bị cắt theo limit."
    )
    @friendly
    @_bridge_failure
    async def cad_query(
        app: App, query: str, limit: int, ctx: Context, params: dict[str, Any] | None = None,
        document_id: Term | None = None, max_chars: int = cad_tools.DEFAULT_MAX_CHARS,
    ) -> str:  # fmt: skip
        who(ctx)
        if app == "revit" and query.startswith("xmep:"):
            if params:
                raise cad_tools.CadToolError("X-MEP không nhận params")
            return await asyncio.to_thread(xmep_revit.read, query[5:], limit, document_id, max_chars)
        return await asyncio.to_thread(
            lambda: cad_tools.run_query(
                factory(app), query, limit=limit, params=params, document_id=document_id, max_chars=max_chars
            )
        )

    @tool(
        description="Xem trước (dry-run) một lệnh GHI; chưa ghi gì. Trả tóm tắt, số phần tử ảnh hưởng và previewToken. "
        "Cần quyền cad_write."
    )
    @friendly
    @_bridge_failure
    async def cad_preview(
        app: App, command: str, ctx: Context, config: dict[str, Any] | None = None,
        document_id: Term | None = None,
    ) -> str:  # fmt: skip
        agent = who(ctx)
        name, cfg = cad_write.prepare_preview(agent, command, config)
        if name.casefold().startswith("xmep_") and app == "revit":
            xmep_revit.validate_write(name, cfg, document_id)
        client = await asyncio.to_thread(factory, app, name)
        result = await asyncio.to_thread(cad_write.run_preview, client, name, cfg, document_id)
        return cad_write.record_preview(store, agent, app, name, cfg, result)

    @tool(
        description="GHI THẬT bằng previewToken của cad_preview (dùng một lần, 10 phút). Chỉ gọi khi người dùng đã duyệt "
        "bản xem trước. Cần quyền cad_write. Kết quả 'chưa rõ' thì KHÔNG gọi lại."
    )
    @friendly
    @_bridge_failure
    async def cad_commit(app: App, preview_token: str, ctx: Context) -> str:
        agent = who(ctx)
        pending = cad_write.prepare_commit(store, agent, app, preview_token)  # claim trước khi gửi
        try:
            client = await asyncio.to_thread(factory, app, pending.command)
            result = await asyncio.to_thread(cad_write.run_commit, client, pending, preview_token)
        except BridgeError as exc:
            return cad_write.record_commit(store, agent, app, pending, None, exc)
        except asyncio.CancelledError:
            # Client huỷ giữa chừng: luồng đã gửi lệnh vẫn chạy tiếp nên lệnh có thể đã ghi. Ghi "chưa rõ" vào sổ
            # (giữ token, cấm gửi lại) rồi mới để việc huỷ đi tiếp; nếu không dòng claim sẽ treo result=NULL.
            cad_write.record_commit(
                store, agent, app, pending, None, BridgeError("cancelled", "client huỷ khi đang ghi")
            )
            raise
        return cad_write.record_commit(store, agent, app, pending, result, None)

    return server
