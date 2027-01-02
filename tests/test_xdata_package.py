"""XD07: gói chỉ gồm thành phần được liệt kê. Chỉ dựng cây giả trong thư mục tạm, không chạy bộ cài."""

import base64
import hashlib
import importlib.util
import io
import json
import shutil
import subprocess
import sys
import tempfile
import unittest
import zipfile
from contextlib import redirect_stdout
from pathlib import Path
from types import ModuleType
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[1]
ISS = (ROOT / "installer/xmcp.iss").read_text(encoding="utf-8")
SITE = "python/Lib/site-packages"
# Tên và nội dung mồi: hồ sơ, mô hình, sao lưu, token và cấu hình của máy dựng.
BAIT = (
    "X-Data/Projects/A/ban-ve.dwg",
    "x-workspaces/projects/DA01/don-gia.xlsx",
    "workspaces/projects/DA01/don-gia.xlsx",
    "Models/rieng.gguf",
    "Backups/hub.db.bak",
    "bridge-token.txt",
    ".env",
)


def load(path: str) -> ModuleType:
    source = ROOT / path
    spec = importlib.util.spec_from_file_location(source.stem.replace("-", "_"), source)
    assert spec and spec.loader
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def put(root: Path, name: str, data: bytes | None = None) -> Path:
    path = root / name
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(name.encode() if data is None else data)
    return path


def row(name: str, data: bytes) -> str:
    digest = base64.urlsafe_b64encode(hashlib.sha256(data).digest()).decode().rstrip("=")
    return f"{name},sha256={digest},{len(data)}\n"


class IgnoreTest(unittest.TestCase):
    def test_git_never_sees_the_owners_files(self) -> None:
        private = (
            "x-workspaces/projects/DA01/don-gia.xlsx",
            "x-workspaces/office/mau.docx",
            "x-workspaces/temp/a.txt",
            "x-workspaces/Library/a.dwg",
            "x-workspaces/goc.txt",
            "workspaces/projects/DA01/don-gia.xlsx",
        )
        public = ("x-workspaces/office/README.md", "x-workspaces/projects/README.md")
        done = subprocess.run(
            ["git", "-C", str(ROOT), "check-ignore", "--no-index", "--stdin", "-z"],
            input="\0".join((*private, *public)).encode(),
            capture_output=True,
            timeout=30,
        )
        self.assertEqual(tuple(done.stdout.decode().split("\0")[:-1]), private)


class StageCase(unittest.TestCase):
    def setUp(self) -> None:
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        # Tên có dấu như thư mục thật của người dùng.
        self.base = Path(folder.name).resolve() / "Bộ cài thử"
        self.root = self.base / "root"
        self.stage = self.base / "out" / "stage"
        with patch.object(sys, "argv", ["build-installer.py"]):
            self.build = load("scripts/build-installer.py")
        patcher = patch.object(self.build, "ROOT", self.root)
        patcher.start()
        self.addCleanup(patcher.stop)
        self.tracked = {"LICENSE", "src/xmcp/__init__.py", "src/xmcp/data/xmep.txt"}
        for name in self.tracked:
            put(self.root, name)
        put(self.root, "requirements/runtime.txt", b"mcp==2.4.1 \\\n    --hash=sha256:00\n")
        self.make_stage()

    def make_stage(self) -> None:
        stage = self.stage
        for name in self.build.FIXED_FILES:
            put(stage, name)
        self.embed = self.base / "embed.zip"
        with zipfile.ZipFile(self.embed, "w") as z:
            for name in ("python.exe", "python315.zip", "python315._pth"):
                z.writestr(name, name)
                put(stage / "python", name)
        put(stage, "python/python315._pth", self.build.python_path("python315").encode("ascii"))
        site = stage / SITE
        put(site, "mcp/__init__.py")
        put(site, "bin/mcp.exe", b"#!C:\\may-dung\\python.exe")
        record = row("mcp/__init__.py", b"mcp/__init__.py")
        put(
            site,
            "mcp-2.4.1.dist-info/RECORD",
            f"../../bin/mcp.exe,,\n{record}mcp-2.4.1.dist-info/RECORD,,\n".encode(),
        )
        hub = ""
        for name in ("xmcp/__init__.py", "xmcp/data/xmep.txt"):
            put(site, name, f"src/{name}".encode())
            hub += row(name, f"src/{name}".encode())
        info = "x_mcp-0.7.0.dist-info"
        put(site, f"{info}/licenses/LICENSE", b"LICENSE")
        put(site, f"{info}/direct_url.json", b'{"url": "file:///C:/may-dung"}')
        hub += row(f"{info}/licenses/LICENSE", b"LICENSE") + f"{info}/direct_url.json,,\n{info}/RECORD,,\n"
        put(site, f"{info}/RECORD", hub.encode())
        put(site, "xmcp/build.txt")
        self.build.drop_build_machine_files(site)

    def check(self, *, with_mep: bool = False) -> set[str]:
        files: set[str] = self.build.package_catalog(self.stage, self.embed, self.tracked, with_mep=with_mep)
        self.build.check_tree(self.stage, files)
        return files

    def add_revit(self) -> None:
        for name in (*self.build.REVIT_FILES, self.build.REVIT_DEPS):
            put(self.stage, f"revit/{name}")
        for index in range(25):
            put(self.root, f"addin/XMep/Revit/resources/Nhom/{index}.rfa", b"family")
            put(self.stage, f"revit/XMEP/Nhom/{index}.rfa", b"family")


class PackageTest(StageCase):
    def add_to_hub(self, name: str) -> None:
        """Mồi nằm trong src được pip chép và ghi vào RECORD như tệp hợp lệ."""
        put(self.stage / SITE, name, b"moi")
        record = self.stage / SITE / "x_mcp-0.7.0.dist-info/RECORD"
        record.write_text(record.read_text("utf-8") + row(name, b"moi"), encoding="utf-8")

    def test_clean_stage_matches_the_catalog(self) -> None:
        files = self.check()
        on_disk = {p.relative_to(self.stage).as_posix() for p in self.stage.rglob("*") if p.is_file()}
        self.assertEqual(files, on_disk)
        self.assertIn(f"{SITE}/xmcp/data/xmep.txt", files)

    def test_build_machine_paths_are_removed(self) -> None:
        site = self.stage / SITE
        self.assertFalse((site / "bin").exists())
        self.assertFalse(list(site.rglob("direct_url.json")))
        for record in site.rglob("RECORD"):
            self.assertNotRegex(record.read_text("utf-8"), r"\.\./bin|direct_url")
        self.build.drop_build_machine_files(site)  # Chạy lại không lỗi.
        self.check()

    def test_bait_anywhere_in_the_stage_stops_the_build(self) -> None:
        for folder in ("", "desktop/", "launcher/", "python/", f"{SITE}/", "addin/XmcpBridge.bundle/"):
            for bait in BAIT:
                with self.subTest(folder + bait):
                    path = put(self.stage, folder + bait)
                    with self.assertRaisesRegex(ValueError, "ngoài danh mục"):
                        self.check()
                    path.unlink()
                    shutil.rmtree(self.stage / (folder + bait.split("/")[0]), ignore_errors=True)
        self.check()

    def test_bait_recorded_by_pip_is_still_rejected(self) -> None:
        for name in (
            "xmcp/data/kho_block_mep/don-gia.xlsx",
            "xmcp/nhap.py",
            "goi_rieng/__init__.py",
            "x_mcp-0.7.0.dist-info/licenses/LICENSE-khach.txt",
            "x_mcp-0.7.0.dist-info/ghi-chu.txt",
        ):
            with self.subTest(name):
                record = self.stage / SITE / "x_mcp-0.7.0.dist-info/RECORD"
                saved = record.read_bytes()
                self.add_to_hub(name)
                with self.assertRaisesRegex(ValueError, "ngoài danh mục"):
                    self.check()
                record.write_bytes(saved)
                (self.stage / SITE / name).unlink()

    def test_unpinned_or_escaping_dependency_is_rejected(self) -> None:
        site = self.stage / SITE
        extra = put(site, "la-1.0.dist-info/RECORD", b"la-1.0.dist-info/RECORD,,\n")
        with self.assertRaisesRegex(ValueError, "chưa khóa"):
            self.check()
        shutil.rmtree(extra.parent)
        record = site / "mcp-2.4.1.dist-info/RECORD"
        saved = record.read_bytes()
        for name in ("../../../desktop/moi.txt", "../thoat.txt", "/tmp/moi", "C:/moi.txt"):  # noqa: S108 - chuỗi đầu vào đối kháng, không ghi ra /tmp
            with self.subTest(name):
                record.write_bytes(saved + f"{name},,\n".encode())
                with self.assertRaises(ValueError):
                    self.check()
        record.write_bytes(saved)
        self.check()

    def test_missing_dependency_is_rejected(self) -> None:
        for name in ("mcp-2.4.1.dist-info", "x_mcp-0.7.0.dist-info"):
            with self.subTest(name):
                folder = self.stage / SITE / name
                folder.rename(self.base / name)
                with self.assertRaises(ValueError):
                    self.check()
                (self.base / name).rename(folder)

    def test_changed_missing_or_empty_component_is_rejected(self) -> None:
        for name in (
            "python/python.exe",
            "python/python315._pth",
            f"{SITE}/mcp/__init__.py",
            f"{SITE}/xmcp/data/xmep.txt",
            f"{SITE}/x_mcp-0.7.0.dist-info/licenses/LICENSE",
        ):
            with self.subTest(name):
                path = self.stage / name
                saved = path.read_bytes()
                path.write_bytes(b"token moi")
                with self.assertRaisesRegex(ValueError, "khác nguồn"):
                    self.check()
                path.write_bytes(saved)
        exe = self.stage / "desktop/X-Enterprise.exe"
        exe.write_bytes(b"")
        with self.assertRaisesRegex(ValueError, "rỗng"):
            self.check()
        exe.unlink()
        with self.assertRaisesRegex(ValueError, "thiếu"):
            self.check()

    def test_empty_folder_and_link_are_rejected(self) -> None:
        folder = self.stage / "desktop/Khach A"
        folder.mkdir()
        with self.assertRaisesRegex(ValueError, "ngoài danh mục"):
            self.check()
        folder.rmdir()
        outside = self.base / "x-workspaces"
        put(outside, "moi.dwg")
        link = self.stage / "python/du-lieu"
        try:
            link.symlink_to(outside, target_is_directory=True)
        except OSError:
            # Windows không có quyền symlink thì dùng junction, chỉ trong thư mục tạm.
            made = subprocess.run(["cmd", "/c", "mklink", "/J", str(link), str(outside)], capture_output=True)
            self.assertEqual(made.returncode, 0)
        with self.assertRaisesRegex(ValueError, "liên kết"):
            self.check()
        link.unlink() if link.is_symlink() else link.rmdir()
        self.assertTrue((outside / "moi.dwg").is_file())

    def test_mep_is_listed_only_when_included(self) -> None:
        for name in self.build.MEP_FILES:
            put(self.stage, name)
        with self.assertRaisesRegex(ValueError, "ngoài danh mục"):
            self.check()
        self.assertLessEqual(set(self.build.MEP_FILES), self.check(with_mep=True))

    def test_revit_package_takes_only_listed_files(self) -> None:
        self.add_revit()
        self.assertEqual(
            sum(name.startswith("revit/") for name in self.check()), 26 + len(self.build.REVIT_FILES)
        )
        for bait in ("revit/XMEP/Mau.rvt", "revit/khach.addin", "revit/XMEP/Nhom/gia.xlsx"):
            with self.subTest(bait):
                path = put(self.stage, bait)
                with self.assertRaisesRegex(ValueError, "ngoài danh mục"):
                    self.check()
                path.unlink()

    def test_script_installs_every_listed_file_and_nothing_else(self) -> None:
        for revit in (False, True):
            if revit:
                self.add_revit()
            files = self.check()
            plan = self.build.installed_files(ISS, files)
            self.assertEqual({item["source"] for item in plan.values()}, files)
            self.assertEqual(plan["{app}/desktop/X-Enterprise.exe"]["when"], "always")
            self.assertEqual(plan["{app}/desktop/X-Explorer.exe"]["when"], "upgrade")
            bundle = "{userappdata}/Autodesk/ApplicationPlugins/XmcpBridge.bundle/PackageContents.xml"
            self.assertEqual(plan[bundle]["when"], "system")
            self.assertEqual("{app}/revit-ownership/XMEP.addin" in plan, revit)
            self.assertFalse(
                [name for name in plan if name.startswith("{app}/python/Lib/site-packages/bin/")]
            )

    def test_script_cannot_take_files_from_elsewhere(self) -> None:
        files = self.check()
        for line in (
            r'Source: "C:\x-workspaces\*"; DestDir: "{app}"',
            r'Source: "{#Stage}\..\*"; DestDir: "{app}"',
            r'Source: "{userappdata}\XMCP\autocad-bridge-token.txt"; DestDir: "{app}"; Flags: external',
            r'Source: "{#Stage}\khong-co\*"; DestDir: "{app}"',
            r'Source: "{#Stage}\chay_hub.pyw"; DestDir: "{app}"; Check: KhongBiet',
            '#include "them.iss"',
        ):
            with self.subTest(line), self.assertRaises(ValueError):
                self.build.installed_files(ISS.replace("[Files]\n", f"[Files]\n{line}\n", 1), files)
        with self.assertRaises(ValueError):  # Tệp có trong danh mục nhưng bộ cài bỏ sót.
            self.build.installed_files(ISS, files | {"desktop/them/khac.dll"})

    def test_compiler_log_must_match(self) -> None:
        files = self.check()
        log = "".join(f"   Compressing: {self.stage}\\{name.replace('/', chr(92))}\n" for name in files)
        log += "   Compressing Setup program executable\n"
        self.build.check_compiled(log, self.stage, files)
        for bad in (
            log + f"   Compressing: {self.stage}\\moi.txt\n",
            log + "   Compressing: C:\\x-workspaces\\Projects\\A\\ban-ve.dwg\n",
            log.split("\n", 1)[1],
            "",
        ):
            with self.assertRaises(ValueError):
                self.build.check_compiled(bad, self.stage, files)

    def test_zip_must_match(self) -> None:
        files = self.check()
        archive = Path(
            shutil.make_archive(str(self.base / "bridge"), "zip", self.stage / "addin", "XmcpBridge.bundle")
        )
        self.build.check_archive(archive, self.stage, files)
        with zipfile.ZipFile(archive, "a") as z:
            z.writestr("XmcpBridge.bundle/bridge-token.txt", "moi")
        with self.assertRaisesRegex(ValueError, "ngoài danh mục"):
            self.build.check_archive(archive, self.stage, files)
        put(self.stage, "addin/XmcpBridge.bundle/PackageContents.xml", b"doi")
        shutil.make_archive(str(self.base / "bridge"), "zip", self.stage / "addin", "XmcpBridge.bundle")
        put(self.stage, "addin/XmcpBridge.bundle/PackageContents.xml", b"khac")
        with self.assertRaisesRegex(ValueError, "khác nguồn"):
            self.build.check_archive(archive, self.stage, files)

    @unittest.skipUnless(sys.platform == "win32" and shutil.which("iscc"), "cần Inno Setup 6")
    def test_real_compiler_takes_only_the_catalog(self) -> None:
        """Chỉ biên dịch từ cây giả. Không chạy tệp .exe tạo ra."""
        for name in BAIT:
            put(self.root, name)
        files = self.check()
        iss = put(self.stage.parent, "xmcp.iss", ISS.encode("utf-8-sig"))
        args = self.build.compiler_args("0.7.0", self.stage, iss)
        with redirect_stdout(io.StringIO()):
            log = self.build.logged_run([self.build.find_iscc(), *args])
        self.assertTrue((self.stage.parent / "X-Enterprise-Setup-0.7.0.exe").is_file())
        self.build.check_compiled(log, self.stage, files)
        put(self.stage, "python/bridge-token.txt")
        with redirect_stdout(io.StringIO()):
            log = self.build.logged_run([self.build.find_iscc(), *args])
        with self.assertRaisesRegex(ValueError, "ngoài danh mục.*bridge-token"):
            self.build.check_compiled(log, self.stage, files)

    def test_uncommitted_source_stops_the_build(self) -> None:
        git = shutil.which("git")
        assert git
        repo = self.base / "kho"
        put(repo, ".gitignore", b"*.rieng.cs\nobj/\n")
        put(repo, "src/xmcp/__init__.py", b"")
        put(repo, "VERSION", b"0.7.0\n")
        run = [git, "-C", str(repo), "-c", "user.name=t", "-c", "user.email=t@invalid"]
        for args in (["init", "-q"], ["add", "."], ["commit", "-qm", "goc", "--no-gpg-sign"]):
            subprocess.run([*run, *args], check=True, capture_output=True)
        put(repo, "desktop/XEnterprise/obj/sinh.cs")
        put(repo, "desktop/ghi-chu.txt")
        self.assertEqual(self.build.unclean_sources(git, repo), [])
        put(repo, "VERSION", b"0.7.1\n")  # Số phiên bản đi vào gói và tên bộ cài.
        self.assertEqual(self.build.unclean_sources(git, repo), ["VERSION"])
        put(repo, "VERSION", b"0.7.0\n")
        put(repo, "src/xmcp/__init__.py", b"TOKEN = 1")
        put(repo, "desktop/XEnterprise/Khoa.cs")
        put(repo, "addin/khoa.rieng.cs")
        put(repo, "launcher/moi.py")
        subprocess.run([*run, "add", "launcher/moi.py"], check=True, capture_output=True)
        self.assertEqual(
            self.build.unclean_sources(git, repo),
            ["addin/khoa.rieng.cs", "desktop/XEnterprise/Khoa.cs", "launcher/moi.py", "src/xmcp/__init__.py"],
        )

    def test_build_path_inside_a_binary_is_rejected(self) -> None:
        root = self.base / "May-Dung"
        self.build.check_no_build_path(self.stage, root)
        for encoding in ("utf-8", "utf-16-le"):
            with self.subTest(encoding):
                put(self.stage, "desktop/X-Enterprise.exe", b"MZ" + str(root).encode(encoding).upper())
                with self.assertRaisesRegex(ValueError, "đường dẫn của máy dựng"):
                    self.build.check_no_build_path(self.stage, root)

    def test_tracked_files_come_from_git_only(self) -> None:
        git = shutil.which("git")
        assert git
        tracked = self.build.tracked_files(git, ROOT)
        self.assertIn("src/xmcp/data/kho_block_mep/danh-muc.json", tracked)
        self.assertIn("LICENSE", tracked)
        self.assertFalse(
            [name for name in tracked if name.startswith(("x-workspaces/projects/DA", "workspaces/"))]
        )

    def test_main_checks_before_and_after_compiling(self) -> None:
        main = (
            (ROOT / "scripts/build-installer.py")
            .read_text("utf-8")
            .split("def main()", 1)[1]
            .split("\ndef ", 1)[0]
        )
        steps = ("unclean_sources(", "find_iscc(", "drop_build_machine_files(", "package_catalog(", "check_tree(",
                 "check_no_build_path(", "logged_run(", "check_compiled(",
                 "make_archive(", "check_archive(", "finish_assets(")  # fmt: skip
        places = [main.index(step) for step in steps]
        self.assertEqual(places, sorted(places))


class InstalledTest(StageCase):
    """So bản đã cài với danh sách đi kèm gói, trên thư mục giả lập kết quả chép của bộ cài."""

    def setUp(self) -> None:
        super().setUp()
        self.verify = load("installer/kiem-sau-cai.py")
        self.add_revit()
        plan = self.build.installed_files(ISS, self.check())
        self.record = self.build.write_file_list(self.base / "ds.json", self.stage, plan, "0.7.0", "abc")
        self.assertEqual(json.loads((self.base / "ds.json").read_text("utf-8")), self.record)
        self.roots = {"{app}": self.base / "app", "{userappdata}": self.base / "roaming"}

    def install(self, *when: str) -> None:
        for name, item in self.build.installed_files(ISS, self.check()).items():
            if item["when"] in when:
                top, rest = name.split("/", 1)
                put(self.roots[top], rest, (self.stage / item["source"]).read_bytes())

    def problems(self, mode: str) -> list[str]:
        found: list[str] = self.verify.compare(self.record, self.roots, mode)
        return found

    def test_list_has_no_build_machine_path(self) -> None:
        self.assertNotIn(str(self.base.parent), json.dumps(self.record, ensure_ascii=False))

    def test_clean_install_has_only_the_list(self) -> None:
        self.install("always")
        self.assertEqual(self.problems("sach"), [])
        for bait in BAIT:
            path = put(self.roots["{app}"], bait)
            self.assertEqual(self.problems("sach"), [f"thừa: {{app}}/{bait}"])
            path.unlink()

    def test_full_install_checks_components_and_leaves_data_alone(self) -> None:
        self.install("always", "system")
        app = self.roots["{app}"]
        for name in ("hub.db", "hub.log", "uninstall/unins000.exe"):
            put(app, name)
        put(app, f"{SITE}/xmcp/__pycache__/__init__.cpython-315.pyc")
        self.assertEqual(self.problems("day-du"), [])
        put(app, f"{SITE}/xmcp/__pycache__/la.cpython-315.pyc")
        put(app, "python/bridge-token.txt")
        put(self.roots["{userappdata}"], "Autodesk/Revit/Addins/2024/XMEP/Mau.rvt")
        put(self.roots["{userappdata}"], "Autodesk/Revit/Addins/2024/Khac.addin")  # Add-in của hãng khác.
        found = self.problems("day-du")
        self.assertEqual(len(found), 3, found)
        self.assertFalse([line for line in found if "Khac.addin" in line])

    def test_missing_and_changed_files_are_named(self) -> None:
        self.install("always")
        app = self.roots["{app}"]
        (app / "chay_hub.pyw").unlink()
        put(app, "python/python.exe", b"khac")
        self.assertEqual(
            self.problems("sach"), ["thiếu: {app}/chay_hub.pyw", "khác: {app}/python/python.exe"]
        )

    def test_upgrade_shortcut_helper_is_optional(self) -> None:
        self.install("always", "system", "upgrade")
        self.assertEqual(self.problems("day-du"), [])

    def run_tool(self, *argv: str) -> "subprocess.CompletedProcess[bytes]":
        command = [sys.executable, "-B", str(ROOT / "installer/kiem-sau-cai.py"), str(self.base / "ds.json")]
        return subprocess.run([*command, *argv], capture_output=True)

    def test_after_removal_only_data_remains(self) -> None:
        put(self.roots["{app}"], "hub.db")
        self.assertEqual(self.problems("da-go"), [])
        put(self.roots["{app}"], "chay_hub.pyw")
        self.assertEqual(self.problems("da-go"), ["còn sót: {app}/chay_hub.pyw"])

    def test_removal_check_uses_the_paths_proven_before(self) -> None:
        self.install("always")
        app, roaming = str(self.roots["{app}"]), self.roots["{userappdata}"]
        roaming.mkdir(parents=True)
        proof = str(self.base / "bien-ban.json")
        paths = ("--app", app, "--appdata", str(roaming))
        self.assertEqual(self.run_tool(*paths, "--che-do", "sach", "--ghi-bien-ban", proof).returncode, 0)
        removal = ("--che-do", "da-go", "--bien-ban", proof)
        self.assertEqual(self.run_tool(*removal).returncode, 1)  # Chưa gỡ.
        shutil.rmtree(app)
        self.assertEqual(self.run_tool(*removal).returncode, 0)
        # Đường dẫn gõ tay không còn được nhận, nên gõ sai không thể ra kết quả đạt.
        self.assertEqual(self.run_tool("--che-do", "da-go", "--app", app + "x").returncode, 2)
        self.assertEqual(self.run_tool(*removal, "--app", app + "x").returncode, 2)
        saved = json.loads(Path(proof).read_text("utf-8"))
        Path(proof).write_text(json.dumps({**saved, "revision": "khac"}), "utf-8")
        self.assertEqual(self.run_tool(*removal).returncode, 2)

    def test_command_reads_only_and_returns_a_result(self) -> None:
        self.install("always")
        command = ("--app", str(self.roots["{app}"]), "--appdata", str(self.base), "--che-do", "sach")
        before = sorted(self.base.rglob("*"))
        self.assertEqual(self.run_tool(*command).returncode, 0)
        self.assertEqual(sorted(self.base.rglob("*")), before)
        put(self.roots["{app}"], "token.txt")
        result = self.run_tool(*command, "--ghi-bien-ban", str(self.base / "khong.json"))
        self.assertEqual(result.returncode, 1)
        self.assertIn("thừa: {app}/token.txt", result.stdout.decode("utf-8"))
        self.assertFalse((self.base / "khong.json").exists())
        (self.base / "ds.json").write_text('{"version": "1", "revision": "a", "files": {}}', "utf-8")
        self.assertEqual(self.run_tool(*command).returncode, 2)
        shutil.rmtree(self.roots["{app}"])
        self.assertEqual(self.run_tool(*command).returncode, 2)

    def test_unreadable_folder_is_not_reported_as_clean(self) -> None:
        def denied(folder: Path, onerror: object = None) -> list[object]:
            assert callable(onerror)
            onerror(PermissionError("cấm đọc"))
            return []

        with patch.object(self.verify.os, "walk", denied), self.assertRaises(PermissionError):
            self.verify.walk("{app}/", self.base)


class UninstallScriptTest(unittest.TestCase):
    def test_install_and_removal_do_not_name_user_data(self) -> None:
        active = "\n".join(line for line in ISS.splitlines() if not line.lstrip().startswith((";", "//")))
        self.assertNotIn("[UninstallDelete]", active)
        self.assertNotIn("[Registry]", active)
        self.assertNotRegex(active, r"(?i)DelTree|x-workspaces")
        deletes = active.split("[InstallDelete]", 1)[1].split("[Icons]", 1)[0]
        folders = [line for line in deletes.splitlines() if "filesandordirs" in line]
        self.assertEqual(len(folders), 1)
        self.assertIn(r'"{app}\python\Lib\site-packages"; Check: UpgradingXmcp', folders[0])


if __name__ == "__main__":
    unittest.main()
