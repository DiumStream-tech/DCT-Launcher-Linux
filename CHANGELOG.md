# Changelog

## 1.0.4

### Security and reliability
- Added SHA-256 verification for downloaded files.
- Added cryptographic verification for launcher updates.
- Strengthened protection against malicious ZIP/TAR archives, including path traversal and unsafe symbolic links.
- Added automatic rollback and recovery after interrupted or failed installations.
- Added protection against multiple launcher instances modifying files simultaneously.
- Centralized exception handling and security event logging.
- Secured permissions for temporary files and directories.

### Performance optimizations
- Reduced unnecessary RAM and CPU usage during background operations.
- Optimized disk I/O and temporary-file cleanup.
- Added intelligent caching and lazy loading to avoid unnecessary work.
- Improved download handling and asynchronous operations.
- Reduced startup overhead and improved memory/resource cleanup.

## 1.0.3

### Advanced mod update management
- Added a selectable update list so you can update only chosen mods or update all available mods.
- Added a persistent history of successful updates, downgrades and rollbacks, including old/new versions, date and source.
- Added per-mod controls to pause update notifications or ignore one exact release; newer releases are still offered.
- Added in-app notifications when a newer mod release is detected while the launcher is open. Mod updates remain manual and are never installed in the background.

### Steam / Proton launch reminder
- Added a permanent, localized Linux/Proton information note below the Play button. It displays `WINEDLLOVERRIDES="dwmapi=n,b"` and the Steam Launch Options path.
- The Play button continues to launch the game directly through Steam; no confirmation dialog or clipboard step is required.
- The launcher does not read, edit, or automatically change Steam configuration; players add the option themselves.

### Languages
- Added the French (`fr`) translation and a Linux-specific German (`de`) override.
- Kept the English, German, and French UI keys synchronized, including the advanced update manager and the inline Proton reminder.

### Linux desktop icon
- Fixed the generic Linux window/taskbar icon by using a Linux PNG derived from the upstream icon.
- Set the GLib application ID to `modrack-launcher` and register a matching per-user desktop entry plus hicolor icon sizes.
- Added `StartupWMClass` for X11 desktop matching; no administrator privileges are required.

## 1.0.2

### Linux port
- Organized Linux-specific code into dedicated folders by responsibility.
- Kept using the shared frontend without duplicating it in the Linux project.
- Separated the Linux self-updater into its own component.

