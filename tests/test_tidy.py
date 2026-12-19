"""Dọn rác hàng loạt: danh sách thư mục được phép, tìm file, nhường tải máy, sao lưu và khôi phục."""

from __future__ import annotations

import contextlib
import io
import os
import subprocess
import tempfile
import unittest
from datetime import datetime
from pathlib import Path
from unittest import mock

from xmcp import cli, tidy

STAMP = datetime(2026, 12, 19, 21, 0, 0)


def dwg(path: Path, body: bytes = b"x" * 100, version: bytes = b"AC1032") -> Path:
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(version + body)
    return path


class TidyBase(unittest.TestCase):
    def setUp(self) -> None:
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.tmp = Path(tmp.name).resolve()
        home = mock.patch.dict(os.environ, {"XMCP_HOME": str(self.tmp / "hub")})
        home.start()
        self.addCleanup(home.stop)
        self.root = self.tmp / "duan"
        self.root.mkdir()


class AllowTest(TidyBase):
    def test_allow_list_forget_roundtrip(self) -> None:
        self.assertEqual(tidy.load_roots(), [])
        self.assertEqual(tidy.allow(self.root), self.root)
        tidy.allow(self.root)  # lặp không nhân đôi
        self.assertEqual(tidy.load_roots(), [self.root])
        self.assertTrue(tidy.forget(self.root))
        self.assertFalse(tidy.forget(self.root))
        self.assertEqual(tidy.load_roots(), [])

    def test_rejects_missing_directory_drive_root_and_home(self) -> None:
        with self.assertRaises(tidy.TidyError):
            tidy.allow(self.root / "khong-co")
        with self.assertRaises(tidy.TidyError):
            tidy.allow(Path(self.root.anchor))
        with self.assertRaises(tidy.TidyError):
            tidy.allow(Path.home())

    def test_corrupt_config_is_an_error_not_an_empty_list(self) -> None:
        tidy.config_path().parent.mkdir(parents=True, exist_ok=True)
        tidy.config_path().write_text("{không phải json", encoding="utf-8")
        with self.assertRaises(tidy.TidyError):
            tidy.load_roots()


class DiscoverTest(TidyBase):
    def test_finds_only_cleanable_dwg_in_stable_order(self) -> None:
        b = dwg(self.root / "b.DWG")
        a = dwg(self.root / "a.dwg")
        sub = dwg(self.root / "con" / "c.dwg")
        dwg(self.root / "ghi-chu.txt")
        dwg(self.root / tidy.BACKUP_DIR / "cu.dwg")  # bản sao lưu của chính ta: bỏ
        opened = dwg(self.root / "dang-mo.dwg")
        (self.root / "dang-mo.dwl").write_text("x")  # AutoCAD đang mở
        (self.root / "dang-mo2.dwl2").write_text("x")
        dwg(self.root / "dang-mo2.dwg")
        ro = dwg(self.root / "chi-doc.dwg")
        os.chmod(ro, 0o444)
        self.addCleanup(os.chmod, ro, 0o666)
        found = list(tidy.discover([self.root]))
        self.assertEqual(found, [a, b, sub])
        self.assertNotIn(opened, found)

    @unittest.skipIf(os.name == "nt", "symlink cần quyền đặc biệt trên Windows")
    def test_symlinks_are_skipped(self) -> None:
        real = dwg(self.tmp / "ngoai" / "that.dwg")
        (self.root / "lien-ket.dwg").symlink_to(real)
        (self.root / "thu-muc-ket").symlink_to(real.parent, target_is_directory=True)
        self.assertEqual(list(tidy.discover([self.root])), [])


class LoadGateTest(unittest.TestCase):
    def test_returns_at_once_when_idle(self) -> None:
        slept: list[float] = []
        ok = tidy.wait_until_idle(60, 85, read=lambda: tidy.Load(10, 40), sleep=slept.append)
        self.assertTrue(ok)
        self.assertEqual(slept, [])

    def test_waits_while_busy_then_proceeds(self) -> None:
        loads = iter([tidy.Load(95, 40), tidy.Load(30, 90), tidy.Load(30, 40)])
        slept: list[float] = []
        ok = tidy.wait_until_idle(60, 85, read=lambda: next(loads), sleep=slept.append, retry=7)
        self.assertTrue(ok)
        self.assertEqual(slept, [7, 7])  # đợi vì CPU cao, rồi vì RAM cao

    def test_gives_up_when_busy_too_long(self) -> None:
        clock = iter([0.0, 10.0, 20.0, 31.0])
        ok = tidy.wait_until_idle(
            60,
            85,
            read=lambda: tidy.Load(99, 99),
            sleep=lambda s: None,
            clock=lambda: next(clock),
            give_up=30,
        )
        self.assertFalse(ok)

    def test_threshold_is_inclusive(self) -> None:
        self.assertTrue(tidy.wait_until_idle(60, 85, read=lambda: tidy.Load(60, 85), sleep=lambda s: None))


class ProcessFileTest(TidyBase):
    def runner_that(self, new_body: bytes | None, ok: bool = True, version: bytes = b"AC1032") -> tidy.Runner:
        def run(path: Path) -> bool:
            if new_body is not None:
                path.write_bytes(version + new_body)
            return ok

        return run

    def test_cleaned_file_keeps_a_backup(self) -> None:
        path = dwg(self.root / "a.dwg", b"x" * 1000)
        result = tidy.tidy_file(path, self.runner_that(b"y" * 400), now=STAMP)
        self.assertEqual(result.status, "đã-dọn")
        self.assertEqual((result.before, result.after), (1006, 406))
        backup = self.root / tidy.BACKUP_DIR / "a.20261219-210000.dwg"
        self.assertEqual(backup.read_bytes(), b"AC1032" + b"x" * 1000)
        self.assertEqual(path.read_bytes(), b"AC1032" + b"y" * 400)

    def test_unchanged_file_leaves_no_backup(self) -> None:
        path = dwg(self.root / "a.dwg")
        result = tidy.tidy_file(path, self.runner_that(None), now=STAMP)
        self.assertEqual(result.status, "không-đổi")
        self.assertEqual(list((self.root / tidy.BACKUP_DIR).iterdir()), [])

    def test_failed_run_restores_original(self) -> None:
        path = dwg(self.root / "a.dwg", b"goc")
        result = tidy.tidy_file(path, self.runner_that(b"hong", ok=False), now=STAMP)
        self.assertEqual(result.status, "đã-khôi-phục")
        self.assertEqual(path.read_bytes(), b"AC1032goc")

    def test_changed_format_is_restored(self) -> None:
        path = dwg(self.root / "a.dwg", b"goc")
        result = tidy.tidy_file(path, self.runner_that(b"moi", version=b"AC1027"), now=STAMP)
        self.assertEqual(result.status, "đã-khôi-phục")
        self.assertIn("định dạng", result.note)
        self.assertEqual(path.read_bytes(), b"AC1032goc")

    def test_empty_or_missing_output_is_restored(self) -> None:
        path = dwg(self.root / "a.dwg", b"goc")

        def wipe(p: Path) -> bool:
            p.write_bytes(b"")
            return True

        self.assertEqual(tidy.tidy_file(path, wipe, now=STAMP).status, "đã-khôi-phục")
        self.assertEqual(path.read_bytes(), b"AC1032goc")

        def delete(p: Path) -> bool:
            p.unlink()
            return True

        self.assertEqual(tidy.tidy_file(path, delete, now=STAMP).status, "đã-khôi-phục")
        self.assertEqual(path.read_bytes(), b"AC1032goc")

    def test_runner_oserror_is_restored(self) -> None:
        path = dwg(self.root / "a.dwg", b"goc")

        def boom(p: Path) -> bool:
            p.write_bytes(b"AC1032nua")
            raise OSError("khong chay duoc")

        result = tidy.tidy_file(path, boom, now=STAMP)
        self.assertEqual(result.status, "đã-khôi-phục")
        self.assertEqual(path.read_bytes(), b"AC1032goc")

    def test_non_dwg_content_is_skipped_untouched(self) -> None:
        path = self.root / "gia.dwg"
        path.write_bytes(b"day khong phai dwg")
        called: list[Path] = []

        def runner(p: Path) -> bool:
            called.append(p)
            return True

        result = tidy.tidy_file(path, runner, now=STAMP)
        self.assertEqual(result.status, "bỏ-qua")
        self.assertEqual(called, [])
        self.assertFalse((self.root / tidy.BACKUP_DIR).exists())

    def test_low_disk_space_skips_before_touching(self) -> None:
        path = dwg(self.root / "a.dwg")
        with mock.patch("xmcp.tidy.shutil.disk_usage", return_value=mock.Mock(free=10)):
            result = tidy.tidy_file(path, self.runner_that(b"x"), now=STAMP)
        self.assertEqual(result.status, "bỏ-qua")
        self.assertIn("chỗ trống", result.note)
        self.assertFalse((self.root / tidy.BACKUP_DIR).exists())


class RunAllTest(TidyBase):
    def test_dry_run_lists_and_never_runs_anything(self) -> None:
        dwg(self.root / "a.dwg")
        dwg(self.root / "b.dwg")
        results = tidy.run_all([self.root], apply=False, runner=lambda p: self.fail("không được chạy"))
        self.assertEqual([r.status for r in results], ["liệt-kê", "liệt-kê"])
        self.assertFalse((self.root / tidy.BACKUP_DIR).exists())

    def test_apply_runs_each_file_after_the_idle_gate(self) -> None:
        a, b = dwg(self.root / "a.dwg"), dwg(self.root / "b.dwg")
        order: list[str] = []
        reported: list[tidy.Result] = []

        def idle(cpu: float, mem: float) -> bool:
            order.append(f"idle({cpu},{mem})")
            return True

        def runner(path: Path) -> bool:
            order.append(path.name)
            return True

        results = tidy.run_all(
            [self.root], apply=True, runner=runner, max_cpu=50, max_mem=70, idle=idle, report=reported.append
        )
        self.assertEqual(order, ["idle(50,70)", "a.dwg", "idle(50,70)", "b.dwg"])  # kiểm tải trước MỖI file
        self.assertEqual([r.path for r in results], [a, b])
        self.assertEqual(reported, results)

    def test_stops_the_whole_run_when_the_machine_stays_busy(self) -> None:
        dwg(self.root / "a.dwg")
        dwg(self.root / "b.dwg")
        results = tidy.run_all([self.root], apply=True, runner=lambda p: True, idle=lambda c, m: False)
        self.assertEqual([r.status for r in results], ["dừng-máy-bận"])  # dừng, không thử file kế

    def test_render_shows_sizes_only_when_they_mean_something(self) -> None:
        p = Path("a.dwg")
        self.assertIn("→", tidy.render(tidy.Result(p, "đã-dọn", 2_000_000, 1_000_000, "ghi chú")))
        self.assertNotIn("→", tidy.render(tidy.Result(p, "liệt-kê", 2_000_000)))


class AccoreTest(TidyBase):
    def test_env_override_must_be_a_file(self) -> None:
        exe = self.tmp / "acc.exe"
        exe.write_text("x")
        self.assertEqual(tidy.find_accore({tidy.ENV_ACCORE: str(exe)}), exe)
        with self.assertRaises(tidy.TidyError):
            tidy.find_accore({tidy.ENV_ACCORE: str(self.tmp / "khong-co.exe")})

    def test_picks_the_newest_install_and_fails_when_missing(self) -> None:
        with self.assertRaises(tidy.TidyError):
            tidy.find_accore({}, root=self.tmp / "khong-co")
        for year in ("2024", "2026", "2025"):
            exe = self.tmp / "ad" / f"AutoCAD {year}" / "accoreconsole.exe"
            exe.parent.mkdir(parents=True)
            exe.write_text("x")
        found = tidy.find_accore({}, root=self.tmp / "ad")
        self.assertEqual(found.parent.name, "AutoCAD 2026")

    def test_script_repeats_purge_then_saves_and_quits(self) -> None:
        text = tidy.script_text(3)
        self.assertEqual(text.count("-PURGE\nAll\n*\nN\n"), 3)
        self.assertTrue(text.endswith("QSAVE\nQUIT\n"))
        self.assertEqual(tidy.script_text(0).count("-PURGE\nAll"), 1)  # tối thiểu một lượt

    def test_runner_runs_low_priority_without_shell_and_reports_exit_code(self) -> None:
        run = tidy.make_runner(Path("acc.exe"), passes=2, timeout=5)
        with mock.patch("xmcp.tidy.subprocess.run", return_value=mock.Mock(returncode=0)) as sp:
            self.assertTrue(run(Path("a.dwg")))
        argv = sp.call_args.args[0]
        self.assertEqual(argv[:3], ["acc.exe", "/i", "a.dwg"])
        self.assertEqual(sp.call_args.kwargs["timeout"], 5)
        self.assertFalse(sp.call_args.kwargs.get("shell", False))
        if os.name == "nt":
            self.assertEqual(sp.call_args.kwargs["creationflags"] & 0x00004000, 0x00004000)  # ưu tiên thấp
        with mock.patch("xmcp.tidy.subprocess.run", return_value=mock.Mock(returncode=1)):
            self.assertFalse(run(Path("a.dwg")))
        with mock.patch("xmcp.tidy.subprocess.run", side_effect=subprocess.TimeoutExpired("acc", 5)):
            self.assertFalse(run(Path("a.dwg")))

    def test_runner_runs_non_windows_flags_too(self) -> None:
        run = tidy.make_runner(Path("acc"), passes=1, timeout=5)
        with (
            mock.patch("xmcp.tidy.os.name", "posix"),
            mock.patch("xmcp.tidy.subprocess.run", return_value=mock.Mock(returncode=0)) as sp,
        ):
            self.assertTrue(run(Path("a.dwg")))
        self.assertEqual(sp.call_args.kwargs["creationflags"], 0)


class CliTest(TidyBase):
    def run_cli(self, *argv: str) -> tuple[int, str, str]:
        out, err = io.StringIO(), io.StringIO()
        with contextlib.redirect_stdout(out), contextlib.redirect_stderr(err):
            code = cli.main(["tidy", *argv])
        return code, out.getvalue(), err.getvalue()

    def test_allow_list_forget(self) -> None:
        code, out, _ = self.run_cli("allow", str(self.root))
        self.assertEqual(code, 0)
        self.assertIn("đã cho phép", out)
        self.assertEqual(self.run_cli("list")[1].strip(), str(self.root))
        self.assertIn("đã bỏ", self.run_cli("forget", str(self.root))[1])
        self.assertIn("không có trong danh sách", self.run_cli("forget", str(self.root))[1])

    def test_allow_bad_directory_exits_2(self) -> None:
        code, _, err = self.run_cli("allow", str(self.root / "khong-co"))
        self.assertEqual(code, 2)
        self.assertIn("lỗi", err)

    def test_run_without_allowed_roots_exits_2(self) -> None:
        code, _, err = self.run_cli("run")
        self.assertEqual(code, 2)
        self.assertIn("xmcp tidy allow", err)

    def test_run_defaults_to_listing(self) -> None:
        dwg(self.root / "a.dwg")
        self.run_cli("allow", str(self.root))
        code, out, _ = self.run_cli("run")
        self.assertEqual(code, 0)
        self.assertIn("[liệt-kê]", out)
        self.assertIn("chỉ liệt kê", out)

    def test_run_apply_reports_savings_and_flags_restores(self) -> None:
        dwg(self.root / "a.dwg", b"x" * 2000)
        self.run_cli("allow", str(self.root))

        def shrink(path: Path) -> bool:
            path.write_bytes(b"AC1032" + b"y" * 500)
            return True

        with (
            mock.patch("xmcp.tidy.find_accore", return_value=Path("acc.exe")),
            mock.patch("xmcp.tidy.make_runner", return_value=shrink),
            mock.patch("xmcp.tidy.wait_until_idle", return_value=True),
        ):
            code, out, _ = self.run_cli("run", "--apply")
        self.assertEqual(code, 0)
        self.assertIn("1 đã dọn", out)

        dwg(self.root / "a.dwg", b"x" * 2000)
        with (
            mock.patch("xmcp.tidy.find_accore", return_value=Path("acc.exe")),
            mock.patch("xmcp.tidy.make_runner", return_value=lambda p: False),
            mock.patch("xmcp.tidy.wait_until_idle", return_value=True),
        ):
            code, out, _ = self.run_cli("run", "--apply")
        self.assertEqual(code, 1)  # có file phải khôi phục: không báo xanh
        self.assertIn("[đã-khôi-phục]", out)


if __name__ == "__main__":
    unittest.main()
