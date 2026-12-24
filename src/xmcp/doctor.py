"""`xmcp doctor`: khảo sát máy để chọn vị trí đặt hub (ADR-0001, T-002/T-003).

Chỉ đọc. Không đọc nội dung token, không gọi model, không ghi file. Mọi truy cập hệ thống đi qua `Env`
để test chạy được trên Linux bằng môi trường giả.
"""

from __future__ import annotations

import html
import json
import os
import platform
import re
import subprocess
import sys
import urllib.error
import urllib.request
from collections.abc import Callable, Mapping, Sequence
from dataclasses import asdict, dataclass, field
from pathlib import Path, PureWindowsPath

from .cad_bridge import APP_PORTS, XMCP_PORTS
from .config import environ_subset

MIN_PYTHON = (3, 13)
AI_CLIS = ("claude", "codex", "agy", "gemini", "hermes")
WIN_SKIP_PROFILES = {"public", "default", "default user", "all users", "desktop.ini"}
AUTODESK_NAME = re.compile(r"^(AutoCAD LT|AutoCAD|Revit) (\d{4})")
_EXECUTABLE = {"AutoCAD": "acad.exe", "AutoCAD LT": "acadlt.exe", "Revit": "Revit.exe"}
SUPPORTED_YEARS = frozenset(str(y) for y in range(2022, 2028))  # AutoCAD và Revit 2022–2027
OK, WARN, FAIL, INFO = "ok", "warn", "fail", "info"


@dataclass(frozen=True)
class RunResult:
    code: int
    stdout: str


@dataclass(frozen=True)
class HttpResult:
    status: int | None
    body: str = ""
    error: str = ""


@dataclass(frozen=True)
class Env:
    """Mọi thứ doctor cần từ máy; thay bằng giả lập khi test."""

    system: str
    release: str
    python: tuple[int, int, int]
    environ: Mapping[str, str] = field(repr=False, metadata={"secret": True})
    which: Callable[[str], str | None]
    run: Callable[[Sequence[str], float], RunResult | None]
    exists: Callable[[str], bool]
    listdir: Callable[[str], list[str]]
    read_text: Callable[[str], str | None]
    http_get: Callable[[str, float], HttpResult]


def _which(name: str) -> str | None:
    from shutil import which

    return which(name)


def _run(argv: Sequence[str], timeout: float) -> RunResult | None:
    from shutil import which

    # Windows: CreateProcess không tự thêm .cmd/.bat (codex, gemini cài qua npm là .cmd) → phân giải qua PATHEXT.
    resolved = which(argv[0]) or argv[0]
    try:
        done = subprocess.run(  # noqa: S603 - argv cố định, không qua shell
            [resolved, *argv[1:]], capture_output=True, timeout=timeout, check=False
        )
    except (OSError, subprocess.SubprocessError):
        return None
    return RunResult(done.returncode, _decode(done.stdout or done.stderr or b"").strip())


def _decode(raw: bytes) -> str:
    """Công cụ của Windows như schtasks ghi theo bảng mã của máy, không phải UTF-8."""
    try:
        text = raw.decode("utf-8")
    except UnicodeDecodeError:
        text = raw.decode("oem" if os.name == "nt" else "latin-1", "replace")
    return text.replace("\r\n", "\n")


def _listdir(path: str) -> list[str]:
    try:
        return sorted(os.listdir(path))
    except OSError:
        return []


def _read_text(path: str) -> str | None:
    try:
        return Path(path).read_text(encoding="utf-8", errors="replace")
    except OSError:
        return None


def _http_get(url: str, timeout: float) -> HttpResult:
    # Không dùng proxy hệ thống, không theo redirect: đây là gọi loopback.
    class _NoRedirect(urllib.request.HTTPRedirectHandler):
        def redirect_request(self, *args: object, **kwargs: object) -> None:
            return None

    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}), _NoRedirect)
    try:
        with opener.open(url, timeout=timeout) as resp:  # noqa: S310 - URL do doctor dựng, http loopback/LAN
            return HttpResult(resp.status, resp.read(4096).decode("utf-8", "replace"))
    except urllib.error.HTTPError as exc:
        with exc:
            return HttpResult(exc.code, error=f"HTTP {exc.code}")
    except (urllib.error.URLError, OSError, ValueError) as exc:
        reason = getattr(exc, "reason", exc)
        return HttpResult(None, error=type(reason).__name__)


def real_env() -> Env:
    return Env(
        system=platform.system(),
        release=platform.release(),
        python=(sys.version_info[0], sys.version_info[1], sys.version_info[2]),
        environ=environ_subset(
            ("WSL_DISTRO_NAME", "USERPROFILE", "APPDATA", "ProgramFiles", "XMCP_WIN_USER")
        ),
        which=_which,
        run=_run,
        exists=os.path.exists,
        listdir=_listdir,
        read_text=_read_text,
        http_get=_http_get,
    )


@dataclass
class Check:
    id: str
    status: str
    title: str
    detail: str = ""


@dataclass
class Report:
    host: str
    checks: list[Check] = field(default_factory=list)
    suggestion: dict[str, str] = field(default_factory=dict)

    def add(self, id: str, status: str, title: str, detail: str = "") -> None:
        self.checks.append(Check(id, status, title, detail))

    @property
    def failed(self) -> bool:
        return any(c.status == FAIL for c in self.checks)

    def to_json(self) -> str:
        data = {
            "schema": 1,
            "host": self.host,
            "checks": [asdict(c) for c in self.checks],
            "suggestion": self.suggestion,
        }
        return json.dumps(data, ensure_ascii=False, indent=2)

    def to_text(self) -> str:
        mark = {OK: "✓", WARN: "⚠", FAIL: "✗", INFO: "·"}
        lines = [f"xmcp doctor — máy: {self.host}"]
        for c in self.checks:
            suffix = f" — {c.detail}" if c.detail else ""
            lines.append(f"{mark[c.status]} [{c.id}] {c.title}{suffix}")
        if self.suggestion:
            lines.append("")
            lines.append(f"Gợi ý vị trí hub: {self.suggestion['option']} — {self.suggestion['reason']}")
            lines.append("(Chỉ là gợi ý. Quyết định ghi ở docs/adr/0001-vi-tri-hub.md, việc T-003.)")
        counts = {s: sum(1 for c in self.checks if c.status == s) for s in (OK, WARN, FAIL)}
        lines.append(f"{counts[OK]} đạt · {counts[WARN]} cảnh báo · {counts[FAIL]} lỗi")
        return "\n".join(lines)


def detect_host(env: Env) -> str:
    system = env.system.lower()
    if system == "windows":
        return "windows"
    if system == "darwin":
        return "macos"
    if system == "linux":
        proc = (env.read_text("/proc/version") or "").lower()
        if env.environ.get("WSL_DISTRO_NAME") or "microsoft" in proc:
            return "wsl"
        return "linux"
    return system or "unknown"


def _version_of(env: Env, exe: str, timeout: float) -> str:
    res = env.run([exe, "--version"], timeout)
    if res is None:
        return "không chạy được --version"
    first = res.stdout.splitlines()[0] if res.stdout else ""
    return first[:80] if res.code == 0 else f"--version thoát {res.code}"


def _check_python(env: Env, rep: Report) -> None:
    ver = ".".join(map(str, env.python))
    if env.python[:2] >= MIN_PYTHON:
        rep.add("python", OK, f"Python {ver}")
    else:
        need = ".".join(map(str, MIN_PYTHON))
        rep.add("python", FAIL, f"Python {ver}", f"cần ≥ {need}")


def _check_git(env: Env, rep: Report, timeout: float) -> None:
    if not env.which("git"):
        rep.add("git", FAIL, "git", "không có trong PATH; bộ đọc repo cần git")
        return
    rep.add("git", OK, _version_of(env, "git", timeout))


def _check_clis(env: Env, rep: Report, timeout: float) -> None:
    found = []
    for name in AI_CLIS:
        if env.which(name):
            found.append(f"{name} ({_version_of(env, name, timeout)})")
    if found:
        rep.add("ai-cli", INFO, "AI CLI trong PATH của môi trường này", "; ".join(found))
    else:
        rep.add("ai-cli", WARN, "Không thấy AI CLI nào trong PATH", f"đã tìm: {', '.join(AI_CLIS)}")


def _windows_profile(env: Env, host: str) -> tuple[str | None, str]:
    """Trả (thư mục hồ sơ người dùng Windows, ghi chú). Từ WSL suy ra qua /mnt/c/Users."""
    if host == "windows":
        home = env.environ.get("USERPROFILE")
        return (home, "") if home else (None, "thiếu USERPROFILE")
    users = "/mnt/c/Users"
    names = [n for n in env.listdir(users) if n.lower() not in WIN_SKIP_PROFILES]
    if len(names) == 1:
        return f"{users}/{names[0]}", ""
    if not names:
        return None, "không đọc được /mnt/c/Users (ổ C: chưa mount?)"
    return None, f"nhiều hồ sơ Windows: {', '.join(names)}; đặt XMCP_WIN_USER để chọn"


def _win_paths(env: Env, host: str) -> tuple[str | None, str | None, str]:
    """(AppData\\Roaming, Program Files\\Autodesk, ghi chú)."""
    if host == "windows":
        appdata = env.environ.get("APPDATA")
        pf = env.environ.get("ProgramFiles", r"C:\Program Files")
        return appdata, os.path.join(pf, "Autodesk"), ""
    override = env.environ.get("XMCP_WIN_USER")
    profile: str | None
    if override:
        profile, note = f"/mnt/c/Users/{override}", ""
    else:
        profile, note = _windows_profile(env, host)
    appdata = f"{profile}/AppData/Roaming" if profile else None
    return appdata, "/mnt/c/Program Files/Autodesk", note


def _check_autodesk(env: Env, rep: Report, host: str) -> dict[str, bool]:
    """Trả {'revit': bool, 'autocad': bool}: có bản cài đầy đủ (không tính LT)."""
    have = {"revit": False, "autocad": False}
    if host not in ("windows", "wsl"):
        rep.add("autodesk", INFO, "Autodesk", "chỉ khảo sát được trên Windows hoặc WSL")
        return have
    appdata, adsk, note = _win_paths(env, host)
    if adsk is None or not env.exists(adsk):
        rep.add("autodesk", WARN, "Không thấy thư mục Autodesk", f"{adsk or 'không dò được'} {note}".strip())
        return have
    versions: dict[str, list[str]] = {}
    for entry in env.listdir(adsk):
        m = AUTODESK_NAME.match(entry)
        # Thư mục còn sót (log, lsp…) sau khi gỡ không tính là đã cài: phải có tệp chạy được.
        if m and env.exists(f"{adsk}/{entry}/{_EXECUTABLE[m.group(1)]}"):
            versions.setdefault(m.group(1), []).append(m.group(2))
    if not versions:
        rep.add("autodesk", WARN, "Không thấy AutoCAD hay Revit", adsk)
        return have
    for product, years in sorted(versions.items()):
        key = "revit" if product == "Revit" else "autocad"
        status = INFO
        extra = ""
        if product == "AutoCAD LT":
            extra = " (LT không có đường plugin .NET; ngoài phạm vi)"
        else:
            have[key] = True
        if product in ("Revit", "AutoCAD") and not SUPPORTED_YEARS & set(years):
            status, extra = (
                WARN,
                f" (Dhcb-Tools hỗ trợ {product} {min(SUPPORTED_YEARS)}–{max(SUPPORTED_YEARS)})",
            )
        ident = "autocad-lt" if product == "AutoCAD LT" else key
        rep.add(f"autodesk-{ident}", status, f"{product}: {', '.join(sorted(years))}", extra.strip())
    if appdata:
        _check_dhcb_install(env, rep, appdata)
    return have


def _check_dhcb_install(env: Env, rep: Report, appdata: str) -> None:
    bundle = f"{appdata}/Autodesk/ApplicationPlugins/DhcbTools.bundle"
    acad_years = sorted(n for n in env.listdir(f"{bundle}/Contents") if n in SUPPORTED_YEARS)
    revit_years = sorted(
        y
        for y in SUPPORTED_YEARS
        if any("dhcb" in n.lower() for n in env.listdir(f"{appdata}/Autodesk/Revit/Addins/{y}"))
    )
    own = env.exists(f"{appdata}/Autodesk/ApplicationPlugins/XmcpBridge.bundle")
    rep.add(
        "xmcp-addin", OK if own else INFO, "Add-in X-MCP cho AutoCAD: " + ("đã cài" if own else "chưa cài")
    )
    parts = [
        "AutoCAD bundle: "
        + (", ".join(acad_years) if acad_years else "có" if env.exists(bundle) else "không"),
        "Revit add-in: " + (", ".join(revit_years) if revit_years else "không"),
    ]
    token = f"{appdata}/DHCB/bridge-token.txt"
    parts.append("file token bridge: " + ("có" if env.exists(token) else "chưa có"))
    status = OK if env.exists(bundle) or revit_years else WARN
    rep.add("dhcb-install", status, "Dhcb-Tools đã cài", "; ".join(parts))


def _bridge_hosts(env: Env, host: str, timeout: float) -> list[str]:
    hosts = ["127.0.0.1"]
    if host == "wsl":
        route = env.run(["ip", "route", "show", "default"], timeout)
        if route:
            m = re.search(r"default via (\d+\.\d+\.\d+\.\d+)", route.stdout)
            if m and m.group(1) not in hosts:
                hosts.append(m.group(1))
    return hosts


def _parse_health(body: str) -> str:
    try:
        data = json.loads(body)
    except ValueError:
        return "phản hồi không phải JSON"
    if not isinstance(data, dict):
        return "phản hồi không đúng dạng"
    return f"app={data.get('app', '?')} version={data.get('version', '?')} status={data.get('status', '?')}"


def _check_bridges(env: Env, rep: Report, host: str, timeout: float) -> dict[str, str]:
    """Thử `GET /health` (không cần token). Trả {app: host_ip đã tới được}."""
    reached: dict[str, str] = {}
    if host not in ("windows", "wsl"):
        rep.add("bridge", INFO, "Bridge CAD", "bỏ qua: không ở Windows hoặc WSL")
        return reached
    for app, port in sorted(APP_PORTS.items(), reverse=True):
        outcomes = []
        # Add-in riêng của X-MCP trước, Dhcb-Tools sau, đúng thứ tự hub chọn.
        ports = [p for p in (XMCP_PORTS.get(app), port) if p]
        for ip, port in ((ip, p) for p in ports for ip in _bridge_hosts(env, host, timeout)):
            res = env.http_get(f"http://{ip}:{port}/health", timeout)
            if res.status == 200:
                reached[app] = ip
                outcomes.append(f"{ip}:{port} → {_parse_health(res.body)}")
            else:
                outcomes.append(f"{ip}:{port} → {res.error or f'HTTP {res.status}'}")
        if app in reached:
            rep.add(f"bridge-{app}", OK, f"Bridge {app} trả lời", "; ".join(outcomes))
        else:
            rep.add(f"bridge-{app}", WARN, f"Bridge {app} chưa tới được", "; ".join(outcomes))
    return reached


def _check_wsl_network(env: Env, rep: Report, timeout: float) -> str:
    res = env.run(["wslinfo", "--networking-mode"], timeout)
    mode = res.stdout.strip().lower() if res and res.code == 0 and res.stdout else ""
    if mode:
        rep.add("wsl-network", INFO, f"Chế độ mạng WSL: {mode}")
        return mode
    rep.add(
        "wsl-network",
        WARN,
        "Không đọc được chế độ mạng WSL",
        "lệnh `wslinfo --networking-mode` không có hoặc lỗi",
    )
    return "unknown"


def _check_windows_python(env: Env, rep: Report, timeout: float) -> bool:
    if not env.which("python.exe"):
        rep.add("win-python", WARN, "WSL không gọi được python.exe của Windows", "phương án A cần nó")
        return False
    ver = _version_of(env, "python.exe", timeout)
    rep.add("win-python", INFO, f"python.exe của Windows: {ver}")
    return True


def _check_ai_launch(env: Env, rep: Report, host: str) -> None:
    appdata, _, _ = _win_paths(env, host)
    if not appdata:
        rep.add("ai-launch", INFO, "X-Launch", "không dò được AppData của Windows")
        return
    path = f"{appdata}/AI-Launch/config.json"  # tên cũ của X-Launch
    text = env.read_text(path)
    if text is None:
        rep.add("ai-launch", INFO, "X-Launch chưa có config.json", "sổ repo sẽ phải thêm tay (T-012)")
        return
    try:
        data = json.loads(text)
        count = len(data.get("projects", [])) if isinstance(data, dict) else 0
    except (ValueError, TypeError, RecursionError):  # `projects` có thể là số hay null
        rep.add("ai-launch", WARN, "X-Launch config.json không đọc được")
        return
    rep.add("ai-launch", OK, f"X-Launch có {count} dự án", "T-012 nhập được file này")


def _check_hub_task(env: Env, rep: Report, timeout: float) -> None:
    """Tác vụ XMCP-Hub chạy từ bản nào. Khác bản đang gọi lệnh thì các sửa mới chưa tới AI đang dùng hub."""
    task = env.run(["schtasks", "/Query", "/TN", "XMCP-Hub", "/XML"], timeout)
    if task is None or task.code:
        rep.add("hub-task", INFO, "Chưa đăng ký tác vụ XMCP-Hub", "hub chỉ chạy khi gọi `xmcp serve`")
        return
    found = re.search(r'([^">]+chay_hub\.pyw)', html.unescape(task.stdout.replace("\0", "")))
    if not found or re.search("[?\ufffd]", found[1]):  # chữ có dấu mà bảng mã của máy không ghi được
        rep.add("hub-task", INFO, "Không đọc được đường dẫn của tác vụ XMCP-Hub", "xem trong Task Scheduler")
        return
    script = PureWindowsPath(found[1])
    base = script.parent.parent if script.parent.name.lower() == "scripts" else script.parent
    same = PureWindowsPath(__file__).is_relative_to(base)
    rep.add(
        "hub-task",
        OK if same else WARN,
        "Tác vụ XMCP-Hub chạy " + ("cùng bản này" if same else "một bản khác"),
        "" if same else f"{base}; các sửa ở bản này chưa có tác dụng với hub đang chạy",
    )


def suggest(host: str, reached: dict[str, str], wsl_mode: str, have_win_python: bool) -> dict[str, str]:
    if host == "windows":
        return {
            "option": "C (hub chạy trên Windows)",
            "reason": "doctor chạy trên Windows; nếu AI CLI chạy trong WSL thì cần chế độ mạng mirrored hoặc chạy lại doctor trong WSL",
        }
    if host == "wsl":
        if wsl_mode == "mirrored" and reached:
            return {
                "option": "B (hub trong WSL, gọi thẳng bridge)",
                "reason": "mạng mirrored và bridge tới được qua 127.0.0.1",
            }
        if have_win_python:
            return {
                "option": "A (hub trong WSL, bộ nối CAD chạy bằng python.exe)",
                "reason": "bridge chỉ nghe loopback phía Windows nên WSL NAT không gọi thẳng được; python.exe đi qua interop",
            }
        return {"option": "chưa chọn được", "reason": "WSL không có python.exe và chưa thấy mạng mirrored"}
    return {
        "option": "chỉ hub (không CAD)",
        "reason": f"{host} không chạy được AutoCAD/Revit; dùng cho giai đoạn 1",
    }


def run_doctor(env: Env | None = None, timeout: float = 3.0) -> Report:
    env = env or real_env()
    host = detect_host(env)
    rep = Report(host=host)
    _check_python(env, rep)
    _check_git(env, rep, timeout)
    _check_clis(env, rep, timeout)
    wsl_mode = "n/a"
    have_win_python = False
    if host == "wsl":
        wsl_mode = _check_wsl_network(env, rep, timeout)
        have_win_python = _check_windows_python(env, rep, timeout)
        _, _, note = _win_paths(env, host)
        if note:
            rep.add("win-profile", WARN, "Không chọn được hồ sơ Windows", note)
    have = _check_autodesk(env, rep, host)
    reached = _check_bridges(env, rep, host, timeout)
    if host == "windows":
        _check_hub_task(env, rep, timeout)
    if host in ("windows", "wsl"):
        _check_ai_launch(env, rep, host)
        if not any(have.values()) and not reached:
            rep.add(
                "cad",
                WARN,
                "Chưa có AutoCAD/Revit nào dùng được",
                "giai đoạn 2 chỉ chạy với bridge giả cho tới khi có",
            )
    rep.suggestion = suggest(host, reached, wsl_mode, have_win_python)
    return rep
