"""BASE-DATA-003: thiếu (`None`), rỗng (`""`, `[]`) và `0` là ba giá trị khác nhau ở các trường tuỳ chọn."""

from __future__ import annotations

import unittest
from datetime import UTC, datetime
from pathlib import Path

from xmcp.auth import issue_agent
from xmcp.config import env, env_opt
from xmcp.messages import MessageError, inbox, send
from xmcp.repos import add_repo
from xmcp.store import Store

T0 = datetime(2026, 12, 21, 9, 0, 0, tzinfo=UTC)
SRC = Path(__file__).resolve().parents[1] / "src" / "xmcp"


class OptionalFieldsTest(unittest.TestCase):
    def setUp(self) -> None:
        self.store = Store.open(":memory:")
        self.addCleanup(self.store.close)
        self.a = issue_agent(self.store, "a", "claude-code")[0].id
        self.b = issue_agent(self.store, "b", "codex")[0].id
        add_repo(self.store, "demo", "C:/demo")

    def test_missing_is_not_empty_for_text_fields(self) -> None:
        send(self.store, self.a, to=["b"], body="một", repo=None, task_ref=None, now=T0)  # thiếu: hợp lệ
        with self.assertRaises(MessageError):
            send(self.store, self.a, to=["b"], body="hai", task_ref="", now=T0)  # rỗng không phải thiếu
        with self.assertRaises(MessageError):
            send(self.store, self.a, to=["b"], body="ba", repo="", now=T0)

    def test_zero_is_a_real_value_not_missing(self) -> None:
        first = send(self.store, self.a, to=["b"], body="gốc", now=T0)
        with self.assertRaises(MessageError):
            send(
                self.store, self.a, to=["b"], body="trả lời", reply_to=0, now=T0
            )  # 0 không bị coi là "không có"
        self.assertEqual(
            inbox(self.store, self.b, thread_id=0, now=T0), []
        )  # lọc luồng 0, không phải "mọi luồng"
        self.assertEqual([m.id for m in inbox(self.store, self.b, thread_id=first, now=T0)], [first])
        self.assertEqual([m.id for m in inbox(self.store, self.b, thread_id=None, now=T0)], [first])
        quiet = send(self.store, self.a, to=["b"], body="importance 0", importance=0, now=T0)
        self.assertEqual(inbox(self.store, self.b, thread_id=quiet, now=T0)[0].importance, 0)

    def test_empty_list_differs_from_missing_only_where_documented(self) -> None:
        """`to=[]` và `to=None` cùng nghĩa "phát cho mọi AI khác" (ghi trong docstring `send`); không phải lỗi âm thầm."""
        one = send(self.store, self.a, to=[], body="phát", now=T0)
        two = send(self.store, self.a, to=None, body="phát", now=T0)
        self.assertEqual({m.id for m in inbox(self.store, self.b, now=T0)}, {one, two})

    def test_environment_missing_vs_empty(self) -> None:
        import os
        from unittest.mock import patch

        with patch.dict(os.environ, {"XMCP_TEST_EMPTY": ""}):
            os.environ.pop("XMCP_TEST_MISSING", None)
            self.assertIsNone(env_opt("XMCP_TEST_MISSING"))
            self.assertEqual(env_opt("XMCP_TEST_EMPTY"), "")  # rỗng khác thiếu
            self.assertEqual(env("XMCP_TEST_MISSING", "mặc định"), "mặc định")
            self.assertEqual(
                env("XMCP_TEST_EMPTY", "mặc định"), ""
            )  # có đặt (rỗng) thì không bị thay bằng mặc định

    def test_no_or_default_on_numeric_parameters(self) -> None:
        """Không dùng `x or <mặc định>` cho tham số số: `0` hợp lệ sẽ bị đổi thành mặc định."""
        offenders = []
        for path in sorted(SRC.rglob("*.py")):
            for number, line in enumerate(path.read_text(encoding="utf-8").splitlines(), 1):
                code = line.split("#", 1)[0]
                if any(
                    f"{name} or " in code
                    for name in ("limit", "ttl", "ttl_seconds", "ttl_minutes", "timeout", "port")
                ):
                    offenders.append(f"{path.name}:{number}")
        self.assertEqual(offenders, [])


if __name__ == "__main__":
    unittest.main()
