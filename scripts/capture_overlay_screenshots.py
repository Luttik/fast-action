"""Regenerate README overlay screenshots from docs/overlay-mock."""

from __future__ import annotations

import http.server
import threading
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
MOCK_DIR = ROOT / "docs" / "overlay-mock"
OUT_DIR = ROOT / "docs" / "screenshots"
PORT = 8766

SHOTS: list[tuple[str, str, str]] = [
    ("overlay.html?view=overlay", "overlay-4x4.png", "#overlay"),
    ("overlay.html?view=overlay&start=Q&cols=3&rows=3", "overlay-3x3.png", "#overlay"),
    ("overlay.html?view=settings", "overlay-settings.png", "#overlay"),
    ("overlay.html?view=edit", "overlay-tile-edit.png", "#overlay"),
]


class _Handler(http.server.SimpleHTTPRequestHandler):
    def __init__(self, *args: object, **kwargs: object) -> None:
        super().__init__(*args, directory=str(MOCK_DIR), **kwargs)

    def log_message(self, format: str, *args: object) -> None:
        del format, args


def _serve() -> http.server.ThreadingHTTPServer:
    server = http.server.ThreadingHTTPServer(("127.0.0.1", PORT), _Handler)
    thread = threading.Thread(target=server.serve_forever, daemon=True)
    thread.start()
    return server


def main() -> None:
    try:
        from playwright.sync_api import sync_playwright
    except ImportError as exc:
        raise SystemExit(
            "Install Playwright: pip install playwright && playwright install chromium"
        ) from exc

    OUT_DIR.mkdir(parents=True, exist_ok=True)
    server = _serve()
    try:
        with sync_playwright() as playwright:
            browser = playwright.chromium.launch()
            page = browser.new_page(viewport={"width": 1100, "height": 900})
            for query, name, clip in SHOTS:
                page.goto(f"http://127.0.0.1:{PORT}/{query}", wait_until="domcontentloaded")
                page.wait_for_timeout(250)
                dest = OUT_DIR / name
                page.locator(clip).screenshot(path=str(dest), type="png")
                print(f"wrote {dest.relative_to(ROOT)}")
            browser.close()
    finally:
        server.shutdown()


if __name__ == "__main__":
    main()
