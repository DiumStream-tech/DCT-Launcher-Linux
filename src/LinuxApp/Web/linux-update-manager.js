/* Linux-only update manager extension. The shared src/App/ui files stay untouched. */
(() => {
  "use strict";

  const selectedUpdateIds = new Set();
  let previousUpdates = null;

  function visibleUpdates() {
    if (!S?.game) return [];
    return (S.mods ?? []).map((mod) => {
      const release = (S.store ?? []).find((item) => item.id === mod.id);
      if (!release || !newer(release.version, mod.version)) return null;
      const preference = S.updatePreferences?.[mod.id] ?? {};
      if (preference.paused || preference.ignoredVersion === release.version) return null;
      return release;
    }).filter(Boolean);
  }

  function historyFor(modId = "") {
    return (S?.updateHistory ?? []).filter((item) => !modId || item.modId === modId);
  }

  function showHistory(modId = "") {
    const items = historyFor(modId);
    const stamp = (value) => new Date(value).toLocaleString(locale(), {
      day: "numeric", month: "short", year: "numeric", hour: "2-digit", minute: "2-digit"
    });
    const action = (item) => item.action === "rollback" ? t("Rolled back")
      : item.action === "downgrade" ? t("Downgraded") : t("Updated");
    const source = (item) => item.source === "GitHub" ? t("from GitHub")
      : item.source === "ZIP" ? t("from ZIP") : t("locally");

    dialog(true, t("Update history"), items.length
      ? h("div.clog", {}, items.map((item) => h("section", {},
        h("div.vhead", {}, h("h3", {}, item.modName || item.modId), h("span.dim", {}, stamp(item.atUtc))),
        h("p", {}, `${action(item)} · ${t("From {0} to {1}", item.fromVersion, item.toVersion)} · ${source(item)}`))))
      : h("p.empty", {}, t("No update history yet.")),
      h("div.row", {}, h("button.btn", { type: "button", onclick: close }, t("Close"))));
  }

  function updatePreferences(mod, release) {
    if (!S?.advancedUpdates || !release) return null;
    const preference = S.updatePreferences?.[mod.id] ?? {};
    const hasNewer = newer(release.version, mod.version);
    const ignored = preference.ignoredVersion === release.version;
    const actions = [
      btn("alt", preference.paused ? t("Resume update notifications") : t("Pause update notifications"),
        () => act(() => call("setUpdatePaused", { mod: mod.id, paused: !preference.paused }),
          preference.paused ? t("Update notifications resumed for {0}", mod.name) : t("Update notifications paused for {0}", mod.name))),
      hasNewer && btn("alt", ignored ? t("Show this update again") : t("Ignore version {0}", release.version),
        () => act(() => call("setIgnoredUpdate", { mod: mod.id, version: ignored ? "" : release.version }),
          ignored ? t("Update notifications restored for {0}", mod.name) : t("Version {0} ignored for {1}", release.version, mod.name)))
    ].filter(Boolean);
    const history = historyFor(mod.id);
    if (history.length) actions.push(btn("link", t("Update history"), () => showHistory(mod.id)));

    return h("section.linux-update-preferences", {},
      h("h3", {}, t("Update preferences")),
      h("p", {}, t("Updates are never installed automatically. These settings only control the alerts shown by the launcher.")),
      h("div.row", {}, actions));
  }

  function updatePanel() {
    const updates = visibleUpdates();
    const availableIds = new Set(updates.map((item) => item.id));
    for (const id of selectedUpdateIds) if (!availableIds.has(id)) selectedUpdateIds.delete(id);
    if (!updates.length) return null;

    const selected = updates.filter((item) => selectedUpdateIds.has(item.id));
    const rows = updates.map((release) => {
      const mod = S.mods.find((item) => item.id === release.id);
      return h("label.linux-update-choice", {},
        h("input", { type: "checkbox", checked: selectedUpdateIds.has(release.id), disabled: locked(),
          onchange: (event) => {
            event.target.checked ? selectedUpdateIds.add(release.id) : selectedUpdateIds.delete(release.id);
            render();
          } }),
        h("span", {}, `${nameOf(mod ?? release)} · ${mod?.version ?? "?"} → ${release.version}`));
    });

    return h("section.linux-update-manager", {},
      h("div.linux-update-manager-head", {},
        h("div", {}, h("b", {}, t("Update management")), h("p", {}, t("{0} updates available", updates.length))),
        h("div.row", {},
          btn("link", t("Select all"), () => { updates.forEach((item) => selectedUpdateIds.add(item.id)); render(); }),
          btn("link", t("Clear selection"), () => { selectedUpdateIds.clear(); render(); }))),
      h("div.linux-update-list", {}, rows),
      h("div.row", {},
        btn("btn", t("Update selected ({0})", selected.length), () => updateAll(selected),
          { disabled: locked() || selected.length === 0 }),
        btn("alt", t("Update all"), () => updateAll(updates), { disabled: locked() })));
  }

  // Add selective updating and history without changing the shared frontend source.
  const originalPageMods = pageMods;
  pageMods = function () {
    const content = originalPageMods();
    if (!S?.advancedUpdates || !Array.isArray(content)) return content;

    const header = content.find((item) => item instanceof HTMLElement && item.classList.contains("head"));
    header?.append(btn("alt", t("Update history"), () => showHistory()));

    const withoutLegacyUpdateBar = content.filter((item) =>
      !(item instanceof HTMLElement && item.classList.contains("note") && item.classList.contains("up")));
    const panel = updatePanel();
    if (panel) withoutLegacyUpdateBar.splice(header ? withoutLegacyUpdateBar.indexOf(header) + 1 : 0, 0, panel);
    return withoutLegacyUpdateBar;
  };

  // Respect per-mod notification preferences in the update count and detail pane.
  const originalSidebar = sidebar;
  sidebar = function () {
    const node = originalSidebar();
    const count = node.querySelector(".counts > div:nth-child(2) b");
    if (count) count.textContent = String(visibleUpdates().length);
    return node;
  };

  const originalModDetails = modDetails;
  modDetails = function (mod) {
    let content = originalModDetails(mod);
    if (!Array.isArray(content)) content = [content];
    const release = (S.store ?? []).find((item) => item.id === mod.id);
    const preference = S.updatePreferences?.[mod.id] ?? {};
    const suppressed = !!(release && (preference.paused || preference.ignoredVersion === release.version));

    if (suppressed) {
      content = content.filter((item) => {
        if (!(item instanceof HTMLElement)) return true;
        if (item.classList.contains("box") && item.classList.contains("up")) return false;
        const githubLink = item.tagName === "SECTION" && item.querySelector("button.link");
        if (githubLink?.textContent === t("View on GitHub")) return false;
        return true;
      });
    }

    const controls = updatePreferences(mod, release);
    if (controls) content.push(controls);
    if (historyFor(mod.id).length) content.push(h("div.row", {},
      btn("alt", t("Update history"), () => showHistory(mod.id))));
    return content;
  };

  // Keep the existing per-mod updater, but let a batch continue when one download fails.
  const originalUpdateAll = updateAll;
  updateAll = function (list) {
    if (!Array.isArray(list) || list.length <= 1) return originalUpdateAll(list ?? []);
    return act(async () => {
      const off = [], again = [], failed = [];
      let updated = 0;
      for (const release of list) {
        say(t("Updating {0}", nameOf(release)));
        try {
          const result = await call("install", { mod: release.id });
          const mod = result.mod;
          updated++;
          if (S.mods.find((item) => item.id === release.id)?.on && !mod.on) off.push(nameOf(mod));
          if (mod.partial) again.push(nameOf(mod));
        } catch (error) {
          failed.push(`${nameOf(release)}: ${error.message}`);
        }
      }
      return { updated, off, again, failed };
    }, ({ updated, off, again, failed }) => [
      t("{0} mods updated", updated),
      failed.length && t("Could not update: {0}", failed.join("; ")),
      off.length && t("Turn on again: {0}", off.join(", ")),
      again.length && t("Allow code patches again: {0}", again.join(", "))
    ].filter(Boolean).join(". "));
  };

  // Notify only when a new release becomes available (initial startup is quiet).
  const originalLoad = load;
  load = async function (refresh = false) {
    await originalLoad(refresh);
    const current = new Map(visibleUpdates().map((item) => [item.id, item.version]));
    if (previousUpdates) {
      const fresh = [...current].filter(([id, version]) => previousUpdates.get(id) !== version);
      if (fresh.length) {
        const names = fresh.map(([id, version]) => `${nameOf(S.mods.find((item) => item.id === id) ?? { id })} ${version}`);
        say(t("New updates available: {0}", names.join(", ")));
      }
    }
    previousUpdates = current;
  };
})();
