#!/usr/bin/env bash
# session-start.sh — SessionStart hook (startup|resume|clear|compact|fork): đưa trạng thái ngắn gọn vào ngữ cảnh để phiên tiếp
# tục đúng chỗ. Nội dung, thứ tự khối và ngân sách ký tự nằm ở `session_context.py` (ADR-0201). Chỉ đọc, trừ hai bước chạy
# nền dưới đây. Fail-open: luôn exit 0.
set -uo pipefail
if ! command -v python3 >/dev/null 2>&1; then # stdout chữ thường của SessionStart vào thẳng ngữ cảnh
  echo "⚠️ Hàng rào của khung không chạy đủ: máy không có python3. Chỉ còn lệnh chỉ đọc đơn giản và lệnh khôi phục hàng rào được chạy, mọi lệnh khác và lần sửa tệp bị chặn. Báo người dùng cài CPython 3.13 trở lên vào PATH rồi mở lại phiên."
  exit 0
fi
. "$(dirname "$0")/_lib.sh"

XT="$(xt_py)" || XT=""
# Chạy nền, tách khỏi stdout nên hook không chờ: đổ bytecode đã ghim của guard vào kho ở máy (ADR-0190).
if [ -f "${XT%/*}/xt_guard_pin.py" ]; then
  python3 -X utf8 -I -S -B "${XT%/*}/xt_guard_pin.py" warm "$XT_ROOT" </dev/null >/dev/null 2>&1 &
fi
# Dọn những gì đã merge ngoài phiên này (ADR-0196; tắt: `cleanup_after_merge: off`).
if [ -n "$XT" ]; then
  py_run "$XT" cleanup-merged --auto </dev/null >/dev/null 2>&1 &
fi

py_run "$(dirname "$0")/session_context.py" "$XT_ROOT" "$XT" 2>/dev/null ||
  context_output SessionStart "Không dựng được trạng thái đầu phiên: đọc PROGRESS.md và AGENTS.md ở gốc dự án trước khi làm. Kiểm khung: xt.py doctor."
exit 0
