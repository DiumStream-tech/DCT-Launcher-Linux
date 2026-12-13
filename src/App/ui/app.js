"use strict";
// Texts. The English text is the key of the translation, see src/Core/lang. T marks texts that are translated later.
const T = (text) => text;
let L = { shown: "en", chosen: "auto", texts: {}, names: [], windows: "English" };
const t = (text, ...values) => (L.texts[text] ?? text).replace(/\{(\d)\}/g, (_, i) => values[i]);
const locale = () => (L.shown === "en" ? "en-GB" : L.shown);
const decimal = (n) => (L.shown === "en" ? String(n) : String(n).replace(".", (1.1).toLocaleString(locale())[1]));

// Before/after bars and wording for known mods. Other mods show their own description.
const INFO = {
  LongerCables: { name: "Longer Cables", desc: T("Cables reach 50 m instead of 20 m."), bar: [T("Maximum cable length"), 40, "20 m", 100, "50 m"] },
  FewerRepairs: { name: "Fewer Repairs", desc: T("Equipment breaks down half as often."), bar: [T("Breakdown frequency"), 100, T("100%"), 50, T("50%")] },
  QuickHands: { name: "Quick Hands", desc: T("Repairing, selling and harness work take half the time."), bar: [T("Hold time"), 100, T("100%"), 50, T("50%")] },
  LongReach: { name: "Long Reach", desc: T("Interact with equipment from further away."), bar: [T("Reach"), 57, "4 m", 100, "7 m"] },
  BetterBots: { name: "Better Bots", desc: T("Bots carry twice as much and fly 50% faster."), bar: [T("Items per bot"), 50, "2", 100, "4"] },
  SameKindStacking: { name: "Same-Kind Stacking", desc: T("Stack a power strip on a power strip."), bar: [T("Same kind per stack"), 33, "1", 100, "3"] },
};
const STEPS = [[T("Save backup"), T("A copy of your saves, just in case")], ["UE4SS", T("Loads mods into the game")],
  ["DCT ModKit", T("Makes mods work with DataCenter Tycoon")], [T("Final check"), T("Makes sure everything is in place")]];
const KINDS = [["values", T("Change values"), T("Prices, times, distances. No coding.")], ["lua", T("React to the game"), T("Events, keys and timers with Lua.")],
  ["patch", T("Change a fixed rule"), T("Code patches, for experts.")]];

const $ = (id) => document.getElementById(id);
const ui = { tab: "mods", open: null, setup: false, step: -1, busy: false, name: null, kind: "values", work: "" };
let S = null;

// Talking to the app ------------------------------------------------------------
let nextId = 1;
const waiting = new Map();
function call(cmd, args = {}, files) {
  return new Promise((resolve, reject) => {
    const id = nextId++;
    waiting.set(id, { resolve, reject });
    const msg = { ...args, id, cmd };
    if (files) chrome.webview.postMessageWithAdditionalObjects(msg, files); else chrome.webview.postMessage(msg);
  });
}
chrome.webview.addEventListener("message", ({ data: m }) => {
  if (m.ev === "step") { ui.step = m.step; render(); return; }
  if (m.ev === "say") { say(m.text, m.bad); return; }
  const w = waiting.get(m.id);
  waiting.delete(m.id);
  if (w) m.ok ? w.resolve(m.result) : w.reject(new Error(m.error));
});

let toastTimer;
function say(text, bad = false) {
  $("toast").textContent = text;
  $("toast").className = bad ? "bad" : "";
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => { $("toast").textContent = ""; }, bad ? 12000 : 5000);
}
function speak(language) {
  L = language;
  document.documentElement.lang = L.shown;
  $("drop").firstChild.textContent = t("Drop the mod ZIP to install it");
}
async function load(refresh = false) {
  S = await call("state", { refresh }); render();
  if (S.updated) say(t("DCT Launcher was updated to {0}", S.version));
}
// Runs a change, shows the result and reloads what is on disk.
async function act(work, done) {
  if (ui.busy) return;
  ui.busy = true; render();
  try {
    const result = await work();
    const text = typeof done === "function" ? done(result) : done;
    if (text) say(text);
  } catch (e) { say(e.message, true); }
  ui.busy = false;
  try { await load(); } catch (e) { render(); say(e.message, true); }
}

// Small DOM helper. Text always goes in as text, never as HTML.
function h(tag, props = {}, ...kids) {
  const [name, ...cls] = tag.split(".");
  const el = document.createElement(name || "div");
  if (cls.length) el.className = cls.join(" ");
  for (const [k, v] of Object.entries(props)) {
    if (v === false || v == null) continue;
    if (k.startsWith("on")) el.addEventListener(k.slice(2), v);
    else if (k === "value") el.value = v;
    else if (k === "width") el.style.width = v;
    else el.setAttribute(k, v === true ? "" : v);
  }
  el.append(...kids.flat().filter((x) => x != null && x !== false));
  return el;
}
const fill = (el, ...kids) => el.replaceChildren(...kids.flat(Infinity).filter(Boolean));
const btn = (cls, text, onclick, props = {}) => h("button." + cls, { type: "button", onclick, disabled: ui.busy, ...props }, text);

// Dialogs ------------------------------------------------------------------------
function dialog(wide, title, ...body) {
  const d = $("dialog");
  d.className = wide === true ? "wide" : wide || "";
  d.setAttribute("aria-label", title);
  fill(d, h("h2", {}, title), body);
  if (!d.open) d.showModal();
}
const close = () => $("dialog").close();
function ask(title, texts, yes, no, onYes) {
  dialog(false, title, texts.map((text) => h("p", {}, text)), h("div.row", {},
    h("button.btn", { type: "button", onclick: () => { close(); onYes(); } }, yes),
    h("button.alt", { type: "button", autofocus: true, onclick: close }, no)));
}

// Actions ------------------------------------------------------------------------
const nameOf = (m) => INFO[m.id]?.name ?? m.name ?? m.title;
function toggle(m) {
  if (m.on) return act(() => call("toggle", { mod: m.id, on: false }), t("{0} turned off", nameOf(m)));
  if (m.changesCode && !m.approved) return ask(t("Let this mod change game code?"), [
    t("{0} changes the game while it runs. No game file is modified, but a faulty mod could crash the game or damage a save.", nameOf(m)),
    t("What you build with it stays in your save, even after you remove the mod.")],
  t("Back up saves and turn on"), t("Keep it off"),
  () => act(() => call("approve", { mod: m.id }), (saved) => (saved ? t("Saves backed up. {0} turned on", nameOf(m)) : t("{0} turned on", nameOf(m)))));
  act(() => call("toggle", { mod: m.id, on: true }), t("{0} turned on", nameOf(m)));
}
function installMod(r) {
  if (!r.community || S.mods.some((m) => m.id === r.id)) return install(r);
  ask(t("Install {0}?", nameOf(r)), [
    t("This is a community mod by {0}, not by MajinBarx. The project is on the launcher's list, but new versions are not reviewed one by one.", r.author),
    t("Mods can run their own code on your PC when the game starts. Only install mods from people you trust.")],
  t("Install mod"), t("Cancel"), () => install(r));
}
const install = (r) => act(() => call("install", { mod: r.id }), (m) => (m.on ? t("{0} installed and turned on", nameOf(r)) : t("{0} installed. Turn it on under My mods.", nameOf(r))));
function removeMod(m) {
  ask(t("Remove {0}?", nameOf(m)), [t("The mod is moved to the folder Removed mods, so you can bring it back. What you built with it stays in your save.")],
    t("Remove mod"), t("Keep it"), () => act(() => call("remove", { mod: m.id }), t("{0} removed", nameOf(m))));
}
async function zip(promise) {
  let z;
  try { z = await promise; } catch (e) { return say(e.message, true); }
  if (!z) return;
  const runs = z.changesCode ? t("It changes game code and starts turned off. You decide when to allow it.")
    : z.hasScript ? t("It runs its own code on your PC when the game starts.") : t("It only changes game values.");
  ask(z.replaces ? t("Update {0}?", z.name) : t("Install {0}?", z.name), [
    (z.author ? t("Version {0} by {1}.", z.version, z.author) : t("Version {0}.", z.version)) + (z.replaces ? " " + t("Replaces version {0}. Your settings stay.", z.replaces) : ""),
    runs, t("Only install mods from people you trust.")],
  z.replaces ? t("Update mod") : t("Install mod"), t("Cancel"),
  () => act(() => call("installZip"), z.replaces ? t("{0} updated", z.name) : t("{0} installed", z.name)));
}
// Settings a mod describes in its mod.json. Only allowed values can be chosen here, and the app checks them again.
const same = (a, b) => JSON.stringify(a) === JSON.stringify(b);
function snap(s, text) {
  let n = parseFloat(String(text).replace(",", "."));
  if (!Number.isFinite(n)) return null;
  n = Math.min(s.max, Math.max(s.min, n));
  if (s.step) n = s.min + Math.min(Math.round((n - s.min) / s.step), Math.floor((s.max - s.min) / s.step + 1e-6)) * s.step;
  return +n.toPrecision(12);
}
function control(s, i, values) {
  const id = "set" + i, common = { id, "aria-describedby": s.help || s.notAllowed ? id + "h" : null };
  const put = (v) => { values[s.key] = v; };
  if (s.type === "bool") {
    const word = document.createTextNode("");
    const el = h("button.switch", { ...common, type: "button", "aria-labelledby": id + "l", onclick: () => show(!values[s.key]) }, word, h("i"));
    const show = (v) => { put(v); word.data = v ? t("On") : t("Off"); el.setAttribute("aria-pressed", String(v)); };
    return { el, show };
  }
  if (s.type === "number") {
    const range = h("input", { type: "range", min: s.min, max: s.max, step: s.step ?? "any", tabindex: "-1", "aria-hidden": "true", oninput: (e) => show(snap(s, e.target.value)) });
    const box = h("input", { ...common, type: "text", inputmode: "decimal", autocomplete: "off",
      oninput: (e) => { const v = snap(s, e.target.value); if (v != null) { put(v); range.value = v; } },
      onchange: (e) => show(snap(s, e.target.value) ?? values[s.key]) });
    const show = (v) => { put(v); range.value = v; box.value = decimal(v); };
    return { el: h("div.num", {}, range, box, s.unit && h("span", {}, s.unit)), show };
  }
  const el = h("select", { ...common, onchange: () => put(s.options[el.selectedIndex].value) }, s.options.map((o) => h("option", {}, o.label)));
  return { el, show: (v) => { put(v); el.selectedIndex = s.options.findIndex((o) => same(o.value, v)); } };
}
async function editSettings(m) {
  let list;
  try { list = await call("settings", { mod: m.id }); } catch (e) { return say(e.message, true); }
  const values = {}, error = h("p.bad", { role: "alert" });
  const rows = list.map((s, i) => {
    const c = control(s, i, values), id = "set" + i;
    c.show(s.current);
    return { s, c, el: h("div.set", {}, h("div", {}, h(s.type === "bool" ? "b" : "label", { id: id + "l", for: s.type === "bool" ? null : id }, s.label),
      (s.help || s.notAllowed) && h("div", { id: id + "h" }, s.help && h("p", {}, s.help),
        s.notAllowed && h("p.bad", {}, t("It is set to {0} now, which this mod does not allow. Saving changes that.", s.notAllowed)))), c.el) };
  });
  const save = async () => {
    buttons.forEach((b) => { b.disabled = true; });
    try { await call("saveSettings", { mod: m.id, values }); close(); say(t("Settings of {0} saved", nameOf(m))); }
    catch (e) { error.textContent = e.message; buttons.forEach((b) => { b.disabled = false; }); }
  };
  const buttons = [h("button.btn", { type: "button", onclick: save, disabled: S.running }, t("Save settings")), h("button.alt", { type: "button", onclick: close }, t("Cancel")),
    h("button.link", { type: "button", onclick: () => rows.forEach((r) => r.c.show(r.s.default)) }, t("Use default values"))];
  dialog("mid", t("{0} settings", nameOf(m)), h("p.dim", {}, S.running ? t("Close the game to change settings.") : t("Changes work the next time you start the game.")),
    h("div.sets", {}, rows.map((r) => r.el)), error, h("div.row", {}, buttons));
}
async function updateLauncher() {
  if (ui.busy) return;
  ui.busy = ui.updating = true; render();
  // After a success the app closes, so everything stays locked until then.
  try { await call("updateLauncher"); }
  catch (e) { ui.busy = ui.updating = false; render(); say(e.message, true); }
}
const setup = () => { ui.step = 0; act(() => call("setup").catch((e) => { ui.step = -1; throw e; }), t("Mod support is installed")); };

// Pages --------------------------------------------------------------------------
function bars(id) {
  const b = INFO[id]?.bar;
  if (!b) return h("div.spacer");
  return h("div.cmp", {}, h("span.lab", {}, t(b[0])), h("i", { width: b[1] + "%" }), h("span", {}, t(b[2])), h("i.new", { width: b[3] + "%" }), h("b", {}, t(b[4])));
}
function modCard(m, i) {
  const open = ui.open === m.id, up = S.store.find((r) => r.id === m.id && newer(r.version, m.version));
  return h("section.card.mod" + (m.on ? ".on" : ""), {},
    h("div.row", {}, h("h3", {}, nameOf(m)), m.blocked ? null
      : h("button.switch", { type: "button", "aria-pressed": String(m.on), "aria-label": t("Use {0}", nameOf(m)), disabled: ui.busy, "data-k": "t" + m.id, onclick: () => toggle(m) }, m.on ? t("On") : t("Off"), h("i"))),
    h("p.desc", {}, INFO[m.id] ? t(INFO[m.id].desc) : m.description),
    m.problem && h("p.problem", {}, m.problem),
    open && h("div.more", {},
      i > 0 && btn("alt", t("Load earlier"), () => act(() => call("up", { mod: m.id }), t("{0} loads earlier", nameOf(m))), { "data-k": "u" + m.id }),
      btn("alt", t("Open folder"), () => run("open", { what: "mod", mod: m.id })),
      btn("alt", t("Remove"), () => removeMod(m))),
    bars(m.id),
    h("div.foot", {},
      h("button.link", { type: "button", "aria-expanded": String(open), "data-k": "o" + m.id, onclick: () => { ui.open = open ? null : m.id; render(); } }, open ? t("Close") : t("Options")),
      m.hasSettings && btn("link", t("Settings"), () => editSettings(m), { "data-k": "s" + m.id, "aria-label": t("Settings of {0}", nameOf(m)) }),
      up && btn("link", t("Update to {0}", up.version), () => installMod(up)),
      h("span.small.dim", {}, t("Loads {0}", ordinal(i + 1)) + (m.version ? ", v" + m.version : ""))));
}
const newer = (a, b) => { const x = a.split("."), y = b.split("."); for (let i = 0; i < 3; i++) { const d = (parseInt(x[i]) || 0) - (parseInt(y[i]) || 0); if (d) return d > 0; } return false; };
const ordinal = (n) => L.shown !== "en" ? n : n + (n % 100 > 10 && n % 100 < 14 ? "th" : ["th", "st", "nd", "rd"][n % 10] ?? "th");

function pageMods() {
  return h("div.grid", {}, S.mods.map(modCard),
    h("div.add", {}, h("h3", {}, t("Add a mod")), h("p", {}, t("Drop a ZIP anywhere in this window")),
      h("div.row", {}, btn("btn", t("Browse mods"), () => go("get")), btn("alt", t("Choose a ZIP"), () => zip(call("pickZip"))))));
}
function pageGet() {
  return h("div", {},
    h("div.head", {}, h("p", {}, t("Mods by MajinBarx and community modders on GitHub. A download is only installed if its checksum is right.")),
      btn("link", t("Add your own mods"), () => run("open", { what: "addMods" })),
      btn("alt", t("Look for new mods"), () => act(() => call("state", { refresh: true }), t("Mod list is up to date")))),
    S.offline && h("div.note", {}, h("p", {}, S.offline)),
    S.missing.length > 0 && h("div.note", {}, h("p", {}, t("Mods by {0} could not be loaded. Try again later.", S.missing.join(", ")))),
    h("div.grid.store", {}, [...S.store].sort((a, b) => a.community - b.community || a.experimental - b.experimental || nameOf(a).localeCompare(nameOf(b))).map((r) => {
      const have = S.mods.find((m) => m.id === r.id), up = have && newer(r.version, have.version);
      return h("section.card.mod", {}, h("div", {}, h("h3", {}, nameOf(r)), h("p.by", {}, r.community && h("b", {}, t("Community mod") + " "), t("by {0}", r.author))), h("p.desc", {}, INFO[r.id] ? t(INFO[r.id].desc) : r.summary), bars(r.id),
        h("div.foot", {}, have && !up ? h("span", {}, t("Installed")) : btn("btn", up ? t("Update") : t("Install"), () => installMod(r), { "aria-label": up ? t("Update {0}", nameOf(r)) : t("Install {0}", nameOf(r)) }),
          h("button.link", { type: "button", "aria-label": t("Details about {0}", nameOf(r)), onclick: () => run("open", { what: "page", mod: r.id }) }, t("Details")),
          h("span.small.dim", {}, (r.experimental ? t("Experimental") + ", v" : "v") + r.version)));
    })));
}
function pageSaves() {
  return h("div", {},
    h("div.head", {}, h("p", {}, t("Backups are copies of all your saves. The launcher also makes one before it installs mod support, allows code changes or restores a backup.")),
      btn("btn", t("Back up saves"), () => act(() => call("backup"), t("Saves backed up"))), btn("alt", t("Open folder"), () => run("open", { what: "backups" }))),
    S.backups.length === 0 ? h("p", {}, t("There are no backups yet.")) : h("div.saves", {}, S.backups.map((b) => h("section.card", {},
      h("div", {}, h("h3", {}, when(b.time)), h("p.dim", {}, `${b.reason || t("Backup")}. ${b.files === 1 ? t("1 save") : t("{0} saves", b.files)}, ${(b.bytes / 1048576).toLocaleString(locale(), { minimumFractionDigits: 1, maximumFractionDigits: 1 })} MB`)),
      btn("alt", t("Restore"), () => ask(t("Restore this backup?"), [
        t("Your saves go back to {0}. Progress made after that is replaced.", when(b.time)),
        t("Your current saves are backed up first, so you can undo this. Saves that are not in the backup stay.")],
      t("Restore saves"), t("Cancel"), () => act(() => call("restore", { backup: b.id }), t("Saves restored"))), { "aria-label": t("Restore") + " " + when(b.time) })))));
}
const when = (time) => new Date(time).toLocaleString(locale(), { day: "numeric", month: "long", year: "numeric", hour: "2-digit", minute: "2-digit" });

const modName = () => ui.name ?? t("My first mod");
const folderId = () => (modName().match(/[A-Za-z0-9]+/g) ?? []).map((w) => w[0].toUpperCase() + w.slice(1)).join("");
function pageCreate() {
  if (!S.mods.some((m) => m.id === ui.work)) ui.work = S.mods[0]?.id ?? "";
  const none = !ui.work, folder = h("p.dim.wrap", {}, t("Creates the folder {0}", "DCTMods\\" + folderId()));
  const tool = (label, hint, fn, off) => h("button.tool", { type: "button", disabled: ui.busy || off, onclick: fn }, h("span", {}, h("span.black", {}, label), h("span.dim", {}, hint)));
  return h("div.cols", {},
    h("section.card", {}, h("h2", {}, t("Create a mod")),
      h("label", {}, t("Name"), h("input", { type: "text", value: modName(), maxlength: 60, spellcheck: "false", "data-k": "name", oninput: (e) => { ui.name = e.target.value; folder.textContent = t("Creates the folder {0}", "DCTMods\\" + folderId()); } })),
      h("b", {}, t("What should it do?")),
      KINDS.map(([id, label, hint]) => h("button.kind", { type: "button", "aria-pressed": String(ui.kind === id), "data-k": "k" + id, onclick: () => { ui.kind = id; render(); } }, h("b", {}, t(label)), h("span", {}, t(hint)))),
      folder,
      btn("btn", t("Create mod"), () => act(async () => { const id = await call("create", { name: modName(), kind: ui.kind }); ui.work = id; await call("open", { what: "mod", mod: id }); return id; }, (id) => t("Created {0}", "DCTMods\\" + id))),
      h("button.link", { type: "button", onclick: () => run("open", { what: "guide" }) }, t("Read the modding guide"))),
    h("section.card", {}, h("h2", {}, t("Work on a mod")),
      none ? h("p", {}, t("Create or install a mod first.")) : h("label", {}, t("Mod"), h("select", { "data-k": "work", onchange: (e) => { ui.work = e.target.value; } },
        S.mods.map((m) => h("option", { value: m.id, selected: m.id === ui.work }, nameOf(m))))),
      tool(t("Find a value"), t("Search everything you can change"), findValue),
      tool(t("Check this mod"), t("Find mistakes before starting the game"), checkMod, none),
      tool(t("Watch the log"), t("See what mods do in the game"), watchLog),
      tool(t("Pack as ZIP"), t("Ready to share"), () => act(() => call("pack", { mod: ui.work }), (f) => t("Packed {0}", f)), none)));
}
async function checkMod() {
  let issues;
  try { issues = await call("check", { mod: ui.work }); } catch (e) { return say(e.message, true); }
  const name = nameOf(S.mods.find((m) => m.id === ui.work));
  dialog(false, issues.length ? t("Found in {0}", name) : t("No mistakes found"), issues.length ? h("ul", {}, issues.map((i) => h("li", {}, i))) : h("p", {}, t("The files of {0} look right.", name)),
    h("p.dim", {}, t("Lua code is not checked here.") + (S.hasDump ? "" : " " + t("Press Ctrl+F8 in the game to also check value names."))),
    h("div.row", {}, h("button.btn", { type: "button", onclick: close }, t("Close"))));
}
function findValue() {
  const out = h("div.found", { tabindex: "0", "aria-label": t("Results") });
  let turn = 0;
  const search = async (q) => {
    const mine = ++turn;
    try {
      const list = await call("find", { query: q });
      if (mine !== turn) return;
      fill(out, list.length === 0 ? h("p", {}, t("Nothing found. Try a shorter word.")) : h("table", {},
        h("thead", {}, h("tr", {}, [t("Value"), t("Now"), t("Target")].map((name) => h("th", {}, name)))),
        h("tbody", {}, list.map((v) => h("tr", {}, h("td", {}, v.property), h("td", {}, v.current), h("td.dim", {}, v.target))))),
      list.length === 100 && h("p.dim", {}, t("Only the first 100 are shown. Add a word to narrow it down.")));
    } catch (e) { if (mine === turn) out.replaceChildren(h("p", {}, e.message)); }
  };
  let timer;
  dialog(true, t("Find a value"), h("label", {}, t("Search"), h("input", { type: "text", autofocus: true, spellcheck: "false", placeholder: t("for example cable length"), oninput: (e) => { clearTimeout(timer); timer = setTimeout(() => search(e.target.value), 200); } })),
    h("p.dim.small", {}, t("Values as they were when you last pressed Ctrl+F8 in the game. Active mods are included.")), out,
    h("div.row", {}, h("button.btn", { type: "button", onclick: close }, t("Close"))));
  search("");
}
function watchLog() {
  const out = h("div.log", { tabindex: "0", "aria-label": t("Log") });
  let only = true, last = null;
  const read = async () => {
    if (!out.isConnected || !$("dialog").open) return;
    try {
      const lines = await call("log", { onlyMods: only }), text = lines.join("\n");
      if (text !== last) {
        const end = last === null || out.scrollHeight - out.scrollTop - out.clientHeight < 40;
        last = text;
        out.replaceChildren(...(lines.length ? lines.map((l) => h(/error|warn/i.test(l) ? "div.err" : "div", {}, l)) : [h("div", {}, t("The log is empty. It fills when you start the game with mods."))]));
        if (end) out.scrollTop = out.scrollHeight;
      }
    } catch (e) { out.textContent = e.message; }
    setTimeout(read, 1500);
  };
  dialog(true, t("Log"), h("label.check", {}, h("input", { type: "checkbox", checked: true, onchange: (e) => { only = e.target.checked; last = null; } }), t("Only show messages from mods")), out,
    h("div.row", {}, h("button.btn", { type: "button", onclick: close }, t("Close"))));
  read();
}
// The languages are named in their own language, so everyone finds theirs.
const languagePicker = (props = {}) => h("select.language", { "aria-label": t("Language"), disabled: ui.busy, "data-k": "lang", onchange: (e) => setLanguage(e.target.value), ...props },
  [{ id: "auto", name: t("Like Windows ({0})", L.windows) }, ...L.names].map((l) => h("option", { value: l.id, selected: l.id === L.chosen, lang: l.id === "auto" ? null : l.id }, l.name)));
async function setLanguage(to) {
  try { speak(await call("language", { to })); await load(); } catch (e) { render(); say(e.message, true); }
}
function pageSettings() {
  const row = (title, text, ...controls) => h("div.set", {}, h("div", {}, h("h2", {}, title), h("p.wrap", {}, text)), controls);
  return h("section.card.prefs", {},
    row(t("Language"), t("Mods use it too for descriptions and settings, if they have texts in this language."), languagePicker()),
    row(t("Game folder"), S.game, btn("alt", t("Choose another folder"), chooseFolder)),
    row(t("Backups and removed mods"), S.documents, btn("alt", t("Open folder"), () => run("open", { what: "documents" }))),
    row("DCT Launcher", t("You have version {0}.", S.version), btn("link", t("What's new"), () => run("open", { what: "launcherPage" })),
      btn("alt", t("Check for updates"), () => act(() => call("checkLauncher"), (v) => (v ? t("DCT Launcher {0} is available.", v) : t("You have the newest version."))))));
}
const run = (cmd, args) => call(cmd, args).catch((e) => say(e.message, true));
const go = (tab) => { ui.tab = tab; ui.open = null; render(); scrollTo(0, 0); };

function pageSetup(ready) {
  const working = ui.busy && ui.step >= 0, at = ready && !working ? 4 : ui.step;
  return h("main.setup", {},
    h("div", {}, h("div.row.top", {}, h("img", { src: "mb.svg", alt: t("MajinBarx MB logo") }), languagePicker()),
      h("h1", {}, !S.game ? t("Where is your game?") : ready ? t("Mod support is installed") : t("Get your game ready for mods")),
      h("p", {}, !S.game ? t("The launcher could not find DataCenter Tycoon in your Steam libraries. Choose its folder to continue.")
        : ready ? t("If mods stopped working, repair puts all files back. Your mods, settings and saves stay.")
          : t("The launcher installs two free tools next to DataCenter Tycoon. Your game files and saves stay as they are.")),
      S.game && h("div", {}, h("b", {}, t("Game folder")), h("p.wrap", {}, S.game)),
      S.game ? btn("link", t("Choose another folder"), chooseFolder) : btn("big.black", t("Choose game folder"), chooseFolder),
      S.game && (working ? h("b", {}, t("Installing. Keep the game closed."))
        : h("div.row", {}, btn("big.black", ready ? t("Repair") : t("Install mod support"), setup, { "data-k": "setup" }),
          ready && btn("alt", t("Back to my mods"), () => { ui.setup = false; go("mods"); }))),
      ready && !working && btn("link", t("Remove mod support"), () => ask(t("Remove mod support?"), [
        t("Mods stop working until you install it again. Your mods and their settings stay in the game folder, and your saves are not touched."),
        t("UE4SS is only removed if this launcher installed it and no other mods use it.")], t("Remove mod support"), t("Keep it"),
      () => act(() => call("removeSupport"), (ue) => { ui.step = -1; return ue ? t("DCT ModKit and UE4SS removed") : t("DCT ModKit removed. UE4SS stays."); })))),
    h("ol", {}, STEPS.map(([name, hint], i) => h("li" + (at > i ? ".done" : at === i ? ".now" : ""), {}, h("div", {}, h("h2", {}, t(name)), h("p", {}, t(hint))), h("b", {}, at > i ? t("Done") : at === i ? t("Working…") : "")))));
}
const chooseFolder = () => act(() => call("chooseFolder"));

function render() {
  if (!S) return;
  const key = document.activeElement?.dataset?.k, caret = document.activeElement?.selectionStart;
  const ready = !!S.game && S.ue4ss.state === "ok" && S.modkit.state === "ok";
  const on = ready ? S.mods.filter((m) => m.on).length : 0;
  if (!ready || ui.setup || ui.step >= 0 && ui.busy) $("app").replaceChildren(pageSetup(ready));
  else {
    const mods = on === 0 ? t("with no mods") : on === 1 ? t("with 1 mod") : t("with {0} mods", on);
    const tabs = [["mods", t("My mods")], ["get", t("Get mods")], ["saves", t("Saves")], ["create", t("Create")], ["settings", t("Settings")]];
    const ue = S.ue4ss.version ? "UE4SS " + S.ue4ss.version : "UE4SS";
    fill($("app"),
      h("header", {}, h("img", { src: "mb.svg", alt: t("MajinBarx MB logo") }), h("h1", {}, "DCT Launcher"),
        h("nav", { "aria-label": t("Sections") }, tabs.map(([id, label]) => h("button", { type: "button", "aria-current": ui.tab === id && "page", "data-k": "n" + id, onclick: () => go(id) }, label)))),
      h("section.play", {}, btn("big.black", S.running ? t("Running") : t("Play"), () => { run("play"); say(t("Starting DataCenter Tycoon through Steam")); }, { disabled: ui.busy || S.running }),
        h("div.info", {}, h("h2", {}, "DataCenter Tycoon"), h("p", {}, (S.running ? t("Runs {0}.", mods) : t("Starts {0}.", mods)) + " " + t("{0} and DCT ModKit {1} are ready.", ue, S.modkit.version))),
        btn("link", t("Repair or remove"), () => { ui.setup = true; ui.step = -1; render(); })),
      S.running && h("div.note", {}, h("p", {}, t("Close the game to change mods or restore saves."))),
      S.launcherUpdate && h("div.note", {}, ui.updating
        ? h("p", { role: "status" }, t("Downloading DCT Launcher {0}. The launcher closes and opens again by itself.", S.launcherUpdate))
        : [h("p", {}, t("DCT Launcher {0} is available. You have {1}.", S.launcherUpdate, S.version)),
          btn("link", t("What's new"), () => run("open", { what: "launcherPage" })), btn("btn", t("Update launcher"), updateLauncher)]),
      S.modkitUpdate && h("div.note", {}, h("p", {}, t("DCT ModKit {0} is available.", S.modkitUpdate)), btn("btn", t("Update ModKit"), setup)),
      h("main", {}, { mods: pageMods, get: pageGet, saves: pageSaves, create: pageCreate, settings: pageSettings }[ui.tab]()));
  }
  if (key) {
    const el = document.querySelector(`[data-k="${CSS.escape(key)}"]`);
    el?.focus({ preventScroll: true });
    if (el?.type === "text" && caret != null) el.setSelectionRange(caret, caret);
  }
}

// Dropping a ZIP anywhere --------------------------------------------------------
let depth = 0;
const hasFiles = (e) => e.dataTransfer?.types.includes("Files");
addEventListener("dragenter", (e) => { if (hasFiles(e)) { depth++; $("drop").hidden = false; } });
addEventListener("dragleave", (e) => { if (hasFiles(e) && --depth <= 0) { depth = 0; $("drop").hidden = true; } });
addEventListener("dragover", (e) => e.preventDefault());
addEventListener("drop", (e) => {
  e.preventDefault(); depth = 0; $("drop").hidden = true;
  if (e.dataTransfer.files.length && S?.game && !ui.busy) zip(call("dropZip", {}, e.dataTransfer.files));
});

// The game or an editor may change things while the launcher is open.
addEventListener("focus", () => { if (S && !ui.busy) load().catch(() => {}); });
setInterval(async () => {
  if (!S || ui.busy) return;
  const running = await call("running").catch(() => S.running);
  if (S.game && running !== S.running && !ui.busy) load().catch(() => {});
}, 3000);
call("texts").then(speak).then(() => load()).catch((e) => say(e.message, true));
