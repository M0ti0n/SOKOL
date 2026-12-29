"use strict";
// The settings of the server. The session lives only in this tab of the browser.

let session = "", told = null, draft = null, statusEnds = null;
try { session = sessionStorage.getItem("sokol.seja") || ""; } catch { }
function setSession(s) { session = s; try { s ? sessionStorage.setItem("sokol.seja", s) : sessionStorage.removeItem("sokol.seja"); } catch { } }

/** The answer, or an Error with words for the person. */
async function admin(what, more) {
  let r;
  try { r = await post("/api/admin", { do: what, ...more }, AbortSignal.timeout(60000), session ? { "X-Sokol-Session": session } : {}); } catch { throw new Error("SOKOL ne odgovarja. Preveri omrežje in poskusi znova."); }
  if (r.code === 401) { setSession(""); draft = null; openSettings(r.a?.error); throw new Error(r.a?.error || "Prijavi se znova."); }
  if (r.code !== 200) throw new Error(r.a?.error || `Strežnik je odgovoril z napako ${r.code}.`);
  return r.a;
}

const field = (title, input, small) => h("label.field", null, h("span", null, title), input, small && h("small", null, small));
const command = (c, said = "Ukaz je kopiran.") => h("div.cmd", null, h("code", null, c), h("button.knob", { onclick: () => copy(c, said) }, pic("copy"), "Kopiraj"));
function page(...parts) { $("settings").replaceChildren(h("div.in_", null, parts)); }
function closeSettings() { clearTimeout(statusEnds); }

async function openSettings(why) {
  clearTimeout(statusEnds);
  let s;
  try { s = await admin("state"); }
  catch (e) { page(h("div.card.small", null, h("h2", null, pic("away"), "SOKOL ne odgovarja"), h("p", null, e.message), h("button.knob.main", { onclick: () => openSettings() }, "Poskusi znova"))); return; }
  if (location.hash !== "#nastavitve") return;
  if (s.in) { try { told = await admin("get"); draft = draft || copyOf(told); showSettings(); } catch { } }
  else if (s.password) signIn(s, why);
  else begin(s);
}

/** A form that shows what went wrong and cannot be sent twice at the same time. */
function form(title, picture, intro, fields, button, work, below) {
  const bad = h("div.bad_", { hidden: true, role: "alert" }), go = h("button.knob.main", { type: "submit" }, button);
  const f = h("form.card.small", {
    onsubmit: async e => {
      e.preventDefault(); bad.hidden = true; go.disabled = true;
      try { await work(); } catch (x) { bad.textContent = x.message; bad.hidden = false; }
      go.disabled = false;
    },
  }, h("h2", null, pic(picture), title), intro && h("p", null, intro), fields, bad, h("div", { style: "display:flex;gap:10px" }, go, h("button.knob", { type: "button", onclick: () => location.hash = "" }, "Nazaj na iskanje")), below);
  page(f);
  f.querySelector("input:not([hidden])").focus();
}
// So that the browser can offer to remember it.
const who = () => h("input", { type: "text", name: "username", autocomplete: "username", value: "SOKOL", hidden: true, readOnly: true });
const secret = (now, name = "password") => h("input", { type: "password", name, autocomplete: now ? "current-password" : "new-password", required: true });

function signIn(s, why) {
  const p = secret(true);
  form("Nastavitve strežnika", "lock", why || "Za iskanje prijave ni. Geslo varuje samo nastavitve.", [who(), field("Geslo", p)], "Prijava",
    async () => { setSession((await admin("enter", { password: p.value })).session); await openSettings(); },
    h("details", { style: "margin-top:16px;color:var(--soft)" }, h("summary", { style: "cursor:pointer" }, "Pozabljeno geslo"), h("p", { style: "margin-top:9px" }, "Na strežniku zaženi ta ukaz. Pokaže novo kodo:"), command(s.reset), h("button.knob", { type: "button", style: "margin-top:6px", onclick: () => begin(s) }, "Imam kodo")));
}
function begin(s) {
  const c = h("input", { type: "text", autocomplete: "off", autocapitalize: "characters", spellcheck: false, required: true, placeholder: "XXXXX-XXXXX" }), p = secret(false), q = secret(false, "again");
  form(s.password ? "Novo geslo" : "Dobrodošel", "lock", s.password ? "Vpiši kodo s strežnika in izberi novo geslo." : "Vpiši kodo, ki jo je na strežniku pokazal ukaz setup, in izberi geslo za nastavitve. Iskanje bo delalo brez gesla.",
    [who(), field("Koda s strežnika", c, "Če je nimaš, jo na strežniku pokaže ukaz: " + s.reset), field("Novo geslo", p, "Vsaj 6 znakov."), field("Še enkrat", q)], "Naprej",
    async () => { if (p.value !== q.value) throw new Error("Gesli nista enaki."); setSession((await admin("begin", { code: c.value, password: p.value })).session); await openSettings(); });
}

const copyOf = t => ({ url: t.url, key: "", night: t.night, inside: t.inside.join(", "), folders: t.folders.map(f => ({ name: f.name, path: f.path, share: f.share })) });
const asSent = d => ({ url: d.url.trim(), key: d.key.trim(), night: d.night.trim(), inside: d.inside.split(",").map(x => x.trim()).filter(Boolean), folders: d.folders });
const changed = () => JSON.stringify(asSent(draft)) !== JSON.stringify(asSent(copyOf(told)));
addEventListener("beforeunload", e => { if (draft && told && changed()) e.preventDefault(); });

/** When something happened, in words. */
function ago(t) {
  if (!t) return "še ne";
  const d = new Date(t), s = (Date.now() - d) / 1000;
  return s < 90 ? "pravkar" : s < 5400 ? `pred ${Math.round(s / 60)} min` : when(d);
}

function showSettings() {
  const d = draft, bar = h("div.save", { hidden: true }), folders = h("div"), general = h("div");
  const input = (o, k, more) => h("input", { value: o[k], autocomplete: "off", spellcheck: false, ...more, oninput: e => { o[k] = e.target.value; dirty(); } });
  const dirty = (why) => {
    bar.hidden = !changed();
    bar.replaceChildren(...(why ? [h("div.bad_", { role: "alert" }, why)] : []), h("button.knob", { onclick: () => { draft = copyOf(told); showSettings(); } }, "Prekliči"), h("button.knob.main", { onclick: save }, "Shrani spremembe"));
  };
  const save = async () => {
    bar.querySelectorAll("button").forEach(b => b.disabled = true);
    try { told = await admin("save", asSent(d)); draft = copyOf(told); showSettings(); toast("Shranjeno."); }
    catch (e) { dirty(e.message); }
  };

  const listFolders = () => folders.replaceChildren(...d.folders.map((f, i) => {
    const known = told.folders.find(x => x.path === f.path), box = h("div.fold"), st = h("div");
    box.dataset.path = f.path;
    box.append(h("div.t", null, pic("dir", ""), h("b", null, f.path), h("button.knob.quiet", { "aria-label": "Odstrani mapo " + f.path, onclick: () => { d.folders.splice(i, 1); listFolders(); dirty(); } }, "Odstrani")), st,
      h("div.two", null, field("Pot do te mape na drugih računalnikih", input(f, "share", { placeholder: "\\\\192.168.1.20\\Narocila" }), "Kako jo odpreš v Raziskovalcu. Brez nje se datoteke najdejo, ne dajo pa se odpreti."),
        field("Kratko ime za druge programe", input(f, "name", { placeholder: "določi se samo" }), "Po njem mapo poznata SOVA in DETEL. Če ga spremeniš, ga popravi tudi tam.")));
    st.className = "state"; paintState(box, st, known ? told.status.folders.find(x => x.path === f.path) : null, known);
    return box;
  }), ...(d.folders.length ? [] : [h("div.fold", null, h("p", null, "Mapa še ni izbrana."))]));

  listFolders();
  const test = h("div"), tryIt = h("button.knob", {
    onclick: async () => {
      tryIt.disabled = true; test.replaceChildren();
      try { await admin("sova", { url: d.url.trim(), key: d.key.trim() }); test.replaceChildren(h("div.good_", null, "SOVA odgovarja in sprejme ključ.")); } catch (e) { test.replaceChildren(h("div.bad_", { role: "alert" }, e.message)); }
      tryIt.disabled = false;
    },
  }, pic("again"), "Preizkusi povezavo");
  const url = input(d, "url", { placeholder: "http://192.168.1.10:8095", type: "url" });

  page(
    h("div.headline", null, h("h1", null, "Nastavitve strežnika"), h("span.gap"), h("button.knob", { onclick: () => location.hash = "" }, pic("back"), "Na iskanje"), h("button.knob", { onclick: leave }, pic("out"), "Odjava")),
    h("section.card", null, h("h2", null, pic("folder"), "Mape za iskanje"), h("p.warn", null, "Vsak v omrežju vidi imena vseh datotek v teh mapah, tudi brez prijave. Izberi samo mape, ki jih smejo videti vsi."), folders,
      h("button.knob.main", { onclick: () => chooser(d, () => { listFolders(); dirty(); }) }, pic("plus"), "Dodaj mapo")),
    h("section.card", null, h("h2", null, pic("link"), "Drugi programi"), h("p", null, "SOVA, DETEL in drugi programi iščejo s SOKOLOM na tem naslovu. Vpiši ga v njihovih nastavitvah. Ključa ne potrebujejo."), command(told.address, "Naslov je kopiran.")),
    // The way in docs/PROTOCOL.md. SOVA asks by itself now, so this is shown only where somebody has it already.
    told.url && h("section.card", null, h("h2", null, pic("link"), "Pošiljanje seznama SOVI"), h("p", null, "SOKOL ji sproti sporoča imena risb. SOVA tega ne potrebuje več; če naslov pobrišeš, se pošiljanje konča."),
      h("div.two", null, field("Naslov SOVE", url), field("Ključ iz SOVE", input(d, "key", { type: "password", autocomplete: "off", placeholder: told.key ? "ključ je shranjen" : "sova_…" }), told.key ? "Pusti prazno, če se ni spremenil." : "Naredi ga skrbnik v SOVI."),
        field("Slike in PDF samo iz map z imenom", input(d, "inside"), "Več imen loči z vejico. Velja samo za SOVO; iskanje pokaže vse.")), test, tryIt),
    h("section.card", null, h("h2", null, pic("moon"), "Nočni pregled"), h("p", null, "Enkrat na dan SOKOL primerja ves seznam z diskom. Izberi uro, ko strežnik ne dela veliko."), h("div", { style: "max-width:150px" }, field("Ura", input(d, "night", { type: "time", required: true })))),
    h("section.card", null, h("h2", null, pic("server"), "Stanje"), general),
    h("section.card", null, h("h2", null, pic("lock"), "Varna povezava (https)"), ...(told.https ? [
      h("p", null, location.protocol === "https:" ? "To stran gledaš po varni povezavi." : "Na tem naslovu je povezava šifrirana:"), command(told.https, "Naslov je kopiran."),
      h("details", null, h("summary", { style: "cursor:pointer;color:var(--strong);font-weight:600" }, "Brskalnik pravi, da povezava ni varna?"),
        h("p", { style: "margin-top:9px" }, "Računalnik temu strežniku še ne zaupa. Če na njem že brez opozorila odpreš KOS, SOVO ali DETEL z istega strežnika, ni treba ničesar. Sicer enkrat zaženi ta ukaz v PowerShellu, klikni Da in povsem zapri brskalnik:"), command(told.trust),
        h("p", { style: "margin-top:9px" }, "Na tablici ali telefonu odpri ta certifikat in ga namesti: ", h("a", { href: "/ca.crt", download: "sokol-ca.crt" }, "certifikat"), "."))]
      : [h("p", null, "Povezava zdaj ni šifrirana. Na strežniku zaženi ta ukaz; naredi certifikat, tak kot pri drugih programih. Ta naslov dela naprej."), command(told.httpsCommand)])),
    h("section.card", null, h("h2", null, pic("lock"), "Geslo"), h("p", null, "Varuje samo te nastavitve." + (location.protocol === "https:" ? "" : " Povezava, po kateri si zdaj tu, ni šifrirana, zato ne uporabi gesla, ki ga imaš drugje.")), h("button.knob", { onclick: newPassword }, "Zamenjaj geslo")),
    bar);
  dirty();
  const paint = () => {
    const s = told.status, bad = s.searchTrouble?.now;
    general.replaceChildren(h("div.fold.x", { style: "border:0;padding:0;margin:0" }, h("div.st", { style: "margin:0" }, h("i.dot" + (bad ? ".b_" : "")), h("span", null, `SOKOL ${s.version}`), `teče od ${when(new Date(s.started))}`)), ...(bad ? [h("div.bad_", null, bad)] : []));
    for (const box of folders.querySelectorAll(".fold[data-path]")) {
      const known = told.folders.find(x => x.path === box.dataset.path);
      paintState(box, box.querySelector(".state"), told.status.folders.find(x => x.path === box.dataset.path), known);
    }
  };
  paint();
  clearTimeout(statusEnds);
  const again = async () => {
    if (location.hash !== "#nastavitve" || !document.contains(general)) return;
    if (!document.hidden) { try { const t = await admin("get"); if (!document.contains(general)) return; told = { ...told, status: t.status }; paint(); } catch { } }
    if (document.contains(general)) statusEnds = setTimeout(again, 2000);
  };
  statusEnds = setTimeout(again, 1000);
}

/** One line that says how it is with a folder, and what to do when it is not all right. */
function paintState(box, st, s, known) {
  const now = s?.folderTrouble?.now, sova = s?.sovaTrouble?.now, bad = s && (now || sova);
  const key = JSON.stringify([s && [s.access, s.listed, s.files, s.drawings, s.unread, now, sova, ago(s.change), s.sova && ago(s.contact), ago(s.night)], !!known]);
  if (st.dataset.key === key) return;
  st.dataset.key = key;
  box.classList.toggle("bad", !!bad);
  if (!s || !known) { st.replaceChildren(h("div.st", null, h("i.dot.w"), h("span", null, "Še ni shranjena"))); return; }
  const parts = [h("div.st", null, h("i.dot" + (bad ? ".b_" : s.listed ? "" : ".w")), h("span", null, s.access === "denied" ? "SOKOL je ne sme videti" : now ? "Težava" : s.listed ? "V redu" : "Delam seznam …"),
    s.access === "denied" ? "" : `${N(s.files)} datotek, ${N(s.drawings)} risb · sprememba ${ago(s.change)} · nočni pregled ${ago(s.night)}` + (s.sova ? ` · stik s SOVO ${ago(s.contact)}` : ""))];
  if (s.access === "denied") parts.push(h("div.bad_", null, "Na strežniku zaženi ta ukaz. Potem se stanje tukaj popravi samo, najpozneje v eni minuti:", command(known.command)));
  else if (now) parts.push(h("div.bad_", null, now));
  if (sova) parts.push(h("div.bad_", null, sova));
  if (s.unread > 0 && s.access !== "denied") parts.push(h("div.bad_", null, `Podmap, ki jih SOKOL ne sme videti: ${N(s.unread)}. Njihovih datotek ni na seznamu. Če jih potrebuješ, na strežniku zaženi:`, command(known.command)));
  st.replaceChildren(...parts);
}

/** Clicking through the folders of the server. */
function chooser(d, done) {
  let at = "", token = 0;
  const path = h("input", { placeholder: "Klikni mapo ali vpiši pot", autocomplete: "off", spellcheck: false, "aria-label": "Pot na strežniku", autofocus: true }), list = h("div.dirs", { role: "list" }), bad = h("div.bad_", { hidden: true, role: "alert", style: "margin-top:11px" });
  const up = h("button.knob", { "aria-label": "Mapa višje", title: "Mapa višje", onclick: () => go(up.to ?? "") }, pic("upp"));
  const pick = h("button.knob.main", { disabled: true, onclick: async () => {
    pick.disabled = true; bad.hidden = true;
    try {
      const l = await admin("look", { path: at });
      if (d.folders.some(f => f.path === l.path)) throw new Error("Ta mapa je že na seznamu.");
      d.folders.push({ name: "", path: l.path, share: l.share });
      close(); done();
    } catch (e) { bad.textContent = e.message; bad.hidden = false; pick.disabled = false; }
  } }, pic("tick"), "Izberi to mapo");
  const go = async p => {
    const mine = ++token;
    bad.hidden = true;
    let b;
    try { b = await admin("browse", { path: p }); } catch (e) { if (mine === token) { bad.textContent = e.message; bad.hidden = false; } return; }
    if (mine !== token) return;
    at = b.path; path.value = at; up.to = b.up; up.disabled = !at; pick.disabled = !at;
    list.replaceChildren(...(b.denied ? [h("div.bad_", null, "SOKOL te mape ne sme videti. Na strežniku zaženi ta ukaz, potem klikni »Poskusi znova«:", command(b.command), h("button.knob", { style: "margin-top:6px;display:inline-flex;width:auto", onclick: () => go(at) }, "Poskusi znova"))] : []),
      ...b.items.map(i => h("button", { onclick: () => go(i.path) }, pic("dir", ""), h("span", null, i.name), pic("right"))),
      ...(b.more ? [h("p", null, "Map je še več. Vpiši pot zgoraj.")] : []), ...(!b.denied && !b.items.length ? [h("p", null, "V tej mapi ni podmap. Če je prava, klikni »Izberi to mapo«.")] : []));
    list.scrollTop = 0;
  };
  path.addEventListener("keydown", e => { if (e.key === "Enter") { e.preventDefault(); go(path.value.trim()); } });
  path.addEventListener("input", () => pick.disabled = path.value.trim() !== at || !at);
  const close = dialog("Izberi mapo na strežniku", [h("div.where", null, up, path, h("button.knob", { onclick: () => go(path.value.trim()) }, "Odpri")), list, bad], [h("button.knob", { onclick: () => close() }, "Prekliči"), pick]);
  go("");
}

function newPassword() {
  const o = secret(true, "old"), p = secret(false), q = secret(false, "again"), bad = h("div.bad_", { hidden: true, role: "alert" });
  const ok = async () => {
    try {
      if (p.value !== q.value) throw new Error("Gesli nista enaki.");
      setSession((await admin("password", { old: o.value, password: p.value })).session);
      close(); toast("Geslo je zamenjano.");
    } catch (e) { bad.textContent = e.message; bad.hidden = false; }
  };
  const close = dialog("Zamenjaj geslo", h("form", { onsubmit: e => { e.preventDefault(); ok(); } }, who(), field("Staro geslo", o), field("Novo geslo", p, "Vsaj 6 znakov."), field("Še enkrat", q), bad, h("button", { type: "submit", hidden: true })), [h("button.knob", { onclick: () => close() }, "Prekliči"), h("button.knob.main", { onclick: ok }, "Zamenjaj")]);
}
async function leave() { try { await admin("leave"); } catch { } setSession(""); draft = told = null; openSettings(); }
