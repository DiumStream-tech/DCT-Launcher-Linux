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
const ui = { tab: "mods", sel: null, filter: "all", query: "", had: [], set: null, step: -1, busy: false, name: null, kind: "values", work: "" };
// With enough room the details stand next to the list, otherwise below the chosen mod.
const wide = matchMedia("(min-width:1100px)");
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
  await loadSettings();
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
  el.append(...kids.flat(Infinity).filter((x) => x != null && x !== false && x !== ""));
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
  dialog(false, title, texts.filter(Boolean).map((text) => h("p", {}, text)), h("div.row", {},
    h("button.btn", { type: "button", onclick: () => { close(); onYes(); } }, yes),
    h("button.alt", { type: "button", autofocus: true, onclick: close }, no)));
}

// Actions ------------------------------------------------------------------------
const nameOf = (m) => INFO[m.id]?.name ?? m.name ?? m.title;
const partsWarning = (m) => [
  m.hasParts && t("{0} adds its own hardware parts. Without the mod, a save loads them as the normal parts they are based on.", nameOf(m)),
  m.hasBuildables && t("{0} adds its own buildables. Without the mod, a save loses the placed ones, together with their cables.", nameOf(m)),
  t("When the game saves after that, the change is permanent. Turning the mod on again does not bring them back, only a backup does.")];
// For several mods: what saves lose when the game saves without them.
const savesLose = (list) => [
  list.some((m) => m.hasParts) && t("New hardware parts from your mods become normal parts in your saves as soon as the game saves without them."),
  list.some((m) => m.hasBuildables) && t("Buildables from your mods disappear from your saves, with their cables, as soon as the game saves without them.")];
function toggle(m) {
  const off = () => act(() => call("toggle", { mod: m.id, on: false }), (saved) => (saved ? t("Saves backed up. {0} turned off", nameOf(m)) : t("{0} turned off", nameOf(m))));
  if (m.on && m.inSaves) return ask(t("Turn off {0}?", nameOf(m)), partsWarning(m), t("Back up saves and turn off"), t("Keep it on"), off);
  if (m.on) return off();
  if (m.changesCode && !m.approved) return allowCode(m);
  act(() => call("toggle", { mod: m.id, on: true }), t("{0} turned on", nameOf(m)));
}
function allowCode(m) {
  ask(t("Let this mod change game code?"), [
    t("{0} changes the game while it runs. No game file is modified, but a faulty mod could crash the game or damage a save.", nameOf(m)),
    t("What you build with it stays in your save, even after you remove the mod.")],
  m.partial ? t("Back up saves and allow") : t("Back up saves and turn on"), m.partial ? t("Cancel") : t("Keep it off"),
  () => act(() => call("approve", { mod: m.id }), (saved) => (saved ? t("Saves backed up. {0} turned on", nameOf(m)) : t("{0} turned on", nameOf(m)))));
}
function installMod(r) {
  if (!r.community || S.mods.some((m) => m.id === r.id)) return install(r);
  ask(t("Install {0}?", nameOf(r)), [
    t("This is a community mod by {0}, not by MajinBarx. The project is on the launcher's list, but new versions are not reviewed one by one.", r.author),
    t("Mods can run their own code on your PC when the game starts. Only install mods from people you trust.")],
  t("Install mod"), t("Cancel"), () => install(r));
}
const install = (r, had = S.mods.some((m) => m.id === r.id)) => act(() => call("install", { mod: r.id }), (m) => (m.partial ? t("{0} updated. Its code patches are off until you allow them again.", nameOf(r)) : m.on ? had ? t("{0} updated", nameOf(r)) : t("{0} installed and turned on", nameOf(r)) : t("{0} installed. Turn it on under My mods.", nameOf(r))));
function goBack(m) {
  const to = S.older[m.id];
  ask(t("Go back to {0} {1}?", nameOf(m), to), [
    t("The older version comes back with the settings it had then. The current version is moved to the folder Removed mods."),
    m.hasParts && t("If the older version does not have all new parts, they turn into normal parts in your saves. So your saves are backed up first."),
    m.hasBuildables && t("If the older version does not have all buildables, the missing ones disappear from your saves. So your saves are backed up first."),
    m.changesCode && t("If the older version changes game code, you have to allow that again."),
    updateOf(m) ? "" : t("The launcher will offer the newer version again as an update.")],
  t("Go back"), t("Cancel"), () => act(() => call("back", { mod: m.id }), ({ mod }) => (mod.partial || (mod.changesCode && !mod.approved)
    ? t("{0} is back to version {1}. Allow its code patches again to use them.", nameOf(m), mod.version) : t("{0} is back to version {1}.", nameOf(m), mod.version))));
}
function removeMod(m) {
  ask(t("Remove {0}?", nameOf(m)), m.inSaves ? [...partsWarning(m), t("The mod is moved to the folder Removed mods, so you can bring it back.")]
    : [t("The mod is moved to the folder Removed mods, so you can bring it back. What you built with it stays in your save.")],
  m.inSaves ? t("Back up saves and remove") : t("Remove mod"), t("Keep it"),
  () => act(() => call("remove", { mod: m.id }), (saved) => (saved ? t("Saves backed up. {0} removed", nameOf(m)) : t("{0} removed", nameOf(m)))));
}
async function zip(promise) {
  let z;
  try { z = await promise; } catch (e) { return say(e.message, true); }
  if (!z) return;
  const runs = z.changesCode && z.inSaves && z.replaces ? t("It changes game code. These changes stay off until you allow them again.") : z.changesCode ? t("It changes game code and starts turned off. You decide when to allow it.")
    : z.hasScript ? t("It runs its own code on your PC when the game starts.") : z.hasParts ? t("It adds new hardware parts to the game.")
    : z.hasBuildables ? t("It adds new buildables to the game.") : t("It only changes game values.");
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
function control(s, i, save) {
  const id = "set" + i, common = { id, "data-k": id, disabled: ui.busy || S.running, "aria-describedby": s.help || s.notAllowed ? id + "h" : null };
  let now = s.current;
  if (s.type === "bool") {
    const word = document.createTextNode("");
    const el = h("button.switch", { ...common, type: "button", "aria-labelledby": id + "l", onclick: () => { show(!now); save(now); } }, word, h("i"));
    const show = (v) => { now = v; word.data = v ? t("On") : t("Off"); el.setAttribute("aria-pressed", String(v)); };
    return { el, show };
  }
  if (s.type === "number") {
    const range = h("input", { type: "range", min: s.min, max: s.max, step: s.step ?? "any", tabindex: "-1", "aria-hidden": "true", disabled: common.disabled,
      oninput: (e) => show(snap(s, e.target.value)), onchange: () => save(now) });
    const box = h("input", { ...common, type: "text", inputmode: "decimal", autocomplete: "off",
      oninput: (e) => { const v = snap(s, e.target.value); if (v != null) range.value = v; },
      onchange: (e) => { show(snap(s, e.target.value) ?? now); save(now); } });
    const show = (v) => { now = v; range.value = v; box.value = decimal(v); };
    return { el: h("div.num", {}, range, box, s.unit && h("span", {}, s.unit)), show };
  }
  const el = h("select", { ...common, onchange: () => save(s.options[el.selectedIndex].value) }, s.options.map((o) => h("option", {}, o.label)));
  return { el, show: (v) => { el.selectedIndex = s.options.findIndex((o) => same(o.value, v)); } };
}
async function loadSettings() {
  const m = ui.tab === "mods" && S.mods?.find((x) => x.id === ui.sel);
  if (!m || !m.hasSettings) return;
  const set = { id: m.id, list: [], error: "" };
  try { set.list = await call("settings", { mod: m.id }); } catch (e) { set.error = e.message; }
  if (ui.sel !== m.id || JSON.stringify(set) === JSON.stringify(ui.set)) return;
  ui.set = set; render();
}
async function saveSettings(m, values) {
  try { await call("saveSettings", { mod: m.id, values }); say(t("Settings of {0} saved", nameOf(m))); }
  catch (e) { ui.set = null; say(e.message, true); }
  await loadSettings();
}
function settingsOf(m) {
  if (!m.hasSettings || ui.set?.id !== m.id) return null;
  const { list, error } = ui.set;
  return h("section", {}, h("h3", {}, t("Settings")), error ? h("p.bad", {}, error) : [
    list.map((s, i) => {
      const c = control(s, i, (v) => { if (s.notAllowed || !same(v, s.current)) saveSettings(m, { [s.key]: v }); }), id = "set" + i;
      c.show(s.current);
      return h("div.set", {}, h("div", {}, h(s.type === "bool" ? "b" : "label", { id: id + "l", for: s.type === "bool" ? null : id }, s.label),
        (s.help || s.notAllowed) && h("div", { id: id + "h" }, s.help && h("p", {}, s.help),
          s.notAllowed && h("p.bad", {}, t("It is set to {0} now, which this mod does not allow. Choose a new value, or use the default values.", s.notAllowed)))), c.el);
    }),
    h("p.dim", {}, S.running ? t("Close the game to change settings.") : t("Changes work the next time you start the game.")),
    list.some((s) => s.notAllowed || !same(s.current, s.default)) && btn("link", t("Use default values"), () => ask(t("Use default values for {0}?", nameOf(m)), [t("Your own values for this mod are replaced.")],
      t("Use default values"), t("Cancel"), () => saveSettings(m, Object.fromEntries(list.map((s) => [s.key, s.default])))), { disabled: ui.busy || S.running })]);
}
async function updateLauncher() {
  if (ui.busy) return;
  ui.busy = ui.updating = true; render();
  // After a success the app closes, so everything stays locked until then.
  try { await call("updateLauncher"); }
  catch (e) { ui.busy = ui.updating = false; render(); say(e.message, true); }
}
const setup = () => { if (ui.busy) return; ui.step = 0; act(() => call("setup").finally(() => { ui.step = -1; }), t("Mod support is installed")); };
const resetAll = () => ask(t("Remove all mods and tools?"), [
  t("This takes all mods, the DCT ModKit and UE4SS out of the game in one step, also those you installed without this launcher. After that, the game runs as it did before mods."),
  ...savesLose(S.mods.filter((m) => m.on)),
  t("Your saves are backed up and stay as they are. What you built with mods stays in them."),
  t("Mods, settings and tools are kept in the folder Before reset. You can bring everything back with one click.")],
t("Remove everything"), t("Cancel"), () => act(() => call("reset"), t("All mods and tools are removed. The game is as it was before.")));
const undoReset = () => ask(t("Bring back mods and tools?"), [
  t("Everything comes back as it was before the reset on {0}: {1}, their settings, the DCT ModKit and UE4SS.", when(S.reset.time), S.reset.mods === 1 ? t("1 mod") : t("{0} mods", S.reset.mods)),
  (S.mods.length > 0 || S.modkit.state === "ok") && t("What you installed since then is moved to the folder Before reset.")],
t("Bring everything back"), t("Cancel"), () => act(() => call("undoReset", { reset: S.reset.id }), t("Your mods and tools are back")));
const removeSupport = () => ask(t("Remove mod support?"), [
  t("Mods stop working until you install it again. Your mods and their settings stay in the game folder, and your saves are not touched."),
  ...savesLose(S.mods.filter((m) => m.on)),
  S.mods.some((m) => m.on && m.inSaves) && t("Back up your saves first under Saves."),
  t("UE4SS is only removed if this launcher installed it and no other mods use it.")], t("Remove mod support"), t("Keep it"),
() => act(() => call("removeSupport"), (ue) => (ue ? t("DCT ModKit and UE4SS removed") : t("DCT ModKit removed. UE4SS stays."))));
function updateAll(list) {
  if (list.length === 1) return installMod(list[0]);
  act(async () => {
    const off = [], ask = [];
    for (const r of list) {
      const before = S.mods.find((m) => m.id === r.id).on, m = await call("install", { mod: r.id });
      if (before && !m.on) off.push(nameOf(m));
      if (m.partial) ask.push(nameOf(m));
    }
    return { off, ask };
  }, ({ off, ask }) => [t("{0} mods updated", list.length), off.length && t("Turn on again: {0}", off.join(", ")), ask.length && t("Allow code patches again: {0}", ask.join(", "))].filter(Boolean).join(". "));
}

// Profiles -----------------------------------------------------------------------
const profileNow = () => S.profiles?.all?.find((p) => p.id === S.profiles.active);
const namesOf = (ids) => ids.map((id) => nameOf(S.mods.find((m) => m.id === id) ?? { id })).join(", ");
const profileDone = (r) => [r.saved ? t("Profile {0} is active. Saves backed up.", r.name) : t("Profile {0} is active.", r.name), r.ask.length && t("Allow code patches again: {0}", namesOf(r.ask))].filter(Boolean).join(" ");
function useProfile(id) {
  const p = S.profiles.all.find((x) => x.id === id), go = () => act(() => call("profileUse", { profile: id }), profileDone);
  render(); // The list shows the active profile until the switch is done.
  if (p.losesParts.length === 0) return go();
  const lost = p.losesParts.map((id) => S.mods.find((m) => m.id === id)).filter(Boolean), of = (k) => namesOf(lost.filter((m) => m[k]).map((m) => m.id));
  ask(t("Switch to {0}?", p.name), [
    t("These mods go off: {0}.", namesOf(p.losesParts)),
    lost.some((m) => m.hasParts) && t("Without {0}, a save loads their hardware parts as the normal parts they are based on.", of("hasParts")),
    lost.some((m) => m.hasBuildables) && t("Without {0}, a save loses their placed buildables, together with their cables.", of("hasBuildables")),
    t("When the game saves after that, the change is permanent. Switching back does not bring them back, only a backup does.")],
  t("Back up saves and switch"), t("Stay here"), go);
}
// A dialog with a name. The app checks the name, and a mistake is shown here so that nothing typed is lost.
function nameDialog(title, value, yes, send, done, ...more) {
  const box = h("input", { type: "text", value, maxlength: 40, spellcheck: "false", autofocus: true, placeholder: t("for example Co-op"), "aria-describedby": "nameerror", oninput: () => { error.textContent = ""; } });
  const error = h("p.bad", { id: "nameerror", role: "alert" }), ok = h("button.btn", { type: "submit" }, yes);
  dialog(false, title, h("form", { onsubmit: async (e) => {
    e.preventDefault();
    if (ui.busy) return;
    ui.busy = ok.disabled = true;
    let result;
    try { result = await send(box.value); } catch (x) { error.textContent = x.message; box.focus(); return; } finally { ui.busy = ok.disabled = false; }
    close(); say(done(result));
    load().catch((x) => say(x.message, true));
  } }, h("label", {}, t("Name"), box), error, more, h("div.row", {}, ok, h("button.alt", { type: "button", onclick: close }, t("Cancel")))));
  box.select();
}
function newProfile() {
  let allOff = false;
  const parts = S.mods.some((m) => m.on && m.inSaves) && h("p", { hidden: true }, ...savesLose(S.mods.filter((m) => m.on)).filter(Boolean).map((x) => x + " "), t("Your saves are backed up first."));
  const kinds = [[false, t("My current mods"), t("The same mods, order and settings as now")], [true, t("All mods off"), t("Turn on only what you want")]].map(([value, label, hint]) =>
    h("button.kind", { type: "button", "aria-pressed": String(!value), onclick: () => {
      allOff = value;
      kinds.forEach((k, i) => k.setAttribute("aria-pressed", String((i === 1) === value)));
      if (parts) parts.hidden = !value;
    } }, h("b", {}, label), h("span", {}, hint)));
  nameDialog(t("New profile"), "", t("Create profile"), (name) => call("profileNew", { name, allOff }), profileDone,
    h("b", {}, t("Start with")), kinds, parts,
    h("p", {}, t("A profile remembers which mods are on, their order and their settings. Changes always belong to the profile you are using.") + (profileNow() ? "" : " " + t("What you use now is kept as the profile {0}.", t("Default")))),
    h("p", {}, t("Your saves are the same in all profiles.")));
}
const modsOn = (n) => (n === 0 ? t("No mods on") : n === 1 ? t("1 mod on") : t("{0} mods on", n));
function manageProfiles() {
  dialog(false, t("Profiles"), S.profiles.all.map((p) => h("div.set", {}, h("div", {}, h("h3", {}, p.name), h("p", {}, modsOn(p.on))),
    p.id === S.profiles.active && h("span.tag", {}, t("In use")),
    h("button.alt", { type: "button", "aria-label": t("Rename {0}", p.name), onclick: () => nameDialog(t("Rename {0}", p.name), p.name, t("Save name"), (name) => call("profileRename", { profile: p.id, name }), (name) => t("Profile renamed to {0}", name)) }, t("Rename")),
    p.id !== S.profiles.active && h("button.alt.bad", { type: "button", "aria-label": t("Delete {0}", p.name), onclick: () => ask(t("Delete {0}?", p.name), [t("Only this choice of mods and its settings are deleted. Your mods and saves stay.")],
      t("Delete profile"), t("Cancel"), () => act(() => call("profileDelete", { profile: p.id }), t("Profile {0} deleted", p.name))) }, t("Delete")))),
  h("div.row", {}, h("button.btn", { type: "button", autofocus: true, onclick: close }, t("Close"))));
}
function profileBar() {
  const off = { disabled: ui.busy || S.running }, now = profileNow();
  if (S.profiles?.problem) return h("div.note", {}, h("p", {}, S.profiles.problem), btn("alt", t("Open folder"), () => run("open", { what: "mods" })));
  return now && h("div.note.profile", {}, h("label", {}, t("Profile"), h("select", { ...off, "data-k": "profile", onchange: (e) => useProfile(e.target.value) },
    S.profiles.all.map((p) => h("option", { value: p.id, selected: p === now }, p.name)))),
    btn("link", t("Manage profiles"), manageProfiles, { ...off, "data-k": "profiles" }), btn("alt", t("New profile"), newProfile, { ...off, "data-k": "newprofile" }));
}

// Pages --------------------------------------------------------------------------
const head = (title, text, ...controls) => h("div.head", {}, h("div", {}, h("h1", {}, title), text && h("p.dim", {}, text)), controls);
const descOf = (m) => (INFO[m.id] ? t(INFO[m.id].desc) : m.description ?? m.summary);
// How the last game went ---------------------------------------------------------
const errorsOf = (m) => S.run?.errors.find((e) => e.id === m.id);
const countErrors = (e) => (e.messages.length === 1 ? t("1 error") : t("{0} errors", e.messages.length));
const errorName = (e) => (e.id ? nameOf(e) : "DCT ModKit");
const copyReport = () => run("copyReport").then((r) => r !== false && say(t("Report copied. Paste it into your message to the mod's author.")));
function showRun() {
  dialog(true, t("Last game, {0}", when(S.run.ended)),
    S.run.crashed && h("p", {}, t("The game crashed. A mod can be the reason, but it can also have other causes. If it happens again, turn your mods off one after the other to find out.")),
    S.run.errors.length > 0 && h("p", {}, t("An error does not always mean that something is broken in the game. Update the mod first, or send the report to its author.")),
    S.run.errors.map((e) => [h("h3", {}, errorName(e) + ": " + countErrors(e)), h("div.log.short", { tabindex: "0", "aria-label": errorName(e) }, e.messages.map((text) => h("div", {}, text)))]),
    h("p.dim.small", {}, t("The report holds your mod list, the versions and these errors. Your user name is left out.")),
    h("div.row", {}, h("button.btn", { type: "button", autofocus: true, onclick: copyReport }, t("Copy report")), h("button.alt", { type: "button", onclick: close }, t("Close"))));
}
function runNote() {
  if (!S.run || S.runHidden || (!S.run.crashed && S.run.errors.length === 0)) return null;
  const list = S.run.errors, what = list.length === 1 ? t("{0} reported {1} in the last game.", errorName(list[0]), countErrors(list[0])) : list.length > 1 ? t("Errors in the last game: {0}.", list.map(errorName).join(", ")) : "";
  return h("div.note", {}, h("p", {}, [S.run.crashed && t("The game crashed last time."), what].filter(Boolean).join(" ")),
    btn("link", t("Hide"), () => act(() => call("hideReport", { run: S.run.id })), { "data-k": "hiderun" }), btn("alt", t("Show details"), showRun, { "data-k": "run" }));
}
// The changes of all versions between the installed one and the new one.
function newsOf(m) {
  const up = updateOf(m);
  if (!up) return null;
  const news = (up.news ?? []).filter((n) => newer(n.version, m.version) && n.lines.length > 0);
  return h("section", {}, news.length === 0 ? h("p.dim", {}, t("The author has not written what changed in {0}.", up.version)) : news.map((n) => {
    const out = [h("h3", {}, t("New in {0}", n.version))];
    for (const line of n.lines) {
      if (!line.startsWith("- ")) { out.push(h("p", {}, line)); continue; }
      if (out.at(-1).tagName !== "UL") out.push(h("ul", {}));
      out.at(-1).append(h("li", {}, line.slice(2)));
    }
    return out;
  }), h("button.link", { type: "button", onclick: () => run("open", { what: "page", mod: m.id }) }, t("View on GitHub")));
}
const storeOf = (m) => S.store.find((r) => r.id === m.id);
const updateOf = (m) => { const r = storeOf(m); return r && newer(r.version, m.version) ? r : null; };
function bars(id) {
  const b = INFO[id]?.bar;
  return b && h("div.cmp", {}, h("span.lab", {}, t(b[0])), h("i", { width: b[1] + "%" }), h("span", {}, t(b[2])), h("i.new", { width: b[3] + "%" }), h("b", {}, t(b[4])));
}
function pick(id) {
  ui.sel = ui.sel === id && !wide.matches ? null : id;
  render(); loadSettings();
}
// Search, filters, one row per mod and the details of the chosen one. Used by My mods and Get mods.
function modList(mods, filters, row, details) {
  const words = ui.query.trim().toLowerCase();
  const fits = filters.find(([id]) => id === ui.filter)?.[2] ?? (() => true);
  const shown = mods.filter((m) => fits(m) && (nameOf(m) + " " + descOf(m) + " " + (m.author ?? "")).toLowerCase().includes(words));
  if (wide.matches && !mods.some((m) => m.id === ui.sel)) ui.sel = shown[0]?.id ?? null;
  const panel = (m) => h("article.panel", { "aria-label": t("Details about {0}", nameOf(m)), "data-scroll": m.id }, details(m));
  const chosen = mods.find((m) => m.id === ui.sel);
  return [
    h("div.tools", {}, filters.length > 1 && filters.map(([id, label, test]) => h("button.chip", { type: "button", "aria-pressed": String(ui.filter === id), "data-k": "f" + id, onclick: () => { ui.filter = id; render(); } }, label + " " + mods.filter(test).length)),
      h("input", { type: "text", "aria-label": t("Search mods"), placeholder: t("Search mods"), value: ui.query, spellcheck: "false", "data-k": "query", oninput: (e) => { ui.query = e.target.value; render(); } })),
    h("div.split", {},
      h("div.list", {}, shown.map((m) => {
        const r = row(m), sel = m.id === ui.sel;
        return [h("div.item" + (sel ? ".sel" : "") + (r.off ? ".off" : ""), {},
          h("button.pick", { type: "button", "aria-pressed": wide.matches ? String(sel) : null, "aria-expanded": wide.matches ? null : String(sel), "data-k": "p" + m.id, onclick: () => pick(m.id) },
            r.no && h("span.no", {}, r.no), h("span.t", {}, h("b", {}, nameOf(m)), h(m.problem || m.partial || r.bad ? "span.d.bad" : "span.d", {}, m.problem || (m.partial && t("Runs without code patches")) || r.bad || descOf(m)))),
          r.experimental && h("span.tag.exp", {}, t("Experimental")), r.tag && h("span.tag" + (r.strong ? "" : ".grey"), {}, r.tag), r.control), sel && !wide.matches && panel(m)];
      }).flat(), shown.length === 0 && h("div.empty", {}, h("p", {}, t("No mod matches.")), h("button.link", { type: "button", onclick: () => { ui.query = ""; ui.filter = "all"; render(); } }, t("Show all")))),
      wide.matches && chosen && panel(chosen))];
}
const newer = (a, b) => { const x = a.split("."), y = b.split("."); for (let i = 0; i < 3; i++) { const d = (parseInt(x[i]) || 0) - (parseInt(y[i]) || 0); if (d) return d > 0; } return false; };

function pageMods() {
  const choose = btn("alt", t("Choose a ZIP"), () => zip(call("pickZip")));
  if (S.mods.length === 0) return [head(t("My mods"), null, choose),
    h("div.empty.box", {}, h("h2", {}, t("You have no mods yet")), h("p", {}, t("Choose one from the list, or drop a ZIP anywhere in this window.")), btn("btn", t("Get mods"), () => go("get")))];
  const ups = S.mods.map(updateOf).filter(Boolean), order = S.mods;
  return [head(t("My mods"), t("Mods load from top to bottom. To add one, drop its ZIP anywhere in this window."),
    !S.profiles && btn("link", t("New profile"), newProfile, { disabled: ui.busy || S.running, "data-k": "newprofile" }), choose),
    profileBar(),
    ups.length > 0 && h("div.note.up", {}, h("p", {}, h("b", {}, ups.length === 1 ? t("1 update:") : t("{0} updates:", ups.length)), " " + ups.map((r) => nameOf(r) + " " + r.version).join(", ")),
      btn("btn", ups.length === 1 ? t("Update") : t("Update all"), () => updateAll(ups), { disabled: ui.busy || S.running })),
    modList(order, [["all", t("All"), () => true], ["on", t("On"), (m) => m.on], ["off", t("Off"), (m) => !m.on]], (m) => {
      const up = updateOf(m);
      const bad = errorsOf(m);
      return { no: order.indexOf(m) + 1, bad: bad && t("{0} in the last game", countErrors(bad)), off: !m.on, strong: !!up, experimental: storeOf(m)?.experimental, tag: up && t("New version"),
        control: !m.blocked && h("button.switch", { type: "button", "aria-pressed": String(m.on), "aria-label": t("Use {0}", nameOf(m)), disabled: ui.busy || S.running, "data-k": "t" + m.id, onclick: () => toggle(m) }, h("i")) };
    }, (m) => {
      const i = order.indexOf(m), up = updateOf(m), off = { disabled: ui.busy || S.running };
      // Moving down is the next mod moving up.
      const move = (other, text, key) => btn("alt", text, () => act(() => call("up", { mod: other }), text === t("Load earlier") ? t("{0} loads earlier", nameOf(m)) : t("{0} loads later", nameOf(m))), { ...off, "data-k": key });
      return [h("div", {}, h("h2", {}, nameOf(m)), h("p.dim", {}, [m.author && t("by {0}", m.author), m.version && t("version {0}", m.version)].filter(Boolean).join(", "))),
        m.problem && h("p.bad", {}, m.problem),
        m.partial && h("section", {}, h("h3", {}, t("Runs without code patches")),
          h("p", {}, t("This mod also wants to change game code, and you have not allowed that. The rest of it runs in the game anyway.")),
          h("div.row", {}, btn("btn", t("Allow code patches"), () => allowCode(m), { ...off, "data-k": "allow" }), btn("alt", t("Turn off completely"), () => toggle(m), { ...off, "data-k": "alloff" }))),
        descOf(m) && h("p", {}, descOf(m)), bars(m.id),
        errorsOf(m) && h("section", {}, h("h3", {}, t("{0} in the last game", countErrors(errorsOf(m)))), h("p.wrap", {}, errorsOf(m).messages[0].split("\n")[0]),
          h("div.row", {}, btn("alt", t("Show details"), showRun, { "data-k": "runmod" }))),
        up && btn("btn", t("Update to {0}", up.version), () => installMod(up), off), newsOf(m),
        settingsOf(m),
        order.length > 1 && h("section", {}, h("h3", {}, t("Load order: place {0}", i + 1)), h("div.row", {},
          i > 0 && move(m.id, t("Load earlier"), "earlier"), i < order.length - 1 && move(order[i + 1].id, t("Load later"), "later"))),
        h("section", {}, h("div.row", {}, btn("alt", t("Open folder"), () => run("open", { what: "mod", mod: m.id })), S.older[m.id] && btn("alt", t("Go back to {0}", S.older[m.id]), () => goBack(m), { ...off, "data-k": "back" }), btn("alt.bad", t("Remove"), () => removeMod(m), off)))];
    })];
}
function pageGet() {
  const mods = [...S.store].sort((a, b) => ui.had.includes(a.id) - ui.had.includes(b.id) || a.community - b.community || a.experimental - b.experimental || nameOf(a).localeCompare(nameOf(b)));
  const state = (r) => { const have = S.mods.find((m) => m.id === r.id); return { up: have && newer(r.version, have.version), have }; };
  const button = (r, up, key) => btn("btn", up ? t("Update") : t("Install"), () => installMod(r), { "data-k": key + r.id, disabled: ui.busy || S.running, "aria-label": up ? t("Update {0}", nameOf(r)) : t("Install {0}", nameOf(r)) });
  return [head(t("Get mods"), t("From GitHub. A download is only installed if its checksum is right."),
    btn("link", t("Add your own mods"), () => run("open", { what: "addMods" })),
    btn("alt", t("Look for new mods"), () => act(() => call("state", { refresh: true }), (s) => !s.offline && t("Mod list is up to date")))),
    S.offline && h("div.note", {}, h("p", {}, S.offline)),
    S.missing.length > 0 && h("div.note", {}, h("p", {}, t("Mods by {0} could not be loaded. Try again later.", S.missing.join(", ")))),
    mods.length > 0 && modList(mods, mods.some((r) => r.community) ? [["all", t("All"), () => true], ["own", "MajinBarx", (r) => !r.community], ["community", t("Community"), (r) => r.community]] : [["all", t("All"), () => true]], (r) => {
      const { have, up } = state(r);
      return { strong: r.community && (!have || !!up), experimental: r.experimental, tag: have && !up ? t("Installed") : r.community && t("Community"), control: (!have || up) && button(r, up, "i") };
    }, (r) => {
      const { have, up } = state(r);
      return [h("div", {}, h("h2", {}, nameOf(r)), h("p.dim", {}, t("by {0}", r.author) + ", " + t("version {0}", r.version))),
        h("p", {}, descOf(r)), bars(r.id),
        r.experimental && h("p", {}, t("Experimental: it may not work in every situation yet.")),
        r.community && h("p", {}, t("Community mod: it can run its own code on your PC when the game starts. Only install mods from people you trust.")),
        h("section", {}, h("div.row", {}, have && !up ? h("b", {}, t("Installed")) : button(r, up, "d"),
          !up && h("button.link", { type: "button", onclick: () => run("open", { what: "page", mod: r.id }) }, t("View on GitHub")))), up && newsOf(have)];
    })];
}
const clock = (time) => new Date(time).toLocaleTimeString(locale(), { hour: "2-digit", minute: "2-digit" });
function dayOf(time) {
  const start = (d) => new Date(d.getFullYear(), d.getMonth(), d.getDate());
  const d = new Date(time), ago = Math.round((start(new Date()) - start(d)) / 864e5);
  if (ago !== 0 && ago !== 1) return d.toLocaleDateString(locale(), { day: "numeric", month: "long", year: "numeric" });
  const word = new Intl.RelativeTimeFormat(locale(), { numeric: "auto" }).format(-ago, "day");
  return word[0].toUpperCase() + word.slice(1);
}
function pageSaves() {
  let day = "";
  return [head(t("Saves"), t("Each backup is a copy of all your saves. The launcher also makes one before it installs mod support, allows code changes or restores a backup."),
    btn("alt", t("Open folder"), () => run("open", { what: "backups" })), btn("btn", t("Back up now"), () => act(() => call("backup"), t("Saves backed up")))),
  S.backups.length === 0 ? h("div.empty.box", {}, h("p", {}, t("There are no backups yet."))) : h("div.list.flat", {}, S.backups.map((b) => {
    const title = dayOf(b.time) !== day && (day = dayOf(b.time));
    return [title && h("h2.day", {}, title), h("div.set", {},
      h("div", {}, h("h3", {}, clock(b.time)), h("p", {}, b.reason || t("Backup"))),
      h("span.dim", {}, `${b.files === 1 ? t("1 save") : t("{0} saves", b.files)}, ${(b.bytes / 1048576).toLocaleString(locale(), { minimumFractionDigits: 1, maximumFractionDigits: 1 })} MB`),
      btn("alt", t("Restore"), () => ask(t("Restore this backup?"), [
        t("Your saves go back to {0}. Progress made after that is replaced.", when(b.time)),
        t("Your current saves are backed up first, so you can undo this. Saves that are not in the backup stay.")],
      t("Restore saves"), t("Cancel"), () => act(() => call("restore", { backup: b.id }), t("Saves restored"))), { disabled: ui.busy || S.running, "aria-label": t("Restore") + " " + when(b.time) }))];
  }).flat())];
}
const when = (time) => new Date(time).toLocaleString(locale(), { day: "numeric", month: "long", year: "numeric", hour: "2-digit", minute: "2-digit" });

const modName = () => ui.name ?? t("My first mod");
const folderId = () => (modName().match(/[A-Za-z0-9]+/g) ?? []).map((w) => w[0].toUpperCase() + w.slice(1)).join("");
function pageCreate() {
  if (!S.mods.some((m) => m.id === ui.work)) ui.work = S.mods[0]?.id ?? "";
  const none = !ui.work, folder = h("p.dim.wrap", {}, t("Creates the folder {0}", "DCTMods\\" + folderId()));
  const tool = (label, hint, fn, off) => h("button.kind", { type: "button", disabled: ui.busy || off, onclick: fn }, h("b", {}, label), h("span", {}, hint));
  return [head(t("Make mods"), t("For modders. You don't need this page to play."), h("button.link", { type: "button", onclick: () => run("open", { what: "guide" }) }, t("Read the modding guide"))), h("div.cols", {},
    h("section.box", {}, h("h2", {}, t("Create a mod")),
      h("label", {}, t("Name"), h("input", { type: "text", value: modName(), maxlength: 60, spellcheck: "false", "data-k": "name", oninput: (e) => { ui.name = e.target.value; folder.textContent = t("Creates the folder {0}", "DCTMods\\" + folderId()); } })),
      h("b", {}, t("What should it do?")),
      KINDS.map(([id, label, hint]) => h("button.kind", { type: "button", "aria-pressed": String(ui.kind === id), "data-k": "k" + id, onclick: () => { ui.kind = id; render(); } }, h("b", {}, t(label)), h("span", {}, t(hint)))),
      folder,
      btn("btn", t("Create mod"), () => act(async () => { const id = await call("create", { name: modName(), kind: ui.kind }); ui.work = id; await call("open", { what: "mod", mod: id }); return id; }, (id) => t("Created {0}", "DCTMods\\" + id)))),
    h("section.box", {}, h("h2", {}, t("Work on a mod")),
      none ? h("p", {}, t("Create or install a mod first.")) : h("label", {}, t("Mod"), h("select", { "data-k": "work", onchange: (e) => { ui.work = e.target.value; } },
        S.mods.map((m) => h("option", { value: m.id, selected: m.id === ui.work }, nameOf(m))))),
      tool(t("Find a value"), t("Search everything you can change"), findValue),
      tool(t("Check this mod"), t("Find mistakes before starting the game"), checkMod, none),
      tool(t("Watch the log"), t("See what mods do in the game"), watchLog),
      tool(t("Pack as ZIP"), t("Ready to share"), () => act(() => call("pack", { mod: ui.work }), (f) => t("Packed {0}", f)), none)))];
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
  return [head(t("Settings")), h("div.list.flat", {},
    row(t("Language"), t("Mods use it too for descriptions and settings, if they have texts in this language."), languagePicker()),
    row(t("Game folder"), S.game, btn("alt", t("Choose another folder"), chooseFolder)),
    row(t("Mod support"), t("{0} and DCT ModKit {1} are installed. Repair puts their files back if mods stopped working.", S.ue4ss.version ? "UE4SS " + S.ue4ss.version : "UE4SS", S.modkit.version),
      btn("alt", t("Repair"), setup, { disabled: ui.busy || S.running }), btn("alt.bad", t("Remove"), removeSupport, { disabled: ui.busy || S.running, "aria-label": t("Remove mod support") })),
    row(t("Remove everything"), t("Takes all mods, the DCT ModKit and UE4SS out of the game in one step. The game is then as it was before mods. You can bring everything back."),
      S.reset && btn("link", t("Undo last reset"), undoReset, { disabled: ui.busy || S.running }), btn("alt.bad", t("Remove everything"), resetAll, { disabled: ui.busy || S.running, "data-k": "reset" })),
    row(t("Problem report"), t("Your mod list, versions and the errors of the last game, to send to a mod's author. Your user name is left out."), btn("alt", t("Copy report"), copyReport)),
    row(t("Backups and removed mods"), S.documents, btn("alt", t("Open folder"), () => run("open", { what: "documents" }))),
    row("DCT Launcher", t("You have version {0}.", S.version), btn("link", t("What's new"), () => run("open", { what: "launcherPage" })),
      btn("alt", t("Check for updates"), () => act(() => call("checkLauncher"), (v) => (v ? t("DCT Launcher {0} is available.", v) : t("You have the newest version."))))))];
}
const run = (cmd, args) => call(cmd, args).catch((e) => { say(e.message, true); return false; });
const go = (tab) => { Object.assign(ui, { tab, sel: null, filter: "all", query: "", had: S.mods.map((m) => m.id) }); render(); scrollTo(0, 0); loadSettings(); };

function pageSetup() {
  const working = ui.busy && ui.step >= 0, at = ui.step;
  return h("main.setup", {},
    h("div", {}, h("div.row.top", {}, h("img", { src: "mb.svg", alt: t("MajinBarx MB logo") }), languagePicker()),
      h("h1", {}, S.game ? t("Get your game ready for mods") : t("Where is your game?")),
      h("p", {}, S.game ? t("The launcher installs two free tools next to DataCenter Tycoon. Your game files and saves stay as they are.")
        : t("The launcher could not find DataCenter Tycoon in your Steam libraries. Choose its folder to continue.")),
      S.game && h("div", {}, h("b", {}, t("Game folder")), h("p.wrap", {}, S.game)),
      S.game ? btn("link", t("Choose another folder"), chooseFolder) : btn("big.black", t("Choose game folder"), chooseFolder),
      S.game && (working ? h("b", {}, t("Installing. Keep the game closed.")) : btn("big.black", t("Install mod support"), setup, { "data-k": "setup" })),
      S.reset && !working && [h("p", {}, t("All mods and tools were removed on {0}.", when(S.reset.time))), btn("alt", t("Bring everything back"), undoReset, { disabled: ui.busy || S.running, "data-k": "undo" })]),
    h("ol", {}, STEPS.map(([name, hint], i) => h("li" + (at > i ? ".done" : at === i ? ".now" : ""), {}, h("div", {}, h("h2", {}, t(name)), h("p", {}, t(hint))), h("b", {}, at > i ? t("Done") : at === i ? t("Working…") : "")))));
}
const chooseFolder = () => act(() => call("chooseFolder"));

const ICONS = {
  mods: "M3 4h14v5H3zM3 11h14v5H3zM6 6.5h.01M6 13.5h.01",
  get: "M10 3v9M6 8.5l4 4 4-4M3 16.5h14",
  saves: "M3 10a7 7 0 1 0 2.2-5.1L3 7M3 3v4h4M10 6.5V10l2.5 2",
  settings: "M3 6h8M15 6h2M13 4v4M3 14h2M9 14h8M7 12v4",
  create: "M7 6l-4 4 4 4M13 6l4 4-4 4M11 4l-2 12",
};
function icon(id) {
  const [svg, path] = ["svg", "path"].map((n) => document.createElementNS("http://www.w3.org/2000/svg", n));
  svg.setAttribute("viewBox", "0 0 20 20"); svg.setAttribute("aria-hidden", "true"); path.setAttribute("d", ICONS[id]);
  svg.append(path);
  return svg;
}
function sidebar() {
  const on = S.mods.filter((m) => m.on).length;
  const item = ([id, label, n]) => h("button", { type: "button", "aria-current": ui.tab === id && "page", "data-k": "n" + id, onclick: () => go(id) }, icon(id), label, n > 0 && h("span", {}, n));
  return h("aside", {}, h("img", { src: "mb.svg", alt: t("MajinBarx MB logo") }),
    h("div.start", {}, btn("play.black", S.running ? t("Running") : t("Play"), () => { run("play"); say(t("Starting DataCenter Tycoon through Steam")); }, { disabled: ui.busy || S.running }),
      h("div.ready", {}, h("i"), h("p", {}, h("b", {}, modsOn(on)), profileNow() && h("span.wrap", {}, t("Profile {0}", profileNow().name)), h("span", {}, S.running ? t("The game is running") : t("Ready to play"))))),
    h("nav", { "aria-label": t("Sections") }, [["mods", t("My mods"), S.mods.length], ["get", t("Get mods")], ["saves", t("Saves")]].map(item), h("hr"), [["settings", t("Settings")], ["create", t("Make mods")]].map(item)));
}
function render() {
  if (!S) return;
  const key = document.activeElement?.dataset?.k, caret = document.activeElement?.selectionStart;
  const old = document.querySelector("[data-scroll]"), seen = old && [old.dataset.scroll, old.scrollTop], top = scrollY;
  const ready = !!S.game && S.ue4ss.state === "ok" && S.modkit.state === "ok", shell = ready && !(ui.step >= 0 && ui.busy);
  $("app").className = shell ? "shell" : "";
  if (!shell) $("app").replaceChildren(pageSetup());
  else {
    fill($("app"), sidebar(), h("main", {}, [
      S.running && h("div.note", {}, h("p", {}, t("Close the game to change mods or restore saves."))),
      S.launcherUpdate && h("div.note", {}, ui.updating
        ? h("p", { role: "status" }, t("Downloading DCT Launcher {0}. The launcher closes and opens again by itself.", S.launcherUpdate))
        : [h("p", {}, t("DCT Launcher {0} is available. You have {1}.", S.launcherUpdate, S.version)),
          btn("link", t("What's new"), () => run("open", { what: "launcherPage" })), btn("btn", t("Update launcher"), updateLauncher)]),
      runNote(),
      S.modkitUpdate && h("div.note", {}, h("p", {}, t("DCT ModKit {0} is available.", S.modkitUpdate)), btn("btn", t("Update ModKit"), setup, { disabled: ui.busy || S.running })),
      { mods: pageMods, get: pageGet, saves: pageSaves, create: pageCreate, settings: pageSettings }[ui.tab]()].flat(Infinity)));
    const now = document.querySelector("[data-scroll]");
    if (seen && now?.dataset.scroll === seen[0]) now.scrollTop = seen[1];
    if (scrollY !== top) scrollTo(0, top);
  }
  if (key) {
    const el = document.querySelector(`[data-k="${CSS.escape(key)}"]`);
    el?.focus({ preventScroll: true });
    if (el?.type === "text" && caret != null) el.setSelectionRange(caret, caret);
  }
}
wide.addEventListener("change", render);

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
