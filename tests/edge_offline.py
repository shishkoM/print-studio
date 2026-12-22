"""Open the standalone file offline in Edge. Test the normal and classic PDF.js paths."""
from pathlib import Path
from io import BytesIO
import base64
import hashlib
import os
import zipfile

import fitz
from playwright.sync_api import sync_playwright, expect

ROOT = Path(__file__).resolve().parents[1]
PAGE = ROOT / "out" / "PrintStudio.html"
PDF = ROOT / "tests" / "sample.pdf"
# Force the local fallback on a current browser. This does not emulate a specific version.
CLASSIC = """
for (const [obj, keys] of [
 [window, ['structuredClone', 'DecompressionStream', 'ResizeObserver', 'createImageBitmap']],
 [Element.prototype, ['replaceChildren']], [Blob.prototype, ['arrayBuffer', 'text']],
 [Object, ['hasOwn', 'fromEntries']], [Array.prototype, ['at']]
]) for (const key of keys) delete obj[key];
"""
# Exercise the in-process transport with no native buffer transfer or font APIs.
LEGACY = CLASSIC + """
for (const [obj, keys] of [
 [window, ['Worker','TextDecoder','TextEncoder','FontFace','DOMMatrix','Path2D','ReadableStream','URLSearchParams']],
 [Document.prototype, ['fonts']], [HTMLCanvasElement.prototype, ['toBlob']],
 [HTMLImageElement.prototype, ['decode']], [CanvasRenderingContext2D.prototype, ['getTransform','resetTransform']],
 [ArrayBuffer.prototype, ['transfer','transferToFixedLength']]
]) for (const key of keys) delete obj[key];
"""
CHECK_INK = """canvas => {
 const data = canvas.getContext('2d').getImageData(0,0,canvas.width,canvas.height).data;
 let ink = 0;
 for (let i=0; i<data.length; i+=32) {
   if (data[i+3] && Math.min(data[i],data[i+1],data[i+2])<225) ink++;
 }
 return ink;
}"""


def check_page(browser, mode):
    ctx = browser.new_context(offline=True, viewport={"width": 1366, "height": 850})
    if mode != "native":
        ctx.add_init_script(LEGACY if mode == "legacy" else CLASSIC)
    page = ctx.new_page()
    page.set_default_timeout(20000)
    errors = []
    network = []
    page.on("pageerror", lambda exc: errors.append(str(exc)))
    ctx.on("request", lambda req: network.append(req.url) if req.url.startswith(("http:", "https:")) else None)
    page.goto(PAGE.as_uri())
    assert not page.evaluate("navigator.onLine")
    canvas = page.locator("#frontCanvas canvas").first
    expect(canvas).to_be_visible(timeout=20000)
    assert canvas.evaluate(CHECK_INK) > 500
    assert page.locator("#rail canvas").first.evaluate(CHECK_INK) > 5
    page.set_input_files("#file", PDF)
    expect(page.locator("#fname")).to_have_text(PDF.name)
    expect(page.locator("#total")).to_have_text("4")
    expect(page.locator("#shade")).to_be_hidden(timeout=20000)
    assert canvas.evaluate(CHECK_INK) > 50
    page.click("[data-mode=regular]")
    expect(page.locator("#total")).to_have_text("2")
    assert page.locator("#backCanvas canvas").first.evaluate(CHECK_INK) > 50
    with page.expect_download() as download:
        page.click("#export")
    with fitz.open(stream=download.value.path().read_bytes(), filetype="pdf") as exported:
        assert len(exported) == 4
        assert all(len(pg.get_text().strip()) for pg in exported)
    page.click("[data-mode=single]")
    # Stop at the system boundary. Never send a real job to a user's printer.
    page.evaluate("""() => { window.print = () => {
      window.raster = [...document.querySelectorAll('#printArea img')].map(im => {
        const canvas = document.createElement('canvas');
        canvas.width=140; canvas.height=190;
        canvas.getContext('2d').drawImage(im,0,0,140,190);
        return [im.naturalWidth, im.naturalHeight, canvas.toDataURL().length];
      });
      document.body.dataset.printReady = "true";
    }; }""")
    page.click("#trial")
    expect(page.locator("body")).to_have_attribute("data-print-ready", "true", timeout=20000)
    assert page.evaluate("window.raster.length") == 1
    assert all(w > 500 and h > 500 and size > 1400 for w,h,size in page.evaluate("window.raster"))
    buf = BytesIO()
    with zipfile.ZipFile(buf, "w", compression=zipfile.ZIP_DEFLATED) as archive:
        archive.writestr("word/document.xml", (
            '<w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">'
            '<w:body><w:p><w:r><w:t>Print Studio offline test 12345</w:t></w:r></w:p>'
            '</w:body></w:document>'))
    page.set_input_files("#file", {"name": "offline.docx", "mimeType": "application/vnd.openxmlformats-officedocument.wordprocessingml.document", "buffer": buf.getvalue()})
    page.click("#simpleYes")
    expect(page.locator("#fname")).to_have_text("offline.docx")
    expect(page.locator("#shade")).to_be_hidden(timeout=20000)
    assert canvas.evaluate(CHECK_INK) > 10
    assert not errors, errors
    assert not network, network
    print("PASS", mode, "offline file, ink, duplex export, print bitmap, reading copy")
    ctx.close()


def test_digest():
    html = PAGE.read_text(encoding="utf8")
    body = html.split("<script>")[1].split("</script>")[0]
    digest = base64.b64encode(hashlib.sha256(body.encode()).digest()).decode()
    assert "script-src 'sha256-" + digest + "'" in html and "connect-src 'none'" in html


if __name__ == "__main__":
    test_digest()
    opts = {"executable_path":os.environ["CHROMIUM"]} if os.getenv("CHROMIUM") else {"channel":"msedge"}
    with sync_playwright() as api:
        browser = api.chromium.launch(**opts)
        try:
            print("Browser", browser.version)
            for compatibility in ("native", "classic", "legacy"):
                check_page(browser, compatibility)
        finally:
            browser.close()

    # Reuse the upstream 5.7.0 assertions on a real local file with the
    # fallback renderer and no network. This exercises the new previews too.
    import unittest
    os.environ["PRINTSTUDIO_HTML"] = str(PAGE)
    from workspace import Workspace

    class OfflineWorkspace(Workspace):
        def setUp(self):
            self.errors = []
            self.external = []
            page = self.browser.new_page(offline=True, viewport={"width": 1440, "height": 900})
            self.addCleanup(page.close)
            self.p = page
            page.set_default_timeout(15000)
            page.on("pageerror", lambda e: self.errors.append(str(e)))
            page.on("request", lambda r: self.external.append(r.url[:140])
                    if r.url.startswith(("http:", "https:")) else None)
            page.add_init_script(LEGACY)
            page.goto(PAGE.as_uri())
            self.assertFalse(page.evaluate("navigator.onLine"))
            expect(page.locator("#frontCanvas canvas")).to_be_visible()

        def tearDown(self):
            super().tearDown()
            self.assertEqual(self.external, [])

        def shot(self, name):
            super().shot("legacy-" + name)

    tests = unittest.defaultTestLoader.loadTestsFromTestCase(OfflineWorkspace)
    if not unittest.TextTestRunner(verbosity=2).run(tests).wasSuccessful():
        raise SystemExit(1)
