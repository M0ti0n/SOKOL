"use strict";
// The search. Everything that comes from the server is put in as text, never as HTML: names of files were typed by many people.

const $ = id => document.getElementById(id);
/** h("div.note", {title: "x", onclick: f}, "text", child) */
function h(what, set, ...kids) {
  const [tag, ...classes] = what.split("."), e = document.createElement(tag || "div");
  if (classes.length) e.className = classes.join(" ");
  for (const [k, v] of Object.entries(set || {})) {
    if (v == null || v === false) continue;
    if (k.startsWith("on")) e.addEventListener(k.slice(2), v);
    else if (k in e && k !== "list" && !k.includes("-")) e[k] = v;
    else e.setAttribute(k, v === true ? "" : v);
  }
  e.append(...kids.flat().filter(x => x != null && x !== false));
  return e;
}
function pic(name, cls = "i") {
  const s = document.createElementNS("http://www.w3.org/2000/svg", "svg"), u = document.createElementNS("http://www.w3.org/2000/svg", "use");
  s.setAttribute("class", cls); s.setAttribute("aria-hidden", "true"); u.setAttribute("href", "#" + name); s.append(u);
  return s;
}
const N = n => String(n).replace(/\B(?=(\d{3})+(?!\d))/g, ".");
const P = n => String(n).padStart(2, "0");

/** What this browser remembers for this person; without it everything works, only nothing is remembered. */
const memory = {
  get(k, or) { try { const v = JSON.parse(localStorage.getItem("sokol." + k)); return v ?? or; } catch { return or; } },
  set(k, v) { try { localStorage.setItem("sokol." + k, JSON.stringify(v)); } catch { } },
};

async function post(path, body, stop, headers) {
  const r = await fetch(path, { method: "POST", headers: { "Content-Type": "application/json", ...headers }, body: JSON.stringify(body), signal: stop, cache: "no-store" });
  let a = null;
  try { a = await r.json(); } catch { }
  return { code: r.status, a };
}

// ---- small things over the page ----------------------------------------------------------------------------------------

let toastEnds;
function toast(text) {
  $("toast").textContent = text;
  $("toast").classList.add("on");
  clearTimeout(toastEnds);
  toastEnds = setTimeout(() => $("toast").classList.remove("on"), 3500);
}

/** The usual way to the clipboard needs https; in a company network the page is on http, so the old way comes second. */
async function copy(text, said) {
  let ok = false;
  try { if (navigator.clipboard && isSecureContext) { await navigator.clipboard.writeText(text); ok = true; } } catch { }
  if (!ok) {
    const was = document.activeElement, t = h("textarea", { value: text, readOnly: true, style: "position:fixed;left:0;top:0;opacity:0" });
    (document.querySelector(".dialog") || document.body).append(t);
    t.select(); t.setSelectionRange(0, text.length);
    try { ok = document.execCommand("copy"); } catch { }
    t.remove(); was?.focus?.({ preventScroll: true });
  }
  toast(ok ? said : "Brskalnik ne dovoli kopiranja.");
}

let closeMenu = () => { };
/** items: [picture, words, what to do, {check, off, more}] or null for a line */
function menu(x, y, items) {
  closeMenu();
  const was = document.activeElement;
  const m = h("div.menu", { role: "menu" }, items.map(i => i == null ? h("hr") : h("button", {
    role: i[3]?.check == null ? "menuitem" : "menuitemcheckbox", "aria-checked": i[3]?.check == null ? null : String(i[3].check), disabled: !!i[3]?.off,
    onclick: () => { closeMenu(); i[2](); },
  }, i[3]?.check == null ? pic(i[0]) : h("span.sq", null, pic("tick")), h("span", null, i[1]), i[3]?.more && h("small", null, i[3].more))));
  document.body.append(m);
  const r = m.getBoundingClientRect();
  m.style.left = Math.max(6, Math.min(x, innerWidth - r.width - 6)) + "px";
  m.style.top = Math.max(6, Math.min(y, innerHeight - r.height - 6)) + "px";
  const outside = e => { if (!m.contains(e.target)) closeMenu(); };
  const keys = e => {
    const all = [...m.querySelectorAll("button:not(:disabled)")], at = all.indexOf(document.activeElement);
    if (e.key === "Escape" || e.key === "Tab") { closeMenu(); e.preventDefault(); }
    else if (e.key === "ArrowDown") { all[(at + 1) % all.length].focus(); e.preventDefault(); }
    else if (e.key === "ArrowUp") { all[(at - 1 + all.length) % all.length].focus(); e.preventDefault(); }
    e.stopPropagation();
  };
  m.addEventListener("keydown", keys);
  setTimeout(() => { addEventListener("pointerdown", outside, true); addEventListener("blur", closeMenu); addEventListener("resize", closeMenu); });
  closeMenu = () => { m.remove(); removeEventListener("pointerdown", outside, true); removeEventListener("blur", closeMenu); removeEventListener("resize", closeMenu); closeMenu = () => { }; was?.focus?.({ preventScroll: true }); };
  m.querySelector("button:not(:disabled)")?.focus({ preventScroll: true });
}

/** A window over the page. Returns what closes it. */
function dialog(title, inside, buttons) {
  const was = document.activeElement;
  const close = () => { v.remove(); was?.focus?.({ preventScroll: true }); };
  const d = h("div.dialog", { role: "dialog", "aria-modal": "true", "aria-label": title },
    h("h2", null, title, h("button", { "aria-label": "Zapri", onclick: close }, pic("x"))),
    h("div.in", null, inside), buttons && h("div.do", null, buttons));
  const v = h("div.veil", {
    onkeydown: e => {
      if (e.key === "Escape") { close(); e.preventDefault(); }
      if (e.key === "Tab") {
        const all = [...d.querySelectorAll("button:not(:disabled),input")].filter(x => x.offsetParent), a = all[0], b = all.at(-1);
        if (e.shiftKey && document.activeElement === a) { b.focus(); e.preventDefault(); } else if (!e.shiftKey && document.activeElement === b) { a.focus(); e.preventDefault(); }
      }
      e.stopPropagation();
    },
  }, d);
  $("over").append(v);
  (d.querySelector("[autofocus]") || d.querySelector(".in input,.do button") || d.querySelector("button")).focus();
  return close;
}

// ---- hidden files ------------------------------------------------------------------------------------------------------

const Groups = [["kopije", "Varnostne kopije", ["bak", "sv$"]], ["zacasne", "Začasne datoteke", ["tmp", "ac$", "dwl", "dwl2"]], ["dnevniki", "Dnevniki", ["log"]]];
const Never = ["dwg", "dxf", "step", "stp", "pdf"];             // nobody should hide these with one click by mistake
let hidden = memory.get("skrito", ["kopije", "zacasne"]);
const endings = () => [...new Set(hidden.flatMap(x => x[0] === "." ? [x.slice(1)] : Groups.find(g => g[0] === x)?.[2] ?? []))].slice(0, 100);
const ending = name => { const i = name.lastIndexOf("."); return i < 0 ? "" : name.slice(i + 1).toLowerCase(); };
function setHidden(l) { hidden = l; memory.set("skrito", l); find(); }

function hidingDialog() {
  const others = h("input", { value: hidden.filter(x => x[0] === ".").join(" "), placeholder: "na primer .lck .old", autocomplete: "off", spellcheck: false }), bad = h("div.bad_", { hidden: true, role: "alert" });
  const ticks = Groups.map(g => { const t = h("input", { type: "checkbox", checked: hidden.includes(g[0]) }); return [g[0], t, h("label.tickline", null, t, h("span.sq", null, pic("tick")), g[1], h("small", null, g[2].map(x => "." + x).join(", ")))]; });
  const ok = () => {
    const l = ticks.filter(t => t[1].checked).map(t => t[0]);
    for (const p of others.value.split(/[\s,;]+/).filter(Boolean)) {
      const e = p.replace(/^\*?\.?/, "").toLowerCase();
      if (!e || e.length > 20 || /[\\/:*?"<>|.=]/.test(e)) { bad.textContent = `»${p}« ni končnica. Vpiši na primer .lck`; bad.hidden = false; others.focus(); return; }
      l.push("." + e);
    }
    close(); setHidden([...new Set(l)]);
  };
  const close = dialog("Skrite datoteke", [
    h("p", { style: "margin:0 0 10px;color:var(--soft)" }, "Teh datotek stran ne pokaže. Koliko jih je, piše spodaj. To velja samo za ta brskalnik; na strežniku se nič ne izbriše."),
    ticks.map(t => t[2]), h("label.field", { style: "margin-top:10px" }, h("span", null, "Druge končnice"), others), bad,
  ], [h("button.knob", { onclick: () => close() }, "Prekliči"), h("button.knob.main", { onclick: ok }, "Shrani")]);
  others.addEventListener("keydown", e => { if (e.key === "Enter") ok(); });
}

// ---- tabs --------------------------------------------------------------------------------------------------------------

const Kinds = [["", "Vse"], ["folder", "Mape"], ["cad", "DWG, DXF"], ["step", "STEP"], ["pdf", "PDF"], ["picture", "Slike"], ["office", "Dokumenti"]];
const Most = 50;
const fresh = o => ({ q: "", kind: "", sort: "", desc: false, all: false, at: 0, chosen: [], items: null, answer: null, ...o });
let tabs = memory.get("zavihki", []).slice(0, Most).map(t => fresh({ q: String(t.q ?? ""), kind: Kinds.some(k => k[0] === t.kind) ? t.kind : "", sort: String(t.sort ?? ""), desc: !!t.desc }));
if (tabs.length < 2) tabs = [fresh()];                          // who has many searches open wants them back; who only searches once expects an empty box
let tab = tabs[Math.min(Math.max(0, memory.get("zavihek", 0)), tabs.length - 1)] || tabs[0];
const keep = () => { memory.set("zavihki", tabs.map(t => ({ q: t.q, kind: t.kind, sort: t.sort, desc: t.desc }))); memory.set("zavihek", tabs.indexOf(tab)); };
const titleOf = t => [t.q.trim(), Kinds.find(k => k[0] === t.kind && k[0])?.[1]].filter(Boolean).join(" · ") || "Novo iskanje";

function showTabs() {
  $("tabs").replaceChildren(...tabs.map(t => {
    const e = h(t === tab ? "div.tab.on" : "div.tab", {
      title: titleOf(t),
      onauxclick: x => { if (x.button === 1) { x.preventDefault(); closeTab(t); } },
      oncontextmenu: x => { x.preventDefault(); tabMenu(t, x.clientX, x.clientY); },
    }, h("button", { role: "tab", "aria-selected": String(t === tab), onclick: () => toTab(t) }, pic("look"), h("span", null, titleOf(t))),
      tabs.length > 1 && h("button.x", { "aria-label": "Zapri zavihek " + titleOf(t), onclick: () => closeTab(t) }, pic("x")));
    drag(e, t);
    return e;
  }));
  $("tabs").querySelector(".on")?.scrollIntoView({ block: "nearest", inline: "nearest" });
  document.title = tab.q.trim() ? titleOf(tab) + " – SOKOL" : "SOKOL";
  keep();
}
/** Tabs and columns are moved in the same way: held and drawn to another place. */
function drag(e, t) {
  e.draggable = true;
  e.addEventListener("dragstart", x => { x.dataTransfer.setData("text/x-sokol-tab", String(tabs.indexOf(t))); x.dataTransfer.effectAllowed = "move"; });
  e.addEventListener("dragover", x => { if (x.dataTransfer.types.includes("text/x-sokol-tab")) x.preventDefault(); });
  e.addEventListener("drop", x => { const from = +x.dataTransfer.getData("text/x-sokol-tab"), to = tabs.indexOf(t); if (x.dataTransfer.types.includes("text/x-sokol-tab") && tabs[from]) { x.preventDefault(); tabs.splice(to, 0, tabs.splice(from, 1)[0]); showTabs(); } });
}
function tabMenu(t, x, y) {
  menu(x, y, [["plus", "Nov zavihek", () => newTab()], ["copy", "Podvoji zavihek", () => newTab({ q: t.q, kind: t.kind, sort: t.sort, desc: t.desc }, tabs.indexOf(t) + 1)], null,
    ["x", "Zapri zavihek", () => closeTab(t), { off: tabs.length < 2 }], ["x", "Zapri druge zavihke", () => { tabs = [t]; toTab(t); }, { off: tabs.length < 2 }]]);
}
function newTab(o, at = tabs.length) {
  if (tabs.length >= Most) { toast(`Odprtih je že ${Most} zavihkov. Najprej katerega zapri.`); return; }
  const t = fresh(o);
  tabs.splice(at, 0, t);
  toTab(t);
}
function closeTab(t) {
  const i = tabs.indexOf(t);
  if (tabs.length < 2 || i < 0) return;
  tabs.splice(i, 1);
  if (t === tab) toTab(tabs[Math.min(i, tabs.length - 1)]); else showTabs();
}
function toTab(t) {
  tab.at = $("scroll").scrollTop;
  tab = t;
  if (location.hash) location.hash = "";
  $("q").value = t.q;
  showTabs(); showKinds(); draw();
  $("scroll").scrollTop = t.at;
  find();
  if (matchMedia("(pointer:fine)").matches) $("q").focus();
}
function showKinds() {
  $("kinds").replaceChildren(...Kinds.map(k => h("button", { "aria-pressed": String(k[0] === tab.kind), onclick: () => { tab.kind = k[0]; tab.all = false; tab.chosen = []; showKinds(); showTabs(); $("scroll").scrollTop = 0; find(); } }, k[1])));
  $("clear").hidden = !$("q").value;
}

// ---- asking ------------------------------------------------------------------------------------------------------------

let asking = null, change = null, away = false, failed = 0, ready = true;
async function find() {
  asking?.abort();
  const mine = asking = new AbortController(), t = tab;
  try {
    const { code, a } = await post("/api/search", { q: t.q, kind: t.kind, sort: t.sort, desc: t.desc, limit: 500, hide: t.all ? [] : endings() }, mine.signal);
    if (mine.signal.aborted) return;
    if (code === 503) { setTimeout(() => { if (asking === mine) find(); }, 400); return; }
    if (code !== 200 || !a?.items) throw new Error(String(code));
    Object.assign(t, { answer: a, items: a.items.map(i => entry(i, a.folders[i.f])) });
    const there = new Set(t.items.map(i => i.id));
    t.chosen = t.chosen.filter(x => there.has(x));
    change = a.change; failed = 0; away = false;
    if (a.folders.length === 0 !== !ready) ready = a.folders.length > 0;
    if (t === tab) draw();
  } catch (e) {
    if (mine.signal.aborted) return;
    lost();
  }
}
function lost() { if (++failed >= 2 || !tab.items) { away = true; draw(); } }

function entry(i, r) {
  const at = i.p.lastIndexOf("/"), name = i.p.slice(at + 1), up = at < 0 ? "" : i.p.slice(0, at).replaceAll("/", "\\"), top = r.share ? r.share.replace(/\\+$/, "") : r.name;
  const folder = r.share && /^[A-Za-z]:$/.test(top) && !up ? top + "\\" : up ? top + "\\" + up : top;
  return { id: i.f + "/" + i.p, name, dir: !!i.d, folder, full: folder.replace(/\\$/, "") + "\\" + name, shared: !!r.share, size: i.s, time: i.t ? new Date(i.t) : null };
}

/** Whether something has changed, every two seconds while somebody looks at the page. */
async function watch() {
  if (!document.hidden && location.hash !== "#nastavitve") {
    try {
      const { code, a } = await post("/api/state", {}, AbortSignal.timeout(8000));
      if (code !== 200) throw new Error();
      if (away || a.change !== change || tab.answer?.listing) await find();
      else failed = 0;
    } catch { lost(); }
  }
  setTimeout(watch, 2000);
}

// ---- the list ----------------------------------------------------------------------------------------------------------

const when = t => t ? `${t.getDate()}. ${t.getMonth() + 1}. ${t.getFullYear()}  ${t.getHours()}:${P(t.getMinutes())}` : "";
const Columns = {
  ime: { title: "Ime", sort: "name", w: 340, cls: "n", cell: i => [sign(i), h("span", null, i.name)] },
  mapa: { title: "Mapa", sort: "path", w: 430, cls: "f", cell: i => [h("bdi", null, i.folder)] },
  vrsta: { title: "Vrsta", sort: "type", w: 80, cls: "v", off: true, cell: i => [i.dir ? "mapa" : ending(i.name).toUpperCase()] },
  velikost: { title: "Velikost", sort: "size", w: 100, cls: "r", big: true, cell: i => [i.dir ? "" : N(Math.ceil(i.size / 1024)) + " kB"] },
  spremenjeno: { title: "Spremenjeno", sort: "time", w: 160, cls: "d", big: true, cell: i => [when(i.time)] },
};
const usual = () => Object.entries(Columns).map(([k, c]) => [k, c.w, !c.off]);
let columns = memory.get("stolpci", null);
if (!Array.isArray(columns) || columns.length !== 5 || !columns.every(c => Columns[c?.[0]] && c[1] >= 40 && c[1] < 3000)) columns = usual();
const Colors = { dwg: "1f6aa5", dxf: "2f7d74", step: "5b4397", stp: "5b4397", pdf: "a92a1a", xls: "2d6f1b", xlsx: "2d6f1b", xlsm: "2d6f1b", ods: "2d6f1b", csv: "2d6f1b", doc: "3a4fa0", docx: "3a4fa0", odt: "3a4fa0", rtf: "3a4fa0", ppt: "a8430f", pptx: "a8430f" };
function sign(i) {
  if (i.dir) return pic("dir", "");
  const e = ending(i.name);
  return h("span.b", { style: "background:#" + (Colors[e] || "4f6168"), "aria-hidden": "true" }, e.slice(0, 4).toUpperCase());
}
function widths() {
  const l = columns.filter(c => c[2]);
  $("scroll").style.setProperty("--cols", l.map(c => c[0] === "ime" || c[0] === "mapa" ? `minmax(${Math.min(c[1], 160)}px,${c[1]}fr)` : c[1] + "px").join(" "));
  $("scroll").style.setProperty("--least", l.reduce((s, c) => s + (c[0] === "ime" || c[0] === "mapa" ? Math.min(c[1], 160) : c[1]), 0) + "px");
}
function setColumns(l) { columns = l; memory.set("stolpci", l); draw(); }

function heads() {
  return h("div.heads", { role: "row", oncontextmenu: e => { e.preventDefault(); columnMenu(e.clientX, e.clientY); } }, columns.filter(c => c[2]).map(c => {
    const k = Columns[c[0]], on = tab.sort === k.sort;
    const e = h("div" + (k.cls === "r" ? ".r" : "") + (on ? ".on" : ""), { role: "columnheader", "aria-sort": on ? (tab.desc ? "descending" : "ascending") : "none", draggable: true },
      h("button", { onclick: () => { if (on) tab.desc = !tab.desc; else { tab.sort = k.sort; tab.desc = !!k.big; } showTabs(); find(); } }, k.title + (on ? tab.desc ? "  ▼" : "  ▲" : "")),
      h("i", { onpointerdown: x => stretch(x, c), draggable: true, ondragstart: x => { x.preventDefault(); x.stopPropagation(); } }));
    e.addEventListener("dragstart", x => { x.dataTransfer.setData("text/x-sokol-column", c[0]); x.dataTransfer.effectAllowed = "move"; });
    e.addEventListener("dragover", x => { if (x.dataTransfer.types.includes("text/x-sokol-column")) { x.preventDefault(); e.classList.add("drop"); } });
    e.addEventListener("dragleave", () => e.classList.remove("drop"));
    e.addEventListener("drop", x => {
      const from = x.dataTransfer.getData("text/x-sokol-column");
      if (!Columns[from] || from === c[0]) { draw(); return; }
      x.preventDefault();
      const l = columns.map(z => [...z]), i = l.findIndex(z => z[0] === from), j = l.findIndex(z => z[0] === c[0]);
      l.splice(j, 0, l.splice(i, 1)[0]);
      setColumns(l);
    });
    return e;
  }));
}
function stretch(e, c) {
  e.preventDefault();
  const from = e.clientX, all = [...e.target.closest(".heads").children], shown = columns.filter(z => z[2]);
  shown.forEach((z, i) => z[1] = Math.round(all[i].getBoundingClientRect().width));     // so that the numbers are what one sees
  const was = c[1], move = x => { c[1] = Math.max(60, Math.min(2000, was + x.clientX - from)); widths(); }, end = () => { removeEventListener("pointermove", move); removeEventListener("pointerup", end); memory.set("stolpci", columns); };
  addEventListener("pointermove", move); addEventListener("pointerup", end);
}
function columnMenu(x, y) {
  menu(x, y, [...columns.map(c => ["", Columns[c[0]].title, () => setColumns(columns.map(z => z[0] === c[0] ? [z[0], z[1], !z[2]] : z)), { check: c[2], off: c[0] === "ime" }]), null,
    ["", "Najboljše ujemanje najprej", () => { tab.sort = ""; tab.desc = false; showTabs(); find(); }, { check: !tab.sort }], ["again", "Ponastavi stolpce", () => setColumns(usual())]]);
}

function advice() {
  const s = tab.q.trim();
  if (!/[\\"]/.test(s)) {
    if (/[*?]/.test(s)) return "Z zvezdico mora ustrezati celo ime; poskusi brez nje.";
    if (/[,;]| ali /i.test(s)) return "V imenu morajo biti vse besede. Za vsako številko odpri svoj zavihek.";
  }
  return "Poskusi z manj besedami ali samo z začetkom besede.";
}
function note(picture, title, text, button) {
  $("note").hidden = !title;
  if (title) $("note").replaceChildren(pic(picture), h("b", null, title), ...(text ? [h("p", null, text)] : []), ...(button ? [button] : []));
}

function draw() {
  const a = tab.answer, items = tab.items || [], box = $("scroll"), top = box.scrollTop;
  widths();
  const chosen = new Set(tab.chosen);
  box.replaceChildren(heads(), ...items.map((i, n) => h(chosen.has(i.id) ? "div.row.on" : "div.row", { role: "row", "aria-selected": String(chosen.has(i.id)), title: i.full },
    columns.filter(c => c[2]).map(c => h("div." + Columns[c[0]].cls, { role: "gridcell" }, Columns[c[0]].cell(i))))));
  box.scrollTop = top;
  if (away) note("away", "SOKOL ne odgovarja", "Poskušam naprej. Preveri omrežje ali strežnik.");
  else if (!a) note();
  else if (!a.folders.length) note("folder", "SOKOL še nima izbranih map", "Skrbnik jih izbere v nastavitvah strežnika.", h("button.knob.main", { onclick: () => location.hash = "nastavitve" }, pic("gearp"), "Nastavitve strežnika"));
  else if (items.length) note();
  else if (a.hidden) note("hide", "Vse najdeno je skrito", "Spodaj klikni »Pokaži«.");
  else if (tab.q.trim() || tab.kind) note("look", "Nič ni najdeno", advice());
  else note("look", a.listing ? "SOKOL še dela seznam" : "Seznam na strežniku je prazen", a.listing ? "Počakaj malo." : "");
  if (!a) { $("left").replaceChildren(); $("right").replaceChildren(); return; }
  $("left").replaceChildren(h("span", null, tab.q.trim() || tab.kind ? [h("b", null, "Najdenih: " + N(a.found)), a.found > items.length ? `, prikazanih prvih ${N(items.length)}` : ""] : [h("b", null, "Zadnje spremenjeno")]),
    ...(tab.all ? [h("span", null, "Prikazane so tudi skrite ", h("button.link", { onclick: () => { tab.all = false; find(); } }, "Skrij"))]
      : a.hidden ? [h("span", null, "Skritih: " + N(a.hidden) + " ", h("button.link", { onclick: () => { tab.all = true; find(); } }, "Pokaži"))] : []),
    ...(tab.chosen.length > 1 ? [h("span", null, "Izbranih: " + N(tab.chosen.length))] : []));
  $("right").replaceChildren(h("i.dot" + (away ? ".b_" : a.listing ? ".w" : "")), h("span", null, h("span.long", null, a.listing ? "Seznam še nastaja: " : "Na seznamu: "), N(a.files) + " datotek"));
}

// ---- choosing in the list ----------------------------------------------------------------------------------------------

let anchor = 0, last = 0;
const chosenItems = () => (tab.items || []).filter(i => tab.chosen.includes(i.id));
function paint() {
  const on = new Set(tab.chosen);
  [...$("scroll").children].slice(1).forEach((r, n) => { const x = on.has(tab.items[n]?.id); r.classList.toggle("on", x); r.setAttribute("aria-selected", String(x)); });
}
function choose(n, e) {
  const l = tab.items;
  if (!l?.length) return;
  n = Math.max(0, Math.min(l.length - 1, n));
  if (e?.shiftKey) tab.chosen = l.slice(Math.min(anchor, n), Math.max(anchor, n) + 1).map(i => i.id);
  else if (e && (e.ctrlKey || e.metaKey) && e.type === "click") { const id = l[n].id; tab.chosen = tab.chosen.includes(id) ? tab.chosen.filter(x => x !== id) : [...tab.chosen, id]; anchor = n; }
  else { tab.chosen = [l[n].id]; anchor = n; }
  last = n;
  paint();
}
const rowAt = e => { const r = e.target.closest?.(".row"); return r ? [...$("scroll").children].indexOf(r) - 1 : -1; };
function copyPaths(l = chosenItems()) {
  if (l.length) copy(l.map(i => i.full).join("\r\n"), !l[0].shared ? "Kopirano. Skrbnik še ni vpisal, kako se ta mapa odpre na drugih računalnikih." : l.length === 1 ? "Pot je kopirana. V Raziskovalcu jo prilepi v naslovno vrstico." : "Kopiranih poti: " + N(l.length));
}
function rowMenu(x, y) {
  const l = chosenItems(), one = l.length === 1 ? l[0] : null;
  if (!l.length) return;
  const e = one && !one.dir ? ending(one.name) : "", can = e && e.length <= 20 && !Never.includes(e) && !/[\s\\/:*?"<>|=]/.test(e);
  menu(x, y, [["path", l.length > 1 ? "Kopiraj poti" : "Kopiraj pot", () => copyPaths(l), { more: "Ctrl+C" }], one && ["folder", "Kopiraj pot do mape", () => copy(one.folder, "Pot do mape je kopirana.")], ["copy", l.length > 1 ? "Kopiraj imena" : "Kopiraj ime", () => copy(l.map(i => i.name).join("\r\n"), "Ime je kopirano.")],
    ...(can ? [null, ["hide", "Ne pokaži več datotek ." + e, () => { setHidden([...new Set([...hidden, Groups.find(g => g[2].includes(e))?.[0] ?? "." + e])]); toast(`Datoteke .${e} so zdaj skrite. Spremeniš v meniju, Skrite datoteke.`); }]] : [])].filter(i => i !== null || can).filter(i => i !== undefined));
}

$("scroll").addEventListener("click", e => {
  const n = rowAt(e);
  if (n < 0) return;
  choose(n, e);
  if (e.pointerType === "touch") rowMenu(e.clientX, e.clientY);
});
$("scroll").addEventListener("dblclick", e => { if (rowAt(e) >= 0) copyPaths(); });
$("scroll").addEventListener("contextmenu", e => { const n = rowAt(e); if (n < 0) return; e.preventDefault(); if (!tab.chosen.includes(tab.items[n].id)) choose(n); rowMenu(e.clientX, e.clientY); });
$("scroll").addEventListener("keydown", e => {
  const page = Math.max(1, Math.floor($("scroll").clientHeight / 28) - 2), to = { ArrowDown: last + 1, ArrowUp: last - 1, PageDown: last + page, PageUp: last - page, Home: 0, End: 1e9 }[e.key];
  if (to !== undefined) { if (e.key === "ArrowUp" && last === 0 && !e.shiftKey) $("q").focus(); else { choose(to, e); $("scroll").children[last + 1]?.scrollIntoView({ block: "nearest" }); if (last === 0) $("scroll").scrollTop = 0; } e.preventDefault(); }
  else if (e.key === "Enter") { copyPaths(); e.preventDefault(); }
  else if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === "a") { tab.chosen = (tab.items || []).map(i => i.id); draw(); e.preventDefault(); }
  else if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === "c") { copyPaths(); e.preventDefault(); }
  else if (e.key === "Escape") $("q").focus();
  else if (e.key === "ContextMenu" || e.key === "F10" && e.shiftKey) { const r = $("scroll").children[last + 1]?.getBoundingClientRect(); if (r) rowMenu(r.left + 60, r.bottom); e.preventDefault(); }
  else if (e.key.length === 1 && !e.ctrlKey && !e.metaKey && !e.altKey) $("q").focus();
});

let typing;
$("q").addEventListener("input", () => { tab.q = $("q").value.slice(0, 1000); tab.all = false; tab.chosen = []; $("clear").hidden = !$("q").value; $("scroll").scrollTop = 0; clearTimeout(typing); typing = setTimeout(() => { showTabs(); find(); }, 60); });
$("q").addEventListener("keydown", e => {
  if (e.key === "ArrowDown" || e.key === "Enter") { if (tab.items?.length) { $("scroll").focus(); choose(tab.chosen.length ? last : 0); } e.preventDefault(); }
  else if (e.key === "Escape") { $("q").value = ""; $("q").dispatchEvent(new Event("input")); }
});
$("clear").addEventListener("click", () => { $("q").value = ""; $("q").dispatchEvent(new Event("input")); $("q").focus(); });
$("new").addEventListener("click", () => newTab());
$("gear").addEventListener("click", () => location.hash = location.hash ? "" : "nastavitve");
$("me").addEventListener("click", () => {
  const r = $("me").getBoundingClientRect();
  menu(r.left, r.bottom + 3, [["hide", "Skrite datoteke…", hidingDialog], ["columns", "Stolpci…", () => columnMenu(r.left, r.bottom + 3)], ["gearp", "Nastavitve strežnika", () => location.hash = "nastavitve"], null, ["info", "O programu SOKOL", about]]);
});
async function about() {
  let v = "";
  try { v = (await post("/api/admin", { do: "state" })).a?.version ?? ""; } catch { }
  dialog("O programu SOKOL", [h("div", { style: "display:flex;gap:18px;align-items:center" }, h("img", { src: "/sokol.png", width: 72, height: 72, alt: "" }), h("div", null, h("b", { style: "font:600 21px var(--title)" }, "SOKOL " + v), h("p", { style: "margin:4px 0 0;color:var(--soft)" }, "Pozna imena datotek na strežniku in jih najde takoj, ko tipkaš. Datotek nikoli ne odpre, ne kopira in ne spremeni."))),
    h("p", { style: "margin:16px 0 0;color:var(--soft)" }, "Prost program z licenco ", h("a", { href: "/licenca.txt", target: "_blank" }, "GNU AGPL 3.0"), ". ", h("a", { href: "https://github.com/M0ti0n/SOKOL", target: "_blank", rel: "noopener" }, "Izvorna koda"), " · ", h("a", { href: "/drugi-deli.txt", target: "_blank" }, "Deli drugih avtorjev"))]);
}

// ---- which page --------------------------------------------------------------------------------------------------------

function route() {
  const s = location.hash === "#nastavitve";
  $("search").hidden = s; $("settings").hidden = !s;
  if (s) openSettings(); else { closeSettings(); if (tab.items) find(); }
}
addEventListener("hashchange", route);
document.addEventListener("visibilitychange", () => { if (!document.hidden && !location.hash) find(); });

// A link from another app: http://streznik:8098/?q=1606-10-02
addEventListener("DOMContentLoaded", () => {
  const u = new URLSearchParams(location.search);
  if (u.has("q")) {
    const o = { q: (u.get("q") || "").slice(0, 1000), kind: Kinds.some(k => k[0] === u.get("kind")) ? u.get("kind") : "" };
    if (tabs.length === 1 && !tab.q) Object.assign(tab, o); else if (tabs.length < Most) { tab = fresh(o); tabs.push(tab); } else Object.assign(tab, o);
    history.replaceState(null, "", "/" + location.hash);
  }
  $("q").value = tab.q;
  showTabs(); showKinds(); draw(); route(); find(); watch();
  if (!location.hash && matchMedia("(pointer:fine)").matches) $("q").focus();
});
