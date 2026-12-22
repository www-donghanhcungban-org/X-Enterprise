"""Run the Python gate locally. Keep optional launcher packages outside the hub runtime."""

import argparse
import os
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
BIN = ROOT / ".venv" / ("Scripts" if os.name == "nt" else "bin")
PY = BIN / ("python.exe" if os.name == "nt" else "python")


def run(*args: str | Path, env: dict[str, str] | None = None) -> None:
    print("+", *args, flush=True)
    subprocess.run(args, cwd=ROOT, check=True, env=env)  # noqa: S603 - fixed project checks


def framework(task: str | None, record: str | None = None) -> None:
    """Use Git for Windows' Bash with Windows Python, without modifying the user's PATH."""
    env = os.environ.copy()
    shell = "bash"
    if os.name == "nt":
        git = shutil.which("git.exe")
        if not git:
            raise SystemExit("Git for Windows is required")
        bash = Path(git).resolve().parents[1] / "bin" / "bash.exe"
        if not bash.is_file():
            raise SystemExit("Cannot locate Git Bash beside git.exe")
        shell = str(bash)
        env["PATH"] = str(bash.parent) + os.pathsep + env["PATH"]
        env["XT_FRAMEWORK_PYTHON"] = Path(sys.executable).as_posix()
    if record:
        command = {
            "T-091": ["python", "scripts/check_project.py", "--extras-only"],
            "T-092": [
                "python",
                ".xtemplates/scripts/xt.py",
                "audit",
                "check",
                "docs/ops/AUDIT-STATUS.md",
                "--strict",
            ],
        }[record]
        run(
            sys.executable,
            ".xtemplates/scripts/xt.py",
            "loop",
            "record",
            "--task",
            record,
            "--",
            *command,
            env=env,
        )
    elif task == "verify":
        run(sys.executable, ".xtemplates/scripts/xt.py", "loop", "verify", "--all", env=env)
    elif task == "doctor":
        run(sys.executable, ".xtemplates/scripts/xt.py", "doctor", env=env)
    else:
        run(shell, ".xtemplates/scripts/dev-task.sh", "gate-fast", env=env)


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--framework", choices=["doctor", "gate-fast", "verify"])
    parser.add_argument("--record", choices=["T-091", "T-092"], help="Run a Windows 0.5.0 PLAN gate")
    parser.add_argument("--extras-only", action="store_true", help="Only launcher and Office checks")
    parser.add_argument("--desktop", action="store_true", help="Rebuild and smoke-test Windows AI-Launch")
    args = parser.parse_args()
    if args.framework or args.record:
        if args.desktop or args.extras_only or (args.record and args.framework):
            parser.error("--framework runs separately")
        framework(args.framework, args.record)
        return
    if not args.extras_only:
        paths = [
            "src",
            "tests",
            "launcher",
            "office",
            "scripts/check_project.py",
            "scripts/sync_xtyping.py",
            "scripts/test_desktop.py",
        ]
        run(PY, "-m", "ruff", "format", "--check", *paths)
        run(PY, "-m", "ruff", "check", *paths)
        run(PY, "-m", "mypy")
        run(PY, "-m", "compileall", "-q", "src")
    with tempfile.TemporaryDirectory() as folder:
        env = {**os.environ, "LOCALAPPDATA": folder}
        for target in ("launcher", "office"):
            run(PY, "-m", "unittest", "discover", "-s", target, "-p", "test_*.py", env=env)
        run(PY, "-m", "launcher.bench_routes", env=env)
    if not args.extras_only:
        run(PY, "-m", "coverage", "run", "-m", "unittest", "discover", "-s", "tests", "-t", ".")
        run(PY, "-m", "coverage", "report")
    if args.desktop:
        run(sys.executable, "launcher/build.py")
        run(sys.executable, "launcher/smoke.py")


if __name__ == "__main__":
    main()
