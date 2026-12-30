"""Ngữ cảnh đầu phiên, do `session-start.sh` gọi (ADR-0201): PROGRESS, việc còn dở, Autopilot, Git, luật, phiên, quyền.

Tổng ≤ 9 800 ký tự: vượt 10 000 thì Claude Code thay cả chuỗi bằng đường dẫn tệp và 2 000 ký tự đầu (AUD-HAR-461). Khối
Autopilot (≤ 2 400), Git và dòng luật dựng trước; việc còn dở (ADR-0200) chỉ lấy chỗ ngoài phần ưu tiên của PROGRESS;
PROGRESS lấy phần còn lại theo thứ tự ưu tiên mục (ADR-0125); luật lõi, phiên rồi quyền lấy chỗ dư sau cùng.

`xt.py` nạp một lần rồi chạy các lệnh chỉ đọc trong cùng tiến trình: trước đây mỗi khối biên dịch lại cả tệp. Lệnh nào
lỗi thì bỏ khối đó.
"""

from __future__ import annotations

import io
import json
import subprocess
import sys
import unicodedata
from contextlib import redirect_stderr, redirect_stdout
from pathlib import Path
from types import ModuleType
from typing import Optional

LIMIT = 9800
# Hai trần của `xt.py progress-check` (test ghim bằng PROGRESS_MAX_CHARS/PROGRESS_PRIORITY_MAX_CHARS). Hook cắt theo ngân
# sách còn lại chứ không theo trần thứ nhất.
PROGRESS_LIMIT_CHARS = 8800
PROGRESS_PRIORITY_CHARS = 5000
STATUS_MAX = 2400
SECTIONS = ("Đang làm", "Tiếp theo", "Quyết định", "Bàn giao")
PROGRESS_HEAD = "===== PROGRESS.md (trạng thái phiên trước) =====\n"
CUT = "\n[đã cắt phần cuối PROGRESS.md — đọc cả tệp]"
SKIP = "[mục Quyết định không nạp vì thiếu chỗ — đọc PROGRESS.md]"
LEFT_HEAD = "===== Việc còn dở"
LEFT_CUT = "… danh sách bị cắt vì thiếu chỗ: chạy lệnh `leftovers` của xt.py"
UNREADABLE = "không đọc được trạng thái"


def clip_bytes(text: str, size: int) -> str:
    """Tối đa `size` byte UTF-8, không cắt giữa ký tự."""
    return text.encode("utf-8", "replace")[:size].decode("utf-8", "ignore")


def whole_lines(text: str, room: int) -> list[str]:
    """Các dòng đầu còn nguyên vẹn vừa trong `room` ký tự."""
    keep: list[str] = []
    for line in text.split("\n"):
        if len("\n".join([*keep, line])) > room:
            break
        keep.append(line)
    return keep


# --- lệnh của xt.py ---------------------------------------------------------------------------------------------------


def load_tool(path: str) -> Optional[ModuleType]:
    """Nạp `xt.py` như `py_run` của `_lib.sh`: biên dịch từ nguồn, không ghi và không tin bytecode (AUD-SEC-074)."""
    if not path:
        return None
    folder, _, name = path.rpartition("/")
    sys.path.insert(0, folder or ".")
    module = ModuleType(name.removesuffix(".py"))
    module.__file__ = path
    try:
        code = compile(Path(path).read_bytes(), path, "exec", dont_inherit=True)
        sys.modules[module.__name__] = module
        exec(code, module.__dict__)
    except (Exception, SystemExit):
        return None
    return module


def ask(tool: Optional[ModuleType], payload: str, *argv: str) -> Optional[str]:
    """Đầu ra của một lệnh chỉ đọc; lỗi hay mã thoát khác 0 → None."""
    if tool is None:
        return None
    out = io.TextIOWrapper(io.BytesIO(), encoding="utf-8", errors="replace", write_through=True)
    old = sys.argv, sys.stdin
    sys.argv = [str(tool.__file__), *argv]
    sys.stdin = io.TextIOWrapper(io.BytesIO(payload.encode("utf-8", "replace")), encoding="utf-8")
    try:
        with redirect_stdout(out), redirect_stderr(io.StringIO()):
            code = tool.main()
    except SystemExit as stop:
        code = stop.code
    except Exception:
        return None
    finally:
        sys.argv, sys.stdin = old
    out.seek(0)
    return out.read().rstrip("\n") if code in (0, None) else None


# --- khối ---------------------------------------------------------------------------------------------------------------


def clip_status(text: str) -> str:
    """Quá trần thì giữ dòng verdict (tối đa nửa trần), bỏ các dòng giữa, giữ nguyên các dòng cuối còn vừa (dòng
    checkpoint); dòng cuối tự quá dài thì giữ phần đầu của nó."""
    if len(text) <= STATUS_MAX:
        return text
    mark, lines = "\n[… đã cắt giữa …]\n", text.split("\n")
    if len(lines) == 1:
        return text[: STATUS_MAX - 1] + "…"
    first = lines[0]
    if len(first) > STATUS_MAX // 2:
        first = first[: STATUS_MAX // 2 - 1] + "…"
    room = STATUS_MAX - len(first) - len(mark)
    tail: list[str] = []
    for line in reversed(lines[1:]):
        if len("\n".join([line, *tail])) > room:
            break
        tail.insert(0, line)
    return first + mark + "\n".join(tail or [lines[-1][: room - 1] + "…"])


def autopilot_block(root: Path, tool: Optional[ModuleType]) -> str:
    if tool is None or not (root / ".autopilot" / "state.json").is_file():
        return ""
    return f"===== Autopilot =====\n{clip_status(ask(tool, '', 'loop', 'status') or UNREADABLE)}\n\n"


def git(root: Path, *args: str) -> Optional[str]:
    try:
        done = subprocess.run(
            ["git", "-C", str(root), *args], stdin=subprocess.DEVNULL, capture_output=True, timeout=10, check=False
        )
    except (OSError, subprocess.SubprocessError):
        return None
    return done.stdout.decode("utf-8", "replace").rstrip("\n") if done.returncode == 0 else None


def name_hint(repo: str, branch: str, cut: bool) -> str:
    """Tên phiên bắt buộc (LOOP-HARNESS-028); tên đã cắt thì không gợi ý vì sẽ sai."""
    if cut:
        return (
            'Tên phiên: "<Tên repo> — <tên nhánh>" (tên repo hoặc nhánh quá dài nên đã cắt khi hiển thị; '
            "lấy tên thật bằng git)."
        )
    how = "(Claude Code: /rename; phiên cloud: tool set_session_title)."
    if branch in ("", "main", "master"):
        return f'Tên phiên: "{repo} — <nhánh>" — tạo nhánh làm việc (<type>/<mô-tả-ngắn>) rồi đặt tên phiên {how}'
    return f'Tên phiên: "{repo} — {branch}" — đặt ngay nếu phiên chưa mang tên này {how}'


def git_block(root: Path) -> str:
    if git(root, "rev-parse", "--git-dir") is None:
        return ""
    names = []
    url = (git(root, "remote", "get-url", "origin") or "").rstrip("/").removesuffix(".git")
    for full in (url.replace(":", "/").rsplit("/", 1)[-1] or root.name, git(root, "branch", "--show-current") or ""):
        short = clip_bytes(full, 200)
        names.append((short if short == full else short + "…", short != full))
    (repo, repo_cut), (branch, branch_cut) = names
    dirty = len((git(root, "status", "--short") or "").splitlines())
    log = clip_bytes(git(root, "log", "--oneline", "-3") or "", 1200)
    hint = name_hint(repo, branch, repo_cut or branch_cut)
    return f"===== Git =====\nBranch: {branch}\n{hint}\nChưa commit: {dirty} file\n{log}\n\n"


def rules_line(root: Path) -> str:
    fw = ".xtemplates/framework" if (root / ".xtemplates" / "framework").is_dir() else "framework"
    return (
        "Luật vận hành: AGENTS.md ở gốc dự án (Claude Code đã nạp qua CLAUDE.md; agent khác tự đọc); chạy autopilot thì "
        f'đọc thêm {fw}/11-autonomous-loop/README.md. Khi người dùng nhắn "tiếp tục": nối tiếp mục Đang làm/Bàn giao ở '
        "trên, không hỏi lại điều đã có trong file."
    )


def read_progress(root: Path) -> str:
    """Dòng đầu và bốn mục được nạp. Chuẩn hoá NFC: tệp soạn trên macOS (NFD) không khớp tên mục."""
    try:
        text = (root / "PROGRESS.md").read_bytes().decode("utf-8", "replace")
    except OSError:
        return ""
    lines, keep, kept = unicodedata.normalize("NFC", text).split("\n"), False, []
    for index, line in enumerate(lines):
        if line.startswith("## "):
            keep = any(name in line for name in SECTIONS)
        if index == 0 or keep:
            kept.append(line)
    return "\n".join("\n".join(kept).rstrip("\n").splitlines())  # CRLF → LF: đếm như `progress-check`


def fit_progress(prog: str, budget: int) -> str:
    """ADR-0125: thiếu chỗ thì (1) mục Quyết định thành một dòng trỏ tệp; (2) cắt đuôi mục Tiếp theo; (3) cắt từ cuối."""
    if len(prog) <= budget:
        return prog
    blocks: list[str] = []
    for line in prog.split("\n"):
        if line.startswith("## ") or not blocks:
            blocks.append(line)
        else:
            blocks[-1] += "\n" + line
    titles = [b.split("\n", 1)[0] if b.startswith("## ") else "" for b in blocks]
    blocks = [t + "\n" + SKIP if "Quyết định" in t else b for t, b in zip(titles, blocks, strict=True)]
    prog = "\n".join(blocks)
    following = next((i for i, t in enumerate(titles) if "Tiếp theo" in t), -1)
    if len(prog) > budget and following >= 0:
        keep = budget - (len(prog) - len(blocks[following])) - len(CUT)
        if keep >= 0:
            blocks[following] = blocks[following][:keep] + CUT
            prog = "\n".join(blocks)
    return prog if len(prog) <= budget else prog[: max(budget - len(CUT), 0)] + CUT


def with_leftovers(rest: str, left: str) -> str:
    """Khối việc còn dở đứng trước `rest`, chỉ lấy chỗ ngoài phần ưu tiên của PROGRESS; chỉ nhận đúng tiêu đề."""
    room = LIMIT - PROGRESS_PRIORITY_CHARS - 60 - len(rest) - 2
    keep = whole_lines(left, room) if left.startswith(LEFT_HEAD) else []
    if keep and len(keep) < left.count("\n") + 1:  # danh sách cụt phải nói là cụt
        keep = [*whole_lines(left, room - len(LEFT_CUT) - 1), LEFT_CUT]
    return "\n".join(keep) + "\n\n" + rest if len(keep) > 2 else rest


def build(root: Path, tool_path: str, payload: str) -> str:
    tool = load_tool(tool_path)
    rest = autopilot_block(root, tool) + git_block(root) + rules_line(root)
    session = clip_bytes(ask(tool, payload, "session-check", "--hook") or "", 12100)
    perm = clip_bytes(ask(tool, payload, "perm-check", "--hook") or "", 2700)
    ctx = with_leftovers(rest, ask(tool, payload, "leftovers", "--hook") or "")
    if prog := read_progress(root):
        ctx = PROGRESS_HEAD + fit_progress(prog, LIMIT - len(ctx) - len(PROGRESS_HEAD) - 2) + "\n\n" + ctx
    core, gap, others = session.partition("\n\n")  # khối luật lõi đi cùng lệnh, trước dòng trống đầu tiên
    for block in (core, others, perm) if gap else (session, perm):
        keep = whole_lines(block, LIMIT - len(ctx) - 2)
        if len(keep) > 1:
            ctx += "\n\n" + "\n".join(keep)
    return ctx


def main() -> int:
    root, tool_path = Path(sys.argv[1]), sys.argv[2]
    payload = sys.stdin.buffer.read().decode("utf-8", "replace")
    out = {
        "hookSpecificOutput": {"hookEventName": "SessionStart", "additionalContext": build(root, tool_path, payload)}
    }
    sys.stdout.buffer.write(json.dumps(out, ensure_ascii=False).encode("utf-8", "replace") + b"\n")
    return 0
