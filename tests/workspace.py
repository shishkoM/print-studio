"""Exercise the standalone editor and capture responsive layouts without network access."""
import os

from playwright.sync_api import sync_playwright, expect

from editor import ROOT, URL, HTML


def run(browser):
    page = browser.new_page(offline=True)
    errors = []
    page.on("pageerror", lambda e: errors.append(str(e)))
    page.route(URL, lambda route: route.fulfill(body=HTML, content_type="text/html; charset=utf-8"))
    page.set_default_timeout(10000)
    page.goto(URL)
    expect(page.locator("#frontCanvas canvas")).to_be_visible()
    page.evaluate("document.fonts.ready")
    for width, height in [(1440, 900), (1024, 720), (390, 844)]:
        page.set_viewport_size({"width": width, "height": height})
        page.screenshot(path=ROOT / f"out/screens/workspace-{width}.png", animations="disabled")
        expect(page.locator("#choose")).to_be_visible()
        expect(page.locator("#print")).to_be_enabled()
    assert not errors, errors
    page.close()


if __name__ == "__main__":
    with sync_playwright() as api:
        browser = api.chromium.launch(executable_path=os.getenv("CHROMIUM"))
        try:
            run(browser)
        finally:
            browser.close()
