"""Test the real WinForms message loop and printer with external network requests blocked."""
from pathlib import Path
import os
import subprocess
import threading
from urllib.parse import urlsplit

import fitz
from playwright.sync_api import sync_playwright, expect

if os.environ.get("GITHUB_ACTIONS") != "true" or os.environ.get("RUNNER_ENVIRONMENT") != "github-hosted":
    raise SystemExit("Only run on a disposable Windows test VM.")
root = Path(os.environ["LOCALAPPDATA"]) / "PrintStudioDesk5"
job = root / "Inbox" / "job-00000000000000000001-11111111111111111111111111111111.pdf"
output = Path(os.environ["RUNNER_TEMP"]) / "studio-picker-result.pdf"

def run(pw, name, exe):
    binary = next(Path(os.environ[p]) / exe for p in ("ProgramFiles", "ProgramFiles(x86)") if (Path(os.environ[p])/exe).exists())
    assert not output.exists() and not job.exists()
    host = subprocess.Popen(["out/TestBrowser.exe"] + (["--browser"] if name=="chrome" else []),
                            text=True, stdout=subprocess.PIPE)
    timer = threading.Timer(105, host.kill)
    timer.start()
    try:
        url = host.stdout.readline().strip()
        assert urlsplit(url).hostname == "127.0.0.1", "Browser fallback did not start"
        browser = pw.chromium.launch(executable_path=str(binary), headless=True,
            args=["--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE 127.0.0.1"])
        page = browser.new_page(viewport={"width": 1366, "height": 820})
        page.set_default_timeout(15000)
        errors = []
        def guard(route):
            u = urlsplit(route.request.url)
            if u.scheme in ("http", "https") and u.netloc != urlsplit(url).netloc:
                errors.append(u.hostname)
                return route.abort()
            route.continue_()
        page.route("**/*", guard)
        page.on("pageerror",lambda err: errors.append(str(err)[:120]))
        page.on("dialog",lambda d: d.accept() if d.type=="beforeunload" else d.dismiss())
        page.goto(url, wait_until="domcontentloaded")
        expect(page.locator("#total")).to_have_text("4", timeout=20000)
        page.wait_for_selector("#targetList")
        expect(page.locator("#contrast")).to_have_attribute("aria-pressed","false" if name=="edge" else "true")
        page.click("#contrast")
        assert page.request.get(url).status == 403
        assert page.request.post(page.url+"call",data="refresh").status == 403
        with page.expect_file_chooser() as files:
            page.click("#append")
        files.value.set_files("tests/sample.pdf")
        expect(page.locator("#total")).to_have_text("8")
        page.click("#stackToggle")
        page.click("#filelist .fileRow:last-child button:first-of-type")
        page.click("#orderApply")
        with page.expect_download() as download:
            page.click("#export")
        with fitz.open(download.value.path()) as doc:
            assert len(doc)==8
        page.select_option("#scope","one")
        page.select_option("#qdpi","150")
        page.keyboard.press("Control+p")
        page.wait_for_selector("#pickerSubmit:enabled")
        expect(page.locator("#pickerTo")).to_have_text("Studio Output Test")
        page.click("#pickerCancel")
        expect(page.locator("#directSend")).to_be_enabled()
        page.click("#directSend")
        page.wait_for_selector("#wait",state="hidden",timeout=30000)
        for _ in range(50):
            if output.exists() and b"%%EOF" in output.read_bytes()[-512:]:
                break
            page.wait_for_timeout(400)
        with fitz.open(output) as doc:
            assert len(doc)==1 and doc[0].get_images()
        assert not errors, errors
        assert job.read_bytes()==Path("tests/sample.pdf").read_bytes()
        job.unlink()  # Only the known synthetic input on the hosted runner.
        page.goto("about:blank",wait_until="commit")
        # Playwright must continue pumping intercepted keepalive requests across pagehide.
        for _ in range(100):
            if host.poll() is not None:
                break
            page.wait_for_timeout(150)
        assert host.poll()==0, "Print host did not exit when the application window closed"
        browser.close()
        output.unlink()
        print("PASS",name,"queue import, one-time URL, access checks, 8 page export, Ctrl+P, direct PDF print, zero external requests")
    finally:
        timer.cancel()
        if host.poll() is None:
            host.kill()
        host.wait()

with sync_playwright() as pw:
    run(pw,"edge","Microsoft/Edge/Application/msedge.exe")
    run(pw,"chrome","Google/Chrome/Application/chrome.exe")
