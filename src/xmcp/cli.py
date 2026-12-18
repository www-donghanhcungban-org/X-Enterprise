"""Giao diện dòng lệnh `xmcp`."""

from __future__ import annotations

import argparse
import sys
from collections.abc import Sequence

from . import __version__
from .doctor import run_doctor


def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(
        prog="xmcp", description="X-MCP: hub MCP cục bộ cho AI, AutoCAD và Revit"
    )
    parser.add_argument("--version", action="version", version=f"xmcp {__version__}")
    sub = parser.add_subparsers(dest="command", required=True)
    doctor = sub.add_parser("doctor", help="khảo sát máy để chọn vị trí đặt hub (chỉ đọc)")
    doctor.add_argument("--json", action="store_true", help="in JSON thay vì văn bản")
    doctor.add_argument(
        "--timeout", type=float, default=3.0, help="giây cho mỗi lệnh/kết nối con (mặc định 3)"
    )
    return parser


def main(argv: Sequence[str] | None = None) -> int:
    args = build_parser().parse_args(argv)
    if args.command == "doctor":
        report = run_doctor(timeout=args.timeout)
        print(report.to_json() if args.json else report.to_text())
        return 1 if report.failed else 0
    return 2  # pragma: no cover - argparse đã chặn lệnh lạ


if __name__ == "__main__":  # pragma: no cover
    sys.exit(main())
