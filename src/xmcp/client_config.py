"""Bộ sinh cấu hình nối client vào hub (T-019). Chỉ IN RA: không ghi file, không đọc hay in token (K-13).

Định dạng theo tài liệu chính thức, tra ngày 2026-12-18:
- Claude Code: https://code.claude.com/docs/en/mcp (`.mcp.json`, mở rộng `${VAR}` trong `headers`)
- Codex CLI: https://learn.chatgpt.com/docs/extend/mcp?surface=cli (`~/.codex/config.toml`, `bearer_token_env_var`)
- Antigravity: https://antigravity.google/docs/mcp (`mcp_config.json`, `serverUrl` + `headers`)
Antigravity: chưa xác minh được cách đọc token từ biến môi trường, nên cấu hình có chỗ trống người dùng tự điền.
"""

from __future__ import annotations

import json

from .config import DEFAULT_HOST, DEFAULT_PORT, ENV_TOKEN, validate_listen

CLIENTS = ("claude-code", "codex", "antigravity")
TOKEN_PLACEHOLDER = "<DAN-TOKEN-VAO-DAY>"  # noqa: S105 - chỗ trống, không phải bí mật


class ClientConfigError(ValueError):
    """Tên client hoặc địa chỉ không hợp lệ."""


def _url(host: str, port: int) -> str:
    host, port = validate_listen(host, port)
    shown = f"[{host}]" if ":" in host else host
    return f"http://{shown}:{port}/mcp"


def render(client: str, *, host: str = DEFAULT_HOST, port: int = DEFAULT_PORT, name: str = "xmcp") -> str:
    """Trả đoạn cấu hình (kèm chú thích đường dẫn file) cho `client`. Token không bao giờ xuất hiện."""
    if client not in CLIENTS:
        raise ClientConfigError(f"client phải là một trong {CLIENTS}")
    if not name.replace("-", "").replace("_", "").isalnum():
        raise ClientConfigError("name chỉ gồm chữ, số, '-' và '_'")
    url = _url(host, port)
    if client == "claude-code":
        body = {
            "mcpServers": {
                name: {"type": "http", "url": url, "headers": {"Authorization": f"Bearer ${{{ENV_TOKEN}}}"}}
            }
        }
        return (
            f"# Claude Code: gộp vào .mcp.json ở gốc dự án (hoặc ~/.claude.json)\n"
            f"# Đặt biến môi trường {ENV_TOKEN} trước khi mở claude; file không chứa token.\n"
            + json.dumps(body, indent=2)
            + "\n"
        )
    if client == "codex":
        return (
            f"# Codex CLI: thêm vào ~/.codex/config.toml (hoặc .codex/config.toml của dự án đã tin cậy)\n"
            f"# Đặt biến môi trường {ENV_TOKEN} trước khi mở codex; file không chứa token.\n"
            f"[mcp_servers.{name}]\n"
            f'url = "{url}"\n'
            f'bearer_token_env_var = "{ENV_TOKEN}"\n'
        )
    body = {
        "mcpServers": {name: {"serverUrl": url, "headers": {"Authorization": f"Bearer {TOKEN_PLACEHOLDER}"}}}
    }
    return (
        "# Antigravity: gộp vào ~/.gemini/config/mcp_config.json (hoặc <workspace>/.agents/mcp_config.json)\n"
        "# CHƯA XÁC MINH: Antigravity có đọc token từ biến môi trường trong headers hay không.\n"
        f"# Nên bạn phải tự thay {TOKEN_PLACEHOLDER} bằng token; khi đó file chứa bí mật, đừng commit.\n"
        + json.dumps(body, indent=2)
        + "\n"
    )
