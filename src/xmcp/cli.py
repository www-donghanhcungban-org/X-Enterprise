"""Giao diện dòng lệnh `xmcp`: mỗi tool của hub có lệnh tương đương (K-12)."""

from __future__ import annotations

import argparse
import json
import math
import os
import re
import socket
import sqlite3
import subprocess
import sys
from collections.abc import Sequence
from pathlib import Path
from typing import Any

from . import __version__, branch_runner, handoff, messages, precommit, repos, tools
from .auth import AuthError, authenticate, find_agent, issue_agent, rotate_token, set_cad_write
from .client_config import CLIENTS, agents_snippet, render_hook
from .client_config import render as render_config
from .config import (
    DEFAULT_HOST,
    DEFAULT_PORT,
    ENV_TOKEN,
    ConfigError,
    data_dir,
    db_path,
    env,
    env_opt,
    validate_environment,
    validate_listen,
)
from .doctor import run_doctor
from .logs import report_unexpected
from .repo_reader import staged_paths
from .setup_client import SETUP_CLIENTS, setup
from .store import Store, StoreError, StoreLock
from .xdata_inventory import inventory

MAX_STDIN_CHARS = 16_000  # dữ kiện tối đa 800 ký tự; phần dư là khoảng trắng được gộp lại


def _ai_launch_config() -> Path:
    base = env("APPDATA") or str(Path.home() / ".config")
    return Path(base) / "AI-Launch" / "config.json"  # tên cũ của X-Launch, thư mục cấu hình giữ nguyên


def _seconds(value: str) -> float:
    timeout = float(value)
    if not math.isfinite(timeout) or timeout <= 0:
        raise argparse.ArgumentTypeError("Thời gian chờ phải là số hữu hạn dương.")
    return timeout


_EXAMPLES = {
    "": "doctor --json",
    "memory": "recall global",
    "xdata": "inventory",
    "xdata inventory": "",
    "memory init": "projects/Demo --folder C:/Demo",
    "memory grant": "global reader read",
    "memory propose": 'global bom "Bơm dự phòng" "Biên bản 01"',
    "memory approve": "global 1",
    "memory reject": "global 1",
    "memory withdraw": "global 1",
    "memory recall": "global bom",
    "memory history": "global",
    "memory backup": "global C:/backup",
    "memory restore": "global C:/backup/copy.sqlite",
    "launcher": "open",
    "launcher open": "",
    "launcher sync": "--home Ubuntu /home/user",
    "doctor": "--json",
    "config": "codex",
    "hook": "claude-code --repo demo",
    "agents-snippet": "--repo demo",
    "precommit": "--repo demo --strict",
    "precommit-hook": "--repo demo",
    "prime": "demo",
    "serve": "--port 8930",
    "branch-run": "--repo demo --branch feat/demo -- python --version",
    "stdio": "",
    "token": "list",
    "token create": "reader --program codex",
    "token rotate": "reader",
    "token list": "",
    "token create-all": "",
    "token grant": "reader --revoke",
    "setup": "codex --dry-run",
    "repo": "list",
    "repo add": "demo C:/Demo/Demo",
    "repo list": "",
    "repo import": "--config C:/Demo/config.json",
    "inbox": "reader",
    "handoff": "show demo",
    "handoff show": "demo",
}


def _color_enabled(no_color: bool) -> bool:
    if no_color or env("NO_COLOR") or env("TERM") == "dumb":
        return False
    return bool(env("FORCE_COLOR") or (sys.stdout and sys.stdout.isatty()))


def _version_text() -> str:
    """The Windows distribution carries the revision even without a Git checkout."""
    package = Path(__file__).resolve().parent
    root = package.parent.parent
    label = f"xmcp {__version__}"
    stamp = package / "build.txt"
    try:
        if stamp.is_file():
            details = stamp.read_text(encoding="ascii").strip()
        elif package.parent.name == "src" and (root / ".git").exists():
            details = subprocess.check_output(
                ["git", "log", "-1", "--format=%H %cs"],  # noqa: S607 - developer checkout only
                cwd=root,
                stderr=subprocess.DEVNULL,
                timeout=3,
                text=True,
            ).strip()
        else:
            return label
    except (OSError, UnicodeError, subprocess.SubprocessError):
        return label
    if not re.fullmatch(r"[0-9a-f]{40,64} \d{4}-\d{2}-\d{2}", details):
        return label
    return f"{label} ({details})"


class _Version(argparse.Action):
    def __call__(
        self,
        parser: argparse.ArgumentParser,
        namespace: argparse.Namespace,
        values: Any,
        option_string: str | None = None,
    ) -> None:
        print(_version_text())
        parser.exit()


def build_parser(*, no_color: bool = False) -> argparse.ArgumentParser:
    class Parser(argparse.ArgumentParser):
        def __init__(self, **kwargs: Any) -> None:
            if sys.version_info >= (3, 14):
                kwargs["color"] = False  # Dùng chung quy tắc màu với Python 3.13.
            super().__init__(**kwargs)
            self.add_argument("--no-color", action="store_true", help="tắt màu trong trợ giúp")

        def format_help(self, *args: Any, **kwargs: Any) -> str:
            # Python 3.15 thêm tham số formatter cho format_help.
            example = _EXAMPLES[self.prog.partition(" ")[2]]
            label = "\033[1mVí dụ\033[0m" if _color_enabled(no_color) else "Ví dụ"
            command = f"{self.prog} {example}".rstrip()
            return f"{label}\n  {command}\n\n" + super().format_help(*args, **kwargs)

    parser = Parser(prog="xmcp", description="Hub MCP cục bộ cho AI, AutoCAD và Revit.")
    parser.add_argument("--version", action=_Version, nargs=0, help="phiên bản và mốc bản dựng khi có")
    parser.add_argument("--db", type=Path, help="file SQLite của hub (mặc định: thư mục dữ liệu của xmcp)")
    sub = parser.add_subparsers(dest="command", required=True)
    mem = sub.add_parser("memory", help="Quản lý bộ nhớ trên máy").add_subparsers(
        dest="action", required=True
    )
    for action in (
        "init",
        "grant",
        "propose",
        "approve",
        "reject",
        "withdraw",
        "recall",
        "history",
        "backup",
        "restore",
    ):
        command = mem.add_parser(action)
        only_global = action in ("backup", "restore")
        command.add_argument(
            "scope", help="chỉ nhận global" if only_global else "global, office hoặc projects/<mã>"
        )
        if action == "init":
            command.add_argument("--folder", type=Path)
        elif action == "grant":
            command.add_argument("agent")
            command.add_argument("role", choices=("read", "propose", "none"))
        elif action == "propose":
            for field in ("topic", "body", "source"):
                command.add_argument(field)
            command.add_argument("--base", type=int, default=0)
            command.add_argument("--expires", default="")
        elif action == "recall":
            command.add_argument("query", nargs="?", default="")
        elif action in ("backup", "restore"):
            command.add_argument("path", type=Path)
            if action == "restore":
                _destructive_flags(command)
        elif action != "history":
            command.add_argument("number", type=int)
    vault = sub.add_parser("xdata", help="kho hồ sơ x-workspaces").add_subparsers(
        dest="action", required=True
    )
    vault.add_parser("inventory", help="kiểm kê nguồn cũ và kho đang dùng (chỉ đọc)")
    launcher = sub.add_parser("launcher", help="X-Launch trên Windows").add_subparsers(
        dest="action", required=True
    )
    launcher.add_parser("open", help="mở giao diện X-Launch trên máy")
    sync = launcher.add_parser("sync", help="nhập dự án mới từ X-Launch")
    sync.add_argument("--config", type=Path)
    sync.add_argument("--home", nargs=2, metavar=("DISTRO", "HOME"), action="append", default=[])

    doctor = sub.add_parser("doctor", help="khảo sát máy để chọn vị trí đặt hub (chỉ đọc)")
    doctor.add_argument("--json", action="store_true", help="in JSON thay vì văn bản")
    doctor.add_argument(
        "--timeout", type=_seconds, default=3.0, help="giây cho mỗi lệnh/kết nối con (mặc định 3)"
    )

    cfg = sub.add_parser("config", help="IN cấu hình nối client vào hub (không ghi file, không in token)")
    cfg.add_argument("client", choices=CLIENTS)
    cfg.add_argument("--host", default=DEFAULT_HOST)
    cfg.add_argument("--port", type=int, default=DEFAULT_PORT)
    cfg.add_argument("--name", default="xmcp", help="tên máy chủ trong cấu hình client")

    hook = sub.add_parser("hook", help="IN hook đầu phiên gọi `xmcp prime` (chỉ claude-code)")
    hook.add_argument("client")
    hook.add_argument("--repo", required=True, help="slug repo trong sổ của hub")
    snippet = sub.add_parser("agents-snippet", help="IN đoạn chỉ dẫn ngắn để dán vào AGENTS.md")
    snippet.add_argument("--repo", required=True)

    pre = sub.add_parser("precommit", help="cảnh báo file đã git add nằm trong vùng AI khác đang giữ")
    pre.add_argument("--repo", required=True, help="slug repo trong sổ của hub")
    pre.add_argument(
        "--root", type=Path, default=Path.cwd(), help="thư mục repo (mặc định: thư mục hiện tại)"
    )
    pre.add_argument(
        "--strict", action="store_true", help="thoát mã 1 khi có xung đột (mặc định chỉ cảnh báo)"
    )
    pre_hook = sub.add_parser("precommit-hook", help="IN nội dung .git/hooks/pre-commit (không ghi file)")
    pre_hook.add_argument("--repo", required=True)
    pre_hook.add_argument("--strict", action="store_true")

    prime = sub.add_parser(
        "prime", help=f"nạp ngữ cảnh đầu phiên cho một repo (AI xác định bằng ${ENV_TOKEN})"
    )
    prime.add_argument("repo")
    prime.add_argument("--max-chars", type=int, default=tools.DEFAULT_MAX_CHARS)

    serve = sub.add_parser(
        "serve", help="chạy hub qua Streamable HTTP (mặc định loopback, --host nhận IP LAN)"
    )
    serve.add_argument("--host", default=DEFAULT_HOST)
    serve.add_argument("--port", type=int, default=DEFAULT_PORT)

    runner = sub.add_parser("branch-run", help="mở chương trình và tự gia hạn quyền giữ nhánh")
    runner.add_argument("--repo", required=True)
    runner.add_argument("--branch", required=True)
    runner.add_argument("--port", type=int, default=DEFAULT_PORT)
    runner.add_argument("argv", nargs=argparse.REMAINDER, help="-- chương trình [đối số ...]")

    sub.add_parser("stdio", help=f"chạy hub qua stdio cho client chỉ nói stdio (đọc token từ ${ENV_TOKEN})")

    token = sub.add_parser("token", help="quản lý AI và token").add_subparsers(dest="action", required=True)
    create = token.add_parser("create", help="tạo AI mới; token chỉ hiện một lần")
    create.add_argument("name")
    create.add_argument("--program", required=True, help="claude-code, codex, antigravity…")
    create.add_argument("--cad-write", action="store_true", help="cho phép ghi CAD (mặc định: chỉ đọc)")
    rotate = token.add_parser("rotate", help="cấp token mới, token cũ hết hiệu lực")
    rotate.add_argument("name")
    _destructive_flags(rotate)
    token.add_parser("list", help="liệt kê AI (không có token)")
    create_all = token.add_parser(
        "create-all", help=f"tạo AI cho mọi client hỗ trợ ({', '.join(CLIENTS)}); bỏ qua AI đã có"
    )
    create_all.add_argument("--cad-write", action="store_true", help="cho phép ghi CAD (mặc định: chỉ đọc)")
    grant = token.add_parser("grant", help="cấp quyền ghi CAD (cad_write) cho AI đã có; --revoke để thu hồi")
    grant.add_argument("names", nargs="*", help="tên AI; bỏ trống thì phải dùng --all")
    grant.add_argument("--all", action="store_true", help="mọi AI đang đăng ký (vẫn cần token)")
    grant.add_argument(
        "--revoke", action="store_true", help="thu hồi thay vì cấp (cần --yes khi không có terminal)"
    )
    _destructive_flags(grant)

    setup_cmd = sub.add_parser(
        "setup",
        help="cấp token cho AI rồi lưu thẳng vào cấu hình client của nó (không in token); codex, antigravity",
    )
    setup_cmd.add_argument("client", choices=SETUP_CLIENTS)
    setup_cmd.add_argument("--cad-write", action="store_true", help="cho phép ghi CAD (mặc định: chỉ đọc)")
    _destructive_flags(setup_cmd)
    setup_cmd.add_argument("--host", default=DEFAULT_HOST)
    setup_cmd.add_argument("--port", type=int, default=DEFAULT_PORT)

    repo = sub.add_parser("repo", help="sổ repo").add_subparsers(dest="action", required=True)
    add = repo.add_parser("add")
    add.add_argument("slug")
    add.add_argument(
        "path", help="đường dẫn tuyệt đối: Windows (C:\\...), WSL/Linux hoặc \\\\wsl.localhost\\..."
    )
    add.add_argument("--distro")
    repo.add_parser("list")
    imp = repo.add_parser("import", help="nhập dự án từ config.json của X-Launch")
    imp.add_argument("--config", type=Path, default=None)

    inbox = sub.add_parser("inbox", help="xem tin chưa xác nhận của một AI (không đánh dấu đã đọc)")
    inbox.add_argument("agent")
    inbox.add_argument("--repo")

    hand = sub.add_parser("handoff", help="bàn giao").add_subparsers(dest="action", required=True)
    show = hand.add_parser("show", help="xem bản bàn giao mới nhất của repo")
    show.add_argument("repo")
    show.add_argument("--task")
    return parser


def _destructive_flags(command: argparse.ArgumentParser) -> None:
    command.add_argument("--dry-run", action="store_true", help="chỉ nêu sẽ làm gì, không đổi gì")
    command.add_argument("--yes", action="store_true", help="xác nhận sẵn (bắt buộc khi chạy trong script)")


def _confirm(args: argparse.Namespace, action: str) -> bool:
    """Hành động phá hủy: `--yes` cho script; có terminal thì hỏi; không terminal mà thiếu `--yes` thì từ chối."""
    if args.yes:
        return True
    if not sys.stdin or not sys.stdin.isatty():
        raise ConfigError(f"cần --yes để {action} khi không có terminal (hoặc dùng --dry-run để xem trước)")
    return input(f"{action}? gõ 'yes' để xác nhận: ").strip().lower() == "yes"  # noqa: S322 - input() của Python 3


def _gate(args: argparse.Namespace, action: str) -> bool:
    """True nếu được phép làm thật; `--dry-run` chỉ in, từ chối xác nhận thì báo huỷ."""
    if args.dry_run:
        print(f"[thử, chưa đổi gì] sẽ {action}")
        return False
    if _confirm(args, action):
        return True
    print("đã huỷ, không đổi gì")
    return False


def _agent(store: Store, name: str) -> sqlite3.Row:
    row = find_agent(store, name)
    if row is None:
        raise ConfigError(f"không có AI tên {name!r}")
    return row


def _run_store_command(args: argparse.Namespace, store: Store) -> int:
    if args.command == "token":
        if args.action == "create":
            agent, tok = issue_agent(store, args.name, args.program, cad_write=args.cad_write)
            print(f"đã tạo AI {agent.name}. Token (chỉ hiện một lần, hãy lưu ngay):\n{tok}")
        elif args.action == "rotate":
            if not _gate(args, f"đổi token của {args.name} (token cũ hết hiệu lực)"):
                return 0
            print(f"token mới (chỉ hiện một lần):\n{rotate_token(store, args.name)}")
        elif args.action == "create-all":
            existing = {r["name"] for r in store.conn.execute("SELECT name FROM agent")}
            for client in CLIENTS:
                if client in existing:
                    print(f"{client}: đã có, bỏ qua (đổi token bằng `token rotate {client}`)")
                    continue
                _, tok = issue_agent(store, client, client, cad_write=args.cad_write)
                print(f"{client}: đã tạo. Token (chỉ hiện một lần, hãy lưu ngay):\n{tok}")
        elif args.action == "grant":
            if args.all == bool(args.names):
                raise ConfigError("chọn đúng một: danh sách tên AI hoặc --all")
            if args.revoke and not _gate(args, "thu hồi cad_write"):
                return 0
            if not args.revoke and args.dry_run:
                print("[thử, chưa đổi gì] sẽ cấp cad_write")
                return 0
            changed = set_cad_write(store, None if args.all else args.names, not args.revoke)
            verb = "thu hồi" if args.revoke else "cấp"
            print(f"đã {verb} cad_write cho {len(changed)} AI: {', '.join(changed) or '(không có)'}")
        else:
            for r in store.conn.execute(
                "SELECT name, program, cad_write, last_seen FROM agent ORDER BY name"
            ):
                print(
                    f"{r['name']}\t{r['program']}\tcad_write={r['cad_write']}\tlast_seen={r['last_seen'] or '-'}"
                )
    elif args.command == "setup":
        if not args.dry_run and not _confirm(args, f"đổi token và ghi cấu hình client {args.client}"):
            print("đã huỷ, không đổi gì")
            return 0
        result = setup(
            store, args.client, cad_write=args.cad_write, host=args.host, port=args.port, dry_run=args.dry_run
        )
        print(result.describe())
    elif args.command == "launcher":
        counts = repos.import_ai_launch(store, args.config or _ai_launch_config(), homes=dict(args.home))
        _print_import(counts)
        return 2 if counts["invalid"] or counts.get("cut") else 0
    elif args.command == "repo":
        if args.action == "add":
            added = repos.add_repo(store, args.slug, args.path, distro=args.distro)
            print(f"đã thêm {added.slug} → {added.path}" + (f" ({added.win_path})" if added.win_path else ""))
        elif args.action == "list":
            for r in repos.list_repos(store):
                print(f"{r.slug}\t{r.path}\t{r.win_path or '-'}\t{r.source}")
        else:
            counts = repos.import_ai_launch(store, args.config or _ai_launch_config())
            _print_import(counts)
    elif args.command == "inbox":
        from .server import render_messages

        items = messages.inbox(store, _agent(store, args.agent)["id"], repo=args.repo, mark_read=False)
        print(render_messages(items))
    else:  # handoff show
        from .repo_reader import local_path

        repo = repos.find_repo(store, args.repo)
        if repo is None:
            raise ConfigError(f"repo {args.repo!r} chưa có trong sổ")
        from .server import render_handoff

        found = handoff.read(store, args.repo, task_ref=args.task, repo_root=local_path(repo))
        print(render_handoff(found) if found else "(chưa có bản bàn giao)")
    return 0


def _print_import(counts: dict[str, int]) -> None:
    print(f"đã thêm {counts['added']}, bỏ qua {counts['skipped']}, không hợp lệ {counts['invalid']}")
    if counts.get("cut"):
        print(f"tệp có quá nhiều dự án: {counts['cut']} mục cuối chưa được đọc", file=sys.stderr)


def _memory_command(args: argparse.Namespace, store: Store) -> int:
    mem = store.memory()
    scope = args.scope
    if scope != "global" and args.action in {"backup", "restore"}:
        raise ConfigError("Chưa hỗ trợ sao lưu hoặc phục hồi phạm vi x-workspaces qua CLI.")
    if args.action == "init":
        mem.register(scope, args.folder)
    elif args.action == "grant":
        mem.grant(scope, _agent(store, args.agent)["name"], args.role)  # đúng tên hub tra khi AI gọi tới
    elif args.action == "propose":
        body = args.body
        if body == "-":  # đọc nội dung từ stdin, có trần để ống dẫn vô tận không nuốt hết bộ nhớ
            body = sys.stdin.read(MAX_STDIN_CHARS + 1)
            if len(body) > MAX_STDIN_CHARS:
                raise ConfigError(f"nội dung từ stdin dài quá {MAX_STDIN_CHARS} ký tự")
        print(mem.propose(scope, args.topic, body, args.source, args.base, args.expires))
    elif args.action == "recall":
        print("\n".join(mem.recall(scope, args.query)))
    elif args.action == "history":
        print(json.dumps(mem.history(scope), ensure_ascii=False, indent=2))
    elif args.action == "backup":
        print(mem.backup(scope, args.path))
    elif args.action == "restore":
        if _gate(args, f"ghi đè kho nhớ {scope} từ {args.path}"):
            mem.restore(scope, args.path)
    else:
        mem.review(scope, args.number, args.action)
    return 0


def main(argv: Sequence[str] | None = None) -> int:
    """Biên CLI: lỗi chưa lường trước → log JSON kèm stack, stderr một dòng có mã tham chiếu, exit 1."""
    try:
        return _main(argv)
    except Exception as exc:
        print(f"lỗi nội bộ (mã tham chiếu {report_unexpected(exc, 'cli')}); chi tiết ở log", file=sys.stderr)
        return 1


def _main(argv: Sequence[str] | None = None) -> int:
    tokens = list(sys.argv[1:] if argv is None else argv)
    options = tokens[: tokens.index("--")] if "--" in tokens else tokens
    args = build_parser(no_color="--no-color" in options).parse_args(tokens)
    if args.command == "launcher" and args.action == "open":
        if sys.platform == "win32":
            package = Path(__file__).resolve().parent
            source = package.parent.name == "src"
            folder = package.parents[1] / ".build" if source else Path(sys.executable).parent.parent
            app = folder / "desktop" / "X-Enterprise.exe"
            if app.is_file():
                try:
                    os.startfile(str(app), "open", "--page launch", str(app.parent))  # noqa: S606 - fixed local CLI target
                except OSError as exc:
                    print(f"Không mở được X-Launch: {exc}", file=sys.stderr)
                    return 2
                return 0
        print(
            "Cần bản X-MCP có X-Launch trên Windows. Từ mã nguồn, dựng ứng dụng theo desktop/README.md",
            file=sys.stderr,
        )
        return 2
    if args.command == "doctor":
        report = run_doctor(timeout=args.timeout)
        print(report.to_json() if args.json else report.to_text())
        return 1 if report.failed else 0
    if args.command == "config":
        try:
            print(render_config(args.client, host=args.host, port=args.port, name=args.name), end="")
        except ValueError as exc:  # ClientConfigError, ConfigError
            print(f"lỗi: {exc}", file=sys.stderr)
            return 2
        return 0
    if args.command in ("hook", "agents-snippet", "precommit-hook"):
        try:
            if args.command == "hook":
                print(render_hook(args.client, args.repo), end="")
            elif args.command == "precommit-hook":
                print(precommit.render_git_hook(args.repo, strict=args.strict), end="")
            else:
                print(agents_snippet(args.repo), end="")
        except ValueError as exc:
            print(f"lỗi: {exc}", file=sys.stderr)
            return 2
        return 0
    if args.command == "branch-run":
        try:
            return branch_runner.run(args.repo, args.branch, args.port, args.argv)
        except ValueError as exc:
            print(f"lỗi: {exc}", file=sys.stderr)
            return 2
    # Hook commit chỉ cảnh báo: kho không mở hay không đọc được cũng không chặn người dùng commit.
    failed = 0 if args.command == "precommit" and not args.strict else 2
    listener = lock = None
    path = args.db or db_path()
    try:
        if args.command in ("serve", "stdio"):
            validate_environment()  # biến sai → thoát ≠ 0, chỉ nêu tên biến
        if args.command == "serve":
            validate_listen(args.host, args.port)  # từ chối trước khi mở kho
            # Hub bản cũ chưa biết khoá kho; nó chỉ dùng kho mặc định ở cổng mặc định. Dò trước khi tự giữ cổng đó.
            old_hub = args.db is None and _hub_is_up()
            # Giữ được cổng rồi mới đụng tới kho: hub đang chạy thì kho của nó phải còn nguyên.
            listener = _listen(args.host, args.port)
            lock = StoreLock(path)
            store = Store.open(path, upgrade=lock.alone and not old_hub)
            lock.share()
            store.check_version()
        else:
            store = Store.open(path, upgrade=False)
    except (ConfigError, OSError, sqlite3.Error, StoreError) as exc:
        print(f"lỗi: {exc}", file=sys.stderr)
        if listener:
            listener.close()
        if lock:
            lock.close()
        return failed
    try:
        store.restrict_xdata = True
        if args.command == "memory":
            return _memory_command(args, store)
        if args.command == "xdata":
            found = inventory(store.memory())
            print(json.dumps(found, ensure_ascii=False, indent=2))
            return 0 if found["copy_allowed"] else 1
        if args.command == "serve":
            return _serve(store, args.host, args.port, listener)
        if args.command == "stdio":
            return _stdio(store)
        if args.command == "prime":
            return _prime(store, args.repo, args.max_chars)
        if args.command == "precommit":
            return _precommit(store, args.repo, args.root, args.strict)
        return _run_store_command(args, store)
    except (ValueError, OSError, sqlite3.Error) as exc:
        print(f"lỗi: {exc}", file=sys.stderr)
        return failed
    finally:
        store.close()
        if lock:
            lock.close()


def _listen(host: str, port: int) -> socket.socket:
    return socket.create_server((host, port), family=socket.AF_INET6 if ":" in host else socket.AF_INET)


def _hub_is_up(port: int = DEFAULT_PORT) -> bool:
    """Có hub đang chạy ở cổng mặc định không (tức đang dùng kho mặc định)."""
    try:
        socket.create_connection((DEFAULT_HOST, port), timeout=1).close()
    except OSError:
        return False
    return True


def _precommit(store: Store, repo: str, root: Path, strict: bool) -> int:
    """Hook không được làm hỏng `git commit`: mọi lỗi (thiếu token, hub trống, git hỏng) chỉ báo và thoát 0 trừ `--strict`."""
    fail = 1 if strict else 0
    try:
        agent = authenticate(store, env_opt(ENV_TOKEN))
    except AuthError as exc:
        print(f"xmcp precommit: bỏ qua ({exc.reason}; đặt {ENV_TOKEN})", file=sys.stderr)
        return 0
    if repos.find_repo(store, repo) is None:
        print(f"xmcp precommit: repo {repo!r} chưa có trong sổ", file=sys.stderr)
        return 0
    paths = staged_paths(root)
    if paths is None:
        print("xmcp precommit: không đọc được danh sách file đã git add", file=sys.stderr)
        return 0
    conflicts = precommit.check(store, agent.id, repo, paths)
    if conflicts:
        print(precommit.render(conflicts), file=sys.stderr)
        return fail
    return 0


def _prime(store: Store, repo: str, max_chars: int) -> int:
    try:
        agent = authenticate(store, env_opt(ENV_TOKEN))
    except AuthError as exc:
        print(f"lỗi: {exc.reason} (đặt biến môi trường {ENV_TOKEN})", file=sys.stderr)
        return 2
    print(tools.prime(store, agent.id, repo, max_chars=max_chars))
    return 0


def _serve(
    store: Store, host: str, port: int, listener: socket.socket | None = None
) -> int:  # pragma: no cover - chạy máy chủ thật, kiểm bằng test e2e
    import uvicorn

    from .server import build_app

    address = f"[{host}]" if ":" in host else host
    print(f"xmcp serve: http://{address}:{port}/mcp (dữ liệu: {data_dir()})", file=sys.stderr)
    app = build_app(store, host, port)
    server = uvicorn.Server(
        uvicorn.Config(app, host=host, port=port, log_level="warning", proxy_headers=False)
    )
    server.run(sockets=[listener] if listener else None)
    return 0 if server.started else 3


def _stdio(store: Store) -> int:  # pragma: no cover - cầu stdio, kiểm bằng test e2e
    from .server import build_server

    try:
        agent = authenticate(store, env_opt(ENV_TOKEN))
    except AuthError as exc:
        print(f"lỗi: {exc.reason} (đặt biến môi trường {ENV_TOKEN})", file=sys.stderr)
        return 2
    build_server(store, fixed_agent=agent, fixed_token=env_opt(ENV_TOKEN)).run("stdio")
    return 0


if __name__ == "__main__":  # pragma: no cover
    sys.exit(main())
