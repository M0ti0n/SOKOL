"""The page in a real browser: the first sign-in, choosing folders by clicking, searching, tabs, columns, copying a path, the password.
Needs: pip install playwright, and Chrome or its Chromium. SOKOL_SHOTS: a folder for pictures. Run: python tests/test_page.py"""
import hashlib, json, os, re, sys, tempfile, time, unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from helper import HOME, WINDOWS, Sokol, free_port, remove, until, write
from playwright.sync_api import expect, sync_playwright

SHOTS = os.environ.get("SOKOL_SHOTS")
CODE = "ABCDE-23456"


def short(code):
    return hashlib.sha256(("SOKOL code " + code.replace("-", "")).encode()).hexdigest().upper()


class Page(unittest.TestCase):
    """One story, in the order of the names."""

    @classmethod
    def setUpClass(cls):
        cls.top = os.path.realpath(tempfile.mkdtemp(prefix="sokol-stran-", dir=HOME))
        cls.d = os.path.join(cls.top, "Naročila")
        for o, n in (("N26-0003 Peskalni stroj", 9), ("N26-0004 Transporter", 6)):
            for i in range(n):
                for e in ("dwg", "pdf", "bak") if i % 2 else ("dwg", "step"):
                    write(os.path.join(cls.d, "2026", o, "RISBE", f"15{36 + i}-10-0{i} Plošča.{e}"), "x" * 700 * (i + 1))
            write(os.path.join(cls.d, "2026", o, "Kosovnica.xlsx"))
        write(os.path.join(cls.d, "2026", "N26-0004 Transporter", "<img src=x onerror=alert(1)>.pdf".replace("<", "(").replace(">", ")") if WINDOWS else "<img src=x onerror=alert(1)>.pdf"))
        os.makedirs(os.path.join(cls.top, "Prazna"))
        cls.port = free_port()
        cls.s = Sokol(cls.d, "", start=False)
        os.remove(os.path.join(cls.s.dir, "settings.json"))
        cls.code(CODE)
        cls.s.start()
        cls.url = f"http://127.0.0.1:{cls.port}"
        cls.pw = sync_playwright().start()
        cls.browser = cls.pw.chromium.launch(channel=os.environ.get("SOKOL_CHROME") or None, args=["--lang=sl"])
        cls.context = cls.browser.new_context(viewport={"width": 1180, "height": 760}, locale="sl-SI")
        cls.context.set_default_timeout(8000)
        cls.p = cls.context.new_page()
        cls.wrong = []
        cls.watch(cls.p)
        until(lambda: cls.up(), 20, "the page")

    @classmethod
    def code(cls, code):
        with open(os.path.join(cls.s.dir, "install.json"), "w") as f:
            json.dump({"port": cls.port, "code": short(code), "grants": []}, f)

    @classmethod
    def watch(cls, p):
        p.on("pageerror", lambda e: cls.wrong.append(str(e)))
        p.on("console", lambda m: m.type == "error" and "Failed to load resource" not in m.text and cls.wrong.append(m.text))
        p.on("dialog", lambda x: (cls.wrong.append("dialog " + x.message), x.dismiss()))

    @classmethod
    def up(cls):
        try:
            return cls.p.goto(cls.url).status == 200
        except Exception:
            return False

    @classmethod
    def tearDownClass(cls):
        cls.browser.close()
        cls.pw.stop()
        cls.s.stop()
        remove(cls.top)

    def tearDown(self):
        self.assertEqual(self.wrong, [], "errors in the browser")

    def shot(self, name, p=None):
        if SHOTS:
            os.makedirs(SHOTS, exist_ok=True)
            (p or self.p).screenshot(path=os.path.join(SHOTS, name + ".png"))

    def rows(self):
        return self.p.locator(".row .n span:last-child").all_inner_texts()

    def fits(self, p=None):
        """nothing sticks out of the page to the right"""
        self.assertLessEqual((p or self.p).evaluate("document.documentElement.scrollWidth - innerWidth"), 0)

    def test_01_not_set_up(self):
        expect(self.p.get_by_text("SOKOL še nima izbranih map")).to_be_visible()
        self.shot("01-prazno")
        self.p.locator("#note button").click()
        expect(self.p.get_by_role("heading", name="Dobrodošel")).to_be_visible()
        self.shot("02-koda")

    def test_02_the_code(self):
        p = self.p
        code, a, b = p.get_by_label("Koda s strežnika"), p.locator("input[name=password]"), p.locator("input[name=again]")
        code.fill("AAAAA-22222"); a.fill("skrivnost"); b.fill("skrivnosti")
        p.get_by_role("button", name="Naprej").click()
        expect(p.get_by_role("alert")).to_have_text("Gesli nista enaki.")
        b.fill("skrivnost")
        p.get_by_role("button", name="Naprej").click()
        expect(p.get_by_role("alert")).to_contain_text("Koda ni prava")
        code.fill("abcde 23456")                                          # as a person types it
        a.fill("kratk"); b.fill("kratk")
        p.get_by_role("button", name="Naprej").click()
        expect(p.get_by_role("alert")).to_contain_text("vsaj 6 znakov")
        a.fill("skrivnost"); b.fill("skrivnost")
        p.get_by_role("button", name="Naprej").click()
        expect(p.get_by_role("heading", name="Nastavitve strežnika")).to_be_visible()

    def test_03_choosing_a_folder_by_clicking(self):
        p = self.p
        p.get_by_role("button", name="Dodaj mapo").click()
        expect(p.locator(".dirs button").first).to_be_visible()
        self.shot("03-kje")
        path = p.get_by_label("Pot na strežniku")
        path.fill(os.path.join(self.top, "ni"))
        path.press("Enter")
        expect(p.locator(".dialog [role=alert]")).to_contain_text("Preveri črkovanje")
        path.fill(self.top)
        path.press("Enter")
        p.locator(".dirs button", has_text="Naročila").click()
        expect(p.locator(".dirs button", has_text="2026")).to_be_visible()
        self.assertEqual(path.input_value(), self.d)
        self.shot("04-izbor")
        p.get_by_role("button", name="Izberi to mapo").click()
        expect(p.locator(".fold b")).to_have_text(self.d)
        p.get_by_label("Pot do te mape").fill("narobe")
        p.get_by_role("button", name="Shrani spremembe").click()
        expect(p.locator(".save [role=alert]")).to_contain_text("mora biti takšna")
        p.get_by_label("Pot do te mape").fill("\\\\192.168.1.20\\Narocila\\")
        p.get_by_role("button", name="Shrani spremembe").click()
        expect(p.locator(".fold[data-path] .st span")).to_have_text("V redu")
        expect(p.locator(".save")).to_be_hidden()
        expect(p.get_by_label("Kratko ime")).to_have_value("narocila")
        expect(p.get_by_text("Pošiljanje seznama SOVI")).to_have_count(0)
        self.assertRegex(p.locator(".cmd code").first.inner_text(), r"^http://[^/:]+:%d$" % self.port)
        self.shot("05-nastavitve")
        self.fits()
        # it is kept, and the setup's own file has not been touched
        with open(os.path.join(self.s.dir, "nastavitve", "settings.json"), encoding="utf-8") as f:
            j = json.load(f)
        self.assertEqual(j["folders"], [{"name": "narocila", "path": self.d, "share": "\\\\192.168.1.20\\Narocila"}])
        self.assertNotIn("skrivnost", json.dumps(j))

    def test_04_search(self):
        p = self.p
        p.get_by_role("button", name="Na iskanje").click()
        q = p.locator("#q")
        q.fill("n26-0003 plosca")
        expect(p.locator("#left")).to_contain_text("Najdenih: 18")
        self.assertEqual(len(self.rows()), 18)
        expect(p.locator("#left")).to_contain_text("Skritih: 4")
        self.shot("06-iskanje")
        self.fits()
        p.get_by_role("button", name="Pokaži").click()
        expect(p.locator("#left")).to_contain_text("Najdenih: 22")
        p.get_by_role("button", name="Skrij", exact=True).click()
        expect(p.locator("#left")).to_contain_text("Najdenih: 18")
        p.locator("#kinds button", has_text="PDF").click()
        expect(p.locator("#left")).to_contain_text("Najdenih: 4")
        p.locator("#kinds button", has_text="Vse").click()
        q.fill("onerror")
        expect(p.locator(".row")).to_have_count(1)                       # the name is words, not a picture
        self.assertEqual(p.locator(".row img").count(), 0)
        q.fill("nictakega")
        expect(p.locator("#note")).to_contain_text("Nič ni najdeno")
        q.fill("*.bak")
        expect(p.locator("#note")).to_contain_text("Vse najdeno je skrito")

    def test_05_order_and_columns(self):
        p = self.p
        p.locator("#q").fill("n26-0003 dwg")
        expect(p.locator(".row")).to_have_count(9)
        p.locator(".heads button", has_text="Velikost").click()
        expect(p.locator(".heads button", has_text="Velikost")).to_contain_text("▼")
        until(lambda: self.rows()[0].startswith("1544"), 5, "the biggest one first")
        p.locator(".heads button", has_text="Velikost").click()
        until(lambda: self.rows()[0].startswith("1536"), 5, "the smallest one first")
        p.locator(".heads button", has_text="Ime").click(button="right")
        self.shot("07-stolpci")
        p.get_by_role("menuitemcheckbox", name="Vrsta").click()
        expect(p.locator(".heads button", has_text="Vrsta")).to_be_visible()
        names = lambda: [re.sub(r"\s*[▲▼]", "", x) for x in p.locator(".heads button").all_inner_texts()]
        self.assertEqual(names(), ["Ime", "Mapa", "Vrsta", "Velikost", "Spremenjeno"])
        p.locator(".heads > div", has_text="Spremenjeno").drag_to(p.locator(".heads > div", has_text="Mapa"))
        until(lambda: names() == ["Ime", "Spremenjeno", "Mapa", "Vrsta", "Velikost"], 5, "the moved column")
        p.reload()
        expect(p.locator(".heads button", has_text="Vrsta")).to_be_visible()
        self.assertEqual(names(), ["Ime", "Spremenjeno", "Mapa", "Vrsta", "Velikost"])
        p.locator(".heads button", has_text="Ime").click(button="right")
        p.get_by_role("menuitem", name="Ponastavi stolpce").click()
        self.assertEqual(names(), ["Ime", "Mapa", "Velikost", "Spremenjeno"])

    def test_06_changes_are_seen(self):
        p = self.p
        p.locator("#q").fill("nosilec")
        expect(p.locator("#note")).to_contain_text("Nič ni najdeno")
        write(os.path.join(self.d, "2026", "N26-0004 Transporter", "RISBE", "Nosilec.dwg"))
        expect(p.locator(".row")).to_have_count(1, timeout=12000)

    def test_07_copying(self):
        p = self.p
        want = "\\\\192.168.1.20\\Narocila\\2026\\N26-0004 Transporter\\RISBE\\Nosilec.dwg"
        p.evaluate("document.addEventListener('copy', e => window.copied = getSelection().toString() || document.activeElement.value)")
        p.evaluate("Object.defineProperty(window, 'isSecureContext', { value: false })")        # as on http in a company
        p.locator(".row").dblclick()
        expect(p.locator("#toast")).to_contain_text("Pot je kopirana")
        self.assertEqual(p.evaluate("window.copied"), want)
        p.locator(".row").click(button="right")
        self.shot("08-meni")
        p.get_by_role("menuitem", name="Kopiraj pot do mape").click()
        self.assertEqual(p.evaluate("window.copied"), want[:want.rindex("\\")])
        # with the keyboard only
        p.locator("#q").fill("n26-0003 dwg")
        expect(p.locator(".row")).to_have_count(9)
        p.locator("#q").press("ArrowDown")
        p.keyboard.press("Shift+ArrowDown")
        p.keyboard.press("Shift+ArrowDown")
        expect(p.locator(".row.on")).to_have_count(3)
        p.keyboard.press("Control+c")
        self.assertEqual(len(p.evaluate("window.copied").splitlines()), 3)

    def test_08_hiding_a_kind(self):
        p = self.p
        p.locator("#q").fill("kosovnica")
        expect(p.locator(".row")).to_have_count(2)
        p.locator(".row").first.click(button="right")
        p.get_by_role("menuitem", name="Ne pokaži več datotek .xlsx").click()
        expect(p.locator("#note")).to_contain_text("Vse najdeno je skrito")
        p.locator("#me").click()
        p.get_by_role("menuitem", name="Skrite datoteke").click()
        self.shot("09-skrite")
        p.get_by_label("Druge končnice").fill("")
        p.get_by_role("button", name="Shrani").click()
        expect(p.locator(".row")).to_have_count(2)

    def test_09_tabs_and_links(self):
        p = self.p
        p.locator("#new").click()
        expect(p.locator(".tab")).to_have_count(2)
        p.locator("#q").fill("1537-10-01")
        expect(p.locator(".tab.on")).to_contain_text("1537-10-01")
        expect(p.locator(".row")).to_have_count(4)
        p.goto(self.url + "/?q=" + "N26-0004&kind=pdf")                    # a link from another app opens its own tab
        expect(p.locator(".tab")).to_have_count(3)
        expect(p.locator(".tab.on")).to_contain_text("N26-0004 · PDF")
        self.assertEqual(p.url, self.url + "/")
        expect(p.locator(".row")).to_have_count(4)
        self.shot("10-zavihki")
        p.locator(".tab").first.locator("button").first.click()
        self.assertEqual(p.locator("#q").input_value(), "kosovnica")
        p.locator(".tab.on .x").click()
        expect(p.locator(".tab")).to_have_count(2)

    def test_09b_license(self):
        p = self.p
        p.locator("#me").click()
        p.get_by_role("menuitem", name="O programu SOKOL").click()
        expect(p.get_by_role("link", name="Izvorna koda")).to_have_attribute("href", "https://github.com/M0ti0n/SOKOL")
        self.shot("16-o-programu")
        for name, words in (("GNU AGPL 3.0", "GNU AFFERO GENERAL PUBLIC LICENSE"), ("Deli drugih avtorjev", "SIL OPEN FONT LICENSE")):
            with self.context.expect_page() as other:
                p.get_by_role("link", name=name).click()
            expect(other.value.locator("body")).to_contain_text(words)
            other.value.close()
        p.keyboard.press("Escape")

    def test_10_small_screen(self):
        c = self.browser.new_context(viewport={"width": 390, "height": 780}, has_touch=True, is_mobile=True, locale="sl-SI")
        p = c.new_page()
        self.watch(p)
        p.goto(self.url + "/?q=n26-0003")
        expect(p.locator(".row").first).to_be_visible()
        self.fits(p)
        self.shot("11-telefon", p)
        p.locator(".row").nth(2).tap()
        expect(p.get_by_role("menuitem", name="Kopiraj pot", exact=False).first).to_be_visible()
        self.shot("12-telefon-meni", p)
        p.keyboard.press("Escape")
        p.goto(self.url + "/#nastavitve")
        expect(p.get_by_text("Za iskanje prijave ni")).to_be_visible()
        p.locator("input[name=password]").fill("narobe1")
        p.get_by_role("button", name="Prijava").click()
        expect(p.get_by_role("alert")).to_have_text("Geslo ni pravo.")
        p.locator("input[name=password]").fill("skrivnost")
        p.get_by_role("button", name="Prijava").click()
        expect(p.locator(".fold[data-path] .st span")).to_have_text("V redu")
        self.fits(p)
        self.shot("13-telefon-nastavitve", p)
        c.close()

    def test_11_password(self):
        """The new password ends the sessions of the others; a new code is for somebody who forgot it."""
        p = self.p
        other = self.context.new_page()
        self.watch(other)
        other.goto(self.url + "/#nastavitve")
        other.locator("input[name=password]").fill("skrivnost")
        other.get_by_role("button", name="Prijava").click()
        expect(other.get_by_role("heading", name="Nastavitve strežnika")).to_be_visible()
        p.goto(self.url + "/#nastavitve")
        p.get_by_role("button", name="Zamenjaj geslo").click()
        p.locator(".dialog input[name=old]").fill("skrivnost")
        p.locator(".dialog input[name=password]").fill("drugo geslo")
        p.locator(".dialog input[name=again]").fill("drugo geslo")
        p.locator(".dialog .do .main").click()
        expect(p.locator("#toast")).to_contain_text("Geslo je zamenjano")
        expect(other.get_by_text("Prijava je potekla")).to_be_visible()
        self.code("FGHJK-34567")
        other.get_by_text("Pozabljeno geslo").click()
        self.shot("14-pozabljeno", other)
        other.get_by_role("button", name="Imam kodo").click()
        other.get_by_label("Koda s strežnika").fill("FGHJK-34567")
        other.locator("input[name=password]").fill("tretje geslo")
        other.locator("input[name=again]").fill("tretje geslo")
        other.get_by_role("button", name="Naprej").click()
        expect(other.get_by_role("button", name="Dodaj mapo")).to_be_visible()
        other.close()

    def test_12_server_goes_away(self):
        p = self.p
        p.goto(self.url + "/?q=n26")
        expect(p.locator(".row").first).to_be_visible()
        self.s.stop()
        expect(p.locator("#note")).to_contain_text("SOKOL ne odgovarja", timeout=15000)
        self.shot("15-ne-odgovarja")
        self.s.start()
        expect(p.locator("#note")).to_be_hidden(timeout=20000)
        expect(p.locator(".row").first).to_be_visible()


if __name__ == "__main__":
    unittest.main(verbosity=2)
