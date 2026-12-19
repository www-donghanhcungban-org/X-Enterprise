"""Quyền giữ nhánh tại một hub. Không cấp quyền push và không chạy git."""

from __future__ import annotations

import re
import sqlite3
import time
import uuid
from typing import Literal, TypedDict

from .store import Store

Action = Literal["status", "acquire", "renew", "check", "checkpoint", "release"]
_BRANCH = re.compile(r"[A-Za-z0-9][A-Za-z0-9_./-]{0,199}")
_SHA = re.compile(r"[0-9a-f]{40}|[0-9a-f]{64}")


class LeaseStatus(TypedDict):
    repo: str
    branch: str
    state: Literal["free", "held", "released", "expired"]
    holder: str | None
    expires_at: int | None
    checkpoint_sha: str | None
    checkpoint_note: str | None
    checkpoint_by: str | None
    pending_publish: str | None


def _state(row: sqlite3.Row | None, now: int) -> Literal["free", "held", "released", "expired"]:
    if row is None:
        return "free"
    if row["released"]:
        return "released"
    return "held" if row["expires_at"] > now else "expired"


def _read(store: Store, repo_id: int, branch: str) -> sqlite3.Row | None:
    row: sqlite3.Row | None = store.conn.execute(
        "SELECT l.*, a.name AS holder, c.name AS saved_by, p.op_id AS pending FROM branch_lease l "
        "JOIN agent a ON a.id = l.agent_id LEFT JOIN agent c ON c.id = l.checkpoint_by "
        "LEFT JOIN branch_publish p ON p.repo_id=l.repo_id AND p.branch=l.branch AND p.state='pending' "
        "WHERE l.repo_id = ? AND l.branch = ?",
        (repo_id, branch),
    ).fetchone()
    return row


def _status(repo: str, branch: str, row: sqlite3.Row | None, now: int) -> LeaseStatus:
    return {
        "repo": repo,
        "branch": row["branch"] if row else branch,
        "state": _state(row, now),
        "holder": row["holder"] if row else None,
        "expires_at": row["expires_at"] if row else None,
        "checkpoint_sha": row["checkpoint_sha"] if row else None,
        "checkpoint_note": row["checkpoint_note"] if row else None,
        "checkpoint_by": row["saved_by"] if row else None,
        "pending_publish": row["pending"] if row else None,
    }


def run(
    store: Store,
    agent_id: int,
    action: Action,
    repo: str,
    branch: str,
    *,
    lease_id: str | None = None,
    ttl_seconds: int = 120,
    checkpoint_sha: str | None = None,
    checkpoint_note: str | None = None,
) -> tuple[LeaseStatus, str | None]:
    if (
        not _BRANCH.fullmatch(branch)
        or ".." in branch
        or branch.startswith("refs/")
        or any(
            not part or part.startswith(".") or part.endswith((".", ".lock")) for part in branch.split("/")
        )
    ):
        raise ValueError("cần tên nhánh Git ngắn, không dùng refs/ hoặc biểu thức tham chiếu")
    if not 30 <= ttl_seconds <= 600:
        raise ValueError("ttl_seconds phải từ 30 đến 600")
    if action == "checkpoint":
        if not checkpoint_sha or not _SHA.fullmatch(checkpoint_sha):
            raise ValueError("checkpoint cần SHA đầy đủ của commit đã lưu trên kho chung")
        if checkpoint_note is not None and len(checkpoint_note) > 2000:
            raise ValueError("ghi chú checkpoint tối đa 2000 ký tự")
    elif checkpoint_sha is not None or checkpoint_note is not None:
        raise ValueError("chỉ action checkpoint nhận SHA và ghi chú")

    with store.transaction():
        # Chỉ đọc đồng hồ hub sau khi lấy khoá SQLite để không dùng giờ cũ khi phải chờ.
        now = int(time.time())
        repo_row = store.conn.execute("SELECT id FROM repo WHERE slug = ?", (repo,)).fetchone()
        if repo_row is None:
            raise ValueError(f"repo {repo!r} chưa có trong sổ")
        repo_id = repo_row["id"]
        row = _read(store, repo_id, branch)
        state = _state(row, now)
        issued: str | None = None
        if action == "status":
            return _status(repo, branch, row, now), None
        if row and row["pending"] and action in ("acquire", "release"):
            raise ValueError("nhánh có lần ghi chưa đối soát; không được bàn giao")
        if action == "acquire":
            if state == "held":
                raise ValueError("nhánh đang được giữ; không tiếp quản trước khi nhả hoặc hết hạn")
            issued = uuid.uuid4().hex
            store.conn.execute(
                "INSERT INTO branch_lease(repo_id,branch,agent_id,lease_id,expires_at,released) "
                "VALUES(?,?,?,?,?,0) ON CONFLICT(repo_id,branch) DO UPDATE SET "
                "agent_id=excluded.agent_id, lease_id=excluded.lease_id, expires_at=excluded.expires_at, released=0",
                (repo_id, branch, agent_id, issued, now + ttl_seconds),
            )
        else:
            if row is None or state != "held" or row["agent_id"] != agent_id or row["lease_id"] != lease_id:
                raise ValueError("phiên này không có quyền giữ nhánh còn hiệu lực")
            if action == "check":
                return _status(repo, branch, row, now), None
            clause, values = {
                "renew": ("expires_at=?", (now + ttl_seconds,)),
                "checkpoint": (
                    "checkpoint_sha=?, checkpoint_note=?, checkpoint_by=?",
                    (checkpoint_sha, checkpoint_note, agent_id),
                ),
                "release": ("released=?", (1,)),
            }[action]
            store.conn.execute(
                "UPDATE branch_lease SET " + clause + " WHERE repo_id=? AND branch=?",  # noqa: S608
                (*values, repo_id, branch),
            )
        result = _read(store, repo_id, branch)
        return _status(repo, branch, result, now), issued
