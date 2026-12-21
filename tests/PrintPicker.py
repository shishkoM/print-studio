"""Exercise the embedded picker offline with a simulated WebView2 bridge."""
import os
from urllib.parse import unquote

from playwright.sync_api import sync_playwright, expect
from editor import ROOT, URL, HTML

HOST = r"""
window.chrome = window.chrome || {};
window.writes = [];
window.print = () => writes.push('browser-print');
window.list = ['Office Laser', 'Print Studio 5', 'Print Studio 5 (PDF)', 'Print Studio',
    '\\\\server\\Print Studio 5', 'מדפסת 2', 'HP Color LaserJet'];
window.preferred = 'Office Laser';
function caps(name){
  if(name==='Offline')return {};
  return {name,duplex:name!=='OneSide',color:true,limit:8,
    paper:name==='Letter'?[{w:216,h:279}]:[{w:210,h:297}],
    trays:[{id:'id:1', label:'מגש עליון'}], resolutions:[{id:'600', label:'600 DPI'}]};
}
window.chrome.webview = {
    addEventListener: (name, listener) => window.reply = data => listener({data}),
    postMessage: msg => {
        writes.push(msg.slice(0,180));
        if(msg==='commit')document.body.dataset.commits=writes.filter(s=>s==='commit').length;
        if (msg==='ready') setTimeout(()=>{
            reply('target|'+preferred);
            reply('device|'+JSON.stringify({...caps(preferred),targets:list.filter(n=>!n.includes('Print Studio'))}));
        },5);
        if (msg.startsWith('probe|')){
            const [,id,key]=msg.split('|'),name=decodeURIComponent(key);
            const data=name?caps(name):{targets:list,preferred};
            setTimeout(()=>reply('probe|'+id+'|'+JSON.stringify(data)),name==='Offline'?350:10)
        }
        if (/^(print\||page\||next$|commit$)/.test(msg)) setTimeout(()=>reply('ok|'),2);
    }
};
"""


def run(p):
    errors = []
    p.on("pageerror", lambda e: errors.append(str(e)))
    p.route(URL, lambda route: route.fulfill(body=HTML, content_type="text/html; charset=utf-8"))
    p.add_init_script(HOST)
    p.set_default_timeout(7000)
    p.goto(URL)
    p.wait_for_selector("#frontCanvas canvas")
    p.wait_for_selector("#targetList")
    p.set_input_files("#file", ROOT / "tests/sample.pdf")
    expect(p.locator("#total")).to_have_text("4")
    # Direct send cannot interpose the picker to correct these values.
    expect(p.locator("#directSend")).to_be_enabled()
    p.select_option("#qpaper", "A3")
    expect(p.locator("#directSend")).to_be_disabled()
    expect(p.locator("#print")).to_be_enabled()
    p.click("#inspectJob")
    expect(p.locator("[data-check=paper]")).to_be_visible()
    p.click("#preDone")
    p.select_option("#qpaper", "A4")
    p.fill("#qcopies", "9")
    expect(p.locator("#directSend")).to_be_disabled()
    p.fill("#qcopies", "1")
    expect(p.locator("#directSend")).to_be_enabled()
    if os.getenv("PICKER_SHOT"):
        p.wait_for_selector("#frontCanvas canvas")
        p.screenshot(path=ROOT / "out/screens/windows.png", animations="disabled")
    p.select_option("#scope", "one")
    p.click("#print")
    p.wait_for_selector("#pickerSubmit:enabled")
    assert p.locator("#pickerList button").count() == 3
    assert p.inner_text("#pickerTo") == "Office Laser"
    assert not p.is_visible("#pickerSearch")
    if os.getenv("PICKER_SHOT"):
        p.locator("#printPicker").screenshot(path=os.environ["PICKER_SHOT"])
    p.click('[data-output="מדפסת 2"]')
    p.click("#pickerCancel")
    p.keyboard.press("Control+p")
    p.wait_for_selector("#pickerSubmit:enabled")
    assert p.inner_text("#pickerTo") == "Office Laser"
    p.keyboard.press("Escape")
    p.wait_for_selector("#printPicker", state="hidden")
    assert not p.evaluate("writes.some(s=>/^(targetset|print\\||commit)/.test(s))")

    p.click("#print")
    p.click('[data-output="מדפסת 2"]')
    p.wait_for_selector("#pickerSubmit:enabled")
    p.uncheck("#pickerSave")
    p.fill("#pickerCopies", "9")
    assert p.is_disabled("#pickerSubmit")
    p.fill("#pickerCopies", "2")
    p.select_option("#pickerTray", "id:1")
    p.select_option("#pickerDpi", "600")
    p.select_option("#pickerFit", "fit")
    p.click("#pickerSubmit")

    def confirm(n, destination, mode):
        expect(p.locator('body')).to_have_attribute("data-commits",str(n),timeout=25000)
        p.wait_for_selector("#wait", state="hidden")
        requests = p.evaluate("writes.filter(s=>s.startsWith('print|'))")
        assert len(requests) == n
        fields = requests[-1].split('|')
        assert unquote(fields[11]) == destination and fields[12] == mode, fields
        return fields

    fields = confirm(1, "מדפסת 2", "once")
    assert fields[5] == "2" and fields[8:11] == ["fit", "id:1", "600"]
    p.click("#trial")
    p.wait_for_selector("#pickerSubmit:enabled")
    assert p.is_disabled("#pickerCopies")
    p.click("#pickerSubmit")
    assert confirm(2, "Office Laser", "save")[5] == "1"
    p.click("#directSend")
    confirm(3, "Office Laser", "direct")
    p.click("[data-mode=regular]")
    p.evaluate("list.push('Letter','OneSide','Offline')")
    p.click("#print")
    p.wait_for_selector("#pickerSearch")
    p.fill("#pickerSearch", "xyz")
    assert p.is_disabled("#pickerSubmit")
    p.fill("#pickerSearch", "")
    p.click('[data-output="Letter"]')
    p.wait_for_selector("#pickerWarn")
    assert p.is_disabled("#pickerSubmit")
    p.click('[data-output="Offline"]')
    p.click('[data-output="OneSide"]')
    p.wait_for_selector("#pickerAck")
    assert p.is_disabled("#pickerSubmit")
    p.check("#pickerAck")
    p.wait_for_timeout(400)
    assert p.is_enabled("#pickerSubmit")
    p.click("#pickerSubmit")
    confirm(4, "OneSide", "save-driver")
    p.evaluate("window.list=['HP Color LaserJet']")
    p.click("#print")
    p.wait_for_selector("#pickerList button")
    assert p.is_disabled("#pickerSubmit")
    p.evaluate("window.list=['Print Studio 5']")
    p.click("#pickerReload")
    expect(p.locator('#pickerEmpty')).to_contain_text("לא נמצאה")
    assert p.is_disabled("#pickerSubmit")
    p.click("#pickerCancel")
    assert not p.evaluate("writes.some(s=>/^(targetset|browser-print)/.test(s))")
    assert not errors, errors
    print("PASS picker, cancel, Ctrl+P, copies, job settings, trial, direct, stale replies, blocked targets")


if __name__ == "__main__":
    with sync_playwright() as api:
        browser = api.chromium.launch(executable_path=os.getenv("CHROMIUM"))
        page = browser.new_page(viewport={"width":1366, "height":800}, offline=True)
        try:
            run(page)
        finally:
            browser.close()
