"""Enroll the local read client without printing its credential. Run with hub Python."""

import os
import sys
from contextlib import closing

from xmcp.auth import authenticate, issue_agent
from xmcp.config import data_dir, db_path
from xmcp.protection import protect
from xmcp.store import Store, StoreError


def enroll(projects):
    if os.name != "nt":
        raise ValueError("Cần Windows DPAPI.")
    path = data_dir() / "qwen-local.dpapi"
    with closing(Store.open(db_path())) as store:
        if path.exists():
            agent = authenticate(store, protect(path.read_bytes(), decrypt=True).decode())
            if agent.name != "qwen-local" or agent.cad_write:
                raise ValueError("Sai tài khoản hoặc quyền.")
        else:
            store.conn.execute("BEGIN IMMEDIATE")
            _, token = issue_agent(store, "qwen-local", "AI-Launch")
            with path.open("xb") as file:
                file.write(protect(token.encode()))
            store.conn.commit()
        mem = store.memory()
        for scope in ["global", "office", *["projects/" + p for p in projects]]:
            with mem.open(scope):
                pass
            try:
                with store.memory("qwen-local").open(scope):
                    continue
            except ValueError:
                mem.grant(scope, "qwen-local", "read")


if __name__ == "__main__":
    try:
        enroll(sys.argv[1:])
    except StoreError as exc:
        sys.exit(f"lỗi: {exc}")
