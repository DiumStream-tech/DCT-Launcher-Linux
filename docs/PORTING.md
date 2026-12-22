# Linux porting architecture

## Source-of-truth rule

`src/App/` and `src/Core/` are maintained by the original Windows project. Do not make Linux-specific edits in those folders.

When the original project changes:

1. Review the upstream commit and identify changes that may affect Linux.
2. Synchronize `src/App/` and `src/Core/` from the original project.
3. Build and test the Linux application.
4. Update only `src/LinuxApp/` and `src/CoreLinux/` when Linux compatibility requires it.

The shared UI lives only in `src/App/ui/`. `LinuxApp.csproj` links that directory into the Linux output; do not create a second UI copy under `src/LinuxApp/`. Linux-only UI additions belong in `src/LinuxApp/Web/` and are injected by the local server at runtime, leaving the shared frontend untouched.

## Linux-specific code map

| Area | Linux implementation | Responsibility |
|---|---|---|
| Application startup and bridge | `src/LinuxApp/Application/` | Photino startup and commands received from the shared UI |
| Desktop integration | `src/LinuxApp/Platform/` | Dialogs, clipboard, opening files, and platform interface |
| Self-updater | `src/LinuxApp/Updater/` | Linux update staging, archive validation, replacement, rollback, restart |
| Mod update manager | `src/LinuxApp/Updates/` | Per-mod notification preferences and persistent update history |
| Local UI hosting | `src/LinuxApp/Web/` | Serves the shared UI, adapts the WebView bridge, and injects Linux-only update controls and the inline Proton reminder |
| Environment and process helpers | `src/CoreLinux/Platform/` | Linux paths, XDG directories, Proton process detection |
| Game integration | `src/CoreLinux/Game/` | Steam library discovery and Proton save paths |
| Release handling | `src/CoreLinux/Releases/` | GitHub release parsing and Linux launcher assets |
| Diagnostics | `src/CoreLinux/Reports/` | Game log and crash report handling |
| Linux-only locales | `src/CoreLinux/lang/` | Translation resources that must survive Windows upstream synchronization |

## Shared Core sources

`CoreLinux.csproj` compiles unchanged business-logic files directly from `src/Core/`. They are linked into the Linux project under `Shared/`; they are not copied or forked.

If a shared Core file needs an OS-specific change, keep the Windows source untouched and place the Linux implementation in the matching `CoreLinux` area. Only add an override when the Linux build actually requires one. `CoreLinux.csproj` uses an explicit compile list so Linux overrides and linked shared files cannot be included twice by a second wildcard.

## Linux-only translations

All Linux launcher translations, including English, live as JSON files in `src/CoreLinux/lang/`. `en.json` is the canonical English source and contains every launcher text key; `fr.json` and `de.json` override those values, while missing translations fall back to the English JSON. `CoreLinux.csproj` embeds these Linux locale files alongside any additional upstream locale resources from `src/Core/lang/`, excluding the upstream German file to avoid duplicate resource names. The Linux-only loader in `src/CoreLinux/Localization/Lang.cs` reads the embedded JSON resources and merges the selected locale over English. This keeps Linux localization changes separate from the Windows source tree.

## Mod update management

`src/LinuxApp/Updates/ModUpdateManager.cs` stores preferences and history under the launcher XDG data directory. `mod-update-preferences.json` records paused notifications and an ignored exact release version per mod. `mod-update-history.json` records successful version changes and rollbacks. The UI extension in `src/LinuxApp/Web/` is copied into the published `ui/` directory and loaded after the shared script by `StaticFileServer`; it adds selective updates, history and per-mod alert controls without editing `src/App/ui/`. Updates are always installed only after the player selects them.

## Proton launch reminder

`src/LinuxApp/Web/linux-proton-warning.js` adds a localized first-launch reminder with `WINEDLLOVERRIDES="dwmapi=n,b" %command%` and the Steam Launch Options path. It also adds a Proton diagnostic panel to Settings, which runs automatically when opened, and a diagnostic entry point in the reminder. The Play action still launches through Steam. The diagnostic reads `localconfig.vdf` in read-only mode to verify the saved launch option; it never writes the file. The player is responsible for adding or changing the option manually. The shared `src/App/ui/` files remain untouched.

## Linux window icon

`src/App/app.ico` remains the shared Windows icon and is not modified. A Linux-specific PNG and hicolor size variants are derived into `src/LinuxApp/Assets/`; `LinuxApp.csproj` copies them into the Linux output. `Program.cs` passes the PNG to Photino with `SetIconFile`. Before creating the Photino window, `LinuxDesktopIntegration` sets the GLib program name to `modrack-launcher` and registers `modrack-launcher.desktop` plus the matching icons under the current user's XDG data directory. The desktop entry basename matches the Wayland application ID, allowing KDE/GNOME task switchers and panels to resolve the correct icon without root access.
