"""T-112. Chỉ chạy trên Windows dùng một lần của GitHub, với hồ sơ giả."""

import hashlib
import json
import os
import shutil
import subprocess
import tempfile
from pathlib import Path

PINS = {
    "0.5.0": "8036edc2d028e2b44c8754385e99d4ce19bc737deac8f6c60e6e575c83d70303",
    "0.6.0": "07599c0ee56d6252069a954661517d8afa7919e74beabed46f6314667c098913",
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


def build_trial():
    """Dựng riêng cho /SKIPSYSTEM=1. Không phân phối gói này."""
    source = Path(os.environ["GITHUB_WORKSPACE"]) / "candidate"
    if digest(Path("compiler.exe")) != "4d11e8050b6185e0d49bd9e8cc661a7a59f44959a621d31d11033124c4e8a7b0":
        raise ValueError("Wrong compiler")
    if digest(Path("bridge.zip")) != "b9eec801bb7549734a56408d0a2e4ed9708724eac293773d1d9fcdcbb33d130b":
        raise ValueError("Wrong fixture")
    tools = Path.cwd() / "inno"
    subprocess.run([Path("compiler.exe").resolve(), "/VERYSILENT", "/NORESTART",
                    "/CURRENTUSER", f"/DIR={tools}"], check=True, timeout=120)
    base = Path.cwd() / "base"
    install(base, "0.6.0")
    # Từ 0.6 đến ứng viên này, runtime và X-Launch không đổi.
    stage = Path.cwd() / "stage"
    for name in ("python", "launcher"):
        shutil.copytree(base / name, stage / name)
    site = stage / "python/Lib/site-packages"
    shutil.copytree(source / "src/xmcp", site / "xmcp", dirs_exist_ok=True)
    shutil.copy2(source / "scripts/chay_hub.pyw", stage)
    shutil.copy2(source / "installer/dang-ky-tac-vu.ps1", stage)
    # Phần AutoCAD không cài trên runner. Dùng bundle đã công bố làm đầu vào Inno.
    shutil.unpack_archive("bridge.zip", stage / "addin")
    subprocess.run(["dotnet", "publish", "desktop/XEnterprise", "-c", "Release",
                    "-r", "win-x64", "-o", stage / "desktop"], cwd=source, check=True, timeout=300)
    iss = Path.cwd() / "trial.iss"
    iss.write_text((source / "installer/xmcp.iss").read_text(encoding="utf-8"), encoding="utf-8-sig")
    subprocess.run([tools / "ISCC.exe", "/Q", "/DAppVersion=0.7.0",
                    "/DSetupBase=0.7.0", f"/DStage={stage}", iss], check=True, timeout=360)
    PINS["0.7.0"] = digest(Path("0.7.0.exe"))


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
    build_trial()
    for old in (None, "0.5.0", "0.6.0"):
        trial(Path(tempfile.mkdtemp(dir=os.environ["RUNNER_TEMP"])), old)
