"""Kho X-Enterprise riêng. Quyền và thay đổi được kiểm trong cùng giao dịch."""

from __future__ import annotations

import json
import re
import unicodedata
import uuid
from datetime import UTC, datetime, timedelta
from typing import TextIO

from .auth import Agent, issue_agent
from .store import Store

_SCHEMA = """
CREATE TABLE IF NOT EXISTS xe_project(code TEXT PRIMARY KEY);
CREATE TABLE IF NOT EXISTS xe_principal(
 id INTEGER PRIMARY KEY REFERENCES agent, owner INTEGER REFERENCES xe_principal, revoked TEXT);
CREATE TABLE IF NOT EXISTS xe_member(
 project TEXT REFERENCES xe_project, person INTEGER REFERENCES xe_principal,
 role TEXT CHECK(role IN ('lead','engineer','reviewer')), expires TEXT NOT NULL,
 PRIMARY KEY(project,person,role));
CREATE TABLE IF NOT EXISTS xe_task(
 project TEXT REFERENCES xe_project, code TEXT NOT NULL, creator INTEGER REFERENCES xe_principal,
 assignee INTEGER REFERENCES xe_principal, source TEXT NOT NULL, digest TEXT NOT NULL,
 goal TEXT NOT NULL, state TEXT CHECK(state IN ('draft','ready','active','review','approved','withdrawn')),
 version INTEGER NOT NULL CHECK(version>0), deadline TEXT, evidence TEXT, reason TEXT,
 reviewer INTEGER REFERENCES xe_principal, retain_until TEXT, PRIMARY KEY(project,code));
CREATE TABLE IF NOT EXISTS xe_release(
 project TEXT, task TEXT, version INTEGER, reviewer INTEGER REFERENCES xe_principal,
 issued TEXT NOT NULL, PRIMARY KEY(project,task,version),
 FOREIGN KEY(project,task) REFERENCES xe_task(project,code));
"""


def initialize(store: Store) -> None:
    with store.transaction():
        for sql in _SCHEMA.strip().rstrip(";").split(";"):
            store.conn.execute(sql)


def _code(value: str) -> str:
    if not re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9_.-]{0,63}", value):
        raise ValueError("Mã không hợp lệ.")
    return value


def _text(value: str) -> str:
    value = unicodedata.normalize("NFC", value.strip())
    if not value or len(value) > 4096 or "\x00" in value:
        raise ValueError("Cần nội dung từ 1 đến 4096 ký tự.")
    return value


def _fold(value: str | None) -> str:
    return unicodedata.normalize("NFC", unicodedata.normalize("NFC", value or "").casefold())


def _principal(store: Store, name: str) -> tuple[int, int | None]:
    row = store.conn.execute(
        "SELECT p.id,p.owner FROM xe_principal p JOIN agent a ON p.id=a.id WHERE a.name=? AND p.revoked IS NULL",
        (name,),
    ).fetchone()
    if not row:
        raise ValueError("Danh tính không khả dụng.")
    return row[0], row[1]


def _audit(store: Store, actor: str, action: str, ref: str, stamp: str) -> None:
    store.append_event(
        actor, "xe." + action, ref, stamp, json.dumps({"request": uuid.uuid4().hex, "result": "ok"})
    )


def register(store: Store, name: str, owner: str = "", *, stream: TextIO | None = None) -> tuple[Agent, str]:
    with store.transaction():
        parent = None
        if owner:
            parent, ancestor = _principal(store, owner)
            if ancestor is not None:
                raise ValueError("Không ủy quyền nối tiếp.")
        agent, token = issue_agent(store, _code(name), "agent" if owner else "human")
        store.conn.execute("INSERT INTO xe_principal(id,owner) VALUES(?,?)", (agent.id, parent))
        _audit(store, "local-admin", "register", name, datetime.now(UTC).isoformat())
        if stream is not None:
            stream.write(token)
            stream.flush()
        return agent, token


def administer(store: Store, name: str, project: str | None = None, role: str = "", days: int = 30) -> None:
    with store.transaction():
        person, owner = _principal(store, name)
        now = datetime.now(UTC)
        if project is not None:
            if (
                role not in ("lead", "engineer", "reviewer")
                or not 1 <= days <= 365
                or (owner and role != "engineer")
            ):
                raise ValueError("Vai trò hoặc thời hạn không hợp lệ.")
            store.conn.execute("INSERT OR IGNORE INTO xe_project VALUES(?)", (_code(project),))
            store.conn.execute(
                "INSERT INTO xe_member VALUES(?,?,?,?) ON CONFLICT(project,person,role) DO UPDATE SET expires=excluded.expires",
                (project, person, role, (now + timedelta(days=days)).isoformat()),
            )
        else:
            store.conn.execute("UPDATE xe_principal SET revoked=? WHERE id=?", (now.isoformat(), person))
            store.conn.execute(
                "UPDATE agent SET token_hash='' WHERE id=? OR id IN (SELECT id FROM xe_principal WHERE owner=?)",
                (person, person),
            )
        _audit(
            store,
            "local-admin",
            "grant" if project else "revoke",
            f"{name}/{project}/{role}",
            now.isoformat(),
        )


def _roles(store: Store, person: int, project: str, stamp: str) -> set[str]:
    return {
        r[0]
        for r in store.conn.execute(
            "SELECT role FROM xe_member m JOIN xe_principal p ON p.id=m.person WHERE m.person=? AND project=? AND expires>? AND revoked IS NULL",
            (person, project, stamp),
        )
    }


def workflow(
    store: Store,
    agent: Agent,
    project: str,
    action: str,
    task: str = "",
    version: int = 0,
    assignee: str = "",
    source: str = "",
    digest: str = "",
    text: str = "",
    *,
    now: datetime | None = None,
) -> str:
    """Phiên bản tăng mỗi lần ghi, kể cả khi nhận lại việc hết hạn."""
    with store.transaction():
        current = (now or datetime.now(UTC)).astimezone(UTC)
        stamp = current.isoformat()
        person, owner = _principal(store, agent.name)
        roles = _roles(store, person, _code(project), stamp)
        if owner:
            roles &= _roles(store, owner, project, stamp)
        if not roles or agent.id != person:
            raise ValueError("Không có quyền dự án.")
        db = store.conn
        if action in ("list", "search", "read"):
            if action == "read":
                _code(task)
            if len(text) > 4096:
                raise ValueError("Từ khoá dài quá 4096 ký tự.")
            db.create_function("xe_fold", 1, _fold, deterministic=True)  # LOWER của SQLite chỉ biết ASCII
            rows = db.execute(
                """SELECT code,source,digest,goal,state,version,deadline,evidence,reason,retain_until
                FROM xe_task WHERE project=? AND (? IS NULL OR assignee=?)
                AND state!='withdrawn' AND (retain_until IS NULL OR retain_until>?)
                AND (?!='read' OR code=?) AND (?!='search' OR (state='approved' AND
                (instr(xe_fold(goal),?)>0 OR instr(xe_fold(evidence),?)>0))) ORDER BY code LIMIT 50""",
                (project, owner, person, stamp, action, task, action, _fold(text), _fold(text)),
            )
            return json.dumps([dict(row) for row in rows], ensure_ascii=False)
        _code(task)
        key = (project, task)
        row = db.execute("SELECT * FROM xe_task WHERE project=? AND code=?", key).fetchone()
        if action == "create" and "lead" in roles and not row and version == 0:
            target, parent = _principal(store, assignee)
            if "engineer" not in _roles(store, target, project, stamp) or (
                parent and "engineer" not in _roles(store, parent, project, stamp)
            ):
                raise ValueError("Người nhận chưa có quyền.")
            if not re.fullmatch("[a-f0-9]{64}", digest):
                raise ValueError("Cần SHA-256 của nguồn.")
            db.execute(
                "INSERT INTO xe_task(project,code,creator,assignee,source,digest,goal,state,version) VALUES(?,?,?,?,?,?,?,'draft',1)",
                (*key, person, target, _text(source), digest, _text(text)),
            )
        elif (
            row
            and action == "approve"
            and row["state"] == "approved"
            and row["version"] == version + 1
            and row["reviewer"] == person
            and "reviewer" in roles
            and digest == row["digest"]
        ):
            return str(version + 1)
        elif row and row["version"] == version and (not owner or row["assignee"] == person):
            state = row["state"]
            worker = "engineer" in roles and row["assignee"] == person
            # Mỗi bước chỉ đổi trường của mình. Hạn giữ thuộc về lần nhận việc nên bước nào khác cũng xoá.
            deadline = None
            evidence, reason, reviewer, retain = (
                row[k] for k in ("evidence", "reason", "reviewer", "retain_until")
            )
            if action == "ready" and state == "draft" and "lead" in roles:
                state = "ready"
            elif (
                action == "claim"
                and worker
                and (state == "ready" or (state == "active" and row["deadline"] <= stamp))
            ):
                state = "active"
                deadline = (current + timedelta(minutes=15)).isoformat()
            elif (
                action == "submit"
                and worker
                and state == "active"
                and row["deadline"] > stamp
                and digest == row["digest"]
            ):
                state = "review"
                evidence = _text(text)
            elif (
                action in ("approve", "return")
                and state == "review"
                and "reviewer" in roles
                and digest == row["digest"]
            ):
                author = db.execute(
                    "SELECT owner FROM xe_principal WHERE id=?", (row["assignee"],)
                ).fetchone()
                if person in (row["assignee"], author[0]):
                    raise ValueError("Cần người duyệt độc lập.")
                reviewer = person
                if action == "return":
                    state = "ready"
                    reason = _text(text)
                else:
                    state = "approved"
                    reason = None  # lý do trả lại của vòng trước đã được xử lý
                    retain = (current + timedelta(days=30)).isoformat()
                    db.execute("INSERT INTO xe_release VALUES(?,?,?,?,?)", (*key, version + 1, person, stamp))
            elif action == "withdraw" and "lead" in roles and state != "withdrawn":
                state = "withdrawn"
            else:
                raise ValueError("Sai quyền, trạng thái, hạn giữ hoặc nguồn.")
            db.execute(
                """UPDATE xe_task SET state=?,version=version+1,deadline=?,evidence=?,reason=?,reviewer=?,retain_until=?
                       WHERE project=? AND code=? AND version=?""",
                (state, deadline, evidence, reason, reviewer, retain, *key, version),
            )
        else:
            raise ValueError("Không thể thực hiện với phiên bản và quyền hiện tại.")
        _audit(store, agent.name, action, f"{project}/{task}/{version + 1}", stamp)
        return str(version + 1)
