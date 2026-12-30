"""`doctor`: hook guard có phủ tool PowerShell và tool MCP không, `claude_min_version` đã khai chưa (T-5823, ADR-0184),
hook có đang báo hàng rào hỏng không (T-5824, ADR-0185), và tool PowerShell có đang được bật không (AUD-SEC-1049,
ADR-0194).

Bản cài cũ hoặc settings dự án tự sửa có thể thiếu matcher: tool đó chạy không qua guard mà không ai thấy. Hook của khung
dựa vào tính năng theo phiên bản Claude Code, nên dự án phải khai bản tối thiểu. Chỉ đọc, chỉ stdlib; chỉ tool PowerShell bật trên Windows gốc là lỗi.
"""

from __future__ import annotations

import contextlib
import json
import os
import re
import shutil
import subprocess
import tempfile
from collections.abc import Iterator
from pathlib import Path
from types import ModuleType
from typing import Any

EXACT_RE = re.compile(r"[\w\-, |]*", re.ASCII)
VERSION_RE = re.compile(r"\d+\.\d+\.\d+")
TOOLS = {  # tool mẫu → (tên gọi trong cảnh báo, hook của khung xét tool đó)
    "PowerShell": ("tool PowerShell", "pre-bash-guard.sh"),
    "mcp__shell__execute_command": ("tool MCP chạy lệnh (`mcp__.*`)", "pre-mcp-local-guard.sh"),
    "mcp__filesystem__write_file": ("tool MCP ghi tệp (`mcp__.*`)", "pre-mcp-local-guard.sh"),
}
RULE_KINDS = ("allow", "ask", "deny")
FRAMEWORK_GUARD_RE = re.compile(r"pre-(?:bash|edit|mcp|mcp-local)-guard\.sh")
MANIFEST = ".xtemplates/manifest.json"  # `install.py` ghi bản tối thiểu của khung vào đây
# Settings khung đặt "0" (tài liệu Claude Code "Tools reference", mục PowerShell tool, đọc 2026-12-25).
SWITCH = "CLAUDE_CODE_USE_POWERSHELL_TOOL"


def covers(matcher: object, tool: str) -> bool:
    """Matcher của Claude Code có khớp tên tool (docs hooks §Matcher patterns, đọc 2026-12-23): vắng, rỗng, `*` là mọi
    tool; chỉ chữ, số, `_`, `-`, khoảng trắng, `,`, `|` là danh sách tên đúng nguyên; còn lại là regex không neo."""
    if matcher in (None, "", "*"):
        return True
    if not isinstance(matcher, str):
        return False
    if EXACT_RE.fullmatch(matcher):
        return tool in [part.strip() for part in re.split(r"[|,]", matcher)]
    try:
        return re.search(matcher, tool) is not None
    except re.error:
        return False


def guard_entries(hooks: dict[str, Any]) -> Iterator[tuple[object, list[str]]]:
    """(matcher, các lệnh) của từng mục `PreToolUse`; dạng lạ thì bỏ qua."""
    entries = hooks.get("PreToolUse")
    for entry in entries if isinstance(entries, list) else []:
        handlers = entry.get("hooks") if isinstance(entry, dict) else None
        handlers = [h for h in handlers if isinstance(h, dict)] if isinstance(handlers, list) else []
        yield (entry.get("matcher") if handlers else 0), [str(h.get("command")) for h in handlers]


def guards(command: str, hook: str) -> bool:
    """Lệnh hook có xét loại tool mà `hook` của khung lo không. Hook khác của khung thì không (`pre-mcp-guard.sh` chỉ đọc
    PR và commit); guard riêng của dự án thì tin, hook ghi nhật ký thì không."""
    own = FRAMEWORK_GUARD_RE.search(command)
    return own[0] == hook if own else "guard" in command


def advice(entries: list[tuple[object, list[str]]], hook: str) -> str:
    """Cách sửa làm được thật: install thêm hoặc đổi matcher của mục chỉ có lệnh khung; không sửa mục dự án gộp thêm lệnh
    riêng, trừ mục Bash (install thêm mục `PowerShell` bên cạnh)."""
    mixed = any(hook in c for _, cmds in entries if len(cmds) > 1 for c in cmds)
    if mixed and hook == "pre-mcp-local-guard.sh":
        return f"mục của {hook} có thêm lệnh của dự án nên install.py không sửa: tự đổi matcher mục đó thành `mcp__.*`"
    return "chạy lại install.py"


def uncovered(hooks: dict[str, Any]) -> list[str]:
    entries = list(guard_entries(hooks))
    found: dict[str, list[str]] = {}
    for tool, (label, hook) in TOOLS.items():
        if not any(covers(m, tool) and any(guards(c, hook) for c in cmds) for m, cmds in entries):
            found.setdefault(hook, []).append(label)
    return [
        f"hook guard ở PreToolUse không phủ {', '.join(labels)} — {advice(entries, hook)} (T-5823)"
        for hook, labels in found.items()
    ]


def version(text: str) -> tuple[int, ...]:
    return tuple(map(int, text.split("."))) if VERSION_RE.fullmatch(text) else ()


def version_problem(minimum: str, need: str) -> str:
    """`install.py` chỉ điền giá trị vắng hoặc rỗng, nên giá trị sai dạng hay thấp hơn mức cần thì phải sửa tay."""
    if not minimum:
        return (
            "xt.yaml `claude_min_version` chưa khai: hook của khung cần bản Claude Code tối thiểu, bản cũ hơn bỏ qua hook "
            "mà không báo — chạy lại install.py để điền (T-5823)"
        )
    fix = (
        f"sửa tay trong xt.yaml{f' thành {need} trở lên' if need else ''}: install.py giữ giá trị dự án đã đặt (T-5823)"
    )
    if not version(minimum):
        return f"xt.yaml `claude_min_version` `{minimum}` không phải X.Y.Z — {fix}"
    if version(minimum) < version(need):
        return f"xt.yaml `claude_min_version` {minimum} thấp hơn mức hook của khung cần — {fix}"
    return ""


def problems(hooks: dict[str, Any], minimum: str, need: str = "") -> list[str]:
    """Các dòng cảnh báo cho khối `hooks` của settings dự án và giá trị `claude_min_version` trong xt.yaml."""
    return [*uncovered(hooks), *filter(None, [version_problem(minimum, need)])]


def fault(base: Path) -> str:
    """Lời báo của hook guard khi hàng rào hỏng (`_lib.sh` cụt, guard thoát lúc nạp…); rỗng là lành hoặc không thử được.

    Chạy đúng hook của dự án với một lệnh PowerShell vô hại nên thử cả `pwsh_plain.py`: hook chỉ xét, không chạy lệnh. Gốc dự
    án là thư mục tạm rỗng để không ghi nhật ký của guard."""
    hook, bash = base / ".claude" / "hooks" / "pre-bash-guard.sh", shutil.which("bash")
    if not bash or not hook.is_file():
        return ""
    call = json.dumps({"tool_name": "PowerShell", "tool_input": {"command": "echo hi"}}).encode()
    env = {k: v for k, v in os.environ.items() if k not in ("XT_GUARD_POLICY", "XT_GUARD_PHASE")}
    said = ""
    with (
        contextlib.suppress(OSError, subprocess.SubprocessError),
        tempfile.TemporaryDirectory(prefix="xt-hook-") as empty,
    ):
        env["CLAUDE_PROJECT_DIR"] = empty
        r = subprocess.run([bash, str(hook)], input=call, capture_output=True, env=env, timeout=60, check=False)
        try:
            out = json.loads(r.stdout)["hookSpecificOutput"]
            said = str(out.get("permissionDecisionReason") or out.get("additionalContext"))
        # Không có JSON, hoặc JSON dạng khác: lành, hoặc thoát 2 kèm lý do ở stderr
        except (ValueError, KeyError, TypeError, AttributeError, RecursionError):
            said = r.stderr.decode("utf-8", "replace")
    return " ".join(said.split()) if "Hàng rào của khung" in said else ""


def native_windows() -> bool:
    return os.name == "nt"


def powershell_signs(base: Path) -> list[str]:
    """Chỗ trong settings dự án bật tool PowerShell: biến `SWITCH` khác 0 (`settings.local.json` đè `settings.json`), hoặc
    một luật `PowerShell` (luật có phạm vi bật lại tool dù luật `Bash(...)` đã tắt; tài liệu không nói nó có thua
    `SWITCH=0` hay không). `deny` mọi lệnh PowerShell là siết, không phải bật."""
    found: list[str] = []
    switch = ""
    for name in ("settings.json", "settings.local.json"):
        data: Any = None
        with contextlib.suppress(OSError, ValueError, RecursionError):
            data = json.loads((base / ".claude" / name).read_text(encoding="utf-8"))
        data = data if isinstance(data, dict) else {}
        env, perms = data.get("env"), data.get("permissions")
        if isinstance(env, dict) and SWITCH in env:
            value = str(env[SWITCH]).strip()
            switch = "" if value.lower() in ("", "0", "false", "no", "off") else f"{name}: env {SWITCH}={value}"
        for kind in RULE_KINDS if isinstance(perms, dict) else ():
            rules = perms.get(kind)
            for rule in rules if isinstance(rules, list) else []:
                whole = rule in ("PowerShell", "PowerShell(*)")
                if (
                    isinstance(rule, str)
                    and (whole or rule.startswith("PowerShell("))
                    and not (whole and kind == "deny")
                ):
                    found.append(f"{name}: {kind} {rule}")
    return [switch, *found] if switch else found


def powershell_advice(signs: list[str]) -> str:
    fix = (
        "Windows gốc không có sandbox nên guard là lớp duy nhất: chạy Claude Code trong WSL2, hoặc gỡ các mục đó"
        if native_windows()
        else "chỉ chạy tool này trong sandbox"
    )
    state = "đang được bật" if f": env {SWITCH}=" in signs[0] else "có thể đang được bật"
    return f"tool PowerShell {state} ({'; '.join(signs)}) — {fix} (AUD-SEC-1049)"


def doctor_powershell(runtime: ModuleType, base: Path) -> list[Any]:
    signs = powershell_signs(base)
    level = "error" if native_windows() else "warn"
    return [runtime.Finding("hook-cover", level, powershell_advice(signs))] if signs else []


def doctor(runtime: ModuleType, base: Path) -> list[Any]:
    shell = doctor_powershell(runtime, base)
    hooks = (runtime._read_json_obj(base / ".claude" / "settings.json") or {}).get("hooks")
    if not isinstance(hooks, dict):  # nhóm `hooks` của doctor đã báo lỗi
        return shell
    minimum = str(runtime._xt_keys(base).get("claude_min_version", "")).strip()
    need = str((runtime._read_json_obj(base / MANIFEST) or {}).get("claude_min_version", ""))
    return [*shell, *(runtime.Finding("hook-cover", "warn", msg) for msg in problems(hooks, minimum, need))]
