from __future__ import annotations

import argparse
import contextlib
import io
import json
import os
import shlex
import tempfile
import unittest
from pathlib import Path
from unittest import mock

from tests.fakes import make_env
from xmcp import __version__, cli
from xmcp.doctor import Env, RunResult


def run(argv: list[str], env: Env) -> tuple[int, str]:
    out = io.StringIO()
    with mock.patch("xmcp.doctor.real_env", return_value=env), contextlib.redirect_stdout(out):
        code = cli.main(argv)
    return code, out.getvalue()


class CliTest(unittest.TestCase):
    def test_positive_timeout_on_legacy_parser(self) -> None:
        with mock.patch("sys.version_info", (3, 13, 0)):
            args = cli.build_parser().parse_args(["doctor", "--timeout", "0.25"])
        self.assertEqual(args.timeout, 0.25)

    def test_version_fallback_outside_checkout(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            package = Path(directory) / "xmcp"
            package.mkdir()
            stamp = package / "build.txt"
            with mock.patch.object(cli, "__file__", str(package / "cli.py")):
                for data in (None, b"not a revision", bytes([255])):
                    if data is not None:
                        stamp.write_bytes(data)
                    with self.subTest(data=data):
                        self.assertEqual(cli._version_text(), f"xmcp {__version__}")

    def test_every_help_example_parses(self) -> None:
        parser = cli.build_parser(no_color=True)
        commands = [parser]
        while commands:
            current = commands.pop()
            with self.subTest(command=current.prog):
                for action in current._actions:
                    if isinstance(action, argparse._SubParsersAction):
                        commands.extend(action.choices.values())
                for flag in ("-h", "--help"):
                    with (
                        self.assertRaises(SystemExit) as ctx,
                        contextlib.redirect_stdout(io.StringIO()) as out,
                    ):
                        parser.parse_args([*current.prog.split()[1:], flag])
                    self.assertEqual(ctx.exception.code, 0)
                    lines = out.getvalue().splitlines()
                    self.assertIn("Ví dụ", lines[0])
                    self.assertTrue(lines[1].strip().startswith(current.prog))
                    parser.parse_args(shlex.split(lines[1])[1:])

    def test_help_color(self) -> None:
        for env, tty, flags, expected in (
            ({}, False, [], False),
            ({"NO_COLOR": "1"}, True, [], False),
            ({"TERM": "dumb"}, True, [], False),
            ({"FORCE_COLOR": "1"}, False, [], True),
            ({"FORCE_COLOR": "1"}, True, ["--no-color"], False),
            ({"NO_COLOR": "", "TERM": "xterm"}, True, [], True),
        ):
            with self.subTest(env=env, flags=flags), mock.patch.dict(os.environ, env, clear=True):
                out = io.StringIO()
                with mock.patch.object(out, "isatty", return_value=tty), contextlib.redirect_stdout(out):
                    with self.assertRaises(SystemExit) as ctx:
                        cli.main(["memory", "recall", *flags, "--help"])
                self.assertEqual(ctx.exception.code, 0)
                self.assertEqual("\x1b[" in out.getvalue(), expected)

    def test_missing_scope_returns_usage(self) -> None:
        with self.assertRaises(SystemExit) as ctx, contextlib.redirect_stderr(io.StringIO()) as err:
            cli.main(["memory", "recall"])
        self.assertEqual(ctx.exception.code, 2)
        self.assertIn("usage:", err.getvalue().lower())

    def test_invalid_timeout_before_probing(self) -> None:
        for timeout in ("nan", "inf", "0", "-1"):
            with self.assertRaises(SystemExit) as ctx, contextlib.redirect_stderr(io.StringIO()):
                cli.main(["doctor", "--timeout", timeout])
            self.assertEqual(ctx.exception.code, 2)

    def test_doctor_text_exit_zero(self) -> None:
        env = make_env(which={"git": "g"}, runs={"git --version": RunResult(0, "git version 2")})
        code, out = run(["doctor"], env)
        self.assertEqual(code, 0)
        self.assertIn("xmcp doctor", out)

    def test_doctor_json_and_failure_exit(self) -> None:
        code, out = run(["doctor", "--json"], make_env(python=(3, 11, 0)))
        self.assertEqual(code, 1)
        self.assertEqual(json.loads(out)["schema"], 1)

    def test_version(self) -> None:
        with self.assertRaises(SystemExit) as ctx, contextlib.redirect_stdout(io.StringIO()) as out:
            cli.main(["--version"])
        self.assertEqual(ctx.exception.code, 0)
        self.assertIn("xmcp", out.getvalue())

    def test_installer_version_uses_build_metadata(self) -> None:
        with (
            mock.patch("xmcp.cli.Path.is_file", return_value=True),
            mock.patch("xmcp.cli.Path.read_text", return_value="a" * 40 + " 2026-12-20\n"),
        ):
            self.assertIn("a" * 40 + " 2026-12-20", cli._version_text())

    def test_command_required(self) -> None:
        with self.assertRaises(SystemExit) as ctx, contextlib.redirect_stderr(io.StringIO()):
            cli.main([])
        self.assertEqual(ctx.exception.code, 2)
