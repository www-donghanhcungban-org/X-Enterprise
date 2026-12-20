from __future__ import annotations

import contextlib
import io
import json
import unittest
from unittest import mock

from tests.fakes import make_env
from xmcp import cli
from xmcp.doctor import Env, RunResult


def run(argv: list[str], env: Env) -> tuple[int, str]:
    out = io.StringIO()
    with mock.patch("xmcp.doctor.real_env", return_value=env), contextlib.redirect_stdout(out):
        code = cli.main(argv)
    return code, out.getvalue()


class CliTest(unittest.TestCase):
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

    def test_command_required(self) -> None:
        with self.assertRaises(SystemExit) as ctx, contextlib.redirect_stderr(io.StringIO()):
            cli.main([])
        self.assertEqual(ctx.exception.code, 2)
