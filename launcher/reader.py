"""Read-only, loopback MCP client. The model gets no credentials, URLs or raw tool arguments."""

import asyncio
import json
import re
from contextlib import asynccontextmanager

from src.xmcp.config import data_dir
from src.xmcp.protection import protect

READ = {"memory_recall", "project_search"}
CAD = {"cad_catalog", "cad_query", "cad_status"}
QUERIES = {
    "autocad": {
        "layer": ("layers", "list_layers"),
        "xref": ("xref_audit",),
        "thong ke": ("stats",),
        "dem block": ("block_quantity",),
        "thuoc tinh": ("block_attributes",),
        "block": ("blocks", "list_blocks"),
        "chu": ("text",),
        "text": ("text",),
        "ban ve": ("drawing_info", "document_info"),
    },
    "revit": {
        "phong": ("rooms", "list_rooms"),
        "room": ("rooms", "list_rooms"),
        "tang": ("levels", "list_levels"),
        "level": ("levels", "list_levels"),
        "view": ("views", "list_views"),
        "sheet": ("sheets", "list_sheets"),
        "ong": ("pipes", "list_pipes"),
        "family": ("families", "list_families"),
        "mo hinh": ("document_info", "project_info", "model_info"),
    },
}


@asynccontextmanager
async def session(cad=False):
    import httpx2
    from mcp import Client
    from mcp.client.streamable_http import streamable_http_client

    token = protect((data_dir() / "qwen-local.dpapi").read_bytes(), decrypt=True).decode()
    url = "http://127.0.0.1:8930/mcp" + ("/cad" if cad else "")
    async with httpx2.AsyncClient(
        headers={"Authorization": "Bearer " + token}, trust_env=False, follow_redirects=False, timeout=20
    ) as http:
        async with Client(streamable_http_client(url, http_client=http)) as client:
            available = {t.name for t in (await client.list_tools()).tools} & (CAD if cad else READ)

            async def call(name, **params):
                if name not in available:
                    raise ValueError("Công cụ không được phép.")
                result = await client.call_tool(name, params)
                if result.is_error or not result.content:
                    raise ValueError("Không đọc được dữ liệu.")
                return result.content[0].text

            yield call


async def lookup(project, question, queries, office=False, files=False, memory_only=False):
    async with asyncio.timeout(30), session() as call:
        result = {"files": [], "notes": [], "more": False}
        if not memory_only:
            result = json.loads(await call("project_search", project=project, query=question))
        if not files:
            seen = {}
            for scope in [f"projects/{project}", "global"] + (["office"] if office else []):
                for term in queries:
                    data = await call("memory_recall", scope=scope, query=term[:300])
                    for line in data.splitlines()[1:]:
                        if line.startswith("[" + scope + " #") and "] " in line:
                            ref, _, body = line.partition("] ")
                            if seen.setdefault(ref, body) != body:
                                raise ValueError("Bộ nhớ thay đổi khi tra cứu.")
            result["notes"].extend([ref + "]", body] for ref, body in seen.items())
        return result


def select_query(app, question, catalog):
    available = set(re.findall(r"^- ([a-z0-9_]+):", catalog, re.M))
    for hint, names in QUERIES[app].items():
        if re.search(r"(?<!\w)" + re.escape(hint) + r"(?!\w)", question) or any(
            re.search(r"\b" + n + r"\b", question) for n in names
        ):
            return next((name for name in names if name in available), None)
    return None


async def layers(call):
    async def current():
        raw = await call("cad_query", app="autocad", query="drawing_info", limit=1)
        info = json.loads(raw)
        return info.get("documentId", info.get("filename")) if isinstance(info, dict) else None

    try:
        source = await current()
        if not isinstance(source, str) or not source.strip():
            raise ValueError("Thiếu tên tài liệu")
        names = []
        total = None
        for offset in range(0, 600, 30):
            page = json.loads(
                await call(
                    "cad_query",
                    app="autocad",
                    query="layers",
                    document_id=source,
                    limit=30,
                    params={"offset": offset},
                    max_chars=20000,
                )
            )
            chunk = [layer["name"] for layer in page["layers"]]
            if not offset:
                total = page.get("total")
            if page.get("total") != total or (total is not None and type(total) is not int):
                break
            if offset and not chunk:
                break
            if page["offset"] != offset or len(chunk) != page["count"] or len(chunk) > 30:
                break
            names.extend(chunk)
            if page["hasMore"] is False:
                if total is not None and total != len(names):
                    break
                if not source or await current() != source or len(set(names)) != len(names):
                    break
                return (
                    f"Nguồn · {source} · cad_query(layers)\nTổng số layer: {len(names)}\n"
                    + ", ".join(names)[:5000]
                )
            if len(chunk) != 30 or page["nextOffset"] != offset + 30:
                break
    except (KeyError, TypeError, ValueError):
        pass
    return "Không kiểm chứng được đủ các trang hoặc tài liệu đã thay đổi. Chưa kết luận tổng số layer."


def pretty(raw):
    """Hub trả JSON một dòng cho ít token; người đọc thì cần thụt dòng. Ghi chú sau JSON được giữ lại."""
    try:
        value, end = json.JSONDecoder().raw_decode(raw)
    except ValueError:
        return raw[:6000]
    text = json.dumps(value, ensure_ascii=False, indent=1)
    return (text if len(text) <= 6000 else text[:6000] + "\n… (còn tiếp)") + raw[end:]


async def drawing(app, question):
    async with asyncio.timeout(45), session(True) as call:
        status = await call("cad_status", app=app)
        if "đang chạy" not in status or "THIẾU token" in status:
            return f"{app} · chưa đọc được tài liệu. Mở ứng dụng, tài liệu và kiểm tra bridge."
        catalog = await call("cad_catalog", app=app, limit=100, max_chars=12000)
        query = select_query(app, question, catalog)
        if not query:
            return (
                status
                + "\nChưa chọn được truy vấn đọc. Công cụ hiện có:\n"
                + "\n".join(
                    line for line in catalog.splitlines() if line.startswith("- ") and "[GHI]" not in line
                )[:2500]
            )
        if app == "autocad" and query == "layers" and re.search(r"^- drawing_info:", catalog, re.M):
            return await layers(call)
        raw = await call("cad_query", app=app, query=query, limit=30, max_chars=20000)
        return (
            f"Nguồn · {app} đang mở · cad_query({query}) · tối đa 30 mục. Kiểm tra đúng tài liệu trước khi áp dụng.\n"
            + pretty(raw)
        )
