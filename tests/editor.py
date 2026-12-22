"""Offline integration test. Requires playwright, Chromium and pymupdf, no Office installation."""
import base64
import os
from pathlib import Path

import fitz
from playwright.sync_api import sync_playwright, expect

ROOT = Path(__file__).resolve().parents[1]
URL = "https://printstudio.invalid/index.html"
PAGE = ROOT / os.environ.get("PRINTSTUDIO_HTML", "studio/Cards-Duplex-A4.html")
HTML = PAGE.read_bytes()
PDF = (ROOT / "tests/sample.pdf").read_bytes()
HOST = """
window.chrome = window.chrome || {};
window.chrome.webview = {
    addEventListener: (name, listener) => window.reply = data => listener({data}),
    postMessage: msg => {
        if (msg === 'queuecheck') reply('queuecheck|manual');
        if (msg === 'engines') reply('engines|Word,Excel,PowerPoint');
    },
    postMessageWithAdditionalObjects: (message, files) => {
        const [verb, id, mode] = message.split('|');
        if (files.length !== 1 || !(files[0] instanceof File) || verb !== 'convert' || mode !== 'auto')
            throw Error('expected one native file');
        const send = text => reply('convert|' + id + '|' + text);
        const pdf = 'CONTENT';
        if (files[0].name === 'failed.docx') return send('error|Test failure');
        send('engine|Word');
        send('size|' + atob(pdf).length);
        send('data|' + pdf.slice(0, 80));
        send('data|' + pdf.slice(80));
        send('done|Word');
    }
};
""".replace('CONTENT', base64.b64encode(PDF).decode())


def run(browser):
    page = browser.new_page(viewport={"width": 1366, "height": 800}, offline=True)
    errors = []
    page.on("pageerror", lambda exc: errors.append(str(exc)))
    page.route(URL, lambda route: route.fulfill(body=HTML, content_type="text/html; charset=utf-8"))
    page.add_init_script(HOST)
    page.set_default_timeout(12000)
    page.goto(URL)
    page.wait_for_selector("#frontCanvas canvas")
    width = page.locator("aside").bounding_box()["width"]
    page.locator("#panelDrag").press("ArrowLeft")
    assert page.locator("aside").bounding_box()["width"] > width
    page.locator("#panelDrag").press("Home")
    assert page.locator("aside").bounding_box()["width"] == width
    page.click("#intakeLink")
    assert "Print Studio 5 (PDF)" in page.inner_text("#queueHow")
    for queue, title in (("save", "Microsoft Print to PDF"), ("found", "Print Studio 5")):
        page.evaluate("q => reply('queuecheck|' + q)", queue)
        assert title in page.inner_text("#queueHow")
    assert "(PDF)" not in page.inner_text("#queueHow")
    page.click("#intakeClose")
    page.evaluate("""() => {
        const dataTransfer = new DataTransfer();
        dataTransfer.items.add(new File(['fixture'], 'source.docx'));
        document.body.dispatchEvent(new DragEvent('drop', {dataTransfer, bubbles:true, cancelable:true}));
    }""")
    page.wait_for_selector("#saveExact")
    assert not page.is_visible("#simpleAsk")
    with page.expect_download() as saved:
        page.click("#saveExact")
    assert saved.value.path().read_bytes() == PDF
    page.set_input_files("#file", [
        {"name": "failed.docx", "mimeType": "application/octet-stream", "buffer": b"fixture"},
        {"name": "next.docx", "mimeType": "application/octet-stream", "buffer": b"fixture"},
    ])
    page.wait_for_selector("#skipProblem")
    assert page.inner_text("#fname") == "source.docx"
    page.click("#skipProblem")
    expect(page.locator("#fname")).to_have_text("next.docx")
    with fitz.open() as mini:
        for name in ("One", "Two"):
            for n in range(3):
                mini.new_page().insert_text((150, 200), name + str(n))
            if name == "One":
                first = mini.tobytes()
                mini.delete_pages(from_page=0, to_page=2)
        second = mini.tobytes()
    with page.expect_file_chooser() as picker:
        page.click("#append")
    picker.value.set_files({"name": "A.pdf", "mimeType": "application/pdf", "buffer": first})
    page.click("#stackToggle")
    expect(page.locator("#filelist bdi")).to_have_text(["next.docx", "A.pdf"])
    page.click("#filelist .fileRow:last-child button:first-of-type")
    page.click("#orderApply")
    with page.expect_download() as joined:
        page.click("#export")
    with fitz.open(stream=joined.value.path().read_bytes(), filetype="pdf") as doc:
        assert len(doc) == 7 and "One0" in doc[0].get_text() and "One2" in doc[2].get_text()
    with page.expect_download() as saved:
        page.click("#saveExact")
    assert saved.value.path().read_bytes() == PDF
    page.set_input_files("#file", [
        {"name": "A.pdf", "mimeType": "application/pdf", "buffer": first},
        {"name": "B.pdf", "mimeType": "application/pdf", "buffer": second},
    ])
    page.wait_for_selector("#jumpToNewSheet")
    page.click("[data-mode=regular]")
    expect(page.locator("#total")).to_have_text("3")
    page.click("#jumpToNewSheet")
    expect(page.locator("#total")).to_have_text("4")
    page.click("#chooseOutput")
    page.click("#sheetSide [data-face=back]")
    page.wait_for_selector("#outputTiles canvas")
    page.click("[data-which=even]")
    page.click("#sheetUse")
    with page.expect_download() as exported:
        page.click("#export")
    with fitz.open(stream=exported.value.path().read_bytes(), filetype="pdf") as output:
        assert [p.get_text().strip() for p in output] == ["One2", "", "Two2", ""]
    assert not errors, errors
    print("PASS queue modes, splitter, simulated Word drop, exact PDF, retry and duplex selection")


if __name__ == "__main__":
    with sync_playwright() as api:
        browser = api.chromium.launch(executable_path=os.getenv("CHROMIUM"))
        try:
            run(browser)
        finally:
            browser.close()
