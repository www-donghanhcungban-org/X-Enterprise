"""Exercise the bundled desktop server without launching a terminal."""

import argparse
import http.client
import json
import subprocess
import tempfile
import time
from pathlib import Path
from urllib.parse import urlsplit

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("--output", type=Path, default=Path(__file__).resolve().parents[1] / ".build/launcher")
parser.add_argument("--browser", action="store_true")
args = parser.parse_args()
app = args.output.resolve() / "X-Launch.exe"
if app.read_bytes() != app.with_name("AI-Launch.exe").read_bytes():
    raise SystemExit("AI-Launch.exe phải là bản sao của X-Launch.exe để lối tắt cũ còn chạy")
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
        if args.browser:
            from playwright.sync_api import sync_playwright

            with sync_playwright() as driver:
                browser = driver.chromium.launch(channel="msedge", headless=True)
                page = browser.new_page()
                page.set_default_timeout(7000)
                errors = []
                page.on("pageerror", lambda error: errors.append(error.name))
                calls = []

                def capture(route):
                    calls.append(route.request.post_data_json)
                    route.fulfill(json={"ok": True})

                def sample(route):
                    response = route.fetch()
                    state = response.json()
                    for project, name in zip(
                        state["config"]["projects"],
                        ("Điện chiếu sáng", "Bản vẽ kết cấu", "Thống kê vật tư"),
                        strict=False,
                    ):
                        project.update(name=name, showOnLauncher=True, launcherMode="folder")
                    route.fulfill(response=response, json=state)

                page.route("**/api/state", sample)
                page.route("**/api/launch", capture)
                page.route("**/api/vps/open", capture)
                page.route("**/api/ai/open", capture)
                page.route("**/api/ai/project", capture)
                page.goto(data["url"] + "/?token=" + data["token"])
                if (
                    page.locator(".xe-tools button").count() != 1
                    or page.locator("#launcher-knowledge").count()
                ):
                    raise RuntimeError("Expected one assistant entry")
                with page.expect_response("**/api/ai/open"):
                    page.get_by_role("button", name="Trò chuyện với trợ lý AI").click()
                if calls != [{}]:
                    raise RuntimeError("Standalone chat sent an unexpected request")
                calls.clear()
                print("Standalone Qwen click intercepted OK")
                page.keyboard.press("Control+k")
                if not page.locator("#home-search").evaluate("e => e === document.activeElement"):
                    raise RuntimeError("Search shortcut failed")
                page.locator("#home-search").fill("no-results-xyz")
                page.get_by_text("Không tìm thấy dự án.", exact=True).wait_for()
                for tab in ("recent", "favorites", "shortcuts"):
                    page.locator(f'[data-list="{tab}"]').click()
                    if page.locator("#home-search").input_value():
                        raise RuntimeError("Filter failed")
                page.locator(".xe-row").first.wait_for()
                page.locator(".toast").first.wait_for(state="hidden")
                for width in (1280, 768, 390, 320):
                    page.set_viewport_size({"width": width, "height": 800})
                    page.screenshot(path=str(app.parent / f"home-{width}.png"), full_page=True)
                    if page.evaluate("document.documentElement.scrollWidth > innerWidth"):
                        raise RuntimeError(f"Overflow at {width}")
                page.locator("#mobile-view").select_option("all")
                page.locator("#project-panel").wait_for(state="visible")
                page.locator("#mobile-view").select_option("home")
                page.set_viewport_size({"width": 1280, "height": 800})
                page.locator("#home-search").fill("dien chieu")
                row = page.locator(".xe-row")
                if row.count() != 1 or "Điện chiếu sáng" not in row.inner_text():
                    raise RuntimeError("Accent-insensitive search failed")
                with page.expect_response("**/api/launch"):
                    row.click()
                if calls.pop()["mode"] != "folder":
                    raise RuntimeError("Wrong launch mode")
                page.locator("#home-search").fill("")
                page.locator("#home-add").click()
                page.locator("dialog[open]").wait_for()
                page.keyboard.press("Escape")
                page.locator("#launcher-settings").click()
                page.locator('[data-view="vps"]').click()
                page.get_by_role("button", name="Mở AI + SSH · Instabox").click()
                page.wait_for_timeout(300)
                if calls != [{"id": "instabox", "mode": "both"}]:
                    raise RuntimeError("Unexpected VPS action")
                page.locator('[data-view="all"]').click()
                page.locator("#project-panel").wait_for(state="visible")
                page.locator('[data-view="home"]').click()
                page.locator("#launcher-home").wait_for(state="visible")
                if errors:
                    raise RuntimeError(errors)
                browser.close()
                print("Instabox click intercepted OK")
        for path, expected in [
            ("/", b"X-Launch"),
            ("/app.js", b"updateClonePath"),
            ("/app.js", b"Qwen3.5"),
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
