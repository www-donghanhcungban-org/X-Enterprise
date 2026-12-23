"""Cảnh báo khi commit vào vùng AI khác đang giữ (T-041). Tuỳ chọn, mặc định chỉ cảnh báo (không chặn).

Claim là lời hứa phối hợp (T-040), nên hook này là lưới đỡ nhẹ: nó chỉ ĐỌC kho của hub và danh sách file đã `git add`,
không sửa gì và không bao giờ làm hỏng `git commit` trừ khi người dùng chủ động bật `--strict`.
"""

from __future__ import annotations

import re
import shlex
from dataclasses import dataclass
from datetime import datetime
from functools import lru_cache

from . import claims
from .store import Store


@dataclass(frozen=True)
class Conflict:
    path: str
    holder: str
    claim_id: int
    task_ref: str | None
    glob: str
    exclusive: bool
    expires_at: str


@lru_cache(maxsize=512)
def _compile(glob: str) -> re.Pattern[str]:
    """Glob → regex: `**` mọi tầng, `*` trong một tầng, `?` một ký tự; glob không có ký tự đại diện phủ cả thư mục."""
    parts: list[str] = []
    i = 0
    while i < len(glob):
        ch = glob[i]
        if glob.startswith("**/", i):
            parts.append("(?:.*/)?")
            i += 3
        elif glob.startswith("**", i):
            parts.append(".*")
            i += 2
        elif ch == "*":
            parts.append("[^/]*")
            i += 1
        elif ch == "?":
            parts.append("[^/]")
            i += 1
        else:
            parts.append(re.escape(ch))
            i += 1
    body = "".join(parts)
    has_wildcard = any(c in glob for c in "*?")
    return re.compile(f"^{body}$" if has_wildcard else f"^{body}(?:/.*)?$")


def path_matches(path: str, glob: str) -> bool:
    return bool(_compile(glob).match(path.replace("\\", "/")))


def check(
    store: Store, agent_id: int, repo_slug: str, paths: list[str], *, now: datetime | None = None
) -> list[Conflict]:
    """Mỗi file đã staged trùng vùng của claim còn hạn do AI khác giữ → một Conflict (mỗi cặp file/claim một lần)."""
    me = store.conn.execute("SELECT name FROM agent WHERE id = ?", (agent_id,)).fetchone()
    if me is None:
        raise ValueError("AI không tồn tại")
    found: list[Conflict] = []
    for claim in claims.list_active(store, repo_slug, now=now):
        if claim.agent == me["name"]:
            continue
        for path in paths:
            for glob in claim.path_globs:
                if path_matches(path, glob):
                    found.append(
                        Conflict(
                            path,
                            claim.agent,
                            claim.id,
                            claim.task_ref,
                            glob,
                            claim.exclusive,
                            claim.expires_at,
                        )
                    )
                    break
    return found


def render(conflicts: list[Conflict]) -> str:
    if not conflicts:
        return ""
    lines = ["xmcp: file sắp commit nằm trong vùng AI khác đang giữ:"]
    lines += [
        f"  {c.path} ← {c.holder} giữ '{c.glob}'{' cho ' + c.task_ref if c.task_ref else ''}"
        f"{' (độc quyền)' if c.exclusive else ''} đến {c.expires_at}"
        for c in conflicts
    ]
    lines.append(
        "Hãy hỏi AI đó (tool msg_send) hoặc chờ claim hết hạn; commit vẫn được phép (đây chỉ là cảnh báo)."
    )
    return "\n".join(lines)


def render_git_hook(repo: str, *, strict: bool = False) -> str:
    """Nội dung `.git/hooks/pre-commit`. In ra để người dùng tự lưu; hub không ghi vào repo (K-09, K-13)."""
    from .client_config import _check_slug

    slug = shlex.quote(_check_slug(repo))
    flag = " --strict" if strict else ""
    tail = "" if strict else " || true"
    return (
        "#!/bin/sh\n"
        "# Hook tuỳ chọn của X-MCP: cảnh báo khi commit vào vùng AI khác đang giữ.\n"
        f"# Cần biến môi trường XMCP_TOKEN và `xmcp` trên PATH. {'Chế độ chặn.' if strict else 'Chỉ cảnh báo, không chặn.'}\n"
        # `exec` thay luôn shell nên `|| true` phía sau sẽ không bao giờ chạy.
        f"{'exec ' if strict else ''}xmcp precommit --repo {slug}{flag}{tail}\n"
    )
