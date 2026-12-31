"""Máy chủ MCP điểm cuối `/mcp/cad` (T-032, T-050, T-051): 3 tool đọc + 3 tool ghi có kiểm soát, tách khỏi `/mcp` (K-05).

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
from .cad_bridge import APP_PORTS, Bridge, BridgeError, pick_bridge
from .dxf_bridge import DxfBridge
from .server import HubServer, Term, ToolFailure, friendly, make_who, text_tool
from .store import Store

INSTRUCTIONS = (
    "X-MEP Revit riêng: cad_catalog(app=revit, search=xmep:), cad_query(app=revit, query=xmep:status, limit=1). "
    "Đọc/sửa bản vẽ-mô hình đang mở trong AutoCAD hoặc Revit qua bridge Dhcb-Tools. "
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
    bridge_factory: Callable[[str], Bridge] | None = None,
) -> MCPServer:
    server = HubServer("xmcp-cad", version=__version__, instructions=INSTRUCTIONS)
    tool = text_tool(server)
    who = make_who(store, fixed_agent, allow_reader=True)

    def default_factory(app: str) -> Bridge:
        return DxfBridge() if app == "dxf" else pick_bridge(app)

    def write_factory(app: str, command: str | None = None) -> Bridge:
        """Bridge để GHI: theo lệnh (xem trước và ghi phải tới cùng bridge); factory tiêm vào (test) thì dùng nguyên."""
        if app == "revit" and command == xmep_revit.EXTEND:
            return xmep_revit.client()
        if bridge_factory is not None:
            return bridge_factory(app)
        return DxfBridge() if app == "dxf" else pick_bridge(app, write=True, command=command)

    factory = bridge_factory or default_factory

    @tool(description="Ứng dụng CAD nào đang mở (AutoCAD/Revit), phiên bản, bridge có sẵn sàng không.")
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
            read, write = factory(app), write_factory(app)
            text = cad_tools.catalog(read, search=search, limit=limit, max_chars=max_chars)
            if repr(write) != repr(read):  # lệnh ghi nằm ở bridge khác bridge đọc: gộp để AI thấy cả hai
                try:
                    text += "\n" + cad_tools.catalog(write, search=search, limit=limit, max_chars=max_chars)
                except (
                    BridgeError
                ) as exc:  # bridge ghi không chạy (vd chỉ có add-in riêng): vẫn trả phần đọc được
                    text += f"\n(Không lấy được danh mục lệnh ghi từ bridge còn lại: {exc.kind})"
            return text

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
        client = await asyncio.to_thread(write_factory, app, name)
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
            client = await asyncio.to_thread(write_factory, app, pending.command)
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

    @tool(
        description="Tiến độ hoặc huỷ một job nền của bridge (id lấy từ kết quả 'chưa rõ'). Đối soát sổ khi job đã xong."
    )
    @friendly
    @_bridge_failure
    async def cad_job(app: App, job_id: str, ctx: Context, cancel: bool = False) -> str:
        agent = who(ctx)
        if cancel:
            cad_write.require_write(agent)
        client = await asyncio.to_thread(write_factory, app)
        info = await asyncio.to_thread(cad_write.run_job, client, job_id, cancel)
        return cad_write.record_job(store, agent, app, job_id, info, cancelled=cancel)

    return server
