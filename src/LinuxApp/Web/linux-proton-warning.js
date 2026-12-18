/* Linux-only Proton reminder. It informs the player; it never edits Steam settings. */
(() => {
  "use strict";

  const requiredLaunchOption = 'WINEDLLOVERRIDES="dwmapi=n,b" %command%';
  const launchGame = play;

  function showProtonReminder() {
    dialog(false, t("Set up Steam for mods"),
      h("p", {}, t("UE4SS and DCT ModKit need this Steam launch command to load correctly through Proton. The launcher cannot add it automatically. Without it, the game may start without loading your mods.")),
      h("pre.linux-proton-command", {}, requiredLaunchOption),
      h("p", {}, t("In Steam: Library > DataCenter Tycoon > Properties > General > Launch Options. Paste the command there.")),
      h("div.row", {},
        h("button.alt", { type: "button", onclick: () => run("copySteamLaunchOption").then((result) => result !== false && say(t("Steam command copied to clipboard."))) }, t("Copy command")),
        h("button.alt", { type: "button", onclick: close }, t("Cancel")),
        h("button.go", { type: "button", autofocus: true, onclick: () => { close(); launchGame(); } }, t("I've added the command — Play"))));
  }

  // Show the reminder before every launch attempt. The player confirms after
  // configuring Steam manually; no Steam files or launch settings are changed.
  play = function () {
    if (ui.busy || S.running) return;
    settleQueue(showProtonReminder);
  };
})();
