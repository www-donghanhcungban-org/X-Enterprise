"""Dựng bộ cài Inno Setup gồm add-in AutoCAD, hub và ứng dụng desktop.

Chạy:  .venv\\Scripts\\python scripts\\build-installer.py
Cần: AutoCAD 2026 + .NET SDK 10 (build add-in), Inno Setup 6 (iscc), mạng (tải Python nhúng, pip).
Kết quả trong .build\\installer. Từ sau 0.6.0 có thêm tên X-Enterprise.
"""

from __future__ import annotations

import hashlib
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import tomllib
import urllib.request
import zipfile
from datetime import UTC, datetime
from pathlib import Path
from xml.etree import ElementTree

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / ".build" / "installer"
DL = OUT / "dl"
if "--preview" in sys.argv:
    OUT = OUT / "with-launcher"
STAGE = OUT / "stage"
ADDIN_OUT = ROOT / ".build" / "xmcp-addin"
PYTHON_VERSION = sys.version.split()[0]  # nhúng đúng phiên bản của venv để wheel cp3xx khớp
EMBED_SHA256 = {"3.15.2": "d012f3aa29cf07436dae8aea1fec0fd195c2612a0b059b1f915ae0afb9ad1f62"}
EMBED_URL = f"https://www.python.org/ftp/python/{PYTHON_VERSION}/python-{PYTHON_VERSION}-embed-amd64.zip"


def run(cmd: list[str], **kw: object) -> None:
    print("+", " ".join(cmd), flush=True)
    subprocess.run(cmd, check=True, **kw)  # noqa: S603 - chương trình và tham số cố định, không qua shell


def addin_version() -> str:
    text = (ROOT / "addin" / "autocad" / "XmcpBridge.csproj").read_text(encoding="utf-8")
    m = re.search(r"<Version>([^<]+)</Version>", text)
    if not m:
        raise SystemExit("không đọc được <Version> trong csproj")
    return m.group(1)


def find_iscc() -> str:
    found = shutil.which("iscc")
    if found:
        return found
    for cand in (r"C:\Program Files (x86)\Inno Setup 6\ISCC.exe", r"C:\Program Files\Inno Setup 6\ISCC.exe"):
        if Path(cand).exists():
            return cand
    raise SystemExit("không thấy iscc (Inno Setup 6)")


def notices() -> str:
    """Giấy phép của mọi gói nằm trong X-Enterprise.exe. Thiếu giấy phép của gói nào thì dừng."""
    store = Path(os.environ.get("NUGET_PACKAGES") or Path.home() / ".nuget/packages")
    lock = json.loads((ROOT / "desktop/XEnterprise/packages.lock.json").read_text(encoding="utf-8"))
    packages = {
        (name, info["resolved"])
        for group in lock["dependencies"].values()
        for name, info in group.items()
        if "resolved" in info and not name.endswith((".Linux", ".macOS", ".WebAssembly"))
    }
    runtime = store / "microsoft.netcore.app.runtime.win-x64"
    newest = max(runtime.iterdir(), key=lambda path: [int(part) for part in re.findall(r"\d+", path.name)])
    packages.add(("Microsoft.NETCore.App.Runtime.win-x64", newest.name))
    parts = [(ROOT / "installer/GHI-NGUON.md").read_text(encoding="utf-8")]
    for name, version in sorted(packages, key=lambda item: item[0].lower()):
        folder = store / name.lower() / version
        spec = next(folder.glob("*.nuspec")).read_text(encoding="utf-8-sig")
        facts = [
            match.group(2).strip()
            for tag in ("authors", "copyright", "license", "projectUrl")
            if (match := re.search(rf"<{tag}(\s[^>]*)?>([^<]+)<", spec))
        ]
        files = [
            path
            for path in sorted(folder.iterdir())
            if path.is_file() and re.search(r"licen[cs]e|notice", path.name, re.IGNORECASE)
        ]
        if not files and "<license " not in spec:
            raise SystemExit(f"Không thấy giấy phép của {name} {version}")
        texts = [path.read_text(encoding="utf-8-sig", errors="replace") for path in files]
        parts.append("\n".join([f"{name} {version}", *facts, *texts]) + "\n")
    mit = (ROOT / "LICENSE").read_text(encoding="utf-8").split("Permission is hereby granted", 1)[1]
    parts.append("MIT License, for the packages marked MIT above\n\nPermission is hereby granted" + mit)
    return ("\n" + "-" * 78 + "\n\n").join(parts)


def install_hub(site: Path, pip: list[str]) -> None:
    """Cài gói xmcp của repo vào site-packages của Python nhúng."""
    # setuptools chép cả build/lib của lần dựng trước, kể cả mô-đun đã xoá khỏi src.
    if (ROOT / "build").exists():
        shutil.rmtree(ROOT / "build")
    # pip --target bỏ qua cả thư mục bin khi đã có script của phụ thuộc.
    with tempfile.TemporaryDirectory(dir=OUT) as package:
        run([*pip, "--target", package, "--no-deps", "--no-index", "--no-build-isolation", str(ROOT)])
        shutil.copytree(package, site, dirs_exist_ok=True)


def verified_core() -> bytes:
    manifest = ROOT / "desktop" / "XTyping.Core" / "SOURCE.json"
    snapshot = manifest.read_bytes()
    run([sys.executable, "sync_xtyping.py", "--check"], cwd=ROOT / "scripts")
    if manifest.read_bytes() != snapshot:
        raise SystemExit("Nguồn X-Typing thay đổi trong lúc kiểm tra.")
    return snapshot


def asset_names(version: str) -> tuple[str, str, str | None]:
    if not re.fullmatch(r"(?:0|[1-9][0-9]*)(?:\.(?:0|[1-9][0-9]*)){2}", version):
        raise ValueError("Phiên bản phải gồm ba số nguyên không âm")
    old = f"XMCP-Setup-{version}.exe"
    if tuple(map(int, version.split("."))) <= (0, 6, 0):
        return old, f"XmcpBridge-{version}.zip", None
    return f"X-Enterprise-Setup-{version}.exe", f"X-Enterprise-Bridge-{version}.zip", old


def finish_assets(folder: Path, version: str) -> None:
    name, archive, legacy = asset_names(version)
    exe = folder / name
    artifacts = [exe, folder / archive]
    if legacy:
        copy = folder / legacy
        if not copy.exists():
            with exe.open("rb") as source, copy.open("xb") as target:
                shutil.copyfileobj(source, target)
        artifacts.append(copy)
    digests = {path: hashlib.sha256(path.read_bytes()).hexdigest() for path in artifacts}
    if legacy and digests[exe] != digests[folder / legacy]:
        raise FileExistsError("Bản tương thích khác nội dung. Dùng thư mục đầu ra sạch.")
    for artifact, digest in digests.items():
        artifact.with_name(artifact.name + ".sha256").write_text(
            f"{digest}  {artifact.name}\n", encoding="ascii", newline="\n"
        )
        print(artifact, artifact.stat().st_size, "byte; sha256", digest)


def include_mep(version: str, *, preview: bool) -> bool:
    asset_names(version)  # Kiểm cú pháp trước khi so sánh theo số.
    return preview or tuple(map(int, version.split("."))) >= (0, 8, 0)


def write_manifest(bundle: Path, *, with_mep: bool) -> None:
    """Giữ manifest cài tay chỉ gồm bridge. Đăng ký thêm X-MEP khi có đủ tệp."""
    source = ROOT / "addin/autocad/PackageContents.xml"
    destination = bundle / source.name
    tree = ElementTree.parse(source)  # noqa: S314 - manifest cố định của dự án
    if with_mep:
        components = tree.find("Components")
        if components is None:
            raise ValueError("Thiếu Components trong manifest AutoCAD")
        ElementTree.SubElement(
            components,
            "ComponentEntry",
            AppName="XEnterprise.Mep.AutoCAD",
            ModuleName="./Contents/2026/XEnterprise.Mep.AutoCAD.dll",
            AppDescription="X-MEP cho AutoCAD 2026",
            LoadOnAutoCADStartup="True",
        )
    required = [bundle / entry.attrib["ModuleName"] for entry in tree.iter("ComponentEntry")]
    if with_mep:
        required.append(bundle / "X-MEP-NOTICES.txt")
    for item in required:
        if not item.is_file() or not item.stat().st_size:
            raise FileNotFoundError(item)
    if with_mep:
        ElementTree.indent(tree)
        tree.write(destination, encoding="utf-8", xml_declaration=True)
    else:
        shutil.copy2(source, destination)


def main() -> None:
    if sys.prefix == sys.base_prefix:
        raise SystemExit("Cần dùng môi trường ảo riêng để dựng bộ cài")
    version = addin_version()
    preview = "--preview" in sys.argv
    if any(arg.startswith("--sign-thumbprint") for arg in sys.argv) and (
        "--revit" not in sys.argv or "--sign-thumbprint" not in sys.argv
    ):
        raise SystemExit("Dùng --revit --sign-thumbprint <40 ký tự hex>")
    with_mep = include_mep(version, preview=preview)
    if "--revit" in sys.argv and not preview and tuple(map(int, version.split("."))) < (0, 9, 0):
        raise SystemExit("Trước 0.9.0 chỉ dựng Revit trong gói thử --preview")
    project = tomllib.loads((ROOT / "pyproject.toml").read_text(encoding="utf-8"))
    for name, dependencies in (("runtime", project["project"]["dependencies"]), ("build", project["build-system"]["requires"])):
        locked = (ROOT / "requirements" / f"{name}.txt").read_text(encoding="utf-8")
        pins = {line.split()[0].lower() for line in locked.splitlines() if line and line[0].isalnum()}
        if not {dep.lower() for dep in dependencies}.issubset(pins):
            raise SystemExit(f"Khóa {name} chưa khớp pyproject.toml")
    if PYTHON_VERSION not in EMBED_SHA256:
        raise SystemExit("Chưa xác minh SHA-256 cho Python nhúng " + PYTHON_VERSION)
    pin = verified_core()
    if STAGE.exists():
        shutil.rmtree(STAGE)
    STAGE.mkdir(parents=True)
    DL.mkdir(parents=True, exist_ok=True)

    # 1) add-in
    run(["dotnet", "build", str(ROOT / "addin" / "autocad"), "-c", "Release", "-o", str(ADDIN_OUT)])
    bundle = STAGE / "addin" / "XmcpBridge.bundle"
    contents = bundle / "Contents" / "2026"
    contents.mkdir(parents=True)
    for name in ("XmcpBridge.AutoCAD.dll", "XmcpBridge.AutoCAD.deps.json", "XmcpBridge.AutoCAD.runtimeconfig.json"):
        shutil.copy2(ADDIN_OUT / name, contents / name)
    mep = ROOT / "addin" / "XMep"
    if with_mep:
        mep_out = ADDIN_OUT / "mep"
        run(["dotnet", "build", str(mep / "AutoCAD"), "-c", "Release", "-o", str(mep_out)])
        shutil.copy2(mep_out / "XEnterprise.Mep.AutoCAD.dll", contents)
        shutil.copy2(mep / "THIRD-PARTY.txt", bundle / "X-MEP-NOTICES.txt")
    write_manifest(bundle, with_mep=with_mep)

    if "--revit" in sys.argv:
        signing = []
        if "--sign-thumbprint" in sys.argv:
            index = sys.argv.index("--sign-thumbprint")
            if index + 1 >= len(sys.argv) or sys.argv.count("--sign-thumbprint") != 1:
                raise SystemExit("Cần đúng một dấu vân tay chứng thư Revit")
            signing = ["--sign-thumbprint", sys.argv[index + 1]]
        run([sys.executable, str(mep / "build_revit.py"), "--output", str(STAGE / "revit"), *signing])

    # 2) Python nhúng (tải một lần, giữ trong .build\installer\dl)
    zip_path = DL / Path(EMBED_URL).name
    if not zip_path.exists():
        print("tải", EMBED_URL, flush=True)
        urllib.request.urlretrieve(EMBED_URL, zip_path)  # noqa: S310  # https cố định python.org
    if hashlib.sha256(zip_path.read_bytes()).hexdigest() != EMBED_SHA256[PYTHON_VERSION]:
        raise SystemExit("SHA-256 Python nhúng không khớp")
    py_dir = STAGE / "python"
    with zipfile.ZipFile(zip_path) as z:
        z.extractall(py_dir)
    pth = next(py_dir.glob("python*._pth"))
    stem = pth.name.split("._pth")[0]
    pth.write_text(f"{stem}.zip\n.\nLib\\site-packages\nimport site\n", encoding="ascii")

    # 3) hub + phụ thuộc vào site-packages của Python nhúng (cùng ABI với venv này)
    site = py_dir / "Lib" / "site-packages"
    site.mkdir(parents=True)
    pip = [sys.executable, "-m", "pip", "install", "--no-compile", "--disable-pip-version-check"]
    locks = ROOT / "requirements"
    run([*pip, "--force-reinstall", "--only-binary=:all:", "--require-hashes", "-r", str(locks / "build.txt")])
    run([*pip, "--target", str(site), "--only-binary=:all:", "--require-hashes", "-r", str(locks / "runtime.txt")])
    install_hub(site, pip)

    git = shutil.which("git")
    if not git:
        raise SystemExit("Cần Git để xác nhận phiên bản nguồn của bộ cài")
    revision = subprocess.check_output(  # noqa: S603 - Git trên máy dựng, đối số cố định
        [Path(git).resolve(), "rev-parse", "HEAD"], cwd=ROOT, text=True, timeout=10
    ).strip()
    (site / "xmcp" / "build.txt").write_text(f"{revision} {datetime.now(UTC).date()}\n", encoding="ascii")
    run([str(py_dir / "python.exe"), "-B", "-m", "xmcp", "--version"])

    # 4) script hub + đăng ký tác vụ
    run([sys.executable, str(ROOT / "launcher" / "build.py"), "--output", str(STAGE / "launcher")])
    shutil.copy2(ROOT / "scripts" / "chay_hub.pyw", STAGE / "chay_hub.pyw")
    shutil.copy2(ROOT / "installer" / "dang-ky-tac-vu.ps1", STAGE / "dang-ky-tac-vu.ps1")

    # 5) ứng dụng desktop: một tệp, máy đích không cần .NET
    desktop = STAGE / "desktop"
    project_file = ROOT / "desktop" / "XEnterprise"
    if verified_core() != pin:
        raise SystemExit("Nguồn X-Typing đã đổi trước khi dựng desktop.")
    run(["dotnet", "publish", str(project_file), "-c", "Release", "-r", "win-x64", "-o", str(desktop)])
    if verified_core() != pin:
        raise SystemExit("Nguồn X-Typing đã đổi trong lúc dựng desktop. Dừng đóng gói.")
    (desktop / "THIRD-PARTY.txt").write_text(notices(), encoding="utf-8")

    # 6) .iss ghi lại kèm BOM UTF-8 (Inno đọc UTF-8 có dấu tiếng Việt chỉ khi có BOM)
    iss = OUT / "xmcp.iss"
    iss.write_text((ROOT / "installer" / "xmcp.iss").read_text(encoding="utf-8"), encoding="utf-8-sig")
    run([find_iscc(), *compiler_args(version, STAGE, iss, require_revit="--revit" in sys.argv)])
    _, archive, _ = asset_names(version)
    shutil.make_archive(str(OUT / Path(archive).stem), "zip", STAGE / "addin", bundle.name)
    finish_assets(OUT, version)


def check_revit_families(revit: Path) -> None:
    resources = ROOT / "addin/XMep/Revit/resources"
    expected = {
        Path("XMEP") / p.relative_to(resources): p for p in resources.rglob("*.rfa", case_sensitive=False)
    }
    if len(expected) != 25:
        raise ValueError("Nguồn Revit phải có đủ 25 family")
    for name, source in expected.items():
        target = revit / name
        if not target.is_file():
            raise FileNotFoundError(f"Thiếu family Revit: {name}")
        if not source.stat().st_size or target.read_bytes() != source.read_bytes():
            raise ValueError(f"Family Revit không khớp nguồn: {name}")
    for path in revit.rglob("*.rfa", case_sensitive=False):
        if path.relative_to(revit) not in expected:
            raise ValueError(f"Family ngoài danh mục: {path.relative_to(revit)}")


def compiler_args(version: str, stage: Path, iss: Path, *, require_revit: bool = False) -> list[str]:
    setup, _, _ = asset_names(version)
    options = []
    revit = stage / "revit"
    if revit.exists() or require_revit:
        required = [
            "XMEP.addin",
            "XMEP.Publish.addin",
            "XMEP/XEnterprise.Mep.Layout.dll",
            "XMEP/XMEP.Issue.R79.2024.dll",
            "XMEP/XMEP_DocCad.scr",
            "XMEP/THIRD-PARTY.txt",
            *(f"XMEP/XMEP.Pro.{part}.dll" for part in ("Core", "Main", "Dim", "Level", "Route", "Single")),
        ]
        for name in required:
            if not (revit / name).is_file() or not (revit / name).stat().st_size:
                raise FileNotFoundError(f"Gói Revit chưa đủ thành phần: {name}")
        check_revit_families(revit)
        options.append("/DWithRevit")
    return [*options, f"/DAppVersion={version}", f"/DStage={stage}", f"/DSetupBase={Path(setup).stem}", str(iss)]


if __name__ == "__main__":
    main()
