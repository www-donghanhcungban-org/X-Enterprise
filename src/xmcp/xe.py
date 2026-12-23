"""Quản trị cục bộ và chạy máy chủ X-Enterprise thử nghiệm."""

from __future__ import annotations

import argparse
import os
import sqlite3
from pathlib import Path

from .config import data_dir, validate_listen
from .enterprise import administer, initialize, register
from .store import Store, StoreError


def main() -> None:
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
    serve.add_argument("--port", type=int, default=8931)
    args = parser.parse_args()
    try:
        store = Store.open(data_dir() / "xe.db", upgrade=True)
    except (OSError, sqlite3.Error, StoreError) as exc:
        parser.error(str(exc))
    try:
        initialize(store)
        if args.action == "serve":
            from .cli import _serve

            _serve(store, *validate_listen(args.host, args.port))
        elif args.action == "register":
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
    except (ValueError, OSError) as exc:
        parser.error(str(exc))
    finally:
        store.close()


if __name__ == "__main__":
    main()
