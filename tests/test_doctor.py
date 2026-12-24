from __future__ import annotations

import json
import os
import threading
import unittest
from http.server import BaseHTTPRequestHandler, HTTPServer
from typing import Any
from unittest import mock

from tests.fakes import HEALTH, make_env
from xmcp import doctor
from xmcp.doctor import (
    FAIL,
    OK,
    WARN,
    Env,
    HttpResult,
    Report,
    RunResult,
    _bridge_hosts,
    _http_get,
    _windows_profile,
    detect_host,
    run_doctor,
    suggest,
)

GIT = {"git": "/usr/bin/git"}
GIT_RUN = {"git --version": RunResult(0, "git version 2.43.0")}


def status(report: Report, check_id: str) -> str:
    return next(c.status for c in report.checks if c.id == check_id)


def detail(report: Report, check_id: str) -> str:
    return next(c.detail for c in report.checks if c.id == check_id)


class DetectHostTest(unittest.TestCase):
    def test_hosts(self) -> None:
        self.assertEqual(detect_host(make_env(system="Windows")), "windows")
        self.assertEqual(detect_host(make_env(system="Darwin")), "macos")
        self.assertEqual(detect_host(make_env()), "linux")
        self.assertEqual(detect_host(make_env(environ={"WSL_DISTRO_NAME": "Ubuntu"})), "wsl")
        self.assertEqual(detect_host(make_env(files={"/proc/version": "Linux ... Microsoft ..."})), "wsl")
        self.assertEqual(detect_host(make_env(system="Plan9")), "plan9")


class BasicChecksTest(unittest.TestCase):
    def test_old_python_fails(self) -> None:
        rep = run_doctor(make_env(python=(3, 12, 4), which=GIT, runs=GIT_RUN))
        self.assertEqual(status(rep, "python"), FAIL)
        self.assertTrue(rep.failed)

    def test_missing_git_fails(self) -> None:
        rep = run_doctor(make_env())
        self.assertEqual(status(rep, "git"), FAIL)

    def test_ok_linux_and_cli_listing(self) -> None:
        env = make_env(
            which={**GIT, "claude": "/bin/claude", "codex": "/bin/codex"},
            runs={
                **GIT_RUN,
                "claude --version": RunResult(0, "2.1 (Claude Code)"),
                "codex --version": RunResult(3, ""),
            },
        )
        rep = run_doctor(env)
        self.assertFalse(rep.failed)
        info = detail(rep, "ai-cli")
        self.assertIn("claude (2.1 (Claude Code))", info)
        self.assertIn("codex (--version thoát 3)", info)
        self.assertIn("chỉ hub", rep.suggestion["option"])

    def test_no_cli_warns_and_unrunnable_version(self) -> None:
        rep = run_doctor(make_env(which=GIT, runs={}))
        self.assertEqual(status(rep, "ai-cli"), WARN)
        self.assertIn("không chạy được", [c.title for c in rep.checks if c.id == "git"][0])


WIN_PF = "/mnt/c/Program Files/Autodesk"
WSL_ENV = {"WSL_DISTRO_NAME": "Ubuntu"}


def wsl_env(**kw: Any) -> Env:
    dirs = {
        "/mnt/c/Users": ["Public", "an"],
        WIN_PF: ["AutoCAD 2026", "Revit 2027", "Revit 2024", "AutoCAD LT 2026", "Other"],
    }
    dirs.update(kw.pop("dirs", {}))
    which = kw.pop("which", GIT)
    files: dict[str, str] = dict(kw.pop("files", {}))
    if not kw.pop("leftovers_only", False):  # mặc định: mỗi thư mục sản phẩm có tệp chạy được
        exe = {"AutoCAD": "acad.exe", "AutoCAD LT": "acadlt.exe", "Revit": "Revit.exe"}
        for entry in dirs[WIN_PF]:
            name = entry.rsplit(" ", 1)[0]
            if name in exe:
                files.setdefault(f"{WIN_PF}/{entry}/{exe[name]}", "")
    return make_env(environ=WSL_ENV, which=which, runs=kw.pop("runs", GIT_RUN), dirs=dirs, files=files, **kw)


class WslTest(unittest.TestCase):
    def test_option_a_when_nat_and_python_exe(self) -> None:
        env = wsl_env(
            which={**GIT, "python.exe": "/mnt/c/py/python.exe"},
            runs={
                **GIT_RUN,
                "wslinfo --networking-mode": RunResult(0, "nat"),
                "python.exe --version": RunResult(0, "Python 3.13.1"),
                "ip route show default": RunResult(0, "default via 172.20.0.1 dev eth0"),
            },
        )
        rep = run_doctor(env)
        self.assertEqual(rep.host, "wsl")
        self.assertTrue(rep.suggestion["option"].startswith("A"))
        self.assertEqual(status(rep, "bridge-revit"), WARN)
        self.assertIn("172.20.0.1:8765", detail(rep, "bridge-revit"))
        self.assertIn(
            "python.exe của Windows: Python 3.13.1", [c.title for c in rep.checks if c.id == "win-python"]
        )

    def test_option_b_when_mirrored_and_bridge_reachable(self) -> None:
        env = wsl_env(
            which={**GIT, "python.exe": "x"},
            runs={**GIT_RUN, "wslinfo --networking-mode": RunResult(0, "mirrored")},
            http={"http://127.0.0.1:8765/health": HttpResult(200, HEALTH)},
        )
        rep = run_doctor(env)
        self.assertTrue(rep.suggestion["option"].startswith("B"))
        self.assertEqual(status(rep, "bridge-revit"), OK)
        self.assertIn("app=revit version=1.2.3", detail(rep, "bridge-revit"))

    def test_undecided_without_python_exe_or_mirrored(self) -> None:
        rep = run_doctor(wsl_env())
        self.assertEqual(rep.suggestion["option"], "chưa chọn được")
        self.assertEqual(status(rep, "wsl-network"), WARN)
        self.assertEqual(status(rep, "win-python"), WARN)

    def test_autodesk_versions_and_lt(self) -> None:
        rep = run_doctor(wsl_env())
        ids = {c.id: c for c in rep.checks}
        self.assertIn("2024, 2027", ids["autodesk-revit"].title)
        self.assertEqual(ids["autodesk-revit"].status, "info")
        lt = [c for c in rep.checks if c.title.startswith("AutoCAD LT")][0]
        self.assertIn("LT không có đường plugin", lt.detail)

    def test_unsupported_revit_only_warns(self) -> None:
        rep = run_doctor(wsl_env(dirs={WIN_PF: ["Revit 2021"]}))
        self.assertEqual(status(rep, "autodesk-revit"), WARN)
        self.assertIn("2022–2027", detail(rep, "autodesk-revit"))

    def test_unsupported_autocad_only_warns_and_2022_is_supported(self) -> None:
        rep = run_doctor(wsl_env(dirs={WIN_PF: ["AutoCAD 2021"]}))
        self.assertEqual(status(rep, "autodesk-autocad"), WARN)
        rep = run_doctor(wsl_env(dirs={WIN_PF: ["AutoCAD 2022"]}))
        self.assertEqual(status(rep, "autodesk-autocad"), "info")

    def test_leftover_folder_without_executable_is_not_installed(self) -> None:
        rep = run_doctor(wsl_env(dirs={WIN_PF: ["AutoCAD 2022"]}, leftovers_only=True))
        self.assertIn("Không thấy AutoCAD hay Revit", [c.title for c in rep.checks])
        self.assertEqual(status(rep, "cad"), WARN)

    def test_no_autodesk_dir_or_no_products(self) -> None:
        rep = run_doctor(make_env(environ=WSL_ENV, which=GIT, runs=GIT_RUN))
        self.assertEqual(status(rep, "autodesk"), WARN)
        self.assertEqual(status(rep, "cad"), WARN)
        rep = run_doctor(wsl_env(dirs={WIN_PF: ["Other"]}))
        self.assertIn("Không thấy AutoCAD hay Revit", [c.title for c in rep.checks])

    def test_many_windows_profiles_need_override(self) -> None:
        rep = run_doctor(wsl_env(dirs={"/mnt/c/Users": ["an", "binh"]}))
        self.assertIn("XMCP_WIN_USER", detail(rep, "win-profile"))
        env = make_env(
            environ={**WSL_ENV, "XMCP_WIN_USER": "binh"},
            which=GIT,
            runs=GIT_RUN,
            dirs={"/mnt/c/Users": ["an", "binh"], WIN_PF: ["Revit 2027"]},
            files={
                "/mnt/c/Users/binh/AppData/Roaming/AI-Launch/config.json": json.dumps({"projects": [{}, {}]})
            },
        )
        rep = run_doctor(env)
        self.assertEqual(status(rep, "ai-launch"), OK)
        self.assertIn("2 dự án", [c.title for c in rep.checks if c.id == "ai-launch"][0])

    def test_no_users_dir(self) -> None:
        rep = run_doctor(make_env(environ=WSL_ENV, which=GIT, runs=GIT_RUN))
        self.assertIn("ổ C:", detail(rep, "win-profile"))

    def test_dhcb_install_detected_without_reading_token(self) -> None:
        base = "/mnt/c/Users/an/AppData/Roaming"
        env = wsl_env(
            dirs={
                f"{base}/Autodesk/ApplicationPlugins/DhcbTools.bundle": [],
                f"{base}/Autodesk/Revit/Addins/2027": ["DhcbTools.addin"],
            },
            files={f"{base}/DHCB/bridge-token.txt": "SECRET"},
        )
        rep = run_doctor(env)
        text = rep.to_text() + rep.to_json()
        self.assertEqual(status(rep, "dhcb-install"), OK)
        self.assertIn("AutoCAD bundle: có", detail(rep, "dhcb-install"))
        self.assertIn("Revit add-in: 2027", detail(rep, "dhcb-install"))
        self.assertNotIn("SECRET", text)

    def test_dhcb_install_lists_bundle_years(self) -> None:
        bundle = "/mnt/c/Users/an/AppData/Roaming/Autodesk/ApplicationPlugins/DhcbTools.bundle"
        env = wsl_env(dirs={bundle: [], f"{bundle}/Contents": ["2026", "2022", "backup-2026-x"]})
        self.assertIn("AutoCAD bundle: 2022, 2026;", detail(run_doctor(env), "dhcb-install"))


class WindowsTest(unittest.TestCase):
    def test_native_profile_is_explicit(self) -> None:
        self.assertEqual(_windows_profile(make_env(), "windows"), (None, "thiếu USERPROFILE"))
        home = "C:/Users/test"
        env = make_env(environ={"USERPROFILE": home})
        self.assertEqual(_windows_profile(env, "windows"), (home, ""))

    def test_wsl_ignores_unknown_and_duplicate_gateways(self) -> None:
        for route in ("default dev eth0", "default via 127.0.0.1"):
            env = make_env(runs={"ip route show default": RunResult(0, route)})
            self.assertEqual(_bridge_hosts(env, "wsl", 1), ["127.0.0.1"])

    def test_windows_host(self) -> None:
        appdata = r"C:\Users\an\AppData\Roaming"
        adsk = r"C:\Program Files\Autodesk"
        env = make_env(
            system="Windows",
            environ={"APPDATA": appdata, "ProgramFiles": r"C:\Program Files", "USERPROFILE": r"C:\Users\an"},
            which=GIT,
            runs=GIT_RUN,
            dirs={adsk: ["Revit 2027"]},
            files={f"{appdata}/AI-Launch/config.json": "{bad json", f"{adsk}/Revit 2027/Revit.exe": ""},
            http={
                "http://127.0.0.1:8766/health": HttpResult(200, "not json"),
                "http://127.0.0.1:8765/health": HttpResult(500, error="HTTP 500"),
            },
        )
        rep = run_doctor(env)
        self.assertEqual(rep.host, "windows")
        self.assertTrue(rep.suggestion["option"].startswith("C"))
        self.assertEqual(status(rep, "ai-launch"), WARN)
        self.assertIn("không phải JSON", detail(rep, "bridge-autocad"))
        self.assertIn("HTTP 500", detail(rep, "bridge-revit"))

    def test_hub_task_tells_which_copy_is_running(self) -> None:
        query = "schtasks /Query /TN XMCP-Hub /XML"

        def task(script: str) -> RunResult:
            xml = f'<Exec><Command>C:\\py\\pythonw.exe</Command><Arguments>"{script}"</Arguments></Exec>'
            return RunResult(0, "\0".join(xml))  # schtasks trả UTF-16, đọc như ANSI thì có byte 0 xen giữa

        def check(runs: dict[str, RunResult]) -> tuple[str, str]:
            rep = run_doctor(make_env(system="Windows", which=GIT, runs={**GIT_RUN, **runs}))
            return status(rep, "hub-task"), detail(rep, "hub-task")

        with mock.patch.object(doctor, "__file__", r"C:\X\repo\src\xmcp\doctor.py"):
            self.assertEqual(check({query: task(r"c:\x\repo\scripts\chay_hub.pyw")})[0], OK)
            state, note = check({query: task(r"C:\Users\an\X-MCP\scripts\chay_hub.pyw")})
            self.assertEqual((state, r"C:\Users\an\X-MCP" in note), (WARN, True))
            self.assertEqual(check({query: RunResult(1, "ERROR")})[0], "info")
            state, note = check(
                {query: task(r"C:\D? án\scripts\chay_hub.pyw")}
            )  # máy không ghi được chữ có dấu
            self.assertEqual((state, "Task Scheduler" in note), ("info", True))
            self.assertEqual(check({})[0], "info")
        with mock.patch.object(doctor, "__file__", r"C:\A&B; C\repo\src\xmcp\doctor.py"):
            self.assertEqual(check({query: task(r"C:\A&amp;B; C\repo\scripts\chay_hub.pyw")})[0], OK)
        with mock.patch.object(doctor, "__file__", r"C:\App\python\Lib\site-packages\xmcp\doctor.py"):
            self.assertEqual(check({query: task(r"C:\App\chay_hub.pyw")})[0], OK)  # bản cài một file

    def test_own_autocad_addin_is_enough(self) -> None:
        body = '{"status":"ok","app":"autocad","version":"0.5.0"}'
        adsk = os.path.join("P", "Autodesk")  # dấu phân cách theo máy chạy bài kiểm
        env = make_env(
            system="Windows",
            environ={"APPDATA": "A", "ProgramFiles": "P"},
            which=GIT,
            runs=GIT_RUN,
            dirs={"A/Autodesk/ApplicationPlugins/XmcpBridge.bundle": [], adsk: ["AutoCAD 2026"]},
            files={f"{adsk}/AutoCAD 2026/acad.exe": ""},
            http={"http://127.0.0.1:8776/health": HttpResult(200, body)},
        )
        rep = run_doctor(env)
        self.assertEqual((status(rep, "bridge-autocad"), status(rep, "xmcp-addin")), (OK, OK))
        self.assertIn("127.0.0.1:8776 → app=autocad", detail(rep, "bridge-autocad"))

    def test_windows_without_env_vars(self) -> None:
        rep = run_doctor(make_env(system="Windows", which=GIT, runs=GIT_RUN))
        self.assertEqual(status(rep, "autodesk"), WARN)
        self.assertEqual(status(rep, "ai-launch"), "info")

    def test_ai_launch_missing_file_and_odd_json(self) -> None:
        env = make_env(
            system="Windows", environ={"APPDATA": "A", "ProgramFiles": "P"}, which=GIT, runs=GIT_RUN
        )
        self.assertIn("chưa có", [c.title for c in run_doctor(env).checks if c.id == "ai-launch"][0])
        env = make_env(
            system="Windows",
            environ={"APPDATA": "A", "ProgramFiles": "P"},
            which=GIT,
            runs=GIT_RUN,
            files={"A/AI-Launch/config.json": "[]"},
        )
        self.assertIn("0 dự án", [c.title for c in run_doctor(env).checks if c.id == "ai-launch"][0])

    def test_ai_launch_with_wrong_nested_type_is_a_warning(self) -> None:
        for text in ('{"projects": 5}', '{"projects": null}', "[" * 200_000):
            env = make_env(
                system="Windows",
                environ={"APPDATA": "A", "ProgramFiles": "P"},
                which=GIT,
                runs=GIT_RUN,
                files={"A/AI-Launch/config.json": text},
            )
            title = [c.title for c in run_doctor(env).checks if c.id == "ai-launch"][0]
            self.assertIn("không đọc được", title)

    def test_health_body_not_object(self) -> None:
        env = make_env(
            system="Windows",
            environ={"APPDATA": "A", "ProgramFiles": "P"},
            which=GIT,
            runs=GIT_RUN,
            http={"http://127.0.0.1:8765/health": HttpResult(200, "[1]")},
        )
        self.assertIn("không đúng dạng", detail(run_doctor(env), "bridge-revit"))


class SuggestTest(unittest.TestCase):
    def test_non_cad_host(self) -> None:
        self.assertIn("macos", suggest("macos", {}, "n/a", False)["reason"])


class ReportTest(unittest.TestCase):
    def test_empty_report_has_counts_without_suggestion(self) -> None:
        text = Report("linux").to_text()
        self.assertNotIn("Gợi ý", text)
        self.assertIn("0 đạt · 0 cảnh báo · 0 lỗi", text)

    def test_json_and_text_shape(self) -> None:
        rep = run_doctor(make_env(which=GIT, runs=GIT_RUN))
        data = json.loads(rep.to_json())
        self.assertEqual(data["schema"], 1)
        self.assertEqual(data["host"], "linux")
        self.assertIn("đạt", rep.to_text())


class RealHttpTest(unittest.TestCase):
    def test_http_get_against_local_server(self) -> None:
        class H(BaseHTTPRequestHandler):
            def do_GET(self) -> None:  # noqa: N802 - tên phương thức do http.server quy định
                if self.path == "/health":
                    body = HEALTH.encode()
                    self.send_response(200)
                    self.end_headers()
                    self.wfile.write(body)
                elif self.path == "/redir":
                    self.send_response(302)
                    self.send_header("Location", "/health")
                    self.end_headers()
                else:
                    self.send_response(404)
                    self.end_headers()

            def log_message(self, *args: object) -> None:
                pass

        srv = HTTPServer(("127.0.0.1", 0), H)
        threading.Thread(target=srv.serve_forever, daemon=True).start()
        self.addCleanup(srv.server_close)
        self.addCleanup(srv.shutdown)
        base = f"http://127.0.0.1:{srv.server_port}"
        ok = _http_get(f"{base}/health", 2)
        self.assertEqual((ok.status, json.loads(ok.body)["app"]), (200, "revit"))
        self.assertEqual(_http_get(f"{base}/nope", 2).error, "HTTP 404")
        redirected = _http_get(f"{base}/redir", 2)
        self.assertNotEqual(redirected.status, 200)
        srv.shutdown()
        self.assertIsNone(_http_get(f"{base}/health", 1).status)


class RunResolvesExecutableTest(unittest.TestCase):
    def test_run_uses_path_resolved_executable(self) -> None:
        from unittest import mock

        from xmcp import doctor

        with (
            mock.patch("shutil.which", return_value=r"C:\npm\codex.cmd"),
            mock.patch("subprocess.run") as run,
        ):
            run.return_value.returncode = 0
            run.return_value.stdout = b"codex-cli 1\r\nm\xe0 l\r\n"  # \xe0 không phải UTF-8
            res = doctor._run(["codex", "--version"], 1.0)
        self.assertEqual(run.call_args.args[0], [r"C:\npm\codex.cmd", "--version"])  # .cmd trên Windows
        self.assertRegex(res.stdout if res else "", r"^codex-cli 1\nm. l$")
