"""Enroll the local read client without printing its credential. Run with hub Python."""

import os
import sys
from contextlib import closing

from xmcp.auth import authenticate, issue_agent
from xmcp.config import data_dir, db_path
from xmcp.protection import protect
from xmcp.store import Store, StoreError


def allow(store, projects):
    """Every scope must be bound to the current vault before any of them is granted."""
    store.restrict_xdata = True
    mem = store.memory()
    scopes = ["global", "office", *["projects/" + p for p in projects]]
    for scope in scopes:
        mem.check_read(scope)
    for scope in scopes:
        try:
            store.memory("qwen-local").check_read(scope)
        except ValueError:
            mem.grant(scope, "qwen-local", "read")


def enroll(projects):
    if os.name != "nt":
        raise ValueError("Cần Windows DPAPI.")
    path = data_dir() / "qwen-local.dpapi"
    with closing(Store.open(db_path())) as store:
        known = path.exists()
        if known:
            agent = authenticate(store, protect(path.read_bytes(), decrypt=True).decode())
            if agent.name != "qwen-local" or agent.cad_write:
                raise ValueError("Sai tài khoản hoặc quyền.")
        allow(store, projects)
        if not known:
            store.conn.execute("BEGIN IMMEDIATE")
            _, token = issue_agent(store, "qwen-local", "AI-Launch")
            with path.open("xb") as file:
                file.write(protect(token.encode()))
            store.conn.commit()


if __name__ == "__main__":
    try:
        enroll(sys.argv[1:])
    except (StoreError, ValueError) as exc:
        sys.exit(f"lỗi: {exc}")
