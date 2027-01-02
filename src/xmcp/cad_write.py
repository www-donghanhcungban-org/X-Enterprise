"""Ghi CAD có kiểm soát (T-050/T-051): xem trước → `previewToken` → ghi, kèm sổ kiểm toán `cad_op`.

Nguyên tắc (K-07):
- Hub KHÔNG tự tạo đường ghi mới: mọi lệnh ghi đi qua `/execute` của bridge Dhcb-Tools, nơi `BridgeCommitGuard` đã bắt buộc
  xem trước, khoá theo tài liệu, token một lần và claim bền vững. Hub thêm ba lớp: quyền `cad_write` theo AI, chỉ nhận lệnh
  bridge khai là `writesModel`, và sổ ghi mọi lần xem trước/ghi.
- AI chỉ đưa `previewToken` khi ghi; lệnh, cấu hình, tài liệu lấy từ lần xem trước của chính AI đó (không thể đổi giữa chừng).
- Mỗi token chỉ gửi tới bridge MỘT lần. Dòng `commit` được ghi vào sổ TRƯỚC khi gửi (result NULL = chưa rõ kết quả); gặp
  timeout/504/mất kết nối thì kết quả là "chưa rõ" và phải hỏi `cad_job`/đọc lại mô hình, không gửi lại.

Hàm chia theo luồng chạy: `prepare_*`/`record_*` đụng kho SQLite (chạy ở luồng của máy chủ), `run_*` gọi bridge (chạy trong
`asyncio.to_thread`).
"""

from __future__ import annotations

import hashlib
import json
import os
import re
from dataclasses import dataclass
from datetime import UTC, datetime, timedelta
from pathlib import Path
from typing import Any

from . import kho_block
from .auth import Agent
from .cad_bridge import Bridge, BridgeError, as_list, check_job_id
from .store import Store
from .xdata import overlaps, plain

PREVIEW_TTL = timedelta(minutes=10)  # khớp BridgeCommitGuard.Lifetime; bridge vẫn là bên quyết định cuối
MAX_CONFIG_BYTES = 64 * 1024
MAX_RESULT_CHARS = 1500
MAX_CREATED_SHOWN = 1000  # handle của phần tử mới trả cho AI trong một lần ghi
_COMMAND = re.compile(r"[A-Za-z_][A-Za-z0-9_]{0,63}")
_TOKEN = re.compile(r"[0-9a-f]{32}")  # định dạng "N" của GUID mà bridge cấp
_UNKNOWN = "chưa rõ"
# Lệnh nhận đường dẫn tệp: True = đọc tệp đã có, False = tạo tệp mới.
_PATH_COMMANDS = {"drawing_open": True, "block_import": True, "drawing_save_copy": False, "plot_pdf": False}


class CadWriteError(ValueError):
    """Lỗi do người gọi (thiếu quyền, lệnh không ghi, token lạ/đã dùng/hết hạn)."""


@dataclass(frozen=True)
class PendingCommit:
    op_id: int  # dòng `commit` đã claim trong sổ
    preview_op_id: int
    command: str
    config: dict[str, Any]
    document_id: str


def _stamp(now: datetime) -> str:
    return now.astimezone(UTC).strftime("%Y-%m-%dT%H:%M:%SZ")


def _hash(token: str) -> str:
    return hashlib.sha256(token.encode("utf-8")).hexdigest()


def require_write(agent: Agent) -> None:
    if not agent.cad_write:
        raise CadWriteError(
            f"AI '{agent.name}' chưa được cấp quyền ghi CAD (cad_write). Chủ máy cấp bằng `xmcp token create --cad-write`; "
            "nếu chỉ cần đọc, dùng cad_query."
        )


def _short(result: dict[str, Any], **extra: Any) -> str:
    keep = {
        "success": result.get("success"),
        "summary": result.get("summary"),
        "affected": result.get("affectedCount"),
        "errors": as_list(result.get("errors"))[:5],
        **extra,
    }
    return json.dumps(keep, ensure_ascii=False)[:MAX_RESULT_CHARS]


# --------------------------------------------------------------------------------------------------- xem trước


def prepare_preview(agent: Agent, command: str, config: dict[str, Any] | None) -> tuple[str, dict[str, Any]]:
    """Kiểm quyền và chuẩn hoá cấu hình. `dryRun` luôn do hub đặt (true): AI không thể đưa lệnh ghi thật qua đường xem trước."""
    require_write(agent)
    if not isinstance(command, str) or not _COMMAND.fullmatch(command):
        raise CadWriteError("command phải là tên lệnh (chữ, số, gạch dưới), tối đa 64 ký tự")
    # `khoPath` không bao giờ lấy từ AI: add-in đọc DWG ở đường dẫn này, nên chỉ hub được quyết (xem dưới).
    cfg = {k: v for k, v in (config or {}).items() if k.lower() not in ("dryrun", "khopath")}
    if command == "block_insert":
        name = cfg.get("name")
        if not isinstance(name, str) or not kho_block.has_block(name.strip()):
            raise CadWriteError("name phải là mã block có trong kho MEP (tra bằng cad_block_catalog)")
        cfg["name"] = name.strip()
        cfg["khoPath"] = str(kho_block.dwg_path())
    if (
        len(json.dumps(cfg, ensure_ascii=False).encode("utf-8")) > MAX_CONFIG_BYTES
    ):  # đếm byte, không đếm ký tự
        raise CadWriteError(f"config quá lớn (> {MAX_CONFIG_BYTES // 1024} KB)")
    cfg["dryRun"] = True
    return command, cfg


def require_writing_command(client: Bridge, command: str) -> str:
    """Chỉ nhận lệnh bridge khai `writesModel`; trả tên chuẩn. Lệnh chỉ đọc thì dùng cad_query, không đi đường ghi."""
    for tool in as_list(client.tools().get("tools")):
        if not isinstance(tool, dict) or not isinstance(tool.get("name"), str):
            continue
        if command == tool["name"] or command in as_list(tool.get("aliases")):
            if not tool.get("writesModel"):
                raise CadWriteError(f"'{command}' là lệnh chỉ đọc; hãy dùng cad_query")
            return str(tool["name"])
    raise CadWriteError(f"bridge không có lệnh '{command}' (tra bằng cad_catalog)")


def check_path(command: str, config: dict[str, Any]) -> None:
    """Từ chối đường dẫn chạm kho X-Data hoặc không xác minh được (ADR-0011): add-in không biết kho nằm ở đâu.

    Đụng đĩa nên chỉ gọi trong luồng riêng. Chưa cấu hình kho thì mọi đường dẫn cục bộ xác minh được đều dùng được.
    """
    reads = _PATH_COMMANDS.get(command)
    if reads is None:
        return
    given = [v for k, v in config.items() if k.lower() == "path"]
    text = given[0].strip() if len(given) == 1 and isinstance(given[0], str) else ""
    path = Path(text)
    # UNC phải bị chặn TRƯỚC khi chạm đĩa: chỉ hỏi thuộc tính cũng gửi danh tính Windows ra mạng.
    if (
        text.replace("/", "\\").startswith("\\\\")
        or ":" in text[2:]
        or any(ord(c) < 32 for c in text)
        or not path.is_absolute()
    ):
        raise CadWriteError("path phải là đường dẫn đầy đủ tới một tệp trên ổ đĩa, không nhận UNC")
    try:
        path = path.parent.resolve(strict=True) / path.name
        closed = overlaps(path)
    except (OSError, ValueError, RuntimeError):
        closed = True
    if closed:
        raise CadWriteError(
            "path nằm trong kho X-Data hoặc không xác minh được (thư mục chưa có, không đọc được); chọn thư mục khác"
        )
    if reads and not plain(path):
        raise CadWriteError("path không có, hoặc là liên kết/hardlink nên không xác minh được tệp thật")
    if not reads and os.path.lexists(path):
        raise CadWriteError("path đã có; lệnh không ghi đè, chọn tên khác")


def run_preview(
    client: Bridge, command: str, config: dict[str, Any], document_id: str | None
) -> dict[str, Any]:
    if document_id is not None and not document_id.strip():
        raise CadWriteError("document_id trống; bỏ hẳn nếu muốn dùng bản vẽ đang mở")
    name = require_writing_command(client, command)
    check_path(name, config)
    return client.execute(name, config, document_id=document_id)


def record_preview(
    store: Store, agent: Agent, app: str, command: str, config: dict[str, Any], result: dict[str, Any],
    *, now: datetime | None = None,
) -> str:  # fmt: skip
    """Ghi sổ và dựng câu trả lời cho AI. Xem trước không có token (lỗi/một phần) thì không thể ghi tiếp."""
    now = now or datetime.now(UTC)
    token = result.get("previewToken")
    ok = (
        bool(result.get("success"))
        and not result.get("partialSuccess")
        and isinstance(token, str)
        and _TOKEN.fullmatch(token)
    )
    document_id = str(result.get("documentId") or "")
    with store.transaction():
        store.conn.execute(
            "INSERT INTO cad_op(agent_id, app, command, document_id, preview_token_hash, phase, result, at, config)"
            " VALUES (?, ?, ?, ?, ?, 'preview', ?, ?, ?)",
            (agent.id, app, command, document_id or None, _hash(str(token)) if ok else None, _short(result),
             _stamp(now), json.dumps(config, ensure_ascii=False)),
        )  # fmt: skip
        store.append_event(
            agent.name, "cad.preview", f"{app}:{command}", _stamp(now), "ok" if ok else "không có token"
        )
    lines = [f"xem trước {app}:{command}: {result.get('summary') or '(không có tóm tắt)'}"]
    lines.append(f"ảnh hưởng: {result.get('affectedCount', '?')} phần tử")
    if document_id:
        lines.append(_drawing(document_id))
    lines += _notes(result, "messages", "ghi chú") + _notes(result, "errors", "lỗi")
    if not ok:
        lines.append(
            "KHÔNG có previewToken (xem trước lỗi hoặc chưa đủ): chưa thể ghi. Sửa config rồi xem trước lại."
        )
        return "\n".join(lines)
    lines.append(
        f"previewToken: {token} (dùng một lần, hết hạn sau {int(PREVIEW_TTL.total_seconds() // 60)} phút)"
    )
    lines.append(
        f"Đây mới là xem trước, CHƯA ghi gì. Người dùng duyệt thì gọi cad_commit(app='{app}', preview_token=...)."
    )
    return "\n".join(lines)


# --------------------------------------------------------------------------------------------------------- ghi


def prepare_commit(
    store: Store, agent: Agent, app: str, preview_token: str, *, now: datetime | None = None
) -> PendingCommit:
    """Kiểm token thuộc về AI này, đúng ứng dụng, còn hạn, chưa dùng; rồi claim (ghi dòng `commit`) trước khi gửi."""
    require_write(agent)
    now = now or datetime.now(UTC)
    if not _TOKEN.fullmatch(preview_token or ""):
        raise CadWriteError("previewToken không đúng định dạng (32 ký tự hex từ cad_preview)")
    digest = _hash(preview_token)
    with store.transaction():
        done = store.conn.execute(
            "SELECT id, result, job_id FROM cad_op WHERE preview_token_hash = ? AND phase = 'commit'",
            (digest,),
        ).fetchone()
        if done is not None:
            raise CadWriteError(_already_used(done["result"], done["job_id"]))
        row = store.conn.execute(
            "SELECT id, app, command, document_id, config, at FROM cad_op"
            " WHERE preview_token_hash = ? AND phase = 'preview' AND agent_id = ?",
            (digest, agent.id),
        ).fetchone()
        if row is None:
            raise CadWriteError("không có lần xem trước nào của AI này với token đó; hãy gọi cad_preview")
        if row["app"] != app:
            raise CadWriteError(f"token này thuộc xem trước của '{row['app']}', không phải '{app}'")
        if now - datetime.strptime(row["at"], "%Y-%m-%dT%H:%M:%SZ").replace(tzinfo=UTC) > PREVIEW_TTL:
            raise CadWriteError("xem trước đã hết hạn (10 phút); hãy gọi lại cad_preview")
        cur = store.conn.execute(
            "INSERT INTO cad_op(agent_id, app, command, document_id, preview_token_hash, phase, result, at, config)"
            " VALUES (?, ?, ?, ?, ?, 'commit', NULL, ?, ?)",
            (agent.id, app, row["command"], row["document_id"], digest, _stamp(now), row["config"]),
        )
        store.append_event(agent.name, "cad.commit.start", f"{app}:{row['command']}", _stamp(now))
    config = json.loads(row["config"])
    config["dryRun"] = False
    return PendingCommit(
        int(cur.lastrowid or 0), int(row["id"]), row["command"], config, row["document_id"] or ""
    )


def _already_used(result: str | None, job_id: str | None) -> str:
    if result is None or result.startswith(_UNKNOWN):
        hint = f" (job {job_id}: hỏi cad_job)" if job_id else ""
        return (
            "token này ĐÃ được gửi tới bridge và kết quả chưa rõ" + hint + ". KHÔNG gửi lại; dùng cad_job "
            "hoặc đọc lại mô hình bằng cad_query để biết lệnh đã chạy chưa."
        )
    return (
        f"token này đã được dùng để ghi rồi (kết quả: {result[:300]}). Muốn ghi lại thì gọi cad_preview mới."
    )


def run_commit(client: Bridge, pending: PendingCommit, preview_token: str) -> dict[str, Any]:
    try:
        check_path(pending.command, pending.config)  # kho hoặc thư mục có thể đã đổi từ lúc xem trước
    except CadWriteError as exc:
        return {
            "success": False,
            "errors": [str(exc)],
        }  # chưa gửi gì tới bridge: kết quả rõ, không phải "chưa rõ"
    return client.execute(
        pending.command, pending.config, document_id=pending.document_id, preview_token=preview_token
    )


def record_commit(
    store: Store, agent: Agent, app: str, pending: PendingCommit,
    result: dict[str, Any] | None, error: BridgeError | None, *, now: datetime | None = None,
) -> str:  # fmt: skip
    """Hoàn tất dòng đã claim. `error` (timeout, mất kết nối…) → "chưa rõ": giữ token, cấm gửi lại."""
    now = now or datetime.now(UTC)
    job_id = error.job_id if error else None
    if error is not None:
        # Kể cả lỗi "không nối được" cũng coi là chưa rõ: yêu cầu có thể đã tới bridge trước khi đứt.
        text = f"{_UNKNOWN}: {error.kind}: {error.message}"[:MAX_RESULT_CHARS]
    else:
        text = _short(result or {})
    with store.transaction():
        store.conn.execute(
            "UPDATE cad_op SET result = ?, job_id = ? WHERE id = ?", (text, job_id, pending.op_id)
        )
        store.append_event(agent.name, "cad.commit.end", f"{app}:{pending.command}", _stamp(now), text[:200])
    where = f"\n{_drawing(pending.document_id)}" if pending.document_id else ""
    if error is not None:
        job = f" (job {job_id}: hỏi cad_job)" if job_id else ""
        return (
            f"KẾT QUẢ CHƯA RÕ cho {app}:{pending.command}: {error.kind}{job}. Lệnh có thể đã chạy. "
            "KHÔNG gọi lại cad_commit với token này; kiểm bằng cad_job hoặc cad_query rồi xem trước lại nếu cần."
            + where
        )
    result = result or {}
    if result.get("success"):
        # Không đếm `changedIds`: add-in cắt danh sách đó, chỉ `affectedCount` là số đủ.
        text = f"ĐÃ GHI {app}:{pending.command}: {result.get('summary') or ''} (ảnh hưởng {result.get('affectedCount', '?')})"
        return "\n".join([text + where, *_notes(result, "messages", "ghi chú")]) + _created(result)
    errors = "; ".join(str(e) for e in as_list(result.get("errors"))[:3]) or str(
        result.get("summary") or "không rõ lý do"
    )
    return (
        f"KHÔNG ghi được {app}:{pending.command}: {errors}. "
        "Token đã bị đánh dấu dùng; sửa nguyên nhân rồi gọi cad_preview lại." + where
    )


def _drawing(document_id: str) -> str:
    """Bỏ `document_id` thì lệnh chạy trên bản vẽ đang mở: người duyệt phải thấy đó là bản nào."""
    # Đường dẫn dài thì bỏ phần đầu: tên tệp mới là thứ phân biệt hai bản vẽ.
    return f"bản vẽ: {document_id if len(document_id) <= 200 else '…' + document_id[-200:]}"


def _notes(result: dict[str, Any], key: str, label: str) -> list[str]:
    """Vài dòng đầu của `messages`/`errors`, kèm số dòng chưa hiện để người duyệt biết danh sách chưa đủ."""
    shown = as_list(result.get(key))
    lines = [f"{label}: {m}" for m in shown[:5]]
    count = result.get("messageCount") if key == "messages" else None
    rest = max(len(shown), count if isinstance(count, int) else 0) - 5
    if rest > 0:
        lines.append(f"{label}: … còn {rest} dòng chưa hiện")
    return lines


def _created(result: dict[str, Any]) -> str:
    """Handle của phần tử mới (chép, phá block, vẽ DIM), đúng thứ tự yêu cầu: thiếu chúng thì AI không thao tác tiếp được."""
    ids = [str(i) for i in as_list(result.get("createdIds"))]
    if not ids:
        return ""
    shown = ids[:MAX_CREATED_SHOWN]
    count = result.get("createdCount")
    rest = max(len(ids), count if isinstance(count, int) else 0) - len(shown)
    more = f" … còn {rest} handle chưa hiện (tra bằng cad_query entity_geometry)" if rest > 0 else ""
    return "\nhandle mới: " + ",".join(shown) + more


# --------------------------------------------------------------------------------------------------------- job


def run_job(client: Bridge, job_id: str, cancel: bool) -> dict[str, Any]:
    check_job_id(job_id)
    return client.cancel(job_id) if cancel else client.progress(job_id)


def record_job(
    store: Store, agent: Agent, app: str, job_id: str, info: dict[str, Any], *, cancelled: bool, now: datetime | None = None
) -> str:  # fmt: skip
    """Đối soát: nếu job đã kết thúc thì cập nhật dòng `commit` còn "chưa rõ" của job đó trong sổ. Trả văn bản cho AI."""
    status = str(info.get("status") or "?")
    final = status in ("done", "error", "abandoned")
    # Tiến độ chưa kết thúc có thể chỉ có status. Đối soát phải có mã khớp.
    if (final or "id" in info or info.get("cancelled")) and info.get("id") != job_id:
        raise CadWriteError("Bridge trả thiếu hoặc sai mã job. Kết quả chưa rõ, KHÔNG gửi lại lệnh.")
    now = now or datetime.now(UTC)
    lines = [f"job {job_id} ({app}): {status}" + (f", lệnh {info['command']}" if info.get("command") else "")]
    if info.get("elapsedMs") is not None:
        lines.append(f"đã chạy {info['elapsedMs']} ms")
    if cancelled:
        lines.append(
            "đã huỷ khi còn xếp hàng (lệnh KHÔNG chạy)" if info.get("cancelled")
            else str(info.get("error") or "bridge không huỷ cưỡng bức việc đã nhận; hỏi lại tiến độ, đừng gửi lại lệnh")
        )  # fmt: skip
    if info.get("progress") is not None:
        lines.append(f"tiến độ: {json.dumps(info['progress'], ensure_ascii=False)[:300]}")
    if final:
        raw = info.get("result")
        body: dict[str, Any] = (
            raw if isinstance(raw, dict) else {"success": False, "summary": info.get("error")}
        )
        text = _short(body, job_status=status)
        with store.transaction():
            cur = store.conn.execute(
                "UPDATE cad_op SET result = ? WHERE app = ? AND job_id = ? AND phase = 'commit' "
                "AND agent_id = ? AND result LIKE ?",
                (text, app, job_id, agent.id, f"{_UNKNOWN}%"),
            )
            if cur.rowcount:
                store.append_event(
                    agent.name, "cad.commit.reconciled", f"{app}:{job_id}", _stamp(now), status
                )
        lines.append(
            "KẾT QUẢ: "
            + (
                str(body.get("summary") or "")
                if body.get("success")
                else f"thất bại: {body.get('errors') or body.get('summary')}"
            )
        )
        if cur.rowcount:
            lines.append("đã cập nhật sổ: lần ghi này không còn ở trạng thái 'chưa rõ'")
    else:
        lines.append("chưa xong: hỏi lại sau, KHÔNG gửi lại lệnh")
    return "\n".join(lines)
