/* Linux-only Proton diagnostics gate and silent health recheck. */
(() => {
  "use strict";

  const requiredLaunchOption = 'WINEDLLOVERRIDES="dwmapi=n,b" %command%';
  const launchGame = play;
  let protonReport = null;
  let protonDiagnosticLoading = false;
  let protonDiagnosticError = "";
  let protonDiagnosticStarted = false;
  let protonAccepted = false;
  let protonStartupCheckComplete = false;

  const statusText = (status) => ({
    ok: t("Passed"), warning: t("Warning"), error: t("Problem"),
    unknown: t("Not verified"), info: t("Information")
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
        h("div", {}, h("b", {}, t(check.title)),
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
    if (protonDiagnosticLoading) return protonReport;
    protonDiagnosticLoading = true;
    protonDiagnosticError = "";
    render();
    try {
      protonReport = await call("protonDiagnostics");
      return protonReport;
    } catch (error) {
      protonDiagnosticError = error.message;
      throw error;
    } finally {
      protonDiagnosticLoading = false;
      render();
    }
  }

  function protonDiagnosticPanel() {
    if (!protonStartupCheckComplete) {
      return h("section.linux-proton-diagnostics.panel", {},
        h("h2", {}, t("Proton diagnostics")),
        h("p.linux-proton-loading", {}, t("Checking the saved Proton setup…")));
    }
    if (protonAccepted && !protonReport) {
      return h("section.linux-proton-diagnostics.panel", {},
        h("h2", {}, t("Proton diagnostics")),
        h("div.linux-proton-summary.ok", {},
          h("b", {}, t("Proton setup verified")),
          h("p", {}, t("Your previous Proton diagnostic passed. The launcher silently rechecks it every time it starts."))),
        btn("alt", t("Run checks again"), refreshProtonDiagnostics));
    }
    if (!protonDiagnosticStarted) {
      protonDiagnosticStarted = true;
      Promise.resolve().then(() => refreshProtonDiagnostics()).catch(() => {});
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
      const report = await refreshProtonDiagnostics();
      const healthy = report.status === "ok";
      dialog(true, t("Proton diagnostics"), diagnosticContent(report),
        h("p.small.dim", {}, t("The diagnostic checks local Steam configuration, game files and process state. It does not change Steam settings, the Proton prefix or game files.")),
        h("div.row", {},
          h("button.alt", { type: "button", onclick: () => run("copySteamLaunchOption").then((result) => result !== false && say(t("Steam command copied to clipboard."))) }, t("Copy required Steam launch option")),
          h("button.alt", { type: "button", onclick: close }, t("Close")),
          healthy
            ? h("button.go", { type: "button", onclick: async () => {
                try {
                  await call("acceptProtonDiagnostics");
                  protonAccepted = true;
                  close();
                  launchGame();
                } catch (error) { say(String(error), true); }
              } }, t("Continue to game"))
            : h("button.alt", { type: "button", onclick: close }, t("Fix the reported problems first"))));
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

  // Recheck silently on every launcher start, but only after the user has
  // completed a successful first diagnostic. A failed check invalidates it.
  const startupHealthCheck = call("protonQuickCheck")
    .then((healthy) => { protonAccepted = healthy === true; })
    .catch(() => { protonAccepted = false; })
    .finally(() => { protonStartupCheckComplete = true; render(); });

  play = async function () {
    if (ui.busy || S.running) return;
    await startupHealthCheck;
    if (protonAccepted) {
      launchGame();
      return;
    }
    settleQueue(showProtonDiagnosticDialog);
  };
})();
