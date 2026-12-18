# Linux port status

This source tree keeps the Windows Core and Windows desktop application separate from the Linux port.

## Project layout

- `src/App` + `src/Core`: Windows application and its original Windows Core. `Core.csproj` targets `net10.0-windows`.
- `src/LinuxApp` + `src/CoreLinux`: Linux Photino/WebKitGTK application and its Linux-adapted Core. `CoreLinux.csproj` targets `net10.0`.
- `src/App/ui`: one shared HTML/CSS/JavaScript frontend used by both desktop hosts.
- `src/App/Bridge.cs`: shared frontend command bridge; platform-specific dialogs, clipboard, opening targets, exit and updates are supplied through `IPlatformService`.

## Implemented for Linux

- Linux Steam library discovery, including native Steam and common Flatpak Steam locations.
- Proton prefix save discovery for Steam App ID `5458740`.
- A permanent, localized Proton launch-option note below the Play button. It displays `WINEDLLOVERRIDES="dwmapi=n,b" %command%` and the Steam Launch Options path. Play still launches directly; the launcher never modifies Steam configuration.
- Linux process detection through `/proc` for the Windows game running under Proton/Wine.
- Linux folder/file dialogs through `zenity` or `kdialog`.
- Linux clipboard through `wl-copy`, `xclip` or `xsel`.
- External links and folders opened through `xdg-open` (with `gio open` fallback).
- Photino.NET host with WebKitGTK. The bundled frontend is served from a loopback HTTP server instead of a `file://` URL, avoiding local-file URL handling problems in WebKitGTK.
- The Photino window icon is loaded from a Linux PNG derived from `src/App/app.ico`; `src/App/` remains unchanged.
- A matching per-user `modrack-launcher.desktop` entry and hicolor icon files are registered at startup for Wayland/KDE/GNOME icon resolution.
- Existing frontend command protocol is retained through the shared Bridge.
- Linux-only UI extensions are injected at runtime for selective mod updates, update history, per-mod update-alert preferences, and the Proton information note; `src/App/ui/` remains unchanged.
- Mod update history and notification preferences are stored under the launcher XDG data directory. Mod updates are never installed automatically.
- Linux automatic self-update is disabled; the user can install a Linux release manually.

## Build

- Bazzite/Linux: `chmod +x build.sh && ./build.sh`
- Windows: `./build.ps1`

Linux output: `publish/linux-x64/ModRack-Launcher`.
Windows output: `publish/windows-x64/ModRack-Launcher.exe`.

## Not yet validated

- The .NET SDK is not installed in the packaging environment, so this archive has not been compiled here. Run the build on Bazzite and send any compiler output for correction.
- UE4SS and DCT ModKit behavior inside the game's Proton prefix is not guaranteed. Back up saves before installing or changing mod support.
- The existing tests target `net10.0-windows`; they are not yet a Linux test suite.
- The Linux update-manager UI, inline Proton note, and persistence require an in-app test on the target machine; the packaging environment does not provide the .NET SDK.

