"""Giám sát hub X-MCP chạy ngầm hoàn toàn (không cửa sổ): tác vụ XMCP-Hub chạy file này bằng pythonw.exe.

Hub chết thì dựng lại sau 5 giây; chết ngay lúc khởi động thì giãn dần tới 5 phút. Log: %LOCALAPPDATA%\\xmcp\\hub.log (cắt khi > 5 MB). Không đọc, không in token.
"""

from __future__ import annotations

import os
import subprocess
import time
from pathlib import Path

CREATE_NO_WINDOW = 0x08000000
MAX_LOG = 5 * 1024 * 1024

def _kill_on_close_job() -> int:
    """Job Object có cờ KILL_ON_JOB_CLOSE: bộ giám sát chết (tác vụ bị dừng) thì hub con chết theo, không mồ côi giữ cổng."""
    import ctypes
    from ctypes import wintypes

    class Basic(ctypes.Structure):
        _fields_ = [
            ("PerProcessUserTimeLimit", ctypes.c_int64),
            ("PerJobUserTimeLimit", ctypes.c_int64),
            ("LimitFlags", wintypes.DWORD),
            ("MinimumWorkingSetSize", ctypes.c_size_t),
            ("MaximumWorkingSetSize", ctypes.c_size_t),
            ("ActiveProcessLimit", wintypes.DWORD),
            ("Affinity", ctypes.c_size_t),
            ("PriorityClass", wintypes.DWORD),
            ("SchedulingClass", wintypes.DWORD),
        ]

    class IoCounters(ctypes.Structure):
        _fields_ = [(n, ctypes.c_uint64) for n in ("a", "b", "c", "d", "e", "f")]

    class Extended(ctypes.Structure):
        _fields_ = [
            ("Basic", Basic),
            ("Io", IoCounters),
            ("ProcessMemoryLimit", ctypes.c_size_t),
            ("JobMemoryLimit", ctypes.c_size_t),
            ("PeakProcessMemoryUsed", ctypes.c_size_t),
            ("PeakJobMemoryUsed", ctypes.c_size_t),
        ]

    k32 = ctypes.WinDLL("kernel32", use_last_error=True)
    k32.CreateJobObjectW.restype = wintypes.HANDLE
    job = k32.CreateJobObjectW(None, None)
    info = Extended()
    info.Basic.LimitFlags = 0x2000  # JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
    k32.SetInformationJobObject(job, 9, ctypes.byref(info), ctypes.sizeof(info))  # 9 = ExtendedLimitInformation
    return int(job)


def _assign(job: int, child: subprocess.Popen[bytes]) -> None:
    import ctypes
    from ctypes import wintypes

    k32 = ctypes.WinDLL("kernel32", use_last_error=True)
    k32.AssignProcessToJobObject.argtypes = [wintypes.HANDLE, wintypes.HANDLE]
    k32.AssignProcessToJobObject(job, int(child._handle))  # type: ignore[attr-defined]


here = Path(__file__).resolve().parent
# Bản cài một file: python nhúng nằm cạnh file này. Chạy từ repo: .venv ở thư mục cha của scripts/.
embedded = here / "python" / "python.exe"
python = embedded if embedded.exists() else here.parent / ".venv" / "Scripts" / "python.exe"
repo = here if embedded.exists() else here.parent
JOB = _kill_on_close_job()
log_dir = Path(os.environ["LOCALAPPDATA"]) / "xmcp"
log_dir.mkdir(parents=True, exist_ok=True)
log = log_dir / "hub.log"

wait = 5
while True:
    if log.exists() and log.stat().st_size > MAX_LOG:
        log.replace(log.with_name("hub.log.old"))
    with log.open("ab") as out:
        started = time.monotonic()
        child = subprocess.Popen(
            [str(python), "-m", "xmcp", "serve"],
            cwd=repo,
            stdin=subprocess.DEVNULL,
            stdout=out,
            stderr=subprocess.STDOUT,
            creationflags=CREATE_NO_WINDOW,
        )
        _assign(JOB, child)
        child.wait()
    wait = 5 if time.monotonic() - started > 60 else min(wait * 2, 300)
    time.sleep(wait)
