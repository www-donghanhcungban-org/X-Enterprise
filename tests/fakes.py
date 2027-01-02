"""Môi trường giả cho test doctor."""

from __future__ import annotations

from collections.abc import Mapping, Sequence

from xmcp.doctor import Env, HttpResult, RunResult


def make_env(
    *,
    system: str = "Linux",
    release: str = "6.1",
    python: tuple[int, int, int] = (3, 13, 1),
    environ: Mapping[str, str] | None = None,
    which: Mapping[str, str] | None = None,
    runs: Mapping[str, RunResult] | None = None,
    files: Mapping[str, str] | None = None,
    dirs: Mapping[str, list[str]] | None = None,
    http: Mapping[str, HttpResult] | None = None,
) -> Env:
    which = which or {}
    runs = runs or {}
    files = files or {}
    dirs = dirs or {}
    http = http or {}

    def run(argv: Sequence[str], timeout: float) -> RunResult | None:
        return runs.get(" ".join(argv))

    def exists(path: str) -> bool:
        return path in files or path in dirs

    return Env(
        system=system,
        release=release,
        python=python,
        environ=dict(environ or {}),
        which=lambda name: which.get(name),
        run=run,
        exists=exists,
        listdir=lambda path: list(dirs.get(path, [])),
        read_text=lambda path: files.get(path),
        http_get=lambda url, timeout: http.get(url, HttpResult(None, error="ConnectionRefusedError")),
    )


HEALTH = '{"status":"ok","app":"autocad","version":"1.2.3"}'
