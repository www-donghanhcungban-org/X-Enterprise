"""Dựng bộ cài Inno Setup gồm add-in AutoCAD, hub và ứng dụng desktop.

Chạy:  .venv\\Scripts\\python scripts\\build-installer.py
Cần: AutoCAD 2026 + .NET SDK 10 (build add-in), Inno Setup 6 (iscc), mạng (tải Python nhúng, pip).
Kết quả trong .build\\installer. Từ sau 0.6.0 có thêm tên X-Enterprise.
"""

from __future__ import annotations

import base64
import csv
import hashlib
import io
import json
import os
import posixpath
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

# Danh mục đóng gói. Thêm tệp vào bộ cài thì phải ghi tên ở đây, không lấy theo cả thư mục.
SITE = "python/Lib/site-packages"
BUNDLE = "addin/XmcpBridge.bundle"
FIXED_FILES = (
    "chay_hub.pyw",
    "dang-ky-tac-vu.ps1",
    "desktop/X-Enterprise.exe",
    "desktop/THIRD-PARTY.txt",
    "launcher/X-Launch.exe",
    "launcher/AI-Launch.exe",
    "launcher/LICENSE.txt",
    f"{BUNDLE}/PackageContents.xml",
    f"{BUNDLE}/Contents/2026/XmcpBridge.AutoCAD.dll",
    f"{BUNDLE}/Contents/2026/XmcpBridge.AutoCAD.deps.json",
    f"{BUNDLE}/Contents/2026/XmcpBridge.AutoCAD.runtimeconfig.json",
)
MEP_FILES = (f"{BUNDLE}/Contents/2026/XEnterprise.Mep.AutoCAD.dll", f"{BUNDLE}/X-MEP-NOTICES.txt")
# 25 family đi kèm được so riêng với nguồn trong check_revit_families.
REVIT_FILES = (
    "XMEP.addin",
    "XMEP.Publish.addin",
    "XMEP/XEnterprise.Mep.Layout.dll",
    "XMEP/XMEP.Issue.R79.2024.dll",
    "XMEP/XMEP_DocCad.scr",
    "XMEP/THIRD-PARTY.txt",
    *(f"XMEP/XMEP.Pro.{part}.dll" for part in ("Core", "Main", "Dim", "Level", "Route", "Single")),
)
REVIT_DEPS = "XMEP/XEnterprise.Mep.Layout.deps.json"  # dotnet build sinh cạnh DLL
# Đầu vào của bước dựng. Tệp chưa commit trong các thư mục này có thể mang token vào bản biên dịch.
INPUTS = ("src", "desktop", "addin", "launcher", "installer", "scripts", "requirements")
ROOT_INPUTS = (
    "pyproject.toml",
    "VERSION",
    "LICENSE",
    ":(glob)*.props",
    ":(glob)*.targets",
    ":(glob)*.config",
)
SOURCE_SUFFIXES = set(".cs .resx .axaml .xaml .props .targets .csproj .config .py .pyw .ps1 .scr".split())
GENERATED = {"bin", "obj", "__pycache__", "node_modules"}
HUB_METADATA = {"METADATA", "RECORD", "REQUESTED", "INSTALLER", "WHEEL", "entry_points.txt", "top_level.txt"}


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


def python_path(stem: str) -> str:
    return f"{stem}.zip\n.\nLib\\site-packages\nimport site\n"


def tracked_files(git: str, root: Path) -> set[str]:
    """Tên các tệp Git quản lý được phép vào gói hub. Tệp riêng nằm lẫn trong src không có ở đây."""
    listed = subprocess.check_output(  # noqa: S603 - Git trên máy dựng, đối số cố định
        [git, "ls-files", "-z", "--", "src/xmcp", ":(glob)*"], cwd=root, timeout=30
    )
    return {name for name in listed.decode("utf-8").split("\0") if name}


def unclean_sources(git: str, root: Path) -> list[str]:
    """Đầu vào khác HEAD: tệp theo dõi đã sửa hoặc mới thêm, và mã chưa theo dõi kể cả tệp bị ignore."""

    def names(*args: str) -> list[str]:
        listed = subprocess.check_output([git, *args], cwd=root, timeout=60)  # noqa: S603 - Git trên máy dựng
        return [name for name in listed.decode("utf-8").split("\0") if name]

    changed = names("diff", "--name-only", "--no-renames", "-z", "HEAD", "--", *INPUTS, *ROOT_INPUTS)
    others = [
        name
        for name in names("ls-files", "-z", "--others", "--", *INPUTS, *ROOT_INPUTS)
        if Path(name).suffix.lower() in SOURCE_SUFFIXES and not GENERATED.intersection(Path(name).parts)
    ]
    return sorted({*changed, *others})


def check_no_build_path(stage: Path, root: Path) -> None:
    """Bản biên dịch của dự án không được ghi đường dẫn của máy dựng."""
    needles = [str(root).encode(encoding).lower() for encoding in ("utf-8", "utf-16-le")]
    for name in (*FIXED_FILES, *MEP_FILES):
        path = stage / name
        if path.suffix.lower() in {".exe", ".dll"} and path.is_file():
            data = path.read_bytes().lower()
            if any(needle in data for needle in needles):
                raise ValueError(f"Tệp còn đường dẫn của máy dựng: {name}")


def read_record(path: Path) -> list[list[str]]:
    return [row for row in csv.reader(io.StringIO(path.read_text(encoding="utf-8"))) if row]


def drop_build_machine_files(site: Path) -> None:
    """Bỏ các tệp pip ghi đường dẫn của máy dựng. Trình chạy trong bin trỏ tới Python của máy dựng nên máy khác không dùng được."""
    if (site / "bin").exists():
        shutil.rmtree(site / "bin")
    for record in site.glob("*.dist-info/RECORD"):
        (record.parent / "direct_url.json").unlink(missing_ok=True)
        rows = [
            row
            for row in read_record(record)
            if not row[0].startswith("../../bin/") and row[0] != f"{record.parent.name}/direct_url.json"
        ]
        with record.open("w", encoding="utf-8", newline="") as target:
            csv.writer(target, lineterminator="\n").writerows(rows)


def check_same(path: Path, data: bytes) -> None:
    if path.is_file() and path.read_bytes() != data:
        raise ValueError(f"Tệp trong gói khác nguồn: {path.name}")


def site_files(stage: Path, tracked: set[str]) -> set[str]:
    """Tệp của từng gói theo RECORD. Gói ngoài phải có trong tệp khóa, gói hub phải khớp mã Git quản lý."""
    site = stage / SITE
    locked = (ROOT / "requirements/runtime.txt").read_text(encoding="utf-8")
    pins = {
        (re.sub(r"[-_.]+", "-", name).lower(), version)
        for name, version in re.findall(r"^([A-Za-z0-9._-]+)==([^\s;]+)", locked, re.MULTILINE)
    }
    files: set[str] = set()
    hub: set[str] = set()
    for record in sorted(site.glob("*.dist-info/RECORD")):
        folder = record.parent.name
        name, _, version = folder.removesuffix(".dist-info").partition("-")
        is_hub = name == "x_mcp"
        if not is_hub and (re.sub(r"[-_.]+", "-", name).lower(), version) not in pins:
            raise ValueError(f"Gói Python chưa khóa phiên bản: {folder}")
        for path, digest, *_ in read_record(record):
            target = posixpath.normpath(posixpath.join(SITE, path))
            if not target.startswith(SITE + "/") or ":" in path or "\\" in path:
                raise ValueError(f"{folder} ghi tệp ra ngoài thư mục gói: {path}")
            file = stage / target
            if is_hub:
                origin = f"src/{path}"
                if path.startswith(f"{folder}/licenses/"):
                    origin = path.removeprefix(f"{folder}/licenses/")
                if origin in tracked:
                    check_same(file, (ROOT / origin).read_bytes())
                elif path not in {f"{folder}/{item}" for item in HUB_METADATA}:
                    raise ValueError(f"Tệp ngoài danh mục trong gói hub: {path}")
                hub.add(origin)
            elif digest and file.is_file():
                method, _, expected = digest.partition("=")
                actual = base64.urlsafe_b64encode(hashlib.new(method, file.read_bytes()).digest())
                if actual.decode("ascii").rstrip("=") != expected:
                    raise ValueError(f"Tệp trong gói khác nguồn: {path}")
            files.add(target)
    missing = {name for name in tracked if name.startswith("src/")} - hub
    if missing:
        raise ValueError(f"Gói hub thiếu tệp nguồn: {', '.join(sorted(missing))}")
    return files | {f"{SITE}/xmcp/build.txt"}


def package_catalog(stage: Path, embed: Path, tracked: set[str], *, with_mep: bool) -> set[str]:
    """Danh mục đầy đủ của gói, lập từ tên cố định, tệp khóa và mã nguồn. Không suy từ những gì đang có trong stage."""
    files = {*FIXED_FILES, *(MEP_FILES if with_mep else ())}
    with zipfile.ZipFile(embed) as z:
        for item in z.infolist():
            if item.is_dir():
                continue
            files.add(f"python/{item.filename}")
            data = z.read(item)
            if item.filename.endswith("._pth"):
                data = python_path(item.filename.removesuffix("._pth")).encode("ascii")
            check_same(stage / "python" / item.filename, data)
    files |= site_files(stage, tracked)
    if (stage / "revit").exists():
        files |= {f"revit/{name}" for name in (*REVIT_FILES, REVIT_DEPS)}
        files |= {f"revit/{name.as_posix()}" for name in revit_families()}
    return files


def compare_names(what: str, actual: set[str], expected: set[str]) -> None:
    extra, missing = sorted(actual - expected), sorted(expected - actual)
    if extra or missing:
        parts = [f"{label}: {', '.join(names[:20])}" for label, names in
                 (("ngoài danh mục", extra), ("thiếu", missing)) if names]  # fmt: skip
        raise ValueError(f"{what} lệch danh mục. {'. '.join(parts)}")


def check_tree(stage: Path, files: set[str]) -> None:
    """Thư mục chuẩn bị phải đúng bằng danh mục, kể cả thư mục rỗng. Không nhận liên kết vì iscc sẽ đi theo."""
    actual: set[str] = set()
    folders = {parent.as_posix() for name in files for parent in Path(name).parents}
    for top, dirs, names in os.walk(stage):
        for name in (*dirs, *names):
            path = Path(top, name)
            relative = path.relative_to(stage).as_posix()
            if path.is_symlink() or path.is_junction():
                raise ValueError(f"Có liên kết trong thư mục đóng gói: {relative}")
            if name in names or relative not in folders:
                actual.add(relative)
    compare_names("Thư mục đóng gói", actual, files)
    for name in (*FIXED_FILES, *MEP_FILES, *(f"revit/{item}" for item in REVIT_FILES)):
        if name in files and not (stage / name).stat().st_size:
            raise ValueError(f"Tệp rỗng trong gói: {name}")


def installed_files(script: str, files: set[str]) -> dict[str, dict[str, str]]:
    """Đọc mục [Files] để biết từng tệp được cài vào đâu. Chỉ nhận nguồn nằm trong thư mục chuẩn bị."""
    with_revit = any(name.startswith("revit/") for name in files)
    when = {"": "always", "TouchSystem": "system", "UpgradingXmcp": "upgrade"}
    plan: dict[str, dict[str, str]] = {}
    section, active = "", True
    for line in map(str.strip, script.splitlines()):
        if line.startswith("["):
            section = line
        if section != "[Files]" or not line or line.startswith((";", "[")):
            continue
        if line in {"#ifdef WithRevit", "#endif"}:
            active = line == "#endif" or with_revit
            continue
        fields = dict(re.findall(r'(\w+):\s*("[^"]*"|[^;]*)', line))
        fields = {key: value.strip().strip('"') for key, value in fields.items()}
        source = fields.get("Source", "").replace("\\", "/")
        flags = fields.get("Flags", "").split()
        check = fields.get("Check", "")
        if (
            not source.startswith("{#Stage}/")
            or ".." in source
            or "external" in flags
            or check not in when
            or "DestDir" not in fields
        ):
            raise ValueError(f"Dòng [Files] không thuộc thư mục chuẩn bị: {line}")
        if not active:
            continue
        source = source.removeprefix("{#Stage}/")
        folder = source[:-1] if source.endswith("/*") else posixpath.dirname(source) + "/"
        found = [
            name
            for name in files
            if name == source
            or source.endswith("/*")
            and name.startswith(folder)
            and ("recursesubdirs" in flags or "/" not in name.removeprefix(folder))
        ]
        if not found:
            raise ValueError(f"Dòng [Files] không khớp tệp nào: {line}")
        for name in found:
            rest = name.removeprefix(folder) if folder != "/" else name
            target = f"{fields['DestDir'].replace(chr(92), '/')}/{fields.get('DestName') or rest}"
            if target in plan:
                raise ValueError(f"Hai dòng [Files] cùng ghi {target}")
            plan[target] = {"source": name, "when": when[check]}
    compare_names("Bộ cài", {item["source"] for item in plan.values()}, files)
    return plan


def logged_run(cmd: list[str]) -> str:
    print("+", " ".join(cmd), flush=True)
    done = subprocess.run(  # noqa: S603 - iscc và đối số cố định, không qua shell
        cmd, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, encoding="utf-8", errors="replace"
    )
    print(done.stdout, flush=True)
    done.check_returncode()
    return done.stdout


def check_compiled(log: str, stage: Path, files: set[str]) -> None:
    """So tên tệp iscc thật sự nén với danh mục. Phần đường dẫn trước thư mục chuẩn bị có thể mất dấu tiếng Việt."""
    marker = f"/{stage.parent.name}/{stage.name}/"
    actual = set()
    for path in re.findall(r"^\s*Compressing: (.+?)\s*$", log, re.MULTILINE):
        _, found, name = path.replace("\\", "/").partition(marker)
        actual.add(name if found else path)
    compare_names("Bộ cài đã biên dịch", actual, files)


def check_archive(archive: Path, stage: Path, files: set[str]) -> None:
    expected = {name.removeprefix("addin/") for name in files if name.startswith("addin/")}
    with zipfile.ZipFile(archive) as z:
        names = [item.filename for item in z.infolist() if not item.is_dir()]
        compare_names(archive.name, set(names), expected)
        for name in names:
            check_same(stage / "addin" / name, z.read(name))


def write_file_list(
    target: Path, stage: Path, plan: dict[str, dict[str, str]], version: str, revision: str
) -> dict[str, object]:
    """Danh sách tệp sau cài kèm SHA-256, dùng với installer/kiem-sau-cai.py trên máy thử."""
    record: dict[str, object] = {
        "version": version,
        "revision": revision,
        "files": {
            name: {
                "sha256": hashlib.sha256((stage / item["source"]).read_bytes()).hexdigest(),
                "when": item["when"],
            }
            for name, item in sorted(plan.items())
        },
    }
    target.write_text(json.dumps(record, ensure_ascii=False, indent=1) + "\n", encoding="utf-8", newline="\n")
    return record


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
    for name, dependencies in (
        ("runtime", project["project"]["dependencies"]),
        ("build", project["build-system"]["requires"]),
    ):
        locked = (ROOT / "requirements" / f"{name}.txt").read_text(encoding="utf-8")
        pins = {line.split()[0].lower() for line in locked.splitlines() if line and line[0].isalnum()}
        if not {dep.lower() for dep in dependencies}.issubset(pins):
            raise SystemExit(f"Khóa {name} chưa khớp pyproject.toml")
    if PYTHON_VERSION not in EMBED_SHA256:
        raise SystemExit("Chưa xác minh SHA-256 cho Python nhúng " + PYTHON_VERSION)
    git = shutil.which("git")
    if not git:
        raise SystemExit("Cần Git để lập danh mục và xác nhận phiên bản nguồn của bộ cài")
    git = str(Path(git).resolve())
    unclean = unclean_sources(git, ROOT)
    if unclean:
        raise SystemExit("Nguồn dựng khác HEAD, commit hoặc chuyển đi trước: " + ", ".join(unclean[:20]))
    find_iscc()  # Kiểm trước khi dựng, thiếu trình biên dịch thì không đụng gói cũ.
    tracked = tracked_files(git, ROOT)
    pin = verified_core()
    if STAGE.exists():
        shutil.rmtree(STAGE)
    STAGE.mkdir(parents=True)
    DL.mkdir(parents=True, exist_ok=True)

    # 1) add-in
    run(
        [
            "dotnet",
            "build",
            str(ROOT / "addin" / "autocad"),
            "-c",
            "Release",
            "-p:DebugType=none",
            "-o",
            str(ADDIN_OUT),
        ]
    )
    bundle = STAGE / "addin" / "XmcpBridge.bundle"
    contents = bundle / "Contents" / "2026"
    contents.mkdir(parents=True)
    for name in (
        "XmcpBridge.AutoCAD.dll",
        "XmcpBridge.AutoCAD.deps.json",
        "XmcpBridge.AutoCAD.runtimeconfig.json",
    ):
        shutil.copy2(ADDIN_OUT / name, contents / name)
    mep = ROOT / "addin" / "XMep"
    if with_mep:
        mep_out = ADDIN_OUT / "mep"
        run(
            [
                "dotnet",
                "build",
                str(mep / "AutoCAD"),
                "-c",
                "Release",
                "-p:DebugType=none",
                "-o",
                str(mep_out),
            ]
        )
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
    pth.write_text(python_path(stem), encoding="ascii", newline="\n")

    # 3) hub + phụ thuộc vào site-packages của Python nhúng (cùng ABI với venv này)
    site = py_dir / "Lib" / "site-packages"
    site.mkdir(parents=True)
    pip = [sys.executable, "-m", "pip", "install", "--no-compile", "--disable-pip-version-check"]
    locks = ROOT / "requirements"
    run(
        [*pip, "--force-reinstall", "--only-binary=:all:", "--require-hashes", "-r", str(locks / "build.txt")]
    )
    runtime = ["--only-binary=:all:", "--require-hashes", "-r", str(locks / "runtime.txt")]
    run([*pip, "--target", str(site), *runtime])
    install_hub(site, pip)
    drop_build_machine_files(site)

    revision = subprocess.check_output(  # noqa: S603 - Git trên máy dựng, đối số cố định
        [git, "rev-parse", "HEAD"], cwd=ROOT, text=True, timeout=10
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
    # DebugType=none: không ghi đường dẫn tệp .pdb của máy dựng. PathMap đổi các đường dẫn còn lại.
    options = ["-p:DebugType=none", f"-p:PathMap={ROOT}=/src"]
    publish = ["-c", "Release", "-r", "win-x64", *options, "-o", str(desktop)]
    run(["dotnet", "publish", str(project_file), *publish])
    if verified_core() != pin:
        raise SystemExit("Nguồn X-Typing đã đổi trong lúc dựng desktop. Dừng đóng gói.")
    (desktop / "THIRD-PARTY.txt").write_text(notices(), encoding="utf-8")

    # 6) .iss ghi lại kèm BOM UTF-8 (Inno đọc UTF-8 có dấu tiếng Việt chỉ khi có BOM)
    iss = OUT / "xmcp.iss"
    iss.write_text((ROOT / "installer" / "xmcp.iss").read_text(encoding="utf-8"), encoding="utf-8-sig")
    args = compiler_args(version, STAGE, iss, require_revit="--revit" in sys.argv)

    # 7) so danh mục trước khi biên dịch, rồi so lại bằng chính nhật ký iscc và tệp ZIP
    files = package_catalog(STAGE, zip_path, tracked, with_mep=with_mep)
    check_tree(STAGE, files)
    check_no_build_path(STAGE, ROOT)
    plan = installed_files(iss.read_text(encoding="utf-8-sig"), files)
    setup, archive, _ = asset_names(version)
    try:
        log = logged_run([find_iscc(), *args])
        check_compiled(log, STAGE, files)
        shutil.make_archive(str(OUT / Path(archive).stem), "zip", STAGE / "addin", Path(BUNDLE).name)
        check_archive(OUT / archive, STAGE, files)
    except BaseException:
        # Không để lại gói chưa qua kiểm.
        for name in (setup, archive):
            (OUT / name).unlink(missing_ok=True)
        raise
    write_file_list(OUT / f"X-Enterprise-Files-{version}.json", STAGE, plan, version, revision)
    finish_assets(OUT, version)


def revit_families() -> dict[Path, Path]:
    resources = ROOT / "addin/XMep/Revit/resources"
    return {
        Path("XMEP") / p.relative_to(resources): p for p in resources.rglob("*.rfa", case_sensitive=False)
    }


def check_revit_families(revit: Path) -> None:
    expected = revit_families()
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
        for name in REVIT_FILES:
            if not (revit / name).is_file() or not (revit / name).stat().st_size:
                raise FileNotFoundError(f"Gói Revit chưa đủ thành phần: {name}")
        check_revit_families(revit)
        options.append("/DWithRevit")
    return [
        *options,
        f"/DAppVersion={version}",
        f"/DStage={stage}",
        f"/DSetupBase={Path(setup).stem}",
        str(iss),
    ]


if __name__ == "__main__":
    main()
