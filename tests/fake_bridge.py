"""Bridge giả của Dhcb-Tools cho test hợp đồng (T-030/T-031): cùng giao thức, chạy trên Linux và Windows.

Dựng theo mã nguồn Dhcb-Tools (đọc 2026-12-18), KHÔNG phải ảnh chụp `/tools` thật: test với bridge giả không chứng minh
add-in chạy đúng trong host (cần T-034/T-035 trên máy thật).
"""

from __future__ import annotations

import json
import threading
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from typing import Any

TOKEN = "t" * 40
CATALOG: dict[str, Any] = {
    "app": "autocad",
    "tools": [
        {
            "name": "list_layers",
            "aliases": [],
            "description": "Liệt kê layer",
            "writesModel": False,
            "inputSchema": {"type": "object", "properties": {}},
        },
        {
            "name": "delete_entities",
            "aliases": [],
            "description": "Xoá đối tượng",
            "writesModel": True,
            "inputSchema": {
                "type": "object",
                "properties": {"handles": {"type": "array", "description": "handle", "jsonEncoded": False}},
            },
        },
    ],
}


class FakeBridge:
    """Dùng: `with FakeBridge() as bridge:` rồi trỏ `BridgeClient(port=bridge.port, token=TOKEN)`."""

    def __init__(self) -> None:
        self.requests: list[dict[str, Any]] = []
        self.query_handler: Any = lambda body: (200, {"rows": [], "echo": body})
        self.fail_auth_after: int | None = None
        outer = self

        class Handler(BaseHTTPRequestHandler):
            def log_message(self, *args: Any) -> None:  # im lặng
                pass

            def _send(self, status: int, body: Any, extra: dict[str, str] | None = None) -> None:
                raw = (
                    body if isinstance(body, bytes) else json.dumps(body, ensure_ascii=False).encode("utf-8")
                )
                self.send_response(status)
                self.send_header("Content-Type", "application/json")
                self.send_header("Content-Length", str(len(raw)))
                for key, value in (extra or {}).items():
                    self.send_header(key, value)
                self.end_headers()
                self.wfile.write(raw)

            def _handle(self, method: str) -> None:
                length = int(self.headers.get("Content-Length") or 0)
                raw = self.rfile.read(length) if length else b""
                headers = {k.lower(): v for k, v in self.headers.items()}
                outer.requests.append({"method": method, "path": self.path, "headers": headers, "body": raw})
                if "origin" in headers or "sec-fetch-site" in headers:
                    return self._send(403, {"error": "forbidden"})
                if self.path == "/health":
                    return self._send(200, {"status": "ok", "app": "autocad", "version": "fake"})
                if headers.get("authorization") != f"Bearer {TOKEN}":
                    return self._send(401, {"error": "unauthorized"})
                if method == "GET" and self.path == "/tools":
                    return self._send(200, CATALOG)
                if method == "GET" and self.path.startswith("/progress/"):
                    job = self.path.rsplit("/", 1)[1]
                    if job == "job-1":
                        return self._send(
                            200, {"id": job, "status": "running", "elapsedMs": 5, "canCancel": True}
                        )
                    return self._send(404, {"error": "không có job"})
                if method == "POST" and self.path == "/query":
                    if headers.get("content-type") != "application/json":
                        return self._send(415, {"error": "content-type"})
                    body = json.loads(raw or b"{}")
                    if "query" not in body:
                        return self._send(400, {"error": "Thiếu trường 'query'."})
                    status, payload = outer.query_handler(body)
                    return self._send(status, payload)
                return self._send(404, {"error": "không có route"})

            def do_GET(self) -> None:  # noqa: N802
                self._handle("GET")

            def do_POST(self) -> None:  # noqa: N802
                self._handle("POST")

        self.server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
        self.port = int(self.server.server_address[1])
        self.thread = threading.Thread(target=self.server.serve_forever, daemon=True)

    def __enter__(self) -> FakeBridge:
        self.thread.start()
        return self

    def __exit__(self, *exc: object) -> None:
        self.server.shutdown()
        self.server.server_close()
        self.thread.join(timeout=5)
