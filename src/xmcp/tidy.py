"""Dọn rác bản vẽ hàng loạt, nền, nhẹ máy: chỉ trong thư mục được cho phép, sao lưu trước, nhường tài nguyên khi máy bận.

Mỗi file DWG: sao lưu → chạy `accoreconsole` (AutoCAD không giao diện) với script `-PURGE` nhiều lượt rồi `QSAVE` → kiểm lại; hỏng
thì khôi phục từ bản sao lưu. Từng file một (không song song), tiến trình con ưu tiên thấp, và trước mỗi file đợi CPU/RAM rảnh.

An toàn:
- Chỉ đụng thư mục đã `xmcp tidy allow` (danh sách nằm ở thư mục dữ liệu của hub). Không nhận ổ đĩa gốc hay thư mục cá nhân.
- Mặc định chỉ liệt kê (dry-run); phải `--apply` mới ghi.
- Bỏ file đang mở (có `.dwl`/`.dwl2` cạnh nó), file chỉ đọc, liên kết tượng trưng, mọi thứ trong `_xmcp-backup`.
- Định dạng DWG (6 byte đầu) đổi sau khi lưu thì khôi phục: không âm thầm nâng định dạng của file người khác dùng.
"""

from __future__ import annotations

import json
import os
import shutil
import subprocess
import sys
import tempfile
import time
from collections.abc import Callable, Iterator, Mapping
from dataclasses import dataclass
from datetime import datetime
from pathlib import Path

from .config import data_dir

BACKUP_DIR = "_xmcp-backup"
DEFAULT_MAX_CPU = 60.0
DEFAULT_MAX_MEM = 85.0
DEFAULT_PASSES = 4
DEFAULT_TIMEOUT = 900
ENV_ACCORE = "XMCP_ACCORE"


class TidyError(ValueError):
    """Lỗi cấu hình hoặc môi trường của lệnh dọn rác."""


# ------------------------------------------------------------------------------------------------ thư mục được phép


def config_path() -> Path:
    return data_dir() / "tidy.json"


def load_roots() -> list[Path]:
    path = config_path()
    if not path.exists():
        return []
    try:
        raw = json.loads(path.read_text(encoding="utf-8"))
        return [Path(p) for p in raw["allowed_roots"] if isinstance(p, str)]
    except (ValueError, KeyError, TypeError, OSError) as exc:
        raise TidyError(f"không đọc được {path}: {exc}") from exc


def _save_roots(roots: list[Path]) -> None:
    path = config_path()
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(
        json.dumps({"allowed_roots": [str(r) for r in roots]}, ensure_ascii=False, indent=2), encoding="utf-8"
    )


def _too_broad(path: Path) -> bool:
    """Ổ đĩa gốc hoặc thư mục cá nhân: dọn cả thứ không phải bản vẽ dự án. Từ chối."""
    return path == Path(path.anchor) or path == Path.home().resolve()


def allow(directory: str | Path) -> Path:
    root = Path(directory).expanduser().resolve()
    if not root.is_dir():
        raise TidyError(f"không phải thư mục: {root}")
    if _too_broad(root):
        raise TidyError(f"quá rộng, chọn thư mục dự án cụ thể: {root}")
    roots = load_roots()
    if root not in roots:
        _save_roots([*roots, root])
    return root


def forget(directory: str | Path) -> bool:
    root = Path(directory).expanduser().resolve()
    roots = load_roots()
    if root not in roots:
        return False
    _save_roots([r for r in roots if r != root])
    return True


def discover(roots: list[Path]) -> Iterator[Path]:
    """Mọi DWG dọn được trong các thư mục được phép, theo thứ tự tên (ổn định). Bỏ file đang mở, chỉ đọc, liên kết, bản sao lưu."""
    for root in roots:
        for current, dirs, files in os.walk(root, followlinks=False):
            dirs[:] = sorted(d for d in dirs if d != BACKUP_DIR and not Path(current, d).is_symlink())
            names = set(files)
            for name in sorted(files):
                if not name.lower().endswith(".dwg"):
                    continue
                path = Path(current, name)
                if (
                    path.is_symlink()
                    or any(
                        n.lower() in {name.lower()[:-4] + ".dwl", name.lower()[:-4] + ".dwl2"} for n in names
                    )
                    or not os.access(path, os.W_OK)
                ):
                    continue
                yield path


# ------------------------------------------------------------------------------------------------ tải máy


@dataclass(frozen=True)
class Load:
    cpu: float  # % CPU cả máy trong khoảng lấy mẫu
    mem: float  # % RAM đang dùng


def read_load(sample: float = 1.0) -> Load:  # pragma: no cover - cần Windows thật
    """CPU và RAM cả máy bằng API hệ thống (không thêm phụ thuộc)."""
    import ctypes

    class FileTime(ctypes.Structure):
        _fields_ = [("lo", ctypes.c_uint32), ("hi", ctypes.c_uint32)]

    class MemStatus(ctypes.Structure):
        _fields_ = [
            ("length", ctypes.c_uint32),
            ("load", ctypes.c_uint32),
            ("total_phys", ctypes.c_uint64),
            ("avail_phys", ctypes.c_uint64),
            ("total_page", ctypes.c_uint64),
            ("avail_page", ctypes.c_uint64),
            ("total_virtual", ctypes.c_uint64),
            ("avail_virtual", ctypes.c_uint64),
            ("avail_ext", ctypes.c_uint64),
        ]

    kernel32 = getattr(
        getattr(ctypes, "windll", None), "kernel32", None
    )  # getattr: một mã cho cả Windows và Linux, mypy không đòi ignore
    if kernel32 is None:
        loadavg = getattr(os, "getloadavg")  # noqa: B009 - chỉ có trên Unix
        return Load(cpu=min(100.0, loadavg()[0] / (os.cpu_count() or 1) * 100.0), mem=0.0)

    def times() -> tuple[int, int, int]:
        idle, kernel, user = FileTime(), FileTime(), FileTime()
        kernel32.GetSystemTimes(ctypes.byref(idle), ctypes.byref(kernel), ctypes.byref(user))
        a, b, c = ((t.hi << 32) | t.lo for t in (idle, kernel, user))
        return a, b, c

    i0, k0, u0 = times()
    time.sleep(sample)
    i1, k1, u1 = times()
    total = (k1 - k0) + (u1 - u0)  # kernel đã gồm thời gian nhàn rỗi
    cpu = 0.0 if total <= 0 else 100.0 * (1 - (i1 - i0) / total)
    status = MemStatus()
    status.length = ctypes.sizeof(MemStatus)
    kernel32.GlobalMemoryStatusEx(ctypes.byref(status))
    return Load(cpu=max(0.0, min(100.0, cpu)), mem=float(status.load))


def wait_until_idle(
    max_cpu: float,
    max_mem: float,
    *,
    read: Callable[[], Load] = read_load,
    sleep: Callable[[float], None] = time.sleep,
    clock: Callable[[], float] = time.monotonic,
    retry: float = 30.0,
    give_up: float = 1800.0,
) -> bool:
    """Đợi tới khi CPU và RAM dưới ngưỡng; quá `give_up` giây vẫn bận thì False (không giành tài nguyên của người đang làm việc)."""
    start = clock()
    while True:
        load = read()
        if load.cpu <= max_cpu and load.mem <= max_mem:
            return True
        if clock() - start >= give_up:
            return False
        sleep(retry)


# ------------------------------------------------------------------------------------------------ accoreconsole


def find_accore(env: Mapping[str, str] | None = None, *, root: Path | None = None) -> Path:
    env = os.environ if env is None else env
    override = env.get(ENV_ACCORE)
    if override:
        path = Path(override)
        if not path.is_file():
            raise TidyError(f"{ENV_ACCORE} không trỏ tới file: {path}")
        return path
    base = root or Path(env.get("ProgramFiles", r"C:\Program Files")) / "Autodesk"
    found = sorted(base.glob("AutoCAD *\\accoreconsole.exe")) if base.is_dir() else []
    if not found:
        raise TidyError(
            f"không thấy accoreconsole.exe (AutoCAD cài chưa?); đặt đường dẫn vào biến {ENV_ACCORE}"
        )
    return found[-1]  # bản mới nhất theo tên thư mục


def script_text(passes: int) -> str:
    """Script `-PURGE` lặp `passes` lượt (thứ chỉ hết dùng sau lượt trước được dọn ở lượt sau), rồi lưu và thoát."""
    purge = "-PURGE\nAll\n*\nN\n-PURGE\nRegapps\n*\nN\n"
    return purge * max(1, passes) + "QSAVE\nQUIT\n"


Runner = Callable[[Path], bool]


def make_runner(accore: Path, passes: int, timeout: int) -> Runner:
    """Hàm chạy một file: accoreconsole ưu tiên thấp, không cửa sổ; quá hạn thì giết CHÍNH tiến trình đã mở."""
    below_normal = 0x00004000
    no_window = 0x08000000

    def run(dwg: Path) -> bool:
        with tempfile.TemporaryDirectory(prefix="xmcp-tidy-") as tmp:
            script = Path(tmp, "don.scr")
            script.write_text(script_text(passes), encoding="ascii")
            flags = (below_normal | no_window) if os.name == "nt" else 0
            try:
                done = subprocess.run(  # noqa: S603 - lệnh dựng từ đường dẫn đã kiểm, không qua shell
                    [str(accore), "/i", str(dwg), "/s", str(script), "/l", "en-US"],
                    stdin=subprocess.DEVNULL,
                    stdout=subprocess.DEVNULL,
                    stderr=subprocess.DEVNULL,
                    timeout=timeout,
                    creationflags=flags,
                    check=False,
                )
            except subprocess.TimeoutExpired:
                return False
            return done.returncode == 0

    return run


# ------------------------------------------------------------------------------------------------ xử lý một file


@dataclass(frozen=True)
class Result:
    path: Path
    status: str  # liệt-kê | đã-dọn | không-đổi | đã-khôi-phục | bỏ-qua | dừng-máy-bận
    before: int = 0
    after: int = 0
    note: str = ""


def dwg_version(path: Path) -> bytes:
    with path.open("rb") as handle:
        return handle.read(6)


def tidy_file(path: Path, runner: Runner, *, now: datetime | None = None) -> Result:
    before = path.stat().st_size
    version = dwg_version(path)
    if not version.startswith(b"AC"):
        return Result(path, "bỏ-qua", before, before, "không phải DWG hợp lệ")
    backup_dir = path.parent / BACKUP_DIR
    if shutil.disk_usage(path.parent).free < before * 2 + 50_000_000:
        return Result(path, "bỏ-qua", before, before, "không đủ chỗ trống để sao lưu")
    backup_dir.mkdir(exist_ok=True)
    stamp = (now or datetime.now()).strftime("%Y%m%d-%H%M%S")
    backup = backup_dir / f"{path.stem}.{stamp}.dwg"
    shutil.copy2(path, backup)

    def restore(why: str) -> Result:
        shutil.copy2(backup, path)
        return Result(
            path, "đã-khôi-phục", before, before, f"{why}; đã trả lại bản gốc, bản sao lưu: {backup}"
        )

    try:
        ok = runner(path)
    except OSError as exc:
        return restore(f"không chạy được AutoCAD: {exc}")
    if not ok:
        return restore("accoreconsole lỗi hoặc quá hạn")
    if not path.exists() or path.stat().st_size == 0:
        return restore("file sau khi lưu rỗng hoặc mất")
    if dwg_version(path) != version:
        return restore("định dạng DWG đã đổi sau khi lưu")
    after = path.stat().st_size
    if path.read_bytes() == backup.read_bytes():
        backup.unlink()  # không đổi gì thì không giữ bản sao lưu thừa
        return Result(path, "không-đổi", before, after)
    return Result(path, "đã-dọn", before, after, f"bản sao lưu: {backup}")


def run_all(
    roots: list[Path],
    *,
    apply: bool,
    runner: Runner | None,
    max_cpu: float = DEFAULT_MAX_CPU,
    max_mem: float = DEFAULT_MAX_MEM,
    idle: Callable[[float, float], bool] = wait_until_idle,
    report: Callable[[Result], None] = lambda r: None,
) -> list[Result]:
    results: list[Result] = []
    for path in discover(roots):
        if not apply or runner is None:
            result = Result(path, "liệt-kê", path.stat().st_size)
        elif not idle(max_cpu, max_mem):
            result = Result(
                path, "dừng-máy-bận", note="máy bận quá lâu; dừng để không giành tài nguyên, chạy lại sau"
            )
            results.append(result)
            report(result)
            break
        else:
            result = tidy_file(path, runner)
        results.append(result)
        report(result)
    return results


def render(result: Result) -> str:
    size = f"{result.before / 1e6:.1f} MB" + (
        f" → {result.after / 1e6:.1f} MB" if result.status in ("đã-dọn", "không-đổi") else ""
    )
    note = f" ({result.note})" if result.note else ""
    return f"[{result.status}] {result.path} · {size}{note}"


def main_run(apply: bool, max_cpu: float, max_mem: float, passes: int, timeout: int) -> int:
    roots = load_roots()
    if not roots:
        print("chưa có thư mục nào được phép: chạy `xmcp tidy allow <thư mục>` trước", file=sys.stderr)
        return 2
    runner = make_runner(find_accore(), passes, timeout) if apply else None
    results = run_all(
        roots,
        apply=apply,
        runner=runner,
        max_cpu=max_cpu,
        max_mem=max_mem,
        report=lambda r: print(render(r), flush=True),
    )
    cleaned = sum(1 for r in results if r.status == "đã-dọn")
    saved = sum(r.before - r.after for r in results if r.status == "đã-dọn")
    mode = "" if apply else " (chỉ liệt kê; thêm --apply để dọn thật)"
    print(f"{len(results)} file xét, {cleaned} đã dọn, giảm {saved / 1e6:.1f} MB{mode}")
    return 1 if any(r.status in ("đã-khôi-phục", "dừng-máy-bận") for r in results) else 0
