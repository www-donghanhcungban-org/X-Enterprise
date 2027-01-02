"""Project questions and reviewed memory for the desktop page. The owner runs this on their own machine.

python -m launcher.records status
python -m launcher.records open DA01
"D21 dùng bảo ôn nào?" | python -m launcher.records ask DA01 --source notes
"D21" | python -m launcher.records read DA01 --file "thư mục/tệp.pdf"
python -m launcher.records memory list projects/DA01 --find D21
python -m launcher.records memory approve projects/DA01 1 --digest <giá trị trong memory list>
"""

import argparse
import hashlib
import json
import logging
import sqlite3
import subprocess
import sys
from contextlib import contextmanager
from pathlib import Path
from uuid import uuid4
from zipfile import BadZipFile

from launcher import knowledge
from launcher.delegate import NO_QWEN, use_nine
from src.xmcp import xdata
from src.xmcp.config import data_dir
from src.xmcp.logs import JsonFormatter
from src.xmcp.memory import ScopeUnavailable

PICTURES = {".png", ".jpg", ".jpeg"}
SHOWN = ("id", "state", "topic", "body", "source", "author", "created", "expires", "base")
MOST_INPUT = 64 * 1024
PROBLEMS = (OSError, ValueError, ImportError, BadZipFile, sqlite3.Error, subprocess.TimeoutExpired)


# Tệp log đang ghi và một tệp cũ, mỗi tệp tối đa chừng này byte.
MOST_LOG = 1_000_000
MOST_TEXT = 4_000


def write_log(problem, ref):
    """Append one masked JSON line in the owner's data folder, never in the vault or this repository."""
    folder = (data_dir() / "logs").resolve()
    if folder.is_relative_to(Path(__file__).resolve().parents[1]) or xdata.overlaps(folder):
        raise ValueError
    record = logging.LogRecord("launcher.records", logging.ERROR, "", 0, "lỗi khi tra hồ sơ", None, None)
    record.exc_info = (type(problem), problem, problem.__traceback__)
    record.trace_id = ref
    body = json.loads(JsonFormatter().format(record))
    del body["exception.causes"]  # Đã nằm trong stacktrace.
    # Phần cuối của stacktrace là lỗi gần người dùng nhất.
    body = {key: value[-MOST_TEXT:] if isinstance(value, str) else value for key, value in body.items()}
    line = (json.dumps(body, ensure_ascii=False) + "\n").encode("utf-8", "backslashreplace")
    folder.mkdir(parents=True, exist_ok=True)
    path = folder / "records.log"
    if path.exists():
        if not xdata.plain(path):
            raise ValueError
        if path.stat().st_size + len(line) > MOST_LOG:
            path.replace(folder / "records.1.log")
    with path.open("ab") as file:
        file.write(line)


def note(problem):
    """Technical text carries real paths, so stderr only gets a reference to the log."""
    ref = uuid4().hex[:12]
    try:
        write_log(problem, ref)
        said = "Chi tiết kỹ thuật đã ghi vào log."
    except Exception:  # Không ghi được log thì vẫn phải trả lời người dùng.
        said = "Không ghi được log."
    print(f"{said} Mã tham chiếu: {ref}", file=sys.stderr)


def explain(problem):
    """One Vietnamese sentence. Text written by a library goes to the log, never to the person."""
    # UnicodeError và JSONDecodeError cũng là ValueError, nhưng chữ của chúng là của thư viện.
    told = isinstance(problem, (ValueError, subprocess.TimeoutExpired, ImportError, BadZipFile))
    library = isinstance(problem, (UnicodeError, json.JSONDecodeError))
    if problem.__cause__ or library or not told:  # Câu cho người dùng che mất nguyên nhân.
        note(problem)
    if isinstance(problem, ValueError) and not library:
        return str(problem)
    if isinstance(problem, subprocess.TimeoutExpired):
        return "Qwen trả lời quá lâu. Thử lại sau."
    if isinstance(problem, ImportError):
        return f"Môi trường Python của dự án thiếu thư viện {problem.name}."
    if isinstance(problem, BadZipFile):
        return "Tệp Office hỏng hoặc đang được ghi."
    if isinstance(problem, (OSError, sqlite3.Error)):
        return "Không đọc được dữ liệu trên máy. Kiểm tra tệp, quyền truy cập rồi thử lại."
    return "Không làm được việc này vì lỗi chưa lường trước. Thử lại, nếu vẫn lỗi thì báo người phụ trách."


def state(root, project):
    """Whether qwen-local may read this project at this folder. Writes nothing."""
    reason = ""
    try:
        knowledge.check_project(root, project)
    except ScopeUnavailable:
        try:
            with knowledge.memory().open("projects/" + project):
                reason = (
                    "Chưa cấp quyền đọc cho trợ lý. Từ thư mục X-Enterprise, chạy "
                    f".venv/Scripts/python.exe -I launcher/connect_qwen.py {project}"
                )
        except ScopeUnavailable:
            reason = "Chưa đăng ký. Mở dự án này để đăng ký."
        except PROBLEMS as problem:
            reason = explain(problem)
    except PROBLEMS as problem:
        reason = explain(problem)
    return {"project": project, "ready": not reason, "reason": reason}


def register(root, project):
    if project not in knowledge.projects(root):
        raise ValueError("Không có thư mục dự án hợp lệ.")
    knowledge.register(knowledge.memory(), root, project)
    return state(root, project)


def read(root, project, name, question):
    if len(question.encode()) > 600 or "<|" in question:
        raise ValueError("Câu hỏi tối đa 600 byte, không chứa token điều khiển.")
    picture = Path(name).suffix.lower() in PICTURES
    try:
        return knowledge.attached(root, project, name, question, picture)
    except (FileNotFoundError, NotADirectoryError) as problem:
        if not picture or not (root / project / name).is_file():
            raise
        # Tệp ảnh đã được kiểm là có, nên thứ còn thiếu là bộ chạy Qwen.
        raise ValueError(NO_QWEN) from problem


def entries(scope, find=""):
    """Every entry of the scope, newest first. `digest` covers exactly what the person sees."""
    words = knowledge.normalized(find).split()
    try:
        rows = knowledge.memory().history(scope)
    except ScopeUnavailable as problem:
        raise ValueError(f"{problem} Sang thẻ Hỏi, chọn dự án rồi bấm Đăng ký.") from None
    for row in rows:
        text = knowledge.normalized(f"{row['topic']} {row['body']} {row['source']}")
        if all(word in text for word in words):
            item = {key: row[key] for key in SHOWN}
            seen = json.dumps([scope, item], ensure_ascii=False, sort_keys=True)
            yield {**item, "digest": hashlib.sha256(seen.encode()).hexdigest()}


def entry(scope, number):
    found = next((item for item in entries(scope) if item["id"] == number), None)
    if not found:
        raise ValueError("Không có mục này.")
    return found


def review(scope, number, action, digest):
    if entry(scope, number)["digest"] != digest:
        raise ValueError("Mục này vừa thay đổi. Xem lại rồi duyệt.")
    # Nội dung một mục không sửa được sau khi ghi, còn trạng thái được review kiểm lại trong giao dịch của nó.
    knowledge.memory().review(scope, number, action)
    return {"id": number, "state": entry(scope, number)["state"]}


def utf8(convert, *args):
    try:
        return convert(*args)
    except UnicodeError as problem:
        raise ValueError("Nội dung gửi vào phải là UTF-8.") from problem


def fields(text, *names):
    try:
        data = json.loads(text)
    except (ValueError, RecursionError) as problem:
        raise ValueError("Nội dung gửi vào phải là một đối tượng JSON.") from problem
    if not isinstance(data, dict) or not all(isinstance(data.get(name), str) for name in names):
        raise ValueError("Thiếu nội dung: " + ", ".join(names) + ".")
    # JSON cho phép nửa cặp surrogate, thứ không ghi ra UTF-8 được.
    utf8("".join(value for value in data.values() if isinstance(value, str)).encode)
    return data


def add(scope, text):
    data = fields(text, "topic", "body", "source")
    mem = knowledge.memory()
    return {"id": mem.propose(scope, data["topic"], data["body"], data["source"], data.get("base", 0))}


def suggest(text):
    answer = fields(text, "answer")["answer"]
    if not answer.strip():
        raise ValueError("Chưa có câu trả lời để tóm tắt.")
    try:
        return {"body": knowledge.suggest(answer)}
    except OSError as problem:
        raise ValueError(NO_QWEN) from problem


def typed():
    data = sys.stdin.buffer.read(MOST_INPUT + 1)
    if len(data) > MOST_INPUT:
        raise ValueError("Nội dung gửi vào quá dài.")
    return utf8(data.decode, "utf-8-sig").strip()


class JsonArguments(argparse.ArgumentParser):
    """A bad argument raises instead of exiting with code 2 and an empty stdout."""

    def error(self, message):
        print(f"{self.prog}: {message}", file=sys.stderr)
        raise ValueError('Tham số lệnh không hợp lệ. Giá trị bắt đầu bằng "-" viết dạng --find=giá-trị.')


def arguments(as_json):
    # Các lệnh con dùng cùng lớp với parser gốc.
    parser = (JsonArguments if as_json else argparse.ArgumentParser)(
        allow_abbrev=False,  # `--js` mà được nhận thì lỗi không còn ra JSON.
        description=__doc__,
        formatter_class=argparse.RawDescriptionHelpFormatter,
    )
    parser.add_argument("--json", action="store_true", help="mỗi dòng kết quả là một JSON, dành cho Explorer")
    commands = parser.add_subparsers(dest="command", required=True)
    commands.add_parser("status")
    commands.add_parser("open").add_argument("project")
    asking = commands.add_parser("ask", help="câu hỏi ở stdin")
    asking.add_argument("project")
    asking.add_argument("--source", choices=knowledge.SOURCES, required=True)
    asking.add_argument("--search", action="store_true", help="chỉ lấy nguồn, không hỏi Qwen")
    asking.add_argument("--office", action="store_true", help="tra thêm bộ nhớ tài liệu chung")
    reading = commands.add_parser("read", help="câu hỏi ở stdin")
    reading.add_argument("project")
    reading.add_argument("--file", required=True, help="đường dẫn tương đối trong dự án")
    memory = commands.add_parser("memory").add_subparsers(dest="action", required=True)
    listing = memory.add_parser("list")
    listing.add_argument("scope", help="global, office hoặc projects/<mã>")
    listing.add_argument("--find", default="")
    memory.add_parser("add", help="JSON topic, body, source, base ở stdin").add_argument("scope")
    memory.add_parser("suggest", help="JSON answer ở stdin")
    for action in ("approve", "reject", "withdraw"):
        reviewing = memory.add_parser(action)
        reviewing.add_argument("scope")
        reviewing.add_argument("id", type=int)
        reviewing.add_argument("--digest", required=True, help="giá trị digest của mục trong memory list")
    return parser


def results(args, root):
    """Pairs of JSON line and plain text."""
    if args.command == "status":
        model = "Qwen3.5 9B" if use_nine() else "Qwen3.5 4B"
        yield {"model": model}, model
        for project in knowledge.projects(root):
            line = state(root, project)
            yield line, f"{project} · {line['reason'] or 'Sẵn sàng'}"
    elif args.command == "open":
        line = register(root, args.project)
        yield line, f"{args.project} · {line['reason'] or 'Sẵn sàng'}"
    elif args.command == "ask":
        answer = knowledge.assist(root, args.project, typed(), args.search, args.office, args.source)
        yield answer.parts(), str(answer)
    elif args.command == "read":
        answer = read(root, args.project, args.file, typed())
        yield answer.parts(), str(answer)
    elif args.action == "list":
        for item in entries(args.scope, args.find):
            yield item, " · ".join(str(value) for value in item.values())
    elif args.action == "add":
        line = add(args.scope, typed())
        yield line, f"Đã ghi nháp #{line['id']}."
    elif args.action == "suggest":
        line = suggest(typed())
        yield line, line["body"]
    else:
        line = review(args.scope, args.id, args.action, args.digest)
        yield line, f"#{line['id']} {line['state']}"


@contextmanager
def command_root(args, root):
    if args.command == "memory" and getattr(args, "scope", "global") == "global":
        yield None
        return
    entered = False
    try:
        with knowledge.project_session(root) as selected:
            entered = True
            yield selected
    except (ValueError, OSError) as error:
        if root is not None or (entered and not isinstance(error, ScopeUnavailable)):
            raise
        raise ValueError("Chưa xác minh được phạm vi x-workspaces.") from None


def main(argv=None, root=None):
    argv = sys.argv[1:] if argv is None else list(argv)
    as_json = "--json" in argv
    try:
        args = arguments(as_json).parse_args(argv)
        with command_root(args, root) as selected:
            for line, text in results(args, selected):
                print(json.dumps(line, ensure_ascii=False) if as_json else text, flush=True)
    except Exception as problem:  # Trang desktop chỉ đọc stdout, nên không lỗi nào được thành traceback trần.
        if as_json:
            print(json.dumps({"error": explain(problem)}, ensure_ascii=False), flush=True)
            raise SystemExit(1) from None
        raise SystemExit(explain(problem)) from None


if __name__ == "__main__":
    main()
