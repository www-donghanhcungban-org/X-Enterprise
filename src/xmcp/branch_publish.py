"""Ghi fast-forward một nhánh GitHub đã chọn, qua một hub giữ quyền ghi duy nhất."""

from __future__ import annotations

import asyncio
import http.client
import json
import os
import re
import time
import uuid
from collections.abc import Mapping
from dataclasses import dataclass, field

from .branch_lease import _read, _state
from .store import Store

_SHA = re.compile(r"[0-9a-f]{40}")
_REPO = re.compile(r"[A-Za-z0-9][A-Za-z0-9-]*/[A-Za-z0-9][A-Za-z0-9_.-]*")
_BRANCH = re.compile(r"xmcp/[a-z0-9][a-z0-9_-]{0,62}")
Response = tuple[int, str | None]


@dataclass(frozen=True, repr=False)
class GitHubWriter:
    repo: str
    branch: str
    token: str = field(repr=False)
    agents: frozenset[str]

    @classmethod
    def configured(cls, env: Mapping[str, str] = os.environ) -> GitHubWriter | None:
        target = env.get("XMCP_BRANCH_PUBLISH_TARGET")
        if not target:
            return None
        repo, sep, branch = target.partition(":")
        token = env.get("XMCP_GITHUB_INSTALLATION_TOKEN", "")
        agents = frozenset(
            n.strip() for n in env.get("XMCP_BRANCH_PUBLISH_AGENTS", "").split(",") if n.strip()
        )
        if not sep or not _REPO.fullmatch(repo) or not _BRANCH.fullmatch(branch) or not token or not agents:
            raise ValueError("publish cần owner/repo:xmcp/tên-nhánh kèm token GitHub App và danh sách agent")
        return cls(repo, branch, token, agents)

    def ref(self, target: str | None = None) -> Response:
        # HTTPS trực tiếp tới host cố định; không proxy, không theo redirect, không retry.
        conn = http.client.HTTPSConnection("api.github.com", timeout=5)
        try:
            method, segment = ("GET", "ref") if target is None else ("PATCH", "refs")
            conn.request(
                method,
                f"/repos/{self.repo}/git/{segment}/heads/{self.branch}",
                body=None if target is None else json.dumps({"sha": target, "force": False}),
                headers={
                    "Authorization": f"Bearer {self.token}",
                    "Accept": "application/vnd.github+json",
                    "Content-Type": "application/json",
                    "X-GitHub-Api-Version": "2022-11-28",
                    "User-Agent": "X-MCP",
                },
            )
            response = conn.getresponse()
            if response.status != 200:
                return response.status, None
            data = json.loads(response.read(65536))
            sha = data["object"]["sha"]
            return response.status, sha if isinstance(sha, str) and _SHA.fullmatch(sha) else None
        finally:
            conn.close()


def _now() -> int:
    return int(time.time())


def _finish(store: Store, op: str, state: str) -> None:
    with store.transaction():
        store.conn.execute("UPDATE branch_publish SET state=? WHERE op_id=? AND state='pending'", (state, op))


async def publish(
    store: Store, writer: GitHubWriter, who: int, lease_id: str, expected_sha: str, target_sha: str
) -> str:
    if not _SHA.fullmatch(expected_sha) or not _SHA.fullmatch(target_sha) or target_sha == expected_sha:
        raise ValueError("cần hai SHA GitHub đầy đủ, khác nhau")
    with store.transaction():
        member = store.conn.execute("SELECT name FROM agent WHERE id=?", (who,)).fetchone()
        if member is None or member["name"] not in writer.agents:
            raise ValueError("agent không có quyền ghi nhánh này")
        row = store.conn.execute("SELECT id FROM repo WHERE slug=?", (writer.repo,)).fetchone()
        if row is None:
            raise ValueError("repo publish chưa có trong sổ")
        lease = _read(store, row["id"], writer.branch)
        now = _now()
        if (
            lease is None
            or _state(lease, now) != "held"
            or lease["agent_id"] != who
            or lease["lease_id"] != lease_id
        ):
            raise ValueError("phiên này không có quyền ghi nhánh còn hiệu lực")
        if lease["pending"]:
            raise ValueError("nhánh có lần ghi chưa đối soát")
        op = uuid.uuid4().hex
        store.conn.execute(
            "INSERT INTO branch_publish VALUES(?,?,?,?,?,?,'pending',?)",
            (op, row["id"], writer.branch, who, expected_sha, target_sha, now),
        )
    try:
        before, current = await asyncio.to_thread(writer.ref)
    except (OSError, http.client.HTTPException, ValueError, KeyError, TypeError):
        before, current = 0, None
    if before != 200 or current != expected_sha:
        _finish(store, op, "not_sent")
        raise ValueError("chưa gửi ghi: không xác minh được HEAD GitHub khớp SHA dự kiến")

    # Tái kiểm quyền ngay trước khi bắt đầu ghi. Nếu đã gửi, fence tồn tại dù lease hết hạn.
    with store.transaction():
        still_held = _state(_read(store, row["id"], writer.branch), _now()) == "held"
    if not still_held:
        _finish(store, op, "not_sent")
        raise ValueError("chưa gửi ghi: quyền giữ đã hết hạn")
    try:
        status, result = await asyncio.to_thread(writer.ref, target_sha)
    except (OSError, http.client.HTTPException, ValueError, KeyError, TypeError):
        status, result = 0, None
    if status in (401, 403, 404, 409, 422, 429):
        _finish(store, op, "rejected")
        raise ValueError(f"GitHub từ chối cập nhật nhánh (HTTP {status})")
    if status != 200 or result != target_sha:
        raise ValueError(f"chưa rõ kết quả ghi #{op}; nhánh bị giữ lại, không thử lại")
    _finish(store, op, "published")
    return op


def reconcile(store: Store, writer: GitHubWriter, op: str) -> None:
    """Chỉ admin cục bộ; mở fence khi HEAD GitHub đã là SHA đích, không dựa vào SHA người gọi khai."""
    row = store.conn.execute(
        "SELECT p.target_sha FROM branch_publish p JOIN repo r ON r.id=p.repo_id "
        "WHERE p.op_id=? AND p.state='pending' AND r.slug=? AND p.branch=?",
        (op, writer.repo, writer.branch),
    ).fetchone()
    if row is None:
        raise ValueError("không thấy lần ghi pending cho nhánh được cấu hình")
    try:
        status, observed = writer.ref()
    except (OSError, http.client.HTTPException, ValueError, KeyError, TypeError):
        status, observed = 0, None
    if status != 200 or observed != row["target_sha"]:
        raise ValueError("chưa đối soát: GitHub chưa xác nhận HEAD đúng SHA đích")
    _finish(store, op, "reconciled")
