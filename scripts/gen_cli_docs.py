"""Sinh `docs/cli-reference.md` từ parser của `xmcp` để tài liệu CLI không viết tay (BASE-DOC-007).

Chạy `python scripts/gen_cli_docs.py` để cập nhật; `--check` thoát 1 khi tệp đã commit lệch parser.
Đọc thẳng cấu trúc argparse (không dùng `format_help`) nên kết quả không đổi giữa các bản Python.
"""

from __future__ import annotations

import argparse
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
OUTPUT = ROOT / "docs" / "cli-reference.md"
sys.path.insert(0, str(ROOT / "src"))


def _walk(
    parser: argparse.ArgumentParser,
    path: list[str],
    rows: list[tuple[list[str], argparse.ArgumentParser, str]],
) -> None:
    for action in parser._actions:
        if isinstance(action, argparse._SubParsersAction):
            helps = {choice.dest: choice.help or "" for choice in action._get_subactions()}
            for name, child in action.choices.items():
                rows.append(([*path, name], child, helps.get(name, "")))
                _walk(child, [*path, name], rows)


def _describe(action: argparse.Action) -> str:
    names = ", ".join(f"`{o}`" for o in action.option_strings) or f"`{action.dest}`"
    extra = []
    if action.choices and not isinstance(action, argparse._SubParsersAction):
        extra.append("giá trị: " + ", ".join(f"`{c}`" for c in action.choices))
    if action.required and action.option_strings:
        extra.append("bắt buộc")
    # Đường dẫn mặc định phụ thuộc máy (thư mục hiện tại, APPDATA…): để phần help tự mô tả, không in vào tài liệu.
    portable = not isinstance(action.default, Path)
    if portable and action.default not in (None, False, argparse.SUPPRESS, "") and action.option_strings:
        extra.append(f"mặc định `{action.default}`")
    text = " · ".join([action.help or "", *extra]).strip(" ·")
    return f"| {names} | {text.replace('|', chr(92) + '|')} |"


def render() -> str:
    from xmcp.cli import build_parser

    root = build_parser(no_color=True)
    rows: list[tuple[list[str], argparse.ArgumentParser, str]] = []
    _walk(root, [], rows)
    lines = [
        "# Tham chiếu dòng lệnh `xmcp`",
        "",
        "<!-- Tệp này được sinh bởi scripts/gen_cli_docs.py từ parser; không sửa tay. -->",
        "",
        root.description or "",
        "",
    ]
    rows.insert(0, ([], root, "Tham số chung, đặt trước tên lệnh con."))
    for path, parser, summary in rows:
        args = [
            a for a in parser._actions if not isinstance(a, argparse._HelpAction | argparse._SubParsersAction)
        ]
        title = f"xmcp {' '.join(path)}" if path else "xmcp"
        lines += [f"## `{title}`", "", summary or (parser.description or ""), ""]
        if args:
            lines += ["| Tham số | Mô tả |", "|---|---|", *(_describe(a) for a in args), ""]
    return "\n".join(lines).rstrip("\n") + "\n"


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(
        description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter
    )
    parser.add_argument("--check", action="store_true", help="chỉ so với tệp đã commit")
    check = parser.parse_args(argv).check
    text = render()
    if check:
        current = OUTPUT.read_text(encoding="utf-8") if OUTPUT.is_file() else ""
        if current.replace("\r\n", "\n") != text:
            print("docs/cli-reference.md lệch parser: chạy python scripts/gen_cli_docs.py", file=sys.stderr)
            return 1
        return 0
    OUTPUT.write_text(text, encoding="utf-8", newline="\n")
    return 0


if __name__ == "__main__":
    sys.exit(main())
