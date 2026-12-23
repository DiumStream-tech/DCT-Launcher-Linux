(() => {
  "use strict";

  const originalSidebar = sidebar;
  const originalRender = render;

  function openProfiles(event) {
    event?.preventDefault();
    if (!S) return;
    Object.assign(ui, { tab: "profiles", sel: null, filter: "all", query: "", had: (S.mods ?? []).map((m) => m.id) });
    try {
      render();
      window.scrollTo(0, 0);
    } catch (error) {
      console.error("Unable to open the Profiles page", error);
      say(error?.message || String(error), true);
    }
  }

  sidebar = function () {
    const element = originalSidebar();
    element.querySelector(".profiles")?.remove();
    const nav = element.querySelector("nav");
    if (nav && !nav.querySelector('[data-k="nprofiles"]')) {
      const item = h("button", {
        type: "button",
        "aria-current": ui.tab === "profiles" ? "page" : null,
        "data-k": "nprofiles",
        onclick: openProfiles,
        "aria-label": t("Profiles")
      }, h("i"), t("Profiles"));
      nav.append(item);
    }
    return element;
  };

  function profileName(profile) {
    const name = String(profile.name || "");
    const defaultNames = ["Default", "Par défaut", "Standard", "既定"];
    return profile.id === "1" && defaultNames.includes(name) ? t("Default") : name;
  }

  function profileCard(profile) {
    const name = profileName(profile);
    const active = profile.isDefault || profile.id === S.profiles?.active;
    const enabled = Number(profile.on) || 0;
    return h("article.linux-profile-card" + (active ? ".active" : ""), {},
      h("div.linux-profile-card-head", {},
        h("div.linux-profile-avatar", {}, h("span", {}, name.trim().charAt(0).toUpperCase())),
        h("div.linux-profile-title", {},
          h("h3", {}, name),
          h("p", {}, modsOn(enabled))),
        active && h("span.tag.ok", {}, t("In use"))),
      h("div.linux-profile-actions", {},
        active
          ? h("button.go", { type: "button", disabled: true }, t("Current profile"))
          : btn("go", t("Use profile"), () => useProfile(profile.id), { disabled: locked() }),
        !profile.isDefault && btn("alt", t("Rename"), () => nameDialog(t("Rename {0}", profile.name), profile.name, t("Save name"),
          (name) => call("profileRename", { profile: profile.id, name }),
          (name) => t("Profile renamed to {0}", name)), { disabled: locked() })));
  }

  function pageProfiles() {
    if (S.profiles?.problem) {
      return [head(t("Profiles"), t("Manage separate mod configurations for different play styles.")),
        h("div.note.warn", {}, h("p", {}, S.profiles.problem),
          btn("alt", t("Open folder"), () => run("open", { what: "mods" })))];
    }

    const profileState = S.profiles ?? {};
    const profiles = Array.isArray(profileState.all) && profileState.all.length
      ? profileState.all
      : [{ id: "__default__", name: t("Default"), on: S.mods.filter((mod) => mod.on).length, isDefault: true }];
    return [
      head(t("Profiles"), t("Each profile keeps its own enabled mods, load order and settings. Your saves are shared between profiles."),
        h("div.row", {},
          btn("go", t("New profile"), newProfile, { disabled: locked() }),
          btn("alt", t("Import code"), addCode, { disabled: locked() }),
          btn("alt", t("Share code"), shareProfile))),
      h("section.linux-profiles-page", {},
        h("div.linux-profiles-summary", {},
          h("div", {}, h("b", {}, String(profiles.length)), h("span", {}, t("Profiles"))),
          h("div", {}, h("b", {}, String(S.mods.length)), h("span", {}, t("Installed mods"))),
          h("div", {}, h("b", {}, String(profiles.some((profile) => profile.isDefault || profile.id === profileState.active) ? 1 : 0)), h("span", {}, t("Active profile")))),
        profiles.length
          ? h("div.linux-profiles-grid", {}, profiles.map(profileCard))
          : h("div.empty.rack", {}, h("h2", {}, t("No profiles yet")),
            h("p", {}, t("Create a profile to save a separate set of mods and settings.")),
            btn("go", t("Create profile"), newProfile, { disabled: locked() })),
        profiles.length > 0 && h("div.linux-profiles-footer", {},
          h("p.dim.small", {}, t("Deleting a profile does not delete your installed mods or saves.")),
          btn("alt", t("Manage profiles"), manageProfiles, { disabled: locked() })))
    ];
  }

  render = function () {
    if (!S) return;
    if (ui.tab !== "profiles") return originalRender();
    const key = document.activeElement?.dataset?.k;
    const caret = document.activeElement?.selectionStart;
    const old = document.querySelector("[data-scroll]");
    const seen = old && [old.dataset.scroll, old.scrollTop];
    const y = scrollY;
    const ready = !!S.game && S.ue4ss.state === "ok" && S.modkit.state === "ok";
    const shell = ready && !(ui.step >= 0 && ui.busy);
    $("app").className = shell ? "shell" : "";
    if (!shell) {
      $("app").replaceChildren(pageSetup());
    } else {
      fill($("app"), topBar(), sidebar(), h("main", {},
        S.running && h("div.note.warn", {}, h("p", {}, t("Close the game to change mods or restore saves."))),
        S.launcherUpdate && h("div.note.up", {}, ui.updating
          ? h("p", { role: "status" }, t("Downloading ModRack Launcher {0}. The launcher closes and opens again by itself.", S.launcherUpdate))
          : [h("p", {}, t("ModRack Launcher {0} is available. You have {1}.", S.launcherUpdate, S.version)),
            btn("link", t("What's new"), () => run("open", { what: "launcherPage" })),
            btn("go", t("Update launcher"), updateLauncher)]),
        runNote(),
        S.modkitUpdate && h("div.note.up", {}, h("p", {}, t("DCT ModKit {0} is available.", S.modkitUpdate)),
          btn("go", t("Update ModKit"), setup, { disabled: locked() })),
        pageProfiles().flat(Infinity)));
      const now = document.querySelector("[data-scroll]");
      if (seen && now?.dataset.scroll === seen[0]) now.scrollTop = seen[1];
      if (scrollY !== y) scrollTo(0, y);
    }
    if (key) {
      const element = document.querySelector(`[data-k="${CSS.escape(key)}"]`);
      element?.focus({ preventScroll: true });
      if (element?.type === "text" && caret != null) element.setSelectionRange(caret, caret);
    }
  };
})();