import argparse
import re
import tomllib
import unittest
from pathlib import Path

from xmcp import __version__, cli
from xmcp.cad_bridge import BridgeClient
from xmcp.doctor import real_env

ROOT = Path(__file__).resolve().parents[1]


class ReleaseTest(unittest.TestCase):
    def test_extra_tests_run_in_project_environment(self) -> None:
        from unittest.mock import patch

        from scripts import check_project

        with (
            patch("sys.argv", ["check_project.py", "--extras-only"]),
            patch.object(check_project, "run") as run,
        ):
            check_project.main()
        self.assertEqual(len(run.call_args_list), 3)
        for call in run.call_args_list:
            self.assertEqual(call.args[0], check_project.PY)

    def test_public_configuration(self) -> None:
        sample = (ROOT / ".env.example").read_text(encoding="utf-8")
        keys = dict(re.findall(r"^([A-Z_]+)=(.*)$", sample, re.MULTILINE))
        for key, value in keys.items():
            if "TOKEN" in key:
                self.assertEqual(value, "")
        for file in (ROOT / "src/xmcp").glob("*.py"):
            source = file.read_text(encoding="utf-8")
            for key in re.findall(r'"((?:XMCP|DHCB)_[A-Z_]*[A-Z])"', source):
                self.assertIn(key, keys, msg=file.name)
        ignored = (ROOT / ".gitignore").read_text(encoding="utf-8").splitlines()
        for rule in (".env", ".env.*", "!.env.example", "*.pem", "*.key"):
            self.assertIn(rule, ignored)

    def test_cli_options_and_defaults(self) -> None:
        parser = cli.build_parser()
        args = parser.parse_args(["serve"])
        self.assertEqual((args.host, args.port), ("127.0.0.1", 8930))
        commands = [parser]
        while commands:
            current = commands.pop()
            for action in current._actions:
                if isinstance(action, argparse._SubParsersAction):
                    commands.extend(action.choices.values())
                for flag in action.option_strings:
                    self.assertNotRegex(flag, r"^--(?:token|password|secret|api-key)$")

    def test_gate_matches_ci(self) -> None:
        config = (ROOT / "xt.yaml").read_text(encoding="utf-8")
        ci = (ROOT / ".github/workflows/ci.yml").read_text(encoding="utf-8")
        commands = dict(re.findall(r'^(\w+): "([^"]+)"', config, re.MULTILINE))
        self.assertEqual(commands["format_check"].replace(" --check", ""), commands["format"])
        for key in ("lint", "test", "typecheck", "build", "format_check", "setup"):
            self.assertTrue(commands[key])
            for command in commands[key].split(" && "):
                self.assertIn(command, ci)

    def test_release_documents(self) -> None:
        readme = (ROOT / "README.md").read_text(encoding="utf-8")
        for path in (".env.example", "docs/ops/RUNBOOK.md", "LICENSE", "SECURITY.md"):
            self.assertIn(f"]({path})", readme)
            self.assertTrue((ROOT / path).is_file())
        for word in ("Python 3.13", "pip install", "xmcp doctor", "check_project.py", "Đóng góp"):
            self.assertIn(word, readme)
        changelog = (ROOT / "CHANGELOG.md").read_text(encoding="utf-8")
        self.assertLess(changelog.index("## [Unreleased]"), changelog.index("## [0.4.0] - 2026-12-19"))
        manifest = tomllib.loads((ROOT / "pyproject.toml").read_text(encoding="utf-8"))
        self.assertEqual(manifest["project"]["license"], "MIT")
        self.assertTrue((ROOT / "LICENSE").read_text(encoding="utf-8").startswith("MIT License"))

    def test_upgrade_instructions_and_notices_match_installer(self) -> None:
        runbook = (ROOT / "docs/ops/RUNBOOK.md").read_text(encoding="utf-8")
        upgrade = runbook.split("## Trước khi nâng cấp")[1].split("## ")[0]
        self.assertEqual(re.findall(r"XMCP-Setup-([\d.]+)\.exe", upgrade), [__version__])
        notice = (ROOT / "installer/GHI-NGUON.md").read_text(encoding="utf-8").splitlines()[0]
        self.assertIn("X-Enterprise.exe", notice)
        self.assertIn("X-Enterprise.exe", (ROOT / "installer/xmcp.iss").read_text(encoding="utf-8"))

    def test_secret_fields_are_private(self) -> None:
        from unittest.mock import patch

        with patch.dict("os.environ", {"XMCP_TOKEN": "test-private-marker"}):
            env = real_env()
            self.assertNotIn("XMCP_TOKEN", env.environ)
            self.assertNotIn("test-private-marker", repr(env))
        marker = "test-private-marker"
        self.assertNotIn(marker, repr(BridgeClient("autocad", token=marker)))

    def test_versions(self) -> None:
        version = tomllib.loads((ROOT / "pyproject.toml").read_text(encoding="utf8"))["project"]["version"]
        self.assertEqual(__version__, version)
        self.assertEqual((ROOT / "VERSION").read_text(encoding="ascii").strip(), version)
        folder = ROOT / "addin/autocad"
        self.assertIn(
            f"<Version>{version}</Version>", (folder / "XmcpBridge.csproj").read_text(encoding="utf8")
        )
        self.assertIn(f'AppVersion="{version}"', (folder / "PackageContents.xml").read_text(encoding="utf8"))

    def test_uninstall_preserves_user_data(self) -> None:
        script = (ROOT / "installer/xmcp.iss").read_text(encoding="utf8").lower()
        # Đệ quy chỉ được đúng một chỗ: gói Python của bản X-MCP cũ, thứ bộ cài chép lại đầy đủ. Dữ liệu nằm cạnh đó.
        recursive = [line for line in script.splitlines() if "filesandordirs" in line]
        self.assertEqual(
            recursive, [r'type: filesandordirs; name: "{app}\python\lib\site-packages"; check: upgradingxmcp']
        )
        self.assertNotIn("deltree", script)
        self.assertIn("uninstalllogmode=overwrite", script)
        self.assertIn("uninstallable=touchsystem", script)
        self.assertIn("createuninstallregkey=touchsystem", script)
        for line in script.splitlines():
            if line.startswith('name: "{userprograms}') or 'destdir: "{userappdata}' in line:
                self.assertIn("check: touchsystem", line)

    def test_upgrade_drops_old_packages_only_in_an_xmcp_folder(self) -> None:
        """Chép đè không xoá gói cũ: 0.0.1 và 0.5.0 từng nằm chung. Thư mục lạ có sẵn python thì không được đụng."""
        script = (ROOT / "installer/xmcp.iss").read_text(encoding="utf8")
        guard = script.split("function UpgradingXmcp: Boolean;", 1)[1].split("\nend;", 1)[0]
        self.assertEqual(
            guard.split("begin", 1)[1].strip(), r"Result := FileExists(ExpandConstant('{app}\chay_hub.pyw'));"
        )
        # Xoá được vì bộ cài chép lại đủ: dòng nguồn không được thêm Excludes hay Check.
        self.assertIn(
            r'Source: "{#Stage}\python\*"; DestDir: "{app}\python"; Flags: recursesubdirs createallsubdirs ignoreversion'
            "\n",
            script,
        )
        self.assertIn("\nAllowCancelDuringInstall=no\n", script)
        ready = script.split("function PrepareToInstall", 1)[1].split("\nend;", 1)[0]
        self.assertIn("if not UpgradingXmcp then exit;", ready)
        self.assertIn("Win32_Process -ErrorAction Stop", ready)
        self.assertIn("if ($busy) { exit 1 }", ready)
        self.assertIn("or (Code <> 0) then", ready)
        # Chỉ bỏ qua hub khi chính bộ cài sẽ tắt nó.
        self.assertLess(ready.index("if TouchSystem then"), ready.index("-notmatch"))
        copying = script.split("procedure CurStepChanged", 1)[1].split("\nend;", 1)[0]
        self.assertLess(copying.index("/End /TN XMCP-Hub"), copying.index("Sleep(3000);"))

    def test_updates_defer_when_the_hub_is_in_use_or_disabled(self) -> None:
        script = (ROOT / "installer/xmcp.iss").read_text(encoding="utf8")
        startup = (ROOT / "desktop/XEnterprise/Program.cs").read_text(encoding="utf8")
        mutex = re.findall(r"^SetupMutex=(.+)$", script, re.MULTILINE)
        self.assertEqual(len(mutex), 1)
        self.assertIn(f'Mutex.TryOpenExisting("{mutex[0]}"', startup)
        ready = script.split("function PrepareToInstall", 1)[1].split("\nend;", 1)[0]
        for field in ("Get-NetTCPConnection -ErrorAction Stop", "OwningProcess", "Enabled", "exit 2"):
            self.assertIn(field, ready)
        self.assertIn("WAITFOREXIT", ready)

    def test_installer_ships_the_desktop_app(self) -> None:
        script = (ROOT / "installer/xmcp.iss").read_text(encoding="utf8")
        self.assertIn('Filename: "{app}\\desktop\\X-Enterprise.exe"; Parameters: "--page launch"', script)
        self.assertIn('DestDir: "{app}\\launcher"', script)  # lối tắt cũ còn trỏ vào đây
        self.assertIn("AppName=X-Enterprise", script)
        for module in ("files", "chat", "studio", "launch"):
            self.assertIn(
                f'Filename: "{{app}}\\desktop\\X-Enterprise.exe"; Parameters: "--module {module}"', script
            )
        self.assertIn('DestName: "X-Explorer.exe"', script)
        for name in ("X-Enterprise.exe", "X-Explorer.exe", "X-Launch.exe", "AI-Launch.exe"):
            self.assertIn(f"Running('{name}')", script)
        build = (ROOT / "scripts/build-installer.py").read_text(encoding="utf8")
        self.assertIn('"sync_xtyping.py", "--check"', build)
        self.assertLess(build.index("pin = verified_core()"), build.index("shutil.rmtree(STAGE)"))
        self.assertLess(build.index("if verified_core() != pin"), build.index('"publish"'))
        self.assertLess(build.index('"publish"'), build.rindex("if verified_core() != pin"))
        self.assertLess(build.rindex("if verified_core() != pin"), build.index("run([find_iscc()"))
        self.assertLess(build.index('"publish"'), build.index("write_text(notices()"))
