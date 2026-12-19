"""Giao diện dòng lệnh `xmcp`: mỗi tool của hub có lệnh tương đương (K-12)."""

from __future__ import annotations

import argparse
import os
import sys
from collections.abc import Sequence
from pathlib import Path

from . import __version__, branch_runner, handoff, messages, precommit, repos, tidy, tools
from .auth import AuthError, authenticate, issue_agent, rotate_token, set_cad_write
from .client_config import CLIENTS, agents_snippet, render_hook
from .client_config import render as render_config
from .config import DEFAULT_HOST, DEFAULT_PORT, ENV_TOKEN, ConfigError, data_dir, db_path, validate_listen
from .doctor import run_doctor
from .repo_reader import staged_paths
from .setup_client import SETUP_CLIENTS, setup
from .store import Store


def _ai_launch_config() -> Path:
    base = os.environ.get("APPDATA") or str(Path.home() / ".config")
    return Path(base) / "AI-Launch" / "config.json"


def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(
        prog="xmcp", description="X-MCP: hub MCP cục bộ cho AI, AutoCAD và Revit"
    )
    parser.add_argument("--version", action="version", version=f"xmcp {__version__}")
    parser.add_argument("--db", type=Path, help="file SQLite của hub (mặc định: thư mục dữ liệu của xmcp)")
    sub = parser.add_subparsers(dest="command", required=True)

    doctor = sub.add_parser("doctor", help="khảo sát máy để chọn vị trí đặt hub (chỉ đọc)")
    doctor.add_argument("--json", action="store_true", help="in JSON thay vì văn bản")
    doctor.add_argument(
        "--timeout", type=float, default=3.0, help="giây cho mỗi lệnh/kết nối con (mặc định 3)"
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

    serve = sub.add_parser("serve", help="chạy hub qua Streamable HTTP (chỉ loopback)")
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
    token.add_parser("list", help="liệt kê AI (không có token)")
    create_all = token.add_parser(
        "create-all", help=f"tạo AI cho mọi client hỗ trợ ({', '.join(CLIENTS)}); bỏ qua AI đã có"
    )
    create_all.add_argument("--cad-write", action="store_true", help="cho phép ghi CAD (mặc định: chỉ đọc)")
    grant = token.add_parser("grant", help="cấp quyền ghi CAD (cad_write) cho AI đã có; --revoke để thu hồi")
    grant.add_argument("names", nargs="*", help="tên AI; bỏ trống thì phải dùng --all")
    grant.add_argument("--all", action="store_true", help="mọi AI đang đăng ký (host lạ vẫn bị chặn)")
    grant.add_argument("--revoke", action="store_true", help="thu hồi thay vì cấp")

    setup_cmd = sub.add_parser(
        "setup",
        help="cấp token cho AI rồi lưu thẳng vào cấu hình client của nó (không in token); codex, antigravity",
    )
    setup_cmd.add_argument("client", choices=SETUP_CLIENTS)
    setup_cmd.add_argument("--cad-write", action="store_true", help="cho phép ghi CAD (mặc định: chỉ đọc)")
    setup_cmd.add_argument("--dry-run", action="store_true", help="chỉ nêu sẽ làm gì, không đổi gì")
    setup_cmd.add_argument("--host", default=DEFAULT_HOST)
    setup_cmd.add_argument("--port", type=int, default=DEFAULT_PORT)

    tidy_cmd = sub.add_parser(
        "tidy", help="dọn rác bản vẽ DWG hàng loạt, nền, nhẹ máy, chỉ trong thư mục được cho phép"
    ).add_subparsers(dest="action", required=True)
    tidy_allow = tidy_cmd.add_parser(
        "allow", help="cho phép dọn mọi DWG trong thư mục này (không nhận ổ gốc hay thư mục cá nhân)"
    )
    tidy_allow.add_argument("directory")
    tidy_forget = tidy_cmd.add_parser("forget", help="bỏ một thư mục khỏi danh sách được phép")
    tidy_forget.add_argument("directory")
    tidy_cmd.add_parser("list", help="liệt kê thư mục được phép")
    tidy_run = tidy_cmd.add_parser("run", help="dọn các DWG trong thư mục được phép; mặc định chỉ liệt kê")
    tidy_run.add_argument("--apply", action="store_true", help="dọn thật (sao lưu trước, hỏng thì khôi phục)")
    tidy_run.add_argument(
        "--max-cpu", type=float, default=tidy.DEFAULT_MAX_CPU, help="đợi khi CPU cả máy vượt %% này"
    )
    tidy_run.add_argument(
        "--max-mem", type=float, default=tidy.DEFAULT_MAX_MEM, help="đợi khi RAM cả máy vượt %% này"
    )
    tidy_run.add_argument("--passes", type=int, default=tidy.DEFAULT_PASSES, help="số lượt purge mỗi file")
    tidy_run.add_argument(
        "--timeout", type=int, default=tidy.DEFAULT_TIMEOUT, help="giây tối đa cho mỗi file"
    )

    repo = sub.add_parser("repo", help="sổ repo").add_subparsers(dest="action", required=True)
    add = repo.add_parser("add")
    add.add_argument("slug")
    add.add_argument(
        "path", help="đường dẫn tuyệt đối: Windows (C:\\...), WSL/Linux hoặc \\\\wsl.localhost\\..."
    )
    add.add_argument("--distro")
    repo.add_parser("list")
    imp = repo.add_parser("import", help="nhập dự án từ config.json của AI-Launch")
    imp.add_argument("--config", type=Path, default=None)

    inbox = sub.add_parser("inbox", help="xem tin chưa xác nhận của một AI (không đánh dấu đã đọc)")
    inbox.add_argument("agent")
    inbox.add_argument("--repo")

    hand = sub.add_parser("handoff", help="bàn giao").add_subparsers(dest="action", required=True)
    show = hand.add_parser("show", help="xem bản bàn giao mới nhất của repo")
    show.add_argument("repo")
    show.add_argument("--task")
    return parser


def _agent_id(store: Store, name: str) -> int:
    row = store.conn.execute("SELECT id FROM agent WHERE name = ?", (name,)).fetchone()
    if row is None:
        raise ConfigError(f"không có AI tên {name!r}")
    return int(row["id"])


def _run_store_command(args: argparse.Namespace, store: Store) -> int:
    if args.command == "token":
        if args.action == "create":
            agent, tok = issue_agent(store, args.name, args.program, cad_write=args.cad_write)
            print(f"đã tạo AI {agent.name}. Token (chỉ hiện một lần, hãy lưu ngay):\n{tok}")
        elif args.action == "rotate":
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
        result = setup(
            store, args.client, cad_write=args.cad_write, host=args.host, port=args.port, dry_run=args.dry_run
        )
        print(result.describe())
    elif args.command == "repo":
        if args.action == "add":
            added = repos.add_repo(store, args.slug, args.path, distro=args.distro)
            print(f"đã thêm {added.slug} → {added.path}" + (f" ({added.win_path})" if added.win_path else ""))
        elif args.action == "list":
            for r in repos.list_repos(store):
                print(f"{r.slug}\t{r.path}\t{r.win_path or '-'}\t{r.source}")
        else:
            counts = repos.import_ai_launch(store, args.config or _ai_launch_config())
            print(f"đã thêm {counts['added']}, bỏ qua {counts['skipped']}, không hợp lệ {counts['invalid']}")
    elif args.command == "inbox":
        from .server import render_messages

        items = messages.inbox(store, _agent_id(store, args.agent), repo=args.repo, mark_read=False)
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


def main(argv: Sequence[str] | None = None) -> int:
    args = build_parser().parse_args(argv)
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
    if args.command == "tidy":
        return _tidy(args)
    if args.command == "branch-run":
        try:
            return branch_runner.run(args.repo, args.branch, args.port, args.argv)
        except ValueError as exc:
            print(f"lỗi: {exc}", file=sys.stderr)
            return 2
    try:
        if args.command == "serve":
            validate_listen(args.host, args.port)  # từ chối trước khi mở kho
        store = Store.open(args.db or db_path())
    except (ConfigError, OSError) as exc:
        print(f"lỗi: {exc}", file=sys.stderr)
        return 2
    try:
        if args.command == "serve":
            return _serve(store, args.host, args.port)
        if args.command == "stdio":
            return _stdio(store)
        if args.command == "prime":
            return _prime(store, args.repo, args.max_chars)
        if args.command == "precommit":
            return _precommit(store, args.repo, args.root, args.strict)
        return _run_store_command(args, store)
    except (ValueError, OSError) as exc:  # ConfigError, RepoError, auth/ghi trùng… đều là ValueError
        print(f"lỗi: {exc}", file=sys.stderr)
        return 2
    finally:
        store.close()


def _tidy(args: argparse.Namespace) -> int:
    try:
        if args.action == "allow":
            print(f"đã cho phép: {tidy.allow(args.directory)}")
        elif args.action == "forget":
            print("đã bỏ" if tidy.forget(args.directory) else "thư mục này không có trong danh sách")
        elif args.action == "list":
            for root in tidy.load_roots():
                print(root)
        else:
            return tidy.main_run(args.apply, args.max_cpu, args.max_mem, args.passes, args.timeout)
    except ValueError as exc:  # TidyError
        print(f"lỗi: {exc}", file=sys.stderr)
        return 2
    return 0


def _precommit(store: Store, repo: str, root: Path, strict: bool) -> int:
    """Hook không được làm hỏng `git commit`: mọi lỗi (thiếu token, hub trống, git hỏng) chỉ báo và thoát 0 trừ `--strict`."""
    fail = 1 if strict else 0
    try:
        agent = authenticate(store, os.environ.get(ENV_TOKEN))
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
        agent = authenticate(store, os.environ.get(ENV_TOKEN))
    except AuthError as exc:
        print(f"lỗi: {exc.reason} (đặt biến môi trường {ENV_TOKEN})", file=sys.stderr)
        return 2
    print(tools.prime(store, agent.id, repo, max_chars=max_chars))
    return 0


def _serve(
    store: Store, host: str, port: int
) -> int:  # pragma: no cover - chạy máy chủ thật, kiểm bằng test e2e
    import uvicorn

    from .server import build_app

    print(f"xmcp serve: http://{host}:{port}/mcp (dữ liệu: {data_dir()})", file=sys.stderr)
    uvicorn.run(build_app(store, host, port), host=host, port=port, log_level="warning")
    return 0


def _stdio(store: Store) -> int:  # pragma: no cover - cầu stdio, kiểm bằng test e2e
    from .server import build_server

    try:
        agent = authenticate(store, os.environ.get(ENV_TOKEN))
    except AuthError as exc:
        print(f"lỗi: {exc.reason} (đặt biến môi trường {ENV_TOKEN})", file=sys.stderr)
        return 2
    build_server(store, fixed_agent=agent, fixed_token=os.environ.get(ENV_TOKEN)).run("stdio")
    return 0


if __name__ == "__main__":  # pragma: no cover
    sys.exit(main())
