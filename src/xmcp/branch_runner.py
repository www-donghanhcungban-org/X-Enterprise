"""Launcher cục bộ giữ nhánh trong khi tiến trình con đang chạy."""

from __future__ import annotations

import asyncio
import contextlib
import json
import re
import signal
import sys
import time
from collections.abc import Sequence
from typing import Any

import httpx2
from mcp import Client
from mcp.client.streamable_http import streamable_http_client

from .config import DEFAULT_HOST, ENV_TOKEN, child_environ, env_opt, validate_listen

LEASE_SECONDS = 120
RENEW_SECONDS = 30
RPC_SECONDS = 8
STOP_SECONDS = 3
RETRY_SECONDS = 5
_LEASE_ID = re.compile(r"[0-9a-f]{32}")


class RunnerError(ValueError):
    """Lỗi launcher có thể hiện ra mà không in token hoặc nội dung tiến trình."""


class HubUnreachable(RunnerError):
    """Không liên lạc được với hub (khác với hub từ chối): gia hạn được thử lại tới gần hạn giữ."""


async def _call(client: Client, action: str, options: dict[str, Any]) -> str:
    try:
        reply = await client.call_tool(
            "branch_work", {"action": action, **options}, read_timeout_seconds=RPC_SECONDS
        )
    except Exception as exc:  # noqa: BLE001 - SDK bọc lỗi transport; không in exception vì có thể kèm header
        raise HubUnreachable(f"không liên lạc được với hub khi {action}") from exc
    if reply.is_error:
        raise RunnerError(f"hub từ chối {action}; xem trạng thái nhánh bằng branch_work/status")
    return "".join(getattr(part, "text", "") for part in reply.content)


async def _stop(proc: asyncio.subprocess.Process, done: asyncio.Task[int]) -> None:
    if not done.done():
        with contextlib.suppress(ProcessLookupError):
            proc.terminate()
        if not (await asyncio.wait({done}, timeout=STOP_SECONDS))[0]:
            with contextlib.suppress(ProcessLookupError):
                proc.kill()
    await done


async def supervise(client: Client, repo: str, branch: str, argv: Sequence[str]) -> int:
    target: dict[str, Any] = {"repo": repo, "branch": branch, "ttl_seconds": LEASE_SECONDS}
    try:
        lease = json.loads(await _call(client, "acquire", target))["lease_id"]
    except (ValueError, KeyError, TypeError) as exc:
        if isinstance(exc, RunnerError):
            raise
        raise RunnerError("hub trả mã giữ nhánh không đọc được; chưa mở tiến trình") from exc
    if not isinstance(lease, str) or not _LEASE_ID.fullmatch(lease):
        raise RunnerError("hub trả mã giữ nhánh không hợp lệ; chưa mở tiến trình")

    target["lease_id"] = lease
    child_env = child_environ()
    child_env.update(XMCP_BRANCH_LEASE_ID=lease, XMCP_BRANCH_REPO=repo, XMCP_BRANCH_NAME=branch)
    try:
        proc = await asyncio.create_subprocess_exec(*argv, env=child_env)  # noqa: S603 - chính người dùng chọn lệnh
    except OSError as exc:
        await _call(client, "release", target)
        raise RunnerError("không mở được chương trình; quyền giữ đã nhả") from exc

    done = asyncio.create_task(proc.wait())
    last_ok = time.monotonic()
    wait = RENEW_SECONDS
    try:
        while not (await asyncio.wait({done}, timeout=wait))[0]:
            try:
                await _call(client, "renew", target)
            except HubUnreachable:
                # Hub khởi động lại hay mạng chập chờn: thử lại tới khi quyền giữ sắp hết hạn, đừng giết phiên vì một lần lỗi.
                if time.monotonic() - last_ok >= LEASE_SECONDS - RENEW_SECONDS:
                    raise
                wait = RETRY_SECONDS
            else:
                last_ok = time.monotonic()
                wait = RENEW_SECONDS
        code = done.result()
    except (RunnerError, asyncio.CancelledError):
        await _stop(proc, done)
        # Không nói đã nhả: mất liên lạc có thể trùng lần ghi GitHub chưa đối soát.
        raise

    if code == 0:
        await _call(client, "release", target)
        return 0
    print("xmcp: phiên thoát lỗi; không nhả sớm, hub áp dụng hạn giữ và kiểm lần ghi chờ", file=sys.stderr)
    return code if code > 0 else 128 - code


async def _connected(token: str, port: int, repo: str, branch: str, argv: Sequence[str]) -> int:
    async with httpx2.AsyncClient(
        headers={"Authorization": f"Bearer {token}"}, trust_env=False, timeout=RPC_SECONDS
    ) as http:
        transport = streamable_http_client(f"http://{DEFAULT_HOST}:{port}/mcp/branch", http_client=http)
        async with Client(transport, read_timeout_seconds=RPC_SECONDS) as client:
            try:
                return await supervise(client, repo, branch, argv)
            except RunnerError as exc:
                failure = exc
        # Raise outside the SDK task group: otherwise it rewraps this safe message.
        raise failure


def run(repo: str, branch: str, port: int, argv: Sequence[str]) -> int:
    args = list(argv)
    if args[:1] == ["--"]:
        args.pop(0)
    if not args or not args[0]:
        raise RunnerError("cần chương trình sau --, ví dụ -- claude")
    token = env_opt(ENV_TOKEN)
    if not token:
        raise RunnerError(f"thiếu {ENV_TOKEN}; chưa mở tiến trình")
    validate_listen(DEFAULT_HOST, port)
    # Ctrl+C là của tiến trình con (Claude Code, Codex dùng nó để ngắt lượt đang chạy): launcher bỏ qua nó,
    # chỉ dừng khi con thoát. Đặt trước asyncio.run để asyncio không tự đổi SIGINT thành huỷ.
    previous = signal.signal(signal.SIGINT, signal.SIG_IGN)
    try:
        return asyncio.run(_connected(token, port, repo, branch, args))
    except KeyboardInterrupt:
        print("xmcp: đã ngắt phiên; hub áp dụng hạn giữ và kiểm lần ghi chờ", file=sys.stderr)
        return 130
    except RunnerError:
        raise
    except Exception as exc:  # noqa: BLE001 - transport có thể ném ExceptionGroup
        raise RunnerError("không chạy được phiên qua hub; kiểm token và cổng loopback") from exc
    finally:
        signal.signal(signal.SIGINT, previous)
