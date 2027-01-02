"""Build with local Autodesk references only. Run --core for the independent routing test."""

import argparse
import os
import re
import shutil
import subprocess
import tempfile
from pathlib import Path
from uuid import UUID
from xml.etree import ElementTree

ROOT = Path(__file__).resolve().parent
REV = ROOT / "Revit"
PUB = ROOT / "Publish"
ENTRIES = {
    "XMEP.addin": ("XMEP.Pro.Single.dll", "XMEP.Professional"),
    "XMEP.Publish.addin": ("XMEP.Issue.R79.2024.dll", "XMEP.Issue.App"),
}


def product_version() -> str:
    version = (ROOT.parents[1] / "VERSION").read_text("ascii").strip()
    if not re.fullmatch(r"(?:0|[1-9][0-9]*)(?:\.(?:0|[1-9][0-9]*)){2}", version):
        raise ValueError("Sai phiên bản X-Enterprise")
    return version


def manifests(templates: list[Path]) -> dict[str, str]:
    """Chỉ đăng ký hai ứng dụng đã dựng trong thư mục XMEP cạnh manifest."""
    ids: set[UUID] = set()
    result: dict[str, str] = {}
    for template in templates:
        name = template.stem
        root = ElementTree.parse(template).getroot()  # noqa: S314 - mẫu cố định trong mã nguồn
        if name not in ENTRIES or name in result or root.tag != "RevitAddIns" or len(root) != 1:
            raise ValueError(f"Sai manifest {name}")
        entry = root[0]
        dll, app = ENTRIES[name]
        if (
            entry.tag != "AddIn"
            or entry.get("Type") != "Application"
            or any(len(entry.findall(k)) != 1 for k in ("Assembly", "FullClassName", "AddInId"))
            or entry.findtext("Assembly") != dll
            or entry.findtext("FullClassName") != app
        ):
            raise ValueError(f"Sai ứng dụng trong {name}")
        key = UUID(entry.findtext("AddInId") or "")
        if not key.int or key in ids:
            raise ValueError(f"AddInId trống hoặc trùng trong {name}")
        ids.add(key)
        entry.findall("Assembly")[0].text = "XMEP\\" + dll
        result[name] = ElementTree.tostring(root, encoding="unicode", xml_declaration=True)
    if result.keys() != ENTRIES.keys():
        raise ValueError("Thiếu manifest X-MEP")
    return result


def run_tool(executable: Path, *args: str | Path, timeout: int = 180) -> None:
    """Chỉ chạy theo đường dẫn tuyệt đối với đối số tách riêng, không dùng shell."""
    if not executable.is_absolute() or not executable.is_file():
        raise FileNotFoundError(executable)
    subprocess.run([executable, *args], cwd=REV, check=True, timeout=timeout)  # noqa: S603 - công cụ dựng cục bộ


def sign(out: Path, thumbprint: str) -> None:
    if not re.fullmatch("[A-Fa-f0-9]{40}", thumbprint):
        raise ValueError("Sai dấu vân tay chứng thư ký mã")
    shell = (
        Path(os.environ.get("SystemRoot", "C:/Windows")) / "System32/WindowsPowerShell/v1.0/powershell.exe"
    )
    run_tool(shell, "-NoProfile", "-NonInteractive", "-File", ROOT / "sign_revit.ps1", out, thumbprint)


def build(out: Path, api: Path, core: bool, thumbprint: str | None = None) -> None:
    registrations: dict[str, str] = {}
    if not core:
        for name in ("RevitAPI.dll", "RevitAPIUI.dll", "Xceed.Wpf.AvalonDock.dll"):
            if not (api / name).is_file():
                raise FileNotFoundError(f"Thiếu thư viện Revit 2024: {api / name}")
        registrations = manifests(
            [REV / "resources/XMEP.addin.template", PUB / "XMEP.Publish.addin.template"]
        )
        if out.name != "XMEP" or (out.parent.exists() and any(out.parent.iterdir())):
            raise FileExistsError("Cần thư mục đóng gói trống dành riêng cho Revit 2024")
    installed = shutil.which("dotnet")
    if not installed:
        raise FileNotFoundError("Cần .NET SDK 10")
    dotnet = Path(installed).resolve()
    sdk = subprocess.check_output(  # noqa: S603 - đường dẫn tuyệt đối, đối số cố định
        [dotnet, "--list-sdks"], text=True, timeout=30
    ).splitlines()
    candidates = [s.split(" [", 1) for s in sdk if s.startswith("10.") and " [" in s]
    if not candidates:
        raise FileNotFoundError("Cần .NET SDK 10")
    version, location = candidates[-1]
    csc = Path(location.rstrip("]")) / version / "Roslyn/bincore/csc.dll"
    windows = Path(os.environ["SystemRoot"])
    refs = [
        Path(line.strip('"')[3:].replace("@WIN@", str(windows)).replace("@REVIT@", str(api)))
        for line in (REV / "references.txt").read_text(encoding="utf-8-sig").splitlines()
        if line.strip()
    ]
    common = [p for p in refs if p.parent != api]
    out.mkdir(parents=True, exist_ok=core)
    version_file = out / "Version.g.cs"
    version_file.write_text(
        f'[assembly: System.Reflection.AssemblyVersion("{product_version()}.0")]\n', encoding="ascii"
    )

    def compile_cs(
        name: str, files: list[Path], libraries: list[Path], options: tuple[str, ...] = ()
    ) -> None:
        for item in libraries:
            if not item.is_file():
                raise FileNotFoundError(item)
        kind = "exe" if name.endswith(".exe") else "library"
        run_tool(
            dotnet,
            csc,
            "/noconfig",
            "/nostdlib",
            "/nologo",
            "/platform:x64",
            "/optimize+",
            "/deterministic+",
            "/codepage:65001",
            f"/target:{kind}",
            "/define:NET48,REVIT2024,R24,R24PLUS",
            f"/out:{out / name}",
            *(f"/r:{item}" for item in libraries),
            *options,
            version_file,
            *files,
        )

    def module(name: str, deps: tuple[str, ...] = ()) -> None:
        libraries = (
            common if name == "Core" else [p for p in refs if name == "Route" or "AvalonDock" not in p.name]
        )
        options = (f"@{name}.rsp",) if (REV / f"{name}.rsp").exists() else ()
        compile_cs(
            f"XMEP.Pro.{name}.dll",
            sorted((REV / "src" / name).glob("*.cs")),
            libraries + [out / f"XMEP.Pro.{d}.dll" for d in deps],
            options,
        )

    module("Core")
    if core:
        compile_cs(
            "OrderTest.exe",
            [
                REV / "tests/OrderTest.cs",
                REV / "tests/RulesTest.cs",
                REV / "src/Single/ActiveSession.cs",
                REV / "src/Single/PreviewSlot.cs",
            ],
            common + [out / "XMEP.Pro.Core.dll"],
        )
        version_file.unlink()
        run_tool(out / "OrderTest.exe", timeout=60)
        return
    module("Main", ("Core",))
    for name in ("Dim", "Level", "Route"):
        module(name)
    module("Single", ("Main", "Level", "Dim", "Route"))
    fx = windows / "Microsoft.NET/Framework64/v4.0.30319"
    libraries = [p for p in refs if "AvalonDock" not in p.name]
    # Windows.Data.Pdf exposes IDisposable through the .NET Framework facade.
    libraries.append(fx / "System.Runtime.dll")
    libraries.append(fx / "System.Runtime.WindowsRuntime.dll")
    libraries.extend(
        windows / f"System32/WinMetadata/Windows.{n}.winmd"
        for n in ("Data", "Foundation", "Storage", "Graphics", "UI")
    )
    compile_cs(
        "XMEP.Issue.R79.2024.dll",
        sorted(p for p in PUB.glob("*.cs") if p.name not in {"Cad.cs", "Frame76.cs"}),
        libraries,
        (f"/resource:{PUB / 'Issue.png'},issue.png",),
    )
    version_file.unlink()
    run_tool(dotnet, "build", PUB / "Layout.csproj", "-c", "Release", "-o", out)
    shutil.copytree(REV / "resources", out, dirs_exist_ok=True, ignore=shutil.ignore_patterns("*.template"))
    shutil.copy2(ROOT / "THIRD-PARTY.txt", out)
    # Compile beside the staged add-in. Some Windows accounts cannot reopen a
    # Python-created private directory from a child process.
    with tempfile.NamedTemporaryFile(dir=out.parent, suffix=".exe", delete_on_close=False) as temp:
        temp.close()
        verify = Path(temp.name)
        run_tool(
            fx / "csc.exe",
            "/nologo",
            "/platform:x64",
            f"/out:{verify}",
            f"/r:{fx / 'System.Xaml.dll'}",
            f"/r:{fx / 'System.IO.Compression.dll'}",
            f"/r:{fx / 'System.ValueTuple.dll'}",
            f"/r:{fx / 'System.Xml.Linq.dll'}",
            f"/r:{fx / 'WPF/UIAutomationTypes.dll'}",
            *(
                f"/r:{fx / 'WPF' / (n + '.dll')}"
                for n in ("WindowsBase", "PresentationCore", "PresentationFramework")
            ),
            REV / "tests/Verify.cs",
            REV / "tests/ExportTest.cs",
            REV / "tests/WindowTest.cs",
        )
        run_tool(verify, out, api, timeout=90)
    for dll in ("XEnterprise.Mep.Layout.dll", *(item[0] for item in ENTRIES.values())):
        if not (out / dll).is_file() or not (out / dll).stat().st_size:
            raise FileNotFoundError(out / dll)
    if thumbprint is not None:
        sign(out, thumbprint)
    for name, xml in registrations.items():
        with (out.parent / name).open("x", encoding="utf8") as f:
            f.write(xml)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--core", action="store_true")
    parser.add_argument("--api", type=Path, default=Path(r"C:\Program Files\Autodesk\Revit 2024"))
    parser.add_argument("--output", type=Path)
    parser.add_argument("--sign-thumbprint", help="Ký DLL Revit bằng chứng thư CurrentUser/My")
    args = parser.parse_args()
    if args.core:
        if args.sign_thumbprint is not None:
            parser.error("--core không tạo gói ký")
        with tempfile.TemporaryDirectory() as temp:
            build(Path(temp), args.api.resolve(), True)
    elif args.output:
        build(args.output.resolve() / "XMEP", args.api.resolve(), False, args.sign_thumbprint)
    else:
        parser.error("Chọn --core hoặc --output <thư mục Addins/2024 trống để đóng gói>")
