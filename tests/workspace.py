"""Regression tests against the real offline interface, PDF output and print DOM."""
import base64
import hashlib
import os
import re
import unittest

import fitz
from playwright.sync_api import sync_playwright, expect

from editor import ROOT, URL, HTML


def pdf_fixture(pages=4):
    with fitz.open() as doc:
        for i in range(1, pages + 1):
            doc.new_page().insert_text((200, 300), f"SOURCE-{i}")
        return {"name": "מסמך.pdf", "mimeType": "application/pdf", "buffer": doc.tobytes()}


class Workspace(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.api = sync_playwright().start()
        cls.addClassCleanup(cls.api.stop)
        cls.browser = cls.api.chromium.launch(executable_path=os.getenv("CHROMIUM"))
        cls.addClassCleanup(cls.browser.close)

    def setUp(self):
        self.errors = []
        page = self.browser.new_page(offline=True, viewport={"width": 1440, "height": 900})
        self.addCleanup(page.close)
        self.p = page
        page.set_default_timeout(10000)
        page.on("pageerror", lambda e: self.errors.append(str(e)))
        page.route(URL, lambda route: route.fulfill(body=HTML, content_type="text/html; charset=utf-8"))
        page.goto(URL)
        expect(page.locator("#frontCanvas canvas")).to_be_visible()
        page.evaluate("document.fonts.ready")

    def tearDown(self):
        self.assertEqual(self.errors, [])

    def shot(self, name):
        self.p.screenshot(path=ROOT / f"out/screens/{name}.png", animations="disabled")

    def load(self, n=4):
        self.p.set_input_files("#file", pdf_fixture(n))
        expect(self.p.locator("#total")).to_have_text(str(n))
        expect(self.p.locator("#fname")).to_have_text("מסמך.pdf")

    def export(self):
        with self.p.expect_download(timeout=30000) as download:
            self.p.click("#export")
        with fitz.open(stream=download.value.path().read_bytes(), filetype="pdf") as doc:
            return [re.findall(r"SOURCE-(\d+)", page.get_text()) for page in doc]

    def test_file_order_and_single_print_job(self):
        p = self.p
        self.load(1)
        with p.expect_file_chooser() as picker:
            p.click("#append")
        picker.value.set_files([dict(pdf_fixture(2), name="B.pdf"), pdf_fixture(3)])
        expect(p.locator("#total")).to_have_text("6")
        p.click("#stackToggle")
        rows = p.locator("#filelist .fileRow")
        expect(rows).to_have_count(3)
        rows.last.drag_to(rows.first)
        expect(rows.first.locator("small")).to_contain_text("3 עמודים")
        rows.last.locator("button").last.click()
        p.click("#orderCancel")
        self.assertEqual(self.export(), [["1"], ["1"], ["2"], ["1"], ["2"], ["3"]])
        p.click("#stackToggle")
        rows.last.press("Alt+ArrowUp")
        rows.first.locator("button").nth(1).click()
        p.click("#orderApply")
        self.assertEqual(self.export(), [["1"], ["2"], ["3"], ["1"], ["1"], ["2"]])
        p.evaluate("""() => {
            window.jobs = [];
            window.print = () => {
                jobs.push(document.querySelectorAll('#printArea img').length);
                document.body.dataset.jobs = jobs.length;
            };
        }""")
        p.select_option("#qdpi", "150")
        p.keyboard.press("Control+p")
        expect(p.locator("body")).to_have_attribute("data-jobs", "1", timeout=30000)
        self.assertEqual(p.evaluate("jobs"), [6])
        p.click("#stackToggle")
        rows.nth(1).locator("button").last.click()
        p.click("#orderApply")
        self.assertEqual(self.export(), [["1"], ["2"], ["3"], ["1"], ["2"]])

    def test_append_after_page_edits(self):
        p = self.p
        self.load(2)
        p.click("#editPages")
        p.click("#pageTiles [data-n='1']")
        p.click("#duplicate")
        p.click("#applyPages")
        with p.expect_file_chooser() as picker:
            p.click("#append")
        picker.value.set_files(dict(pdf_fixture(1), name="B.pdf"))
        expect(p.locator("#total")).to_have_text("4")
        p.set_viewport_size({"width": 375, "height": 700})
        p.click("#stackToggle")
        self.assertTrue(p.eval_on_selector("#fileOrder", "x => x.scrollWidth <= x.clientWidth"))
        p.click("#filelist .fileRow:last-child button:first-of-type")
        p.click("#orderApply")
        self.assertEqual(self.export(), [["1"], ["1"], ["2"], ["2"]])

    def test_screen_sizes_and_mobile_tools(self):
        p = self.p
        for width, height in [(1440, 900), (1024, 720), (770, 590), (390, 844), (320, 640)]:
            with self.subTest(width=width):
                p.set_viewport_size({"width": width, "height": height})
                self.shot(f"workspace-{width}")
                self.assertLessEqual(p.evaluate("document.documentElement.scrollWidth"), width)
                for selector in ("#choose", "#lookUp", "#print", "#export", "#inspectJob", "#frontCanvas"):
                    box = p.locator(selector).bounding_box()
                    self.assertIsNotNone(box, selector)
                    self.assertGreaterEqual(box["x"], -1, selector)
                    self.assertLessEqual(box["x"] + box["width"], width + 1, selector)
                if width < 766:
                    self.assertGreaterEqual(p.locator("#scope").bounding_box()["width"], 100)
                    p.click("#toolsToggle")
                    p.click("#editPages")
                    expect(p.locator("#organizer")).to_be_visible()
                    p.click("#cancelPages")
                    p.click("#jumpSection")
                    expect(p.locator("#jumpSection")).to_have_attribute("aria-label", "מעבר לתצוגה המקדימה")
                    p.click("#jumpSection")
                    expect(p.locator("#stage")).to_be_in_viewport()
                    p.evaluate("window.scrollTo(0,0)")

    def test_offline_controls_and_csp(self):
        html = HTML.decode().replace("\r\n", "\n")
        script = html.split("<script>")[1].split("</script>")[0]
        digest = base64.b64encode(hashlib.sha256(script.encode()).digest()).decode()
        self.assertIn(f"script-src 'sha256-{digest}'", html)
        p = self.p
        ids = p.locator("[id]").evaluate_all("els=>els.map(e=>e.id)")
        self.assertEqual(len(ids), len(set(ids)))
        self.assertEqual(p.locator("#mode option").evaluate_all("els=>els.map(e=>e.value)"),
                         ["single", "regular", "pair", "split", "common", "same", "book", "poster"])
        for n, panel in enumerate(("fastPane", "layout", "content", "finish", "decor"), 1):
            p.keyboard.press(f"Alt+{n}")
            expect(p.locator("#" + panel)).to_be_visible()
        p.keyboard.press("ArrowRight")
        expect(p.locator("#finish")).to_be_visible()
        p.click("#contrast")
        p.reload()
        expect(p.locator("#contrast")).to_have_attribute("aria-pressed", "true")
        expect(p.locator("#frontCanvas canvas")).to_be_visible()
        p.click("#focus")
        expect(p.locator("aside")).to_be_hidden()
        p.keyboard.press("Escape")
        expect(p.locator("aside")).to_be_visible()

    def test_finder_and_pins(self):
        p = self.p
        p.keyboard.press("Control+k")
        p.fill("#needle", "נייר")
        p.press("#needle", "ArrowDown")
        expect(p.locator("#matches .match").nth(1)).to_have_class(re.compile("highlight"))
        p.press("#needle", "ArrowUp")
        p.fill("#needle", "רקע כהה")
        p.click("#matches .setStar")
        p.press("#needle", "Enter")
        expect(p.locator("#contrast")).to_have_attribute("aria-pressed", "true")
        p.reload()
        expect(p.locator("#pins button")).to_have_count(1)
        p.click("#pins button")
        expect(p.locator("#contrast")).to_have_attribute("aria-pressed", "false")
        p.click("#lookUp")
        p.fill("#needle", "xyz123")
        expect(p.locator("#matches .match")).to_have_count(0)
        p.press("#needle", "Enter")
        expect(p.locator("#findSettings")).to_be_visible()

    def test_output_range_and_navigation(self):
        p = self.p
        self.load()
        p.select_option("#scope", "some")
        p.fill("#pick", "9")
        expect(p.locator("#export")).to_be_disabled()
        expect(p.locator("#print")).to_be_disabled()
        p.click("#fixIssue")
        expect(p.locator("#pick")).to_be_focused()
        p.fill("#pick", "4,2")
        expect(p.locator("#excluded")).to_be_visible()
        expect(p.locator("#rail .omitted")).to_have_count(2)
        p.press("#scrub", "End")
        expect(p.locator("#jump")).to_have_value("4")
        expect(p.locator("#excluded")).to_be_hidden()
        p.press("#rail .here", "ArrowUp")
        expect(p.locator("#jump")).to_have_value("3")
        self.assertEqual(self.export(), [["4"], ["2"]])
        p.select_option("#scope", "all")
        p.click("[data-pages=custom]")
        p.fill("#qrange", "5-9")
        expect(p.locator("#print")).to_be_disabled()
        p.click("#fixIssue")
        expect(p.locator("#range")).to_be_focused()
        p.fill("#range", "4-2")
        self.assertEqual(self.export(), [["4"], ["3"], ["2"]])

    def test_duplex_and_different_pdf_sides(self):
        p = self.p
        self.load(3)
        p.click("[data-mode=regular]")
        p.fill("#qcopies", "3")
        expect(p.locator("#printVolume")).to_contain_text("6")
        expect(p.locator("#pdfVolume")).to_contain_text("4")
        p.click("[data-tab=content]")
        p.select_option("#side", "front")
        expect(p.locator("#pdfVolume")).to_contain_text("2")
        p.click("#inspectJob")
        expect(p.locator("[data-check=side]")).to_be_visible()
        expect(p.locator("[data-check=blank]")).to_be_visible()
        self.shot("preflight")
        p.click("[data-check=blank] button")
        expect(p.locator("#jump")).to_have_value("2")
        expect(p.locator("[data-view=back]")).to_have_attribute("aria-pressed", "true")
        self.assertEqual(self.export(), [["1"], ["3"]])
        p.select_option("#side", "both")
        self.assertEqual(self.export(), [["1"], ["2"], ["3"], []])
        p.select_option("#scope", "one")
        p.click("#first")
        p.click("#inspectJob")
        expect(p.locator("[data-check=blank]")).to_have_count(0)

    def test_imposition_and_back_mapping(self):
        p = self.p
        self.load()
        p.click("[data-format=book]")
        self.assertEqual(self.export(), [["1", "4"], ["3", "2"]])
        p.select_option("#quickBind", "l")
        self.assertEqual(self.export(), [["4", "1"], ["2", "3"]])
        p.click("[data-format=card]")
        expect(p.locator("#backCanvas canvas")).to_be_visible()
        self.shot("cards")
        for mode, expected in (("pair", [["1", "3"], ["4", "2"]]),
                               ("split", [["1", "2"], ["4", "3"]]),
                               ("common", [["1", "2", "3"], ["4", "4", "4"]]),
                               ("same", [["1", "2", "3", "4"], ["2", "1", "4", "3"]])):
            with self.subTest(mode=mode):
                p.select_option("#cardMapping", mode)
                self.assertEqual(self.export(), expected)
        p.click("[data-format=poster]")
        expect(p.locator("#total")).to_have_text("16")
        p.select_option("#scope", "one")
        self.assertEqual(len(self.export()), 1)
        p.click("[data-format=doc]")
        expect(p.locator("#total")).to_have_text("4")

    def test_image_quality_and_cropping(self):
        p = self.p
        image = fitz.Pixmap(fitz.csRGB, fitz.IRect(0, 0, 120, 60), False)
        image.clear_with(125)
        p.set_input_files("#file", {"name": "wide.png", "mimeType": "image/png", "buffer": image.tobytes()})
        expect(p.locator("#fname")).to_have_text("wide.png")
        p.select_option("#qscale", "fill")
        p.click("#inspectJob")
        expect(p.locator("[data-check=image]")).to_contain_text("DPI")
        expect(p.locator("[data-check=crop]")).to_be_visible()
        p.click("[data-check=crop] button")
        p.select_option("#qscale", "fit")
        p.click("#inspectJob")
        expect(p.locator("[data-check=crop]")).to_have_count(0)
        p.click("#preDone")
        p.click("[data-format=poster]")
        p.click("#inspectJob")
        expect(p.locator("[data-check=crop]")).to_have_count(0)

    def poster_fixture(self):
        p = self.p
        with fitz.open() as doc:
            page = doc.new_page(width=400, height=580)
            for n, rgb in enumerate(((0.9, 0.2, 0.2), (0.1, 0.7, 0.3),
                                     (0.1, 0.3, 0.8), (1, 0.7, 0))):
                x, y = n % 2 * 200, n // 2 * 290
                page.draw_rect((x, y, x + 200, y + 290), color=None, fill=rgb)
                page.insert_text((x + 50, y + 145), f"Tile {n+1}", fontsize=28, color=(1, 1, 1))
            doc.new_page(width=400, height=580).insert_text((75, 70), "Second page")
            data = doc.tobytes()
        p.set_input_files("#file", {"name": "poster.pdf", "mimeType": "application/pdf", "buffer": data})
        expect(p.locator("#fname")).to_have_text("poster.pdf")
        p.click("[data-format=poster]")
        expect(p.locator("#total")).to_have_text("8")

    def test_poster_source_map_and_separate_sheets(self):
        p = self.p
        self.poster_fixture()
        p.click("#showSource")
        expect(p.locator("#lensBoard > canvas")).to_be_visible()
        expect(p.locator(".mapCell")).to_have_count(4)
        expect(p.locator(".overlapBand")).to_have_count(2)
        expect(p.locator("#sheets")).to_be_hidden()
        halves = p.locator("#lensBoard > canvas").evaluate("""c=>{
            const ctx = c.getContext('2d');
            return [[.17,.17],[.67,.17],[.17,.67],[.67,.67]].map(
              ([x,y])=>Array.from(ctx.getImageData(c.width*x,c.height*y,1,1).data).slice(0,3))
        }""")
        self.shot("poster-map")
        p.click("#showLayout")
        expect(p.locator(".tilePiece canvas")).to_have_count(4)
        self.shot("poster-pieces")
        # Physical grid goes left-to-right in the Hebrew UI, just like placement().
        boxes = [b.bounding_box() for b in p.locator(".tilePiece").all()]
        self.assertLess(boxes[0]["x"], boxes[1]["x"])
        self.assertLess(boxes[0]["y"], boxes[2]["y"])
        colors = p.locator(".tilePiece canvas").evaluate_all("""els=>els.map(c=>Array.from(
            c.getContext('2d').getImageData(c.width/3,c.height/3,1,1).data).slice(0,3))""")
        self.assertEqual(halves, colors)
        for actual, expected in zip(colors, [(230, 51, 51), (26, 179, 77), (26, 77, 204), (255, 179, 0)]):
            self.assertLess(max(abs(a-b) for a, b in zip(actual, expected)), 6)
        p.click(".tilePiece[data-sheet='2']")
        expect(p.locator("#jump")).to_have_value("3")
        expect(p.locator("#frontCanvas canvas")).to_be_visible()
        p.click("#showSource")
        expect(p.locator(".mapCell[data-active]")).to_have_attribute("data-sheet", "2")
        p.click("#itemNext")
        expect(p.locator("#itemLabel")).to_have_text("עמוד מקור 2")
        expect(p.locator(".mapCell").first).to_have_attribute("data-sheet", "4")
        p.click(".mapCell[data-sheet='7']")
        expect(p.locator("#jump")).to_have_value("8")
        expect(p.locator("#showSheet")).to_have_attribute("aria-pressed", "true")

    def test_poster_grid_change_selection_zoom_and_mobile(self):
        p = self.p
        self.poster_fixture()
        p.click("#showSource")
        p.click("#itemNext")
        p.fill("#fastTx", "3")
        expect(p.locator("#itemLabel")).to_have_text("עמוד מקור 2")
        expect(p.locator("#jump")).to_have_value("7")
        expect(p.locator(".mapCell")).to_have_count(6)
        p.click("[data-tab=layout]")
        p.fill("#overlap", "0")
        expect(p.locator(".overlapBand")).to_have_count(0)
        p.select_option("#scope", "some")
        p.fill("#pick", "8,9")
        expect(p.locator(".mapCell[data-omitted]")).to_have_count(4)
        p.click("#showLayout")
        expect(p.locator(".tilePiece canvas")).to_have_count(6)
        p.click("#plus")
        expect(p.locator("#fit")).to_have_text("125%")
        p.click("#fit")
        p.set_viewport_size({"width": 320, "height": 640})
        expect(p.locator("#itemNext")).to_be_disabled()
        self.shot("poster-small")
        self.assertLessEqual(p.evaluate("document.documentElement.scrollWidth"), 320)
        self.assertLessEqual(p.locator("#lensBoard").bounding_box()["width"], 320)
        self.assertEqual(len(self.export()), 2)
        expect(p.locator("#pick")).to_have_value("8,9")
        p.click("#showSource")
        p.click("#showSheet")
        expect(p.locator("#frontCanvas canvas")).to_be_visible()
        expect(p.locator("#jump")).to_have_value("7")

    def test_large_poster_and_interrupted_edits(self):
        p = self.p
        self.poster_fixture()
        p.click("#showSource")
        p.press("#showSource", "ArrowLeft")
        expect(p.locator("#itemLabel")).to_have_text("עמוד מקור 2")
        p.fill("#fastTx", "")
        expect(p.locator("#print")).to_be_disabled()
        p.fill("#fastTx", "15")
        p.fill("#fastTy", "15")
        expect(p.locator("#itemLabel")).to_have_text("עמוד מקור 2")
        expect(p.locator("#jump")).to_have_value("226")
        expect(p.locator(".mapCell")).to_have_count(225)
        expect(p.locator(".overlapBand")).to_have_count(28)
        p.click("#itemPrev")
        p.click("#showLayout")
        expect(p.locator(".tilePiece canvas")).to_have_count(225, timeout=60000)
        p.click(".tilePiece[data-sheet='224']")
        expect(p.locator("#jump")).to_have_value("225")
        p.click("#showSource")
        expect(p.locator(".mapCell[data-active]")).to_have_attribute("data-sheet", "224")
        p.click("#showLayout")
        p.click("#showSource")
        p.click("#showSheet")
        expect(p.locator("#frontCanvas canvas")).to_be_visible()
        expect(p.locator("#lensBoard canvas")).to_have_count(0)

    def test_source_multiple_slots_and_reverse_order(self):
        p = self.p
        self.load()
        p.click("[data-pages=custom]")
        p.fill("#qrange", "4,3,1,2")
        p.click("#nupBtns [data-arr='2x2']")
        expect(p.locator("#total")).to_have_text("1")
        p.click("#showSource")
        for i, num in enumerate([4, 3, 1, 2]):
            if i:
                p.click("#itemNext")
            expect(p.locator("#itemLabel")).to_have_text(f"עמוד מקור {num}")
            expect(p.locator("#itemDetail")).to_contain_text("טור")
            expect(p.locator("#jump")).to_have_value("1")
        p.click("#showSheet")
        expect(p.locator("#frontCanvas canvas")).to_be_visible()
        self.assertEqual(sorted(self.export()[0]), ["1", "2", "3", "4"])

    def test_source_navigation_and_sheet_link(self):
        p = self.p
        self.load()
        p.click("[data-mode=regular]")
        p.click("#showSource")
        expect(p.locator(".plainSource canvas")).to_be_visible()
        p.click("#itemNext")
        expect(p.locator("#itemLabel")).to_have_text("עמוד מקור 2")
        expect(p.locator("#jump")).to_have_value("1")
        p.click(".plainSource")
        expect(p.locator("[data-view=back]")).to_have_attribute("aria-pressed", "true")
        p.click("[data-format=doc]")
        p.click("[data-mode=single]")
        p.click("[data-pages=custom]")
        p.fill("#qrange", "4,1,3")
        p.click("#showSource")
        expect(p.locator("#itemLabel")).to_have_text("עמוד מקור 4")
        p.click("#itemNext")
        expect(p.locator("#itemLabel")).to_have_text("עמוד מקור 1")
        expect(p.locator("#jump")).to_have_value("2")
        self.assertEqual(self.export(), [["4"], ["1"], ["3"]])

    def test_folded_booklet_reading_order(self):
        p = self.p
        self.load(7)
        p.click("[data-format=book]")
        p.click("#showLayout")
        pages = lambda: p.locator(".cellProof").evaluate_all("els=>els.map(e=>e.dataset.page)")
        self.assertEqual(pages(), ["1"])
        p.click("#itemNext")
        expect(p.locator(".cellProof canvas")).to_have_count(2)
        self.assertEqual(pages(), ["3", "2"])
        self.shot("booklet-spread")
        p.click(".cellProof[data-page='3']")
        expect(p.locator("#jump")).to_have_value("2")
        expect(p.locator("[data-view=front]")).to_have_attribute("aria-pressed", "true")
        p.click("#first")
        p.select_option("#quickBind", "l")
        p.select_option("#quickSig", "1")
        p.click("#showLayout")
        p.click("#itemNext")
        self.assertEqual(pages(), ["2", "3"])
        p.click("#itemNext")
        self.assertEqual(pages(), ["4", "5"])
        p.click("#itemNext")
        p.click("#itemNext")
        self.assertEqual(pages(), [""])
        expect(p.locator("#itemNext")).to_be_disabled()

    def test_cards_are_paired_by_physical_flip(self):
        p = self.p
        self.load()
        p.click("[data-format=card]")
        for mode, back in (("pair", "2"), ("split", "3"), ("common", "4"), ("same", "1")):
            with self.subTest(mode=mode):
                p.select_option("#cardMapping", mode)
                p.click("#showLayout")
                expect(p.locator(".cellProof canvas")).to_have_count(2)
                if mode == "pair":
                    self.shot("matching-card")
                expect(p.locator(".cellProof[data-side=front]")).to_have_attribute("data-page", "1")
                expect(p.locator(".cellProof[data-side=back]")).to_have_attribute("data-page", back)
                p.click("#itemNext")
                expect(p.locator(".cellProof[data-side=front]")).to_have_attribute("data-page", "3" if mode == "pair" else "2")
                p.click("#showSheet")
        p.click("#showLayout")
        p.click("[data-tab=layout]")
        p.select_option("#edge", "short")
        expect(p.locator(".cellProof[data-side=back]")).to_have_attribute("data-slot", "2")
        p.click(".cellProof[data-side=back]")
        expect(p.locator("[data-view=back]")).to_have_attribute("aria-pressed", "true")

    def test_builtin_presets_on_twelve_pages(self):
        # Reference output of the built-in 5.5.2 layouts. New presets can coexist.
        expected = {
            "מסמך רגיל": 12,
            "מסמך דו־צדדי": 6,
            "חוברת בעברית": 3,
            "4 כרטיסים דו־צדדיים": 2,
            "שני עמודים בדף": 6,
            "4 עמודים בדף": 3,
            "חוברת בכריכה משמאל": 3,
            "חוברת בקבוצות": 3,
            "6 כרטיסים דו־צדדיים": 1,
            "8 כרטיסים דו־צדדיים": 1,
            "9 כרטיסים דו־צדדיים": 1,
            "כרטיסים עם גב משותף": 3,
            "חזיתות ואחריהן גבים": 2,
            "כרטיס ביקור": 6,
            "מדבקות כתובת": 1,
            "מדבקה חוזרת": 12,
            "כרזה מארבעה דפים": 48,
            "כרזה מתשעה דפים": 108,
            "הרצאה חסכונית": 2,
            "סדר חיתוך לערימות": 2,
            "חוברת קטנה על A5": 3,
            "טיוטה בגוני אפור": 3,
        }
        p = self.p
        self.load(12)
        for name, sheets in expected.items():
            with self.subTest(preset=name):
                p.click("#profiles")
                item = p.locator("#builtins").get_by_text(name, exact=True)
                expect(item).to_have_count(1)
                item.click()
                expect(p.locator("#tplName")).to_have_text(name)
                p.click("#applyProfile")
                expect(p.locator("#total")).to_have_text(str(sheets))
                expect(p.locator("#export")).to_be_enabled()

    def test_preset_undo_and_organizer(self):
        p = self.p
        self.load()
        p.click("[data-mode=regular]")
        p.click("#settingsBack")
        expect(p.locator("#total")).to_have_text("4")
        p.click("#settingsNext")
        expect(p.locator("#total")).to_have_text("2")
        p.click("#storePreset")
        p.fill("#profileName", "דו צדדי לבדיקה")
        p.click("#storeOK")
        p.click("#reset")
        p.click("#profiles")
        p.fill("#search", "דו צדדי לבדיקה")
        p.click("#builtins button")
        p.click("#applyProfile")
        expect(p.locator("#total")).to_have_text("2")
        p.click("#undoSet")
        p.click("#editPages")
        p.click("#pageTiles [data-n='1']")
        p.click("#duplicate")
        p.click("#undoPages")
        p.click("#moveUp")
        p.click("#applyPages")
        self.assertEqual(self.export(), [["2"], ["1"], ["3"], ["4"]])

    def test_odd_pair_recovery_and_advanced_tools(self):
        p = self.p
        self.load(3)
        p.click("[data-format=card]")
        expect(p.locator("#export")).to_be_disabled()
        p.click("#fixIssue")
        expect(p.locator("#allowBlank")).to_be_focused()
        p.check("#allowBlank")
        expect(p.locator("#export")).to_be_enabled()
        self.assertEqual(self.export(), [["1", "3"], ["2"]])
        p.click("#reset")
        for control, dialog in (("scanAll", "auditBox"), ("tuneButton", "adjustBox"),
                                ("splitCards", "sliceBox"), ("openRegions", "region"),
                                ("seePages", "visualPages"), ("chooseOutput", "sheetGallery")):
            with self.subTest(control=control):
                p.click("#" + control)
                expect(p.locator("#" + dialog)).to_be_visible()
                p.keyboard.press("Escape")
                expect(p.locator("#" + dialog)).to_be_hidden()
                expect(p.locator("#total")).to_have_text("3")

    def test_color_export_and_visual_range(self):
        p = self.p
        self.load()
        p.click("#seePages")
        p.click("#visualGrid [data-n='1']")
        p.click("#visualGrid [data-n='3']", modifiers=["Shift"])
        p.click("#useGallery")
        self.assertEqual(self.export(), [["2"], ["3"], ["4"]])
        p.select_option("#scope", "one")
        p.click("[data-color=gray]")
        p.select_option("#qdpi", "150")
        p.click("#inspectJob")
        expect(p.locator("[data-check=raster]")).to_be_visible()
        p.click("#preDone")
        with p.expect_download(timeout=30000) as saved:
            p.click("#export")
        with fitz.open(stream=saved.value.path().read_bytes(), filetype="pdf") as doc:
            self.assertEqual(len(doc), 1)
            self.assertTrue(doc[0].get_images())
            self.assertFalse(doc[0].get_text().strip())

    def test_print_trial_copies_and_real_file(self):
        p = self.p
        p.goto((ROOT / "studio/Cards-Duplex-A4.html").as_uri())
        expect(p.locator("#frontCanvas canvas")).to_be_visible()
        self.load(2)
        p.evaluate("""() => {
            window.printed = [];
            window.print = () => {
                printed.push(Array.from(document.querySelectorAll('#printArea img'),
                    img => img.complete && img.naturalWidth > 0 && img.naturalHeight > 0));
                document.body.dataset.prints = printed.length;
            }
        }""")
        p.select_option("#qdpi", "150")
        p.fill("#qcopies", "2")
        p.click("#trial")
        expect(p.locator("body")).to_have_attribute("data-prints", "1", timeout=30000)
        p.keyboard.press("Control+p")
        expect(p.locator("body")).to_have_attribute("data-prints", "2", timeout=30000)
        self.assertEqual(p.evaluate("printed"), [[True], [True] * 4])
        p.emulate_media(media="print")
        expect(p.locator("#app")).to_be_hidden()
        expect(p.locator("#printArea img")).to_have_count(4)


if __name__ == "__main__":
    unittest.main(verbosity=2)
