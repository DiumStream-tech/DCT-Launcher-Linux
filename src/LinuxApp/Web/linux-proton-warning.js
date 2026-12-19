/* Linux-only Proton checks and launch-option reminder. */
(() => {
  "use strict";

  const requiredLaunchOption = 'WINEDLLOVERRIDES="dwmapi=n,b" %command%';
  const launchGame = play;
  let protonReport = null;
  let protonDiagnosticLoading = false;
  let protonDiagnosticError = "";
  let protonDiagnosticStarted = false;

  const statusText = (status) => ({
    ok: t("Passed"),
    warning: t("Warning"),
    error: t("Problem"),
    unknown: t("Not verified"),
    info: t("Information")
  })[status] ?? t("Not verified");

  function diagnosticSummary(report) {
    if (report.errors > 0) return t("{0} problem(s) and {1} warning(s) found", report.errors, report.warnings);
    if (report.warnings > 0) return t("{0} warning(s) found", report.warnings);
    return t("All Proton checks passed.");
  }

  function diagnosticRows(report) {
    return h("div.linux-proton-checks", {}, (report?.checks ?? []).map((check) =>
      h("div.linux-proton-check", {},
        h("span.linux-proton-mark." + check.status, {}, statusText(check.status)),
        h("div", {},
          h("b", {}, t(check.title)),
          h("p", {}, check.value ? t(check.detail, check.value) : t(check.detail))))));
  }

  function diagnosticContent(report) {
    return [
      h("div.linux-proton-summary." + (report?.status ?? "warning"), {},
        h("b", {}, t("Proton diagnostic")),
        h("p", {}, report ? diagnosticSummary(report) : t("The diagnostic could not be completed."))),
      report && diagnosticRows(report)
    ];
  }

  async function refreshProtonDiagnostics() {
    if (protonDiagnosticLoading) return;
    protonDiagnosticLoading = true;
    protonDiagnosticError = "";
    render();
    try {
      protonReport = await call("protonDiagnostics");
    } catch (error) {
      protonDiagnosticError = error.message;
    } finally {
      protonDiagnosticLoading = false;
      render();
    }
  }

  function protonDiagnosticPanel() {
    if (!protonDiagnosticStarted) {
      protonDiagnosticStarted = true;
      Promise.resolve().then(() => refreshProtonDiagnostics());
    }

    return h("section.linux-proton-diagnostics.panel", {},
      h("div.linux-proton-diagnostics-head", {},
        h("div", {}, h("h2", {}, t("Proton diagnostics")),
          h("p", {}, t("Automatically checks Steam, the Proton prefix, UE4SS, DCT ModKit and the required Steam launch option."))),
        btn("alt", protonDiagnosticLoading ? t("Checking…") : t("Run checks again"), refreshProtonDiagnostics,
          { disabled: protonDiagnosticLoading })),
      protonDiagnosticLoading && !protonReport
        ? h("p.linux-proton-loading", {}, t("Checking your Proton setup…"))
        : protonDiagnosticError
          ? h("div.note.warn", {}, h("p", {}, protonDiagnosticError))
          : protonReport && diagnosticContent(protonReport),
      h("div.row.linux-proton-actions", {},
        h("button.alt", { type: "button", onclick: () => run("copySteamLaunchOption").then((result) => result !== false && say(t("Steam command copied to clipboard."))) }, t("Copy required Steam launch option")),
        h("button.link", { type: "button", onclick: showProtonDiagnosticDialog }, t("View diagnostic details"))));
  }

  async function showProtonDiagnosticDialog() {
    dialog(true, t("Proton diagnostics"), h("p", {}, t("Checking your Proton setup…")));
    try {
      const report = await call("protonDiagnostics");
      dialog(true, t("Proton diagnostics"), diagnosticContent(report),
        h("p.small.dim", {}, t("The diagnostic checks local Steam configuration, game files and process state. It does not change Steam settings, the Proton prefix or game files.")),
        h("div.row", {},
          h("button.alt", { type: "button", onclick: () => run("copySteamLaunchOption").then((result) => result !== false && say(t("Steam command copied to clipboard."))) }, t("Copy required Steam launch option")),
          h("button.btn", { type: "button", onclick: close }, t("Close"))));
    } catch (error) {
      dialog(false, t("Proton diagnostics"), h("p", {}, error.message),
        h("div.row", {}, h("button.btn", { type: "button", onclick: close }, t("Close"))));
    }
  }

  const originalPageSettings = pageSettings;
  pageSettings = function () {
    const content = originalPageSettings();
    if (Array.isArray(content)) content.splice(3, 0, protonDiagnosticPanel());
    return content;
  };

  function showProtonReminder() {
    dialog(false, t("Set up Steam for mods"),
      h("p", {}, t("UE4SS and DCT ModKit need this Steam launch command to load correctly through Proton. The launcher cannot add it automatically. Without it, the game may start without loading your mods.")),
      h("pre.linux-proton-command", {}, requiredLaunchOption),
      h("p", {}, t("In Steam: Library > DataCenter Tycoon > Properties > General > Launch Options. Paste the command there.")),
      h("div.row", {},
        h("button.alt", { type: "button", onclick: () => run("copySteamLaunchOption").then((result) => result !== false && say(t("Steam command copied to clipboard."))) }, t("Copy command")),
        h("button.alt", { type: "button", onclick: showProtonDiagnosticDialog }, t("Run Proton diagnostic")),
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
