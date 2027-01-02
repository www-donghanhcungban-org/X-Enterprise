"""Read the selected project's curated notes and lookup workbook, without caching."""

import argparse
import asyncio
import re
import sqlite3
import stat
import subprocess
import sys
import unicodedata
from contextlib import ExitStack, contextmanager, nullcontext
from contextvars import ContextVar
from pathlib import Path
from zipfile import BadZipFile

from launcher import media, reader
from launcher.answers import Answer, cite
from launcher.delegate import conflicting_values, run, selected_instruction, use_nine
from src.xmcp import xdata
from src.xmcp.config import data_dir
from src.xmcp.memory import Memory

_bound = ContextVar("xdata_bound", default=False)


@contextmanager
def project_session(root=None):
    """The CLI takes no filesystem root. Explicit roots are for embedded callers."""
    if root is not None:
        yield root
        return
    with xdata.project_root() as projects_dir:
        token = _bound.set(True)
        try:
            yield projects_dir
        finally:
            _bound.reset(token)


def memory(agent=None):
    return Memory(data_dir() / "memory", agent, restrict_xdata=_bound.get())


SHEETS = {"Quy định", "Vật tư", "Cần xác nhận", "Quạt", "Rà đơn quạt", "Hồ sơ"}
UNKNOWN = "Chưa đủ căn cứ trong hồ sơ tra cứu. Cần kiểm tra bản gốc."
# Nguồn người dùng chọn hẳn thì không đoán lại theo câu chữ. Lệnh rỗng là ghi chú và bảng tra.
SOURCES = {"notes": "", "memory": "/nhoai", "files": "/tep", "autocad": "/cad", "revit": "/revit"}


def notice(text):
    return Answer(text, "unknown", text)


def valid(path):
    """False for every kind of redirection, not only links and junctions. A missing path is left to the caller."""
    try:
        info = path.lstat()
    except OSError:
        return True
    redirected = getattr(info, "st_file_attributes", 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT
    return not redirected and not stat.S_ISLNK(info.st_mode)


def told(problem):
    """Words for the person or agent asking. Windows puts the real path of the vault in an OSError."""
    if isinstance(problem, (OSError, sqlite3.Error)):
        return "Không đọc được dữ liệu trên máy. Kiểm tra tệp, quyền truy cập rồi thử lại."
    return clean(str(problem))


def clean(text):
    return " ".join("".join(c if c.isprintable() else " " for c in text).split())


def normalized(text):
    text = text.casefold().replace("đ", "d").replace("ø", "d").replace("φ", "d")
    text = "".join(c for c in unicodedata.normalize("NFD", text) if not unicodedata.combining(c))
    text = re.sub(r"\b(dn|d)\s*(?=\d)", r"\1", text)
    text = re.sub(r"\b(dn?\d+),(?=\d)", r"\1.", text)
    return text.replace("cach nhiet", "bao on")


def projects(root):
    if not root.is_dir() or not valid(root):
        raise ValueError("Không có thư mục dự án.")
    return sorted(
        p.name for p in root.iterdir() if valid(p) and p.is_dir() and re.fullmatch(r"[\w-]{1,64}", p.name)
    )


def records(root, project):
    if not re.fullmatch(r"[\w-]+", project):
        raise ValueError("Mã dự án không hợp lệ.")
    folder = root / project
    if not valid(root) or not valid(folder) or not folder.is_dir():
        raise ValueError("Không có thư mục dự án hợp lệ.")
    notes = folder / "DU-AN.md"
    if valid(notes) and notes.is_file():
        section = ""
        archived = False
        try:
            with xdata.pin(notes):
                lines = notes.read_text(encoding="utf-8-sig").splitlines()
        except UnicodeDecodeError as exc:
            raise ValueError("DU-AN.md phải lưu bằng UTF-8.") from exc
        for i, line in enumerate(lines, 1):
            if line.startswith("#"):
                section = line.lstrip("# ")
                if line.startswith(("# ", "## ")):
                    archived = "ho so cu" in normalized(section)
                continue
            if archived or not line.strip() or line.startswith("|"):
                continue
            line = re.sub(r"\[([^]]+)\]\([^)]+\)", r"\1", line).replace("**", "")
            yield f"DU-AN.md:{i}", clean(section + " • " + line)
    for path in sorted(folder.glob("* - Tra cứu *.xlsx")):
        if not valid(path) or path.name.startswith("~$"):
            continue
        from openpyxl import load_workbook

        handles = ExitStack()
        try:
            handles.enter_context(xdata.pin(path))
            book = load_workbook(path, read_only=True, data_only=True, keep_links=False)
            try:
                for sheet in book:
                    if sheet.title not in SHEETS or sheet.sheet_state != "visible":
                        continue
                    rows = sheet.iter_rows(min_row=3, max_col=12, values_only=True)
                    headers = next(rows, ())
                    for i, row in enumerate(rows, 4):
                        line = " • ".join(
                            f"{h}: {v}" for h, v in zip(headers, row, strict=True) if h and v is not None
                        )
                        if line:
                            yield f"{path.name} › {sheet.title}!{i}", clean(line)
            finally:
                book.close()
        except Exception as exc:
            raise ValueError(f"Không đọc được bảng tra {path.name}. Tệp hỏng hoặc đang được ghi.") from exc
        finally:
            handles.close()


def identifiers(question):
    return set(re.findall(r"\b(?:dn?\d+|[a-z]+(?:[-.]\w+)*[-.]\d+)(?:[.-]\w+)*\b", normalized(question)))


def contains(text, code):
    return bool(re.search(r"(?<![\w-])" + re.escape(code) + r"(?!\w|[-.]\w)", text))


def exact_table_row(question, rows):
    """Return an unambiguous Excel row only for an explicit key, column and condition."""
    codes = identifiers(question)
    if len(codes) != 1:
        return None
    code = next(iter(codes))
    query = normalized(question)
    found = []
    schema = None
    for ref, line in rows:
        if not contains(normalized(line), code):
            continue
        if not re.search(r"\.xlsx › .+!\d+$", ref) or "<|" in line:
            return None
        fields = [cell.partition(": ") for cell in line.split(" • ")]
        if len(fields) != 3 or any(not sep or not value for _, sep, value in fields):
            return None
        headers = tuple(normalized(key) for key, _, _ in fields)
        if (
            headers[0] != "ma"
            or normalized(fields[0][2]) != code
            or len(set(headers)) != 3
            or not all(re.fullmatch(r"[\w ]{1,40}", header) for header in headers)
        ):
            return None
        if schema is not None and schema != headers:
            return None
        schema = headers
        condition = normalized(fields[1][2])
        if not re.fullmatch(r"[\w ]{1,40}", condition):
            return None
        parts = (code, headers[2], headers[1] + " " + condition)
        remainder = query
        for part in sorted(parts, key=len, reverse=True):
            remainder = re.sub(r"(?<!\w)" + re.escape(part) + r"(?!\w)", " ", remainder, count=1)
        if all(contains(query, p) for p in parts) and not (
            set(re.findall(r"\w+", remainder))
            - {"cua", "o", "tai", "la", "bao", "nhieu", "gi", "cho", "biet", "trong"}
        ):
            found.append((ref, line))
    return found


def retrieve(question, rows, limit=4):
    q = normalized(question)
    codes = identifiers(q)
    words = set(re.findall(r"[a-z]{2,}", q)) - set(
        "bao nhieu cho cua gi va the nao hay tai sao dung theo co loai can phai duoc la trong ho so xem".split()
    )
    ranked = []
    for ref, line in rows:
        text = normalized(line)
        if codes and not any(contains(text, code) for code in codes):
            continue
        matches = words.intersection(re.findall(r"[a-z]+", text))
        if not codes and (not words or len(matches) < min(len(words), max(2, (len(words) + 1) // 2))):
            continue
        score = len(matches) + 2 * ref.startswith("DU-AN") + 2 * ("loai can cu: xac nhan" in text)
        ranked.append((score, ref, line))
    ordered = [(ref, line) for _, ref, line in sorted(ranked, key=lambda r: -r[0])]
    # Reserve a result for each identifier before filling remaining slots.
    first = []
    for code in sorted(codes):
        hit = next((row for row in ordered if contains(normalized(row[1]), code)), None)
        if not hit:
            return []
        first.append(hit)
    return list(dict.fromkeys(first + ordered))[:limit]


def ask(project, question, *, root=None, **options):
    """Without `root`, use the configured vault and drop the answer if the grant ended meanwhile."""
    if root is not None:
        return _ask(root, project, question, **options)
    with project_session() as configured:
        check_project(configured, project)
        answer = _ask(configured, project, question, **options)
        check_project(configured, project)
        return answer


def _ask(
    root,
    project,
    question,
    *,
    search_only=False,
    mem=None,
    office=False,
    extra=(),
    memory_only=False,
    use_lora=False,
):
    question = clean(question)
    if not question or len(question.encode()) > 600 or "<|" in question:
        raise ValueError("Câu hỏi phải dài 1–600 byte UTF-8.")
    sources = []
    prompt = f"Câu hỏi: {question}\nDữ liệu trích dẫn:\n"
    rows = [] if memory_only else list(records(root, project))
    rows.extend((ref, clean(text)) for ref, text in extra if ref.startswith("["))
    if mem:
        scopes = [f"projects/{project}", "global"]
        if office:
            scopes.append("office")
        for scope in scopes:
            for item in mem.recall(scope, limit=20):
                ref, _, text = item.partition("] ")
                rows.append((ref + "]", text))
    if not search_only and not use_lora and not memory_only and any(".xlsx › " in ref for ref, _ in rows):
        exact = exact_table_row(question, rows)
        if exact and len(exact) > 1:
            note = "Nhiều dòng cùng điều kiện · " + ", ".join(ref for ref, _ in exact[:4])
            return Answer(
                f"{UNKNOWN}\n{note}",
                "unknown",
                UNKNOWN,
                "Nhiều dòng cùng điều kiện",
                tuple(cite(*row) for row in exact[:4]),
                more=len(exact) > 4,
            )
        if exact and len(exact[0][1].encode()) <= 3000:
            ref, line = exact[0]
            title = f"Tra bảng · {project}"
            return Answer(f"{title}\n{ref}\n{line}", "table", line, title, (cite(ref, line, True),))
    for ref, text in retrieve(question, rows):
        if "<|" in text or len((prompt + text + "\n").encode()) > 3196:
            continue
        sources.append(cite(ref, text))
        prompt += chr(64 + len(sources)) + ". " + text + "\n"
    excerpts = prompt.split("\n", 1)[1]
    if not sources or not all(contains(normalized(excerpts), code) for code in identifiers(question)):
        return notice(UNKNOWN)

    def quote(items):
        return "\n\n".join(f"{s.ref}\n{s.text}" for s in items)

    evidence = quote(sources)
    compare = f"Nguồn cần đối chiếu · {project}"
    unsure = Answer(f"{UNKNOWN}\n{compare}\n{evidence}", "unknown", UNKNOWN, compare, tuple(sources))
    if search_only:
        return Answer(evidence, "sources", "", f"Trích đoạn · {project}", tuple(sources))
    if use_lora and len(sources) < 2:
        note = "LoRA cần ít nhất hai trích đoạn."
        title = f"Nguồn hiện có · {project}"
        return Answer(f"{note} {title}\n{evidence}", "sources", note, title, tuple(sources))
    codes = identifiers(question)
    if not use_lora and (
        not any(all(contains(normalized(s.text), c) for c in codes) for s in sources)
        or all(conflicting_values(prompt, key) for key in "ABCD"[: len(sources)])
        or any(selected_instruction(prompt, key) for key in "ABCD"[: len(sources)])
    ):
        return unsure
    try:
        answer = clean(run("select", prompt, use_lora=True) if use_lora else run("select", prompt))
    except (OSError, ValueError, subprocess.TimeoutExpired):
        if use_lora:
            note = "Không chạy được LoRA. Kiểm tra bộ trọng số hoặc hỏi lại không kèm /lora."
            return Answer(f"{note}\n{evidence}", "sources", note, sources=tuple(sources))
        note = "Qwen chưa trả lời được. Xem trích đoạn bên dưới."
        return Answer(str(unsure), "sources", note, compare, tuple(sources))
    # Never allow the model to join measurements from unrelated records or invent a reference.
    match = dict(zip("ABCD", sources, strict=False)).get(answer)
    if not match or not all(contains(normalized(match.text), code) for code in identifiers(question)):
        return unsure
    others = [s for s in sources if s is not match]
    source_label = "LoRA thử nghiệm" if use_lora else "trích theo nguồn"
    title = f"Qwen · {source_label} · {project}"
    return Answer(
        f"{title}\n{quote([match])}" + (f"\n\nĐối chiếu thêm\n{quote(others)}" if others else ""),
        "model",
        match.text,
        title,
        (cite(match.ref, match.text, True), *others),
    )


def check_project(root, project):
    if not re.fullmatch(r"[\w-]{1,64}", project):
        raise ValueError("Sai mã dự án.")
    with memory("qwen-local").open("projects/" + project) as (_, row):
        folder = (root / project).absolute()
        if not row["folder"] or Path(row["folder"]) != folder or folder.resolve() != folder:
            raise ValueError("Sai thư mục đã đăng ký.")


def attached(root, project, name, question, vision):
    check_project(root, project)
    with xdata.pin(media.attachment(root, project, name)) if _bound.get() else nullcontext():
        result = media.read(root, project, name, question, vision)
    check_project(root, project)
    return result


def assist(root, project, q, search_only=False, office=False, source=None):
    """Answer one question. `source` is a key of SOURCES, or None to route by the wording."""
    if not re.fullmatch(r"[\w-]{1,64}", project):
        raise ValueError("Sai mã dự án.")
    # Hỏi quyền trước khi chạm thư mục, để dự án lạ và dự án chưa được cấp nhận cùng một câu.
    check_project(root, project)
    with xdata.pin(root / project, directory=True) if _bound.get() else nullcontext():
        answer = _assist(root, project, q, search_only, office, source)
    check_project(root, project)
    return answer


def _assist(root, project, q, search_only, office, source):
    cmd, _, value = q.strip().partition(" ") if source is None else (SOURCES[source], "", q)
    request = source is None and re.fullmatch(
        r'(?:đọc|xem|doc|xem ảnh|đọc ảnh)\s+"([^"]+\.(png|jpg|jpeg|pdf|docx|xlsx|xlsm|pptx))"\s*(.*)',
        q.strip(),
        re.I,
    )
    if request:
        cmd = "/anh" if request[2].lower() in {"png", "jpg", "jpeg"} else "/doc"
        value = request[1] + "|" + request[3]
    if cmd in {"/anh", "/doc"}:
        name, _, question = value.partition("|")
        if search_only and cmd == "/anh":
            raise ValueError("Bỏ --search để đọc ảnh bằng Qwen.")
        return attached(root, project, name.strip(), question.strip(), cmd == "/anh")
    text = clean(value if cmd == "/lora" or cmd in SOURCES.values() else q)
    if not text or len(text.encode()) > 600 or "<|" in text:
        raise ValueError("Cần câu hỏi từ 1 đến 600 byte.")
    key = normalized(text)
    memory_only = cmd == "/nhoai" or (
        source is None and not cmd.startswith("/") and bool(re.match(r"^(?:tra |tim |xem )?bo nho\b", key))
    )
    file_hint = re.search(r"\b(?:file|tep|pdf|dwg|rvt|xlsx|xlsm|docx|pptx|dxf|png|jpg|jpeg|csv)\b", key)
    files = cmd == "/tep" or bool(
        re.search(r"\b(?:tim|liet ke|kiem) (?:tep|file|ho so|ban ve)\b", key)
        or file_hint
        and re.search(r"\b(?:duong dan|vi tri (?:file|tep)|thu muc nao|o dau)\b", key)
    )
    app = {"/cad": "autocad", "/revit": "revit"}.get(cmd)
    if memory_only or cmd == "/lora" or source == "notes":
        files = False
        if cmd == "/lora" and search_only:
            raise ValueError("Bỏ --search khi dùng /lora.")
    elif cmd == "/tep":
        files = True
    elif not app and not files and re.search(r"\b(?:dang mo|hien tai|autocad|revit)\b", key):
        if re.search(r"\b(?:revit|rvt)\b", key):
            app = "revit"
        elif re.search(r"\b(?:autocad|dwg|layer|block|ban ve)\b", key):
            app = "autocad"
    if (
        not app
        and not files
        and not memory_only
        and cmd != "/lora"
        and source is None
        and not search_only
        and re.search(r"\b(?:file|tep|pdf|dwg|rvt|xlsx|png|bo nho)\b", key)
    ):
        try:
            intent = run("classify", text, labels="PROJECT,MEMORY,FILES")
            files = intent == "FILES" and bool(re.search(r"\b(?:file|tep|pdf|dwg|rvt|xlsx|png)\b", key))
            memory_only = intent == "MEMORY" and "bo nho" in key
        except (OSError, ValueError, subprocess.TimeoutExpired):
            pass
    try:
        if app:
            drawn = asyncio.run(reader.drawing(app, key))
            title = {"autocad": "AutoCAD", "revit": "Revit"}[app] + " đang mở"
            return Answer(drawn, "drawing", drawn, title)
        queries = sorted(identifiers(text))
        if len(queries) > 4 and memory_only:
            return notice("Chỉ đối chiếu tối đa bốn mã mỗi lần. Hãy chia nhỏ câu hỏi.")
        if not queries:
            terms = [
                w
                for w in re.findall(r"\w+", key)
                if w not in "hay cho toi va voi can gi la nao ho so du an bo nho tim".split()
            ]
            queries = [max(terms, key=len, default="")]
        if len(queries) > 4:
            queries = []  # Keep project search, without a partial memory comparison.
        result = asyncio.run(reader.lookup(project, text, queries, office, files, memory_only))
    except Exception as exc:
        raise ValueError("Không thể đọc qua X-MCP. Kiểm tra hub, quyền dự án, từ khóa và bridge.") from exc
    paths = result["files"]
    if files:
        extensions = set(re.findall(r"\b(?:dwg|dxf|rvt|pdf|docx|xlsx|xlsm|pptx|csv|png|jpg|jpeg|md)\b", key))
        if extensions:
            paths = [p for p in paths if Path(p).suffix.lower()[1:] in extensions]
            locations = set(re.findall(r"\b[a-z]+\d+\b", key))
            if locations:
                paths = [
                    p
                    for p in paths
                    if all(
                        re.search(r"(?<!\w)" + re.escape(loc) + r"(?!\w)", normalized(p)) for loc in locations
                    )
                ]
        title = f"Tệp · {project}"
        empty = "" if paths else "Không tìm thấy tệp."
        return Answer(
            (empty or "\n".join([title, *paths])) + ("\nKết quả đã giới hạn." if result["more"] else ""),
            "files",
            empty,
            title,
            files=tuple(paths),
            more=result["more"],
        )

    def versions():
        base = root / project
        return [
            (p.name, p.stat().st_mtime_ns, p.stat().st_size)
            for p in [base / "DU-AN.md", *sorted(base.glob("* - Tra cứu *.xlsx"))]
            if valid(p) and p.is_file()
        ]

    before = versions()
    answer = ask(
        project,
        text,
        root=root,
        search_only=search_only,
        office=office,
        extra=result["notes"],
        memory_only=memory_only,
        use_lora=cmd == "/lora",
    )
    if versions() != before:
        return notice("Nguồn thay đổi khi tra cứu. Cần hỏi lại.")
    if any(ref.startswith("[") for ref, _ in result["notes"]):
        try:
            latest = asyncio.run(reader.lookup(project, text, queries, office, False, True))
        except Exception as exc:
            raise ValueError("Không thể kiểm tra lại quyền và nguồn bộ nhớ.") from exc
        if any(row not in latest["notes"] for row in result["notes"] if row[0].startswith("[")):
            return notice("Bộ nhớ thay đổi khi tra cứu. Cần hỏi lại.")
    if answer == UNKNOWN and paths:
        return Answer(
            "\n".join([UNKNOWN, "Tệp liên quan · dùng /doc hoặc /anh", *paths]),
            "unknown",
            UNKNOWN,
            "Tệp liên quan",
            files=tuple(paths),
            more=result["more"],
        )
    return answer


HELP = """Hồ sơ · /tep từ khóa · /doc tệp | từ khóa · /anh tệp | câu hỏi
/lora câu hỏi · thử chọn giữa nhiều trích đoạn, cần kiểm tra nguồn
Đang mở · /cad layer · /revit level
Bộ nhớ · /tim từ khóa · /lichsu · /nho · /goiy
/duyet ID · /bo ID (bỏ nháp) · /rut ID (thu hồi)
/chung · /office · /duan để chọn kho. /hoi để trở về hỏi hồ sơ. Enter để thoát."""


def register(mem, root, project):
    mem.register("global")
    mem.register("office", root.parent / ("Office" if _bound.get() else "office"))
    mem.register(f"projects/{project}", root / project)


def suggest(answer):
    return clean(
        run(
            "draft",
            f"Tóm tắt thành một dữ kiện, giữ phạm vi và tình trạng duyệt. Chỉ dùng dữ liệu sau: {answer[:850]}",
        )
    )


def manage(mem, scope, command, last):
    cmd, _, value = command.partition(" ")
    if cmd == "/tim":
        return "\n".join(mem.recall(scope, value.strip(), limit=20)) or "Không có kết quả."
    if cmd == "/lichsu":
        return (
            "\n".join(
                f"#{r['id']} {r['state']} · {r['topic']} · {r['body']} · {r['source']} · {r['author']} · {r['created']}"
                for r in mem.history(scope)
            )
            or "Kho trống."
        )
    if cmd in {"/nho", "/goiy"}:
        topic = input("Tên mục: ").strip()
        base = int(input("ID bản nền (Enter nếu tạo mới): ") or "0")
        if cmd == "/goiy":
            if not last or not scope.startswith("projects/"):
                return "Chỉ gợi ý sau khi đã hỏi hồ sơ, trong kho dự án."
            body = suggest(last)
            print("Bản nháp Qwen:", body)
            if input("Gõ LƯU để tạo nháp: ").strip() != "LƯU":
                return "Đã hủy."
        else:
            body = input("Nội dung: ")
        source = input("Căn cứ (ví dụ file:DU-AN.md#11): ")
        number = mem.propose(scope, topic, body, source, base)
        return f"Đã ghi nhận #{number}. Xem /lichsu để kiểm tra."
    actions = {"/duyet": "approve", "/bo": "reject", "/rut": "withdraw"}
    if cmd in actions:
        item = next((r for r in mem.history(scope) if r["id"] == int(value)), None)
        if not item:
            return "Không có mục này."
        print(scope, item)
        if input(f"Xác nhận {cmd} bằng cách gõ lại mã #{value}: ").strip() != str(item["id"]):
            return "Đã hủy."
        mem.review(scope, item["id"], actions[cmd])
        return "Đã cập nhật."
    return HELP


def main(root=None):
    try:
        with project_session(root) as selected:
            return run_cli(selected)
    except (ValueError, OSError) as exc:
        raise SystemExit("Không thể truy cập kho x-workspaces.") from exc


def run_cli(root):
    parser = argparse.ArgumentParser()
    parser.add_argument("project", nargs="?")
    parser.add_argument("--search", action="store_true")
    parser.add_argument("--office", action="store_true")
    args = parser.parse_args()
    interactive = sys.stdin.isatty()
    project = args.project
    if not project:
        try:
            choices = projects(root)
        except ValueError as exc:
            parser.error(str(exc))
        if interactive:
            size = "9B" if use_nine() else "4B"
            print(f"Qwen3.5 {size} · Hỏi hồ sơ cục bộ\nDự án:", ", ".join(choices))
        if len(choices) == 1:
            project = choices[0]
        elif interactive:
            project = input("Mã dự án: ").strip()
    if not project:
        parser.error("Cần mã dự án.")
    if not re.fullmatch(r"[\w-]{1,64}", project):
        parser.error("Mã dự án không hợp lệ.")
    scope = project_scope = f"projects/{project}"
    mem = memory()
    last = ""
    if interactive:
        print(HELP)
        register(mem, root, project)
        for entry in mem.context(scope, office=args.office):
            print(entry)
    else:
        # Noninteractive clients use authenticated MCP for memory, never local operator mode.
        mem = None
    while True:
        try:
            q = input(f"{scope} > ") if interactive else sys.stdin.buffer.read(604).decode("utf-8-sig")
            if interactive and not q.strip():
                break
            if (
                interactive
                and q.startswith("/")
                and q.partition(" ")[0] not in {"/tep", "/doc", "/anh", "/cad", "/revit", "/nhoai", "/lora"}
            ):
                choices = {
                    "/chung": "global",
                    "/office": "office",
                    "/duan": project_scope,
                    "/hoi": project_scope,
                }
                if q in choices:
                    scope = choices[q]
                    print(manage(mem, scope, "/tim", ""))
                else:
                    print(manage(mem, scope, q, last))
                continue
            if interactive and scope != project_scope:
                print(manage(mem, scope, "/tim " + q, ""))
                continue
            if interactive:
                print("Đang tra hồ sơ trên máy…", flush=True)
            answer = assist(root, project, q, args.search, args.office)
            if interactive:
                last = answer if answer.startswith("Qwen ·") and UNKNOWN not in answer else ""
                print(answer)
            else:
                sys.stdout.buffer.write((answer + "\n").encode())
        except (EOFError, KeyboardInterrupt):
            break
        except (
            OSError,
            ValueError,
            ImportError,
            BadZipFile,
            sqlite3.Error,
            subprocess.TimeoutExpired,
        ) as exc:
            if not interactive:
                parser.exit(1, f"{told(exc)}\n")
            print(told(exc))
        if not interactive:
            break


if __name__ == "__main__":
    main()
