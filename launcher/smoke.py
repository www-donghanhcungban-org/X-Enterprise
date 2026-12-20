"""Exercise the bundled desktop server without launching a terminal."""

import http.client
import json
import subprocess
import sys
import tempfile
import time
from pathlib import Path
from urllib.parse import urlsplit

app = Path(__file__).resolve().parents[1] / ".build/launcher/AI-Launch.exe"
with tempfile.TemporaryDirectory() as directory:
    session = Path(directory) / "session.json"
    proc = subprocess.Popen([str(app), "--no-open", "--config-dir", directory])  # noqa: S603 - local build
    try:
        for _ in range(100):
            if session.exists() and session.stat().st_size:
                break
            time.sleep(0.1)
        data = json.loads(session.read_text(encoding="utf-8-sig"))
        url = urlsplit(data["url"])
        if url.hostname != "127.0.0.1":
            raise RuntimeError("Expected loopback")
        if "--browser" in sys.argv:
            from playwright.sync_api import sync_playwright

            with sync_playwright() as driver:
                browser = driver.chromium.launch(channel="msedge", headless=True)
                page = browser.new_page()
                page.set_default_timeout(7000)
                calls = []

                def capture(route):
                    calls.append(route.request.post_data_json)
                    route.fulfill(json={"ok": True})

                page.route("**/api/vps/open", capture)
                page.route("**/api/ai/open", capture)
                page.route("**/api/ai/project", capture)
                page.goto(data["url"] + "/?token=" + data["token"])
                with page.expect_response("**/api/ai/project"):
                    page.get_by_role("button", name="Hỏi hồ sơ").click()
                if calls != [{}]:
                    raise RuntimeError("Unexpected project assistant request")
                calls.clear()
                print("Project assistant click intercepted OK")
                with page.expect_response("**/api/ai/open"):
                    page.get_by_role("button", name="Mở Qwen3.5 4B ngoại tuyến").click()
                if calls != [{}]:
                    raise RuntimeError("Standalone chat sent an unexpected request")
                calls.clear()
                print("Standalone Qwen click intercepted OK")
                page.locator("#launcher-core").click()
                page.locator("#launcher-settings").click()
                page.locator('[data-view="vps"]').click()
                page.get_by_role("button", name="Mở AI + SSH · Instabox").click()
                page.wait_for_timeout(300)
                if calls != [{"id": "instabox", "mode": "both"}]:
                    raise RuntimeError("Unexpected VPS action")
                page.locator('[data-view="all"]').click()
                page.locator("#project-panel").wait_for(state="visible")
                browser.close()
                print("Instabox click intercepted OK")
        for path, expected in [
            ("/", b"X-MCP"),
            ("/app.js", b"updateClonePath"),
            ("/app.js", b"Qwen3.5 4B"),
            ("/health", b"1.4.1"),
            ("/api/vps", b"instabox"),
            ("/api/quit", b"ok"),
        ]:
            conn = http.client.HTTPConnection("127.0.0.1", url.port, timeout=4)
            quit_app = path == "/api/quit"
            conn.request(
                "POST" if quit_app else "GET",
                path,
                body=b"{}" if quit_app else None,
                headers={"X-AILaunch-Token": data["token"], "Content-Type": "application/json"}
                if path.startswith("/api/")
                else {},
            )
            response = conn.getresponse()
            if response.status != 200 or expected not in response.read():
                raise RuntimeError((path, response.status))
            conn.close()
        if proc.wait(timeout=5):
            raise RuntimeError("Launcher failed")
        print("UI, JS, health and quit OK")
    finally:
        if proc.poll() is None:
            proc.terminate()
            proc.wait(timeout=5)
