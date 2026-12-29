"""T-112. Chỉ chạy trên Windows dùng một lần của GitHub, với hồ sơ giả."""

import hashlib
import json
import os
import subprocess
import tempfile
from pathlib import Path

PINS = {
    "0.5.0": "8036edc2d028e2b44c8754385e99d4ce19bc737deac8f6c60e6e575c83d70303",
    "0.6.0": "07599c0ee56d6252069a954661517d8afa7919e74beabed46f6314667c098913",
    "0.7.0": "0a69fad01ed13de03a8f8828ec7a1c8e5c998b9df7b5e4a032bbc2e2d0ab93ac",
}


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def install(root, version):
    installer = Path(f"{version}.exe").resolve()
    if digest(installer) != PINS[version]:
        raise ValueError(f"Wrong installer {version}")
    subprocess.run(
        [installer, "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/SKIPSYSTEM=1", f"/DIR={root}"],
        timeout=120, check=True,
    )
    actual = subprocess.check_output(
        [root / "python/python.exe", "-c", "import xmcp;print(xmcp.__version__)"],
        text=True, timeout=20,
    ).strip()
    if actual != version:
        raise ValueError((version, actual))


def open_modules(root, profile):
    opened = []
    for module in ("files", "chat", "studio", "launch"):
        # Chỉ đóng tiến trình vừa khởi động trên runner tạm.
        subprocess.run(
            ["pwsh", "-NoProfile", "-NonInteractive", "-Command", """
            $ErrorActionPreference = 'Stop'
            $p = Start-Process -FilePath $env:TRIAL_EXE -ArgumentList '--module',$env:TRIAL_MODULE -PassThru
            try {
                for ($i=0; $i -lt 100; $i++) {
                    Start-Sleep -Milliseconds 200
                    $p.Refresh()
                    if ($p.HasExited) { throw 'exited early' }
                    if ($p.MainWindowHandle -ne 0 -and $p.Responding) { break }
                }
                if ($p.MainWindowHandle -eq 0 -or !$p.Responding) { throw 'no window' }
                if (!$p.CloseMainWindow() -or !$p.WaitForExit(15000)) { throw 'close failed' }
                if ($p.ExitCode -ne 0) { throw 'module failed' }
            } finally { $p.Dispose() }
            """],
            env=dict(os.environ, TRIAL_EXE=str(root / "desktop/X-Enterprise.exe"),
                     TRIAL_MODULE=module, XE_DESKTOP_DATA=str(profile)),
            timeout=50, check=True,
        )
        opened.append(module)
    return opened


def trial(folder, previous):
    root = folder / "XMCP"
    profile = folder / "profile"
    if previous:
        install(root, previous)
    samples = {
        root / "data/demo.txt": "DEMO F1 FAD",
        profile / "settings.json": '{"Instructions":"DEMO","AutoUpdate":false}',
        profile / "bai-dang-soan.json": '{"Title":"DEMO","Scenes":[]}',
    }
    if not previous:
        install(root, "0.7.0")
    for path, content in samples.items():
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(content, encoding="utf-8")

    def state():
        return {p.name: digest(p) for p in samples}

    before = state()
    if previous:
        install(root, "0.7.0")
    modules = open_modules(root, profile)
    after = state()
    if previous:
        install(root, previous)
    restored = state()
    if before != after or before != restored:
        raise ValueError("Fixture changed")
    print("TRIAL " + json.dumps(dict(previous=previous, target="0.7.0", modules=modules,
                                     before=before, after=after, rollback=previous, restored=restored,
                                     pins=PINS, run=os.environ["GITHUB_RUN_ID"])), flush=True)


if __name__ == "__main__":
    if (os.name != "nt" or os.getenv("RUNNER_ENVIRONMENT") != "github-hosted"
            or os.getenv("GITHUB_REPOSITORY") != "www-donghanhcungban-org/X-Enterprise"):
        raise SystemExit("Requires a disposable GitHub Windows runner")
    for old in (None, "0.5.0", "0.6.0"):
        trial(Path(tempfile.mkdtemp(dir=os.environ["RUNNER_TEMP"])), old)
