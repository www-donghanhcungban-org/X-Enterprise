"""Quản trị cục bộ và chạy máy chủ X-Enterprise thử nghiệm."""

from __future__ import annotations

import argparse
import os
import socket
import sqlite3
from pathlib import Path

from .config import data_dir, validate_listen
from .enterprise import administer, initialize, register
from .store import Store, StoreError, StoreLock

DEFAULT_PORT = 8931


def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="action", required=True)
    add = commands.add_parser("register")
    add.add_argument("name")
    add.add_argument("--owner", default="")
    add.add_argument("--token-file", required=True, type=Path)
    grant = commands.add_parser("grant")
    grant.add_argument("name")
    grant.add_argument("project")
    grant.add_argument("role", choices=["lead", "engineer", "reviewer"])
    grant.add_argument("--days", type=int, default=30)
    commands.add_parser("revoke").add_argument("name")
    serve = commands.add_parser("serve")
    serve.add_argument("--host", default="127.0.0.1")
    serve.add_argument("--port", type=int, default=DEFAULT_PORT)
    return parser


def main() -> None:
    parser = build_parser()
    args = parser.parse_args()
    path = data_dir() / "xe.db"
    held: list[socket.socket | StoreLock | Store] = []
    try:
        if args.action == "serve":
            # Như `xmcp serve`: giữ cổng rồi khoá kho trước khi mở, chỉ máy chủ duy nhất trên kho mới được nâng lược đồ.
            from .cli import _hub_is_up, _listen, _serve

            host, port = validate_listen(args.host, args.port)
            old_server = _hub_is_up(DEFAULT_PORT)  # máy chủ bản cũ chưa biết khoá kho
            listener = _listen(host, port)
            held.append(listener)
            lock = StoreLock(path)
            held.append(lock)
            store = Store.open(path, upgrade=lock.alone and not old_server)
            held.append(store)
            lock.share()
            store.check_version()
            initialize(store)
            _serve(store, host, port, listener)
            return
        store = Store.open(path)
        held.append(store)
        initialize(store)
        if args.action == "register":
            created = False
            try:
                with open(
                    args.token_file,
                    "x",
                    encoding="utf-8",
                    opener=lambda path, flags: os.open(path, flags, 0o600),
                ) as stream:
                    created = True
                    register(store, args.name, args.owner, stream=stream)
            except BaseException:
                if created:
                    args.token_file.unlink(missing_ok=True)
                raise
        elif args.action == "grant":
            administer(store, args.name, args.project, args.role, args.days)
        else:
            administer(store, args.name)
    except (ValueError, OSError, sqlite3.Error, StoreError) as exc:
        parser.error(str(exc))
    finally:
        for item in reversed(held):
            item.close()


if __name__ == "__main__":
    main()
