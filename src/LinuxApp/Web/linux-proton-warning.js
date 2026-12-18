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
        h("button.go", { type: "button", autofocus: true, onclick: () => {
          run("acceptProtonWarning").then((saved) => {
            if (saved !== true) return;
            close();
            launchGame();
          }).catch((error) => say(String(error)));
        } }, t("I've added the command — Play"))));
  }

  // The confirmation is stored for the current launcher version. A launcher
  // update changes ProductVersion, so the reminder is shown once again.
  play = function () {
    if (ui.busy || S.running) return;
    run("protonWarningAccepted").then((accepted) => {
      if (accepted === true) {
        launchGame();
        return;
      }
      settleQueue(showProtonReminder);
    }).catch((error) => say(String(error)));
  };
})();
