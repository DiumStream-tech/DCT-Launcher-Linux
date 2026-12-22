# Updating from the original Windows project

This repository is a Linux port, not a second implementation of the Windows application.

## Before synchronizing

1. Check the original project's latest commits and release notes.
2. Review the changed files, especially changes to APIs, dependencies, game paths, process handling, UI bridge messages, and update behavior.
3. Note which Linux-specific files may be affected.

## Synchronize

Only synchronize these original-project folders:

- `src/App/`
- `src/Core/`

Do not overwrite `src/LinuxApp/` or `src/CoreLinux/` with files from the Windows project. Linux-only translation files and locale overrides in `src/CoreLinux/lang/` must also be kept; they are embedded by the Linux Core project and survive upstream synchronization. The original `src/Core/lang/de.json` remains untouched and is not embedded into the Linux assembly while its Linux-specific override is active. Keep `src/LinuxApp/Updates/` and the Linux-only extension assets in `src/LinuxApp/Web/`; they hold mod update preferences, history, and the Linux-only controls injected at runtime, including the inline Proton launch reminder. Preserve `src/App/app.ico` as the upstream icon source, and keep the Linux-derived PNG assets in `src/LinuxApp/Assets/`; Linux must use the PNG assets and `LinuxDesktopIntegration.cs`, not copy the Windows ICO directly. Preserve the locale files in `src/CoreLinux/lang/`, including the canonical English catalog `en.json`, and the Linux-only loader in `src/CoreLinux/Localization/`. Do not copy those controls into a second `src/App/ui/` tree. Run `python3 scripts/validate-translations.py` after changing any locale JSON.

## Validate Linux

Run the Linux CI/build and check:

- the application compiles for `linux-x64`;
- the shared UI loads from `src/App/ui/`;
- Steam and Proton game detection still works;
- folder and ZIP dialogs, clipboard, and file opening work;
- mod installation, selective updates, update-all, per-mod notification preferences, update history, profiles, backups, and reports still work;
- Linux-only update controls and the Proton information note are injected after the shared UI script, while `src/App/ui/` remains unchanged;
- the Proton command remains visible below Play, and Play launches directly without editing Steam configuration;
- the Linux PNG icon in `src/LinuxApp/Assets/` is copied beside the executable and loaded by Photino;
- `LinuxDesktopIntegration.cs` keeps the per-user `modrack-launcher.desktop` entry and hicolor icons aligned with the running executable;
- the Linux launcher updater detects, downloads, verifies, installs, and restarts correctly.

Fix compatibility issues only in `src/LinuxApp/` or `src/CoreLinux/`. Do not modify `src/App/` or `src/Core/` to make the Linux port compile.

## Release

After the Linux checks pass, update the version in `src/LinuxApp/LinuxApp.csproj` and its fallback in `src/LinuxApp/Platform/LinuxPlatformService.cs`, update `CHANGELOG.md`, then publish a Linux release using the matching `vX.Y.Z` tag and the repository's Linux release workflow.
