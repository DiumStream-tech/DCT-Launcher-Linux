# Changelog

## 1.2.0

- **Version sync with the Windows launcher:** brings the Linux launcher in line with the Windows changes up to 1.3.0, on top of 1.1.0.
- **Steam Workshop:** **Get mods** also lists the Workshop mods, with author and subscribers. **Open in Steam** takes you to the page where you subscribe.
- **My mods** shows the Workshop mods you subscribed to.
- **Installed twice:** the launcher tells you when you have the same mod from the launcher and from the Workshop, and lets you remove one.
- **ModUplink:** view, publish and update your own Steam Workshop mods.
- Bundled the Linux Steamworks runtime library required by ModUplink.

## 1.1.0

### Rust Rewrite and Linux Integration

- **Rewritten in Rust:** the Linux launcher now shares its core application structure and new window with Windows Launcher 1.1.0. The new window is inspired by the design of [uta1508](https://github.com/uta1508).
- Removed the .NET, GTK and WebKitGTK runtime requirements.
- Detects Steam installations from native Linux distributions and Flatpak.
- Detects and uses the save directory inside the Proton prefix of the selected game.
- Displays the required UE4SS Steam launch option until it has been configured.

### Proton Diagnostics

- Added the Proton Diagnostics panel to Settings.
- Checks the Steam installation, DataCenter Tycoon game directory and Proton prefix.
- Checks the UE4SS and DCT ModKit installations.
- Checks whether the required Steam launch option is configured.
- Displays diagnostic results, warnings, errors and guidance for correcting detected problems.
- Provides an action to copy the required Steam launch option.
- Runs a silent Proton health check at launcher startup and reopens the diagnostic gate when the setup is no longer healthy.
- Keeps automatic diagnostics read-only: Steam configuration, the Proton prefix and game files are not modified.

### Localization

- Added and integrated French, German and Japanese translations alongside the English source language.
- Expanded the translation catalogs to cover the launcher interface and Linux-specific text, including Proton Diagnostics messages and results.
- Routed Proton Diagnostics labels, statuses, warnings and error messages through the shared translation system.
- Checked the translation catalogs for missing keys and placeholder consistency.
- Kept automatic language selection based on the desktop system language when a supported translation is available.
- Kept the language selector in Settings as a dropdown with manual language selection.


## 1.0.8

### Language Support and Selection

- Added Japanese as a supported application language.
- Changed the language selector in Settings from the previous control to a dropdown menu.
- Kept automatic language selection based on the desktop system language when a matching translation is available.
- Added language-specific translations for the Linux application interface, including English, French, German and Japanese.

### Profile Management

- Added a dedicated Profiles page alongside Mods and Settings.
- Moved profile switching and profile creation out of the global sidebar.
- Added profile cards with the active profile clearly identified.
- Added profile rename, import-code and share-code actions to the Profiles page.
- Added localized profile labels and actions for English, French, German and Japanese.
- Displayed the built-in default profile name in the selected application language.
- Kept existing profile data, mod configurations and save files intact.

### Startup

- Added a loading screen while the launcher prepares the application.
- The loading screen remains visible for at least 10 seconds.
- Checks for available launcher, mod and DCT ModKit updates during startup.
- Continues launching when update services are temporarily unavailable.

### Launcher Updates

- Improved update package validation before installation.
- Verifies the downloaded launcher package with SHA-256.
- Keeps a backup of the previous installation and attempts to restore it if an update fails.

## 1.0.7

### Automatic Proton Diagnostics

- Added automatic Proton diagnostics for the Linux launcher.
- Added detection of the Steam installation and DataCenter Tycoon game directory.
- Added verification of the Proton prefix.
- Added checks for UE4SS and DCT ModKit installations.
- Added verification of the required Steam launch options.
- Added diagnostic results with warnings and error reporting.
- Added manual correction guidance and a copy action for the required launch option.
- Replaced the first-launch Proton reminder overlay with the full Proton Diagnostics report before the first game launch.
- Added a persistent successful-diagnostic state so the full report is not shown again while the setup remains healthy.
- Added a silent Proton health check on every launcher startup. A failed check invalidates the saved successful state and restores the diagnostic gate before the next game launch.
- Kept Steam configuration, the Proton prefix and game files read-only during automatic checks.

### Windows Upstream Synchronization

- Synchronized the shared `src/App/` and `src/Core/` directories with the corresponding versions from the original Windows project.
- Integrated upstream application and Core changes while keeping the shared source files aligned with Windows.
- Adapted the upstream co-op compatibility metadata for Linux through Linux-specific integration code, without adding Linux-specific changes to `src/App/` or `src/Core/`.
- Preserved Linux-only implementations in `src/LinuxApp/` and `src/CoreLinux/`, including Proton diagnostics, the Linux self-updater, platform services, locale overrides and desktop integration.
- Kept Linux-specific translation resources and runtime UI extensions separate from the shared Windows source.
- Updated the Linux project integration to consume the synchronized shared sources while retaining Linux-specific build and runtime behavior.

### Complete Localization System

- Expanded localization coverage across the Linux application.
- Completed the French and German translations.
- Added consistent translations for Linux-specific features, including Proton diagnostics and silent health-check messages.
- Added missing translation-key detection.
- Added translation placeholder validation.
- Added automatic translation consistency checks.
- Added a translation validation script.
- Integrated translation validation into GitHub Actions.

### Improvements

- Added Linux integration for the upstream co-op compatibility metadata in `src/CoreLinux/Releases/` and the Linux bridge.
- Improved Linux-specific settings and diagnostic integration.
- Improved localization consistency and maintainability.
- Added automated translation validation to help prevent missing or inconsistent translations.
- Preserved the Linux-specific updater, Proton integration, platform services and locale overrides.

## 1.0.6

### Stable Launcher Auto-Updates

- Launcher self-updates now ignore GitHub Pre-releases.
- Development tags such as vX.Y.Z-Dev are not considered for stable updates.

## 1.0.5

### Upstream 1.0.2 Integration

- Integrated the original launcher's shared release index for mod versions, reducing separate GitHub API requests for individual projects.
- The launcher periodically refreshes the index and uses it only while it is recent and valid.
- If the index is missing, invalid or too old, the launcher falls back to requesting release lists directly from GitHub.
- Preserved Linux-specific release handling, including `.tar.gz` packages, the Linux self-updater and the Proton launch reminder.

## 1.0.4

### Proton Launch Reminder

- The Steam/Proton launch-command confirmation is now shown only until the player confirms it.
- The confirmation is saved locally and remains valid across launcher restarts.
- The reminder is shown again after a launcher update, because the saved confirmation is tied to the launcher version.
- Steam settings are still never read or modified automatically.

## 1.0.3

### Advanced Mod Update Management

- Added a selectable update list so you can update only chosen mods or update all available mods.
- Added a persistent history of successful updates, downgrades and rollbacks, including old/new versions, date and source.
- Added per-mod controls to pause update notifications or ignore one exact release; newer releases are still offered.
- Added in-app notifications when a newer mod release is detected while the launcher is open. Mod updates remain manual and are never installed in the background.
- Kept the Linux-only update controls in `src/LinuxApp/Web/` and the update data manager in `src/LinuxApp/Updates/`; the shared Windows frontend and Core sources stay untouched.

### Steam / Proton Launch Reminder

- Added a permanent, localized Linux/Proton information note below the Play button. It displays `WINEDLLOVERRIDES="dwmapi=n,b" %command%` and the Steam Launch Options path.
- The Play button continues to launch the game directly through Steam; no confirmation dialog or clipboard step is required.
- The launcher does not read, edit, or automatically change Steam configuration; players add the option themselves.

### Languages

- Added the French (`fr`) translation and a Linux-specific German (`de`) override in `src/CoreLinux/lang/`; the original Windows German resource in `src/Core/lang/` remains unchanged.
- Kept the English, German and French UI keys synchronized, including the advanced update manager and the inline Proton reminder.

### Linux Updates

- Embedded Linux-only German and French locale resources in `DctLauncher.CoreLinux.dll`; both ship inside the regular Linux application package.
- Kept the existing Linux self-updater and its download, checksum verification, staging, replacement, backup and rollback flow unchanged. The translation is delivered as part of the normal application update.

### Linux Desktop Icon

- Fixed the generic Linux window/taskbar icon by using a Linux PNG derived from `src/App/app.ico`.
- Set the GLib application ID to `modrack-launcher` before GTK initialization and register a matching per-user `modrack-launcher.desktop` entry plus hicolor icon sizes.
- Added `StartupWMClass` for X11 desktop matching; no administrator privileges or Windows source changes are required.

## 1.0.2

### Linux Porting

- Organized Linux-specific code into dedicated folders by responsibility.
- Kept the original `src/App/` and `src/Core/` files untouched for easier synchronization with the Windows project.
- Continued using the shared frontend directly from `src/App/ui/`, without duplicating it in `src/LinuxApp/`.
- Grouped unchanged Core source files under `Shared/` in the Linux project view.

### Auto-Updater

- Separated the Linux self-update installer into its own `LinuxUpdater` class.
- Kept Linux update staging, SHA-256-verified package installation, backup, rollback and restart behavior separate from general desktop integration.

### Build

- Updated the Linux application project version to 1.0.2.
- Updated the project documentation and release instructions for the new structure.

## 1.0.1

- **Linux support (Beta):** added a Linux version of ModRack Launcher. The Linux port is currently in Beta; some features and compatibility may vary depending on the Linux distribution, desktop environment and Proton setup.
- **Changelog:** opens a window with what changed in every version of a mod, with the date and an Experimental or Installed mark. Before, the versions were squeezed into the side panel.
- The launcher, the DCT ModKit and the mods now live in the GitHub organization **ModworksDCT**. The launcher looks there first, and the links in the app and the README point there.
