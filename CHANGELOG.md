
# Changelog

## 1.0.7-Dev

### Automatic Proton Diagnostics

- Added an automatic Proton diagnostic system.
- Added Steam installation and game directory detection.
- Added Proton prefix verification.
- Added UE4SS and DCT ModKit installation checks.
- Added Steam launch options verification.
- Added diagnostic results with warnings and error reporting.
- Added manual correction guidance and launch option copying.
- Integrated Proton diagnostics into Settings and the initial Proton reminder.

### Complete Localization System

- Expanded the localization system across the Linux application.
- Completed French and German translations.
- Added consistent translation coverage for Linux-specific features.
- Added missing translation key detection.
- Added translation placeholder validation.
- Added automatic translation consistency checks.
- Added a translation validation script.
- Integrated translation validation into GitHub Actions.

### Improvements

- Improved Linux-specific settings and diagnostic integration.
- Improved localization consistency and maintainability.
- Added automated translation validation to help prevent missing or inconsistent translations.

## 1.0.6

### Stable launcher auto-updates
- Launcher self-updates now ignore GitHub Pre-releases.
- Development tags such as `vX.Y.Z-Dev` are not considered for stable updates.

## 1.0.5

### Upstream 1.0.2 integration
- Integrated the original launcher's shared release index for mod versions, reducing separate GitHub API requests for individual projects.
- The launcher periodically refreshes the index and uses it only while it is recent and valid.
- If the index is missing, invalid or too old, the launcher falls back to requesting release lists directly from GitHub.
- Preserved Linux-specific release handling, including `.tar.gz` packages, the Linux self-updater and the Proton launch reminder.

## 1.0.4

### Proton launch reminder
- The Steam/Proton launch-command confirmation is now shown only until the player confirms it.
- The confirmation is saved locally and remains valid across launcher restarts.
- The reminder is shown again after a launcher update, because the saved confirmation is tied to the launcher version.
- Steam settings are still never read or modified automatically.

## 1.0.3

### Advanced mod update management
- Added a selectable update list so you can update only chosen mods or update all available mods.
- Added a persistent history of successful updates, downgrades and rollbacks, including old/new versions, date and source.
- Added per-mod controls to pause update notifications or ignore one exact release; newer releases are still offered.
- Added in-app notifications when a newer mod release is detected while the launcher is open. Mod updates remain manual and are never installed in the background.
- Kept the Linux-only update controls in `src/LinuxApp/Web/` and the update data manager in `src/LinuxApp/Updates/`; the shared Windows frontend and Core sources stay untouched.

### Steam / Proton launch reminder
- Added a permanent, localized Linux/Proton information note below the Play button. It displays `WINEDLLOVERRIDES="dwmapi=n,b" %command%` and the Steam Launch Options path.
- The Play button continues to launch the game directly through Steam; no confirmation dialog or clipboard step is required.
- The launcher does not read, edit, or automatically change Steam configuration; players add the option themselves.

### Languages
- Added the French (`fr`) translation and a Linux-specific German (`de`) override in `src/CoreLinux/lang/`; the original Windows German resource in `src/Core/lang/` remains unchanged.
- Kept the English, German, and French UI keys synchronized, including the advanced update manager and the inline Proton reminder.

### Linux updates
- Embedded Linux-only German and French locale resources in `DctLauncher.CoreLinux.dll`; both ship inside the regular Linux application package.
- Kept the existing Linux self-updater and its download, checksum verification, staging, replacement, backup and rollback flow unchanged. The translation is delivered as part of the normal application update.

### Linux desktop icon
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
- Kept Linux update staging, SHA-256-verified package installation, backup, rollback, and restart behavior separate from general desktop integration.

### Build
- Updated the Linux application project version to 1.0.2.
- Updated the project documentation and release instructions for the new structure.

## 1.0.1

- **Linux support (Beta):** added a Linux version of ModRack Launcher. The Linux port is currently in Beta; some features and compatibility may vary depending on the Linux distribution, desktop environment and Proton setup.
- **Changelog** opens a window with what changed in every version of a mod, with the date and an Experimental or Installed mark. Before, the versions were squeezed into the side panel
- The launcher, the DCT ModKit and the mods now live in the GitHub organization **ModworksDCT**. The launcher looks there first, and the links in the app and the README point there