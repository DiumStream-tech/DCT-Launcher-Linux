# ModRack Launcher for Linux

An unofficial, independent Linux launcher for **DataCenter Tycoon**. It helps install and manage UE4SS, the DCT ModKit, and game mods.

This project is an independent community fork of [ModworksDCT/DCT-Launcher](https://github.com/ModworksDCT/DCT-Launcher). It has its own Linux-focused development and release schedule and is not affiliated with or endorsed by the original project's developers.

## Porting architecture

DCT Launcher Linux is an independently maintained Linux fork of the original project. It preserves the fork lineage and applicable license notices, but its codebase, features and release schedule can evolve independently. Upstream changes are reviewed and selectively ported; folders are never synchronized blindly.

- `src/App/` and `src/Core/`: inherited project code that may be independently maintained and refactored in this fork.
- `src/LinuxApp/Application/`: Linux application entry point and UI command bridge.
- `src/LinuxApp/Platform/`: Linux desktop services, dialogs, clipboard, and file opening.
- `src/LinuxApp/Updater/`: Linux-specific self-update installation, backup, and rollback.
- `src/LinuxApp/Updates/`: Linux-side persistence for mod update preferences and update history.
- `src/LinuxApp/Web/`: local HTTP server, compatibility bridge, and a small Linux-only frontend extension injected at runtime.
- `src/CoreLinux/Platform/`: Linux filesystem, environment, and process helpers.
- `src/CoreLinux/Game/`, `Releases/`, and `Reports/`: Linux-specific game detection, launcher release handling, and diagnostics.
- `src/CoreLinux/lang/`: Linux-only language resources, embedded by `CoreLinux.csproj` without changing the Windows source tree.
- `src/CoreLinux/CoreLinux.csproj`: Linux Core project that currently links selected shared business-logic files from `src/Core/`; this boundary may evolve as the fork becomes more independent.
- `src/App/ui/`: the single shared frontend. Linux publishes this exact directory; it is not copied into `src/LinuxApp/`.
- Windows self-update is not used by the Linux application. Linux uses its own updater implementation.

The port adapts platform APIs, libraries, filesystem paths, process handling, dialogs, clipboard, and update behavior. Linux-only language resources are kept separate from the shared Windows source tree.

## Features

- Detects DataCenter Tycoon in Steam libraries, including supported native and Flatpak Steam locations.
- Installs, repairs, and removes UE4SS and the DCT ModKit.
- Installs and updates mods from DCT-Mods, approved community projects, or a ZIP archive.
- Enables and disables mods, changes load order, and applies or discards pending changes.
- Installs required dependencies declared by mods.
- Manages multiple mod profiles and allows profiles to be shared using a code.
- Backs up and restores game saves.
- Displays DCT ModKit and mod logs and prepares diagnostic reports.
- Supports mod settings, validation, and reverting to a previous mod version.
- Offers selective mod updates, update-all, a persistent update history, and per-mod notification preferences.
- Keeps mod installation manual: pausing or ignoring a notification never silently installs or blocks a manual update.
- Checks for Linux launcher updates, verifies downloaded release assets, and installs updates.
- Shows a permanent Linux/Proton launch-option reminder below the Play button; the game still launches directly through Steam.
- Uses a Linux PNG derived from the shared `src/App/app.ico` for the Photino window icon.
- Registers a matching per-user `.desktop` entry and hicolor icons so Wayland/KDE/GNOME can associate the running window with the ModRack Launcher icon.

## Linux compatibility

ModRack Launcher targets **64-bit Linux desktops using the x86-64 architecture (`linux-x64`)**.

It is designed to run on distributions that provide the required .NET, GTK 3, and WebKitGTK 4.1 runtime libraries. This includes, subject to the availability of those dependencies:

| Distribution family | Examples | Status |
|---|---|---|
| Debian-based | Debian, Ubuntu, Linux Mint, Pop!_OS | Expected to work; not individually certified |
| Fedora-based | Fedora, Bazzite | Expected to work; not individually certified |
| Arch-based | Arch Linux, Manjaro, EndeavourOS | Expected to work; not individually certified |
| openSUSE | openSUSE Tumbleweed / Leap | Requires testing |

**Important:** this is a compatibility target, not a claim that every distribution and desktop environment has been tested. Package names, library versions, display servers, and desktop integration can vary. If the application does not start, check that the runtime dependencies below are installed.

### Architecture and desktop requirements

- Supported architecture: x86-64 / AMD64 (`linux-x64`).
- ARM / ARM64 systems are not supported by the current release.
- A graphical desktop session is required. This is not a headless/server application.
- Steam version of DataCenter Tycoon is required.
- Steam must have Proton configured for the game.

## Download

Download the latest Linux x64 release from the [GitHub Releases page](https://github.com/DiumStream-tech/DCT-Launcher-Linux/releases).

The release currently contains:

- `ModRack-Launcher-linux-x64.tar.gz` — Linux x64 application package.
- `ModRack-Launcher-linux-x64.tar.gz.sha256` — SHA-256 checksum for the package.

The archive is a portable application bundle, **not** a distribution-specific `.deb` or `.rpm` installer. Extract it and launch `ModRack-Launcher` from a terminal or your file manager. The application needs write access to its installation directory to install self-updates.

Example:

```bash
mkdir -p "$HOME/Applications/ModRack"
tar -xzf ModRack-Launcher-linux-x64.tar.gz -C "$HOME/Applications/ModRack"
cd "$HOME/Applications/ModRack"
chmod +x ModRack-Launcher
./ModRack-Launcher
```

To verify the downloaded archive, run this in the directory containing both release files:

```bash
sha256sum -c ModRack-Launcher-linux-x64.tar.gz.sha256
```

## Requirements

The current release is framework-dependent and requires:

- .NET 10 runtime.
- GTK 3 runtime libraries.
- WebKitGTK 4.1 runtime libraries.
- A working Linux desktop session and its normal desktop integration utilities.

The GitHub Actions workflow installs development packages on its build runner. Those build dependencies are **not bundled** into the published `.tar.gz`; users must install the runtime libraries on their own system.

### Debian / Ubuntu / Linux Mint / Pop!_OS

Install GTK 3 and WebKitGTK 4.1 runtime libraries using your distribution's package manager. On current Ubuntu releases, the package names are typically:

```bash
sudo apt update
sudo apt install libgtk-3-0 libwebkit2gtk-4.1-0 zenity xdg-utils
```

On Debian and derivative distributions, package names and availability can differ by release. If a package cannot be found, check the package search for your exact distribution version and install the equivalent GTK 3 and WebKitGTK 4.1 runtime packages.

Install the **.NET 10 runtime** using the official instructions for your distribution:
[Install .NET on Linux](https://learn.microsoft.com/dotnet/core/install/linux).

### Fedora

Install the GTK 3 and WebKitGTK 4.1 runtime packages available for your Fedora release, plus the .NET 10 runtime. Package names can vary by Fedora version:

```bash
sudo dnf install gtk3 webkit2gtk4.1 zenity xdg-utils
```

Follow Microsoft's [official .NET Linux installation instructions](https://learn.microsoft.com/dotnet/core/install/linux) for the .NET 10 runtime.

### Bazzite

Bazzite is an image-based Fedora variant. The following command may be used where the packages are available in the configured repositories:

```bash
sudo rpm-ostree install gtk3 webkit2gtk4.1 zenity wl-clipboard xdg-utils
systemctl reboot
```

Install or enable the .NET 10 runtime using a method supported by your Bazzite image. Do not assume that installing the SDK is necessary just to run the launcher.

On KDE, `kdialog` can be used for desktop dialogs. For clipboard support under X11, install `xclip` or `xsel` if needed.

### Arch Linux / Manjaro / EndeavourOS

Install the equivalent GTK 3 and WebKitGTK 4.1 runtime packages from your distribution's repositories, together with the .NET 10 runtime. Package availability and names may differ between Arch-based distributions.

## Build from source

Requires the .NET 10 SDK and the Linux desktop development dependencies.

```bash
chmod +x build.sh
./build.sh
```

The published application is created at:

```text
publish/linux-x64/ModRack-Launcher
```

Launch it with:

```bash
./publish/linux-x64/ModRack-Launcher
```

To create the Linux release archive and its checksum locally:

```bash
./build.sh --package
```

The package is written to `dist/`.

## Linux desktop icon

The Linux build converts the shared Windows icon (`src/App/app.ico`) into a Linux PNG in `src/LinuxApp/Assets/`. At startup, the launcher sets its GLib application ID to `modrack-launcher` before Photino initializes GTK, then registers `modrack-launcher.desktop` and the matching hicolor PNG sizes in the current user's XDG data directory. This is required by Wayland compositors such as KDE Plasma, which resolve application icons through a desktop entry whose basename matches the window's application ID. The registration is per-user and does not require `sudo`; it is refreshed if the launcher is moved.

## Steam and Proton

**Required Steam launch option for mods on Linux:** UE4SS and DCT ModKit need `WINEDLLOVERRIDES="dwmapi=n,b" %command%` to load correctly through Proton.

A permanent note below **Play** displays the exact command: `WINEDLLOVERRIDES="dwmapi=n,b" %command%`. Add it manually in **Steam > Library > right-click DataCenter Tycoon > Properties > General > Launch Options**. The launcher does not read, edit, or automatically change Steam's configuration, and pressing **Play** still launches the game directly through Steam. Without this option, the game may start without loading UE4SS/DCT ModKit mods.

- Steam libraries are discovered from supported native and Flatpak locations and `libraryfolders.vdf`.
- The game runs as a Windows title through Steam/Proton.
- Save paths are resolved through the game's Proton prefix (`steamapps/compatdata/5458740/pfx`).
- UE4SS and DCT ModKit behavior can vary between Proton versions. Their compatibility has not been validated on every Proton release. Back up your saves before installing or changing mod support.

## Updates

The Linux launcher checks releases from this repository:

`DiumStream-tech/DCT-Launcher-Linux`

For game mods, the Linux update manager lets you select individual updates or update all currently notified mods. Successful version changes and rollbacks are recorded locally. You can pause update alerts for one mod or ignore one exact release; a newer release is shown again. In-app notifications appear when a newer release is detected while the launcher is open. Mod updates remain manual and are never installed in the background.

When an update is available, the launcher downloads the Linux x64 archive, verifies its SHA-256 checksum, stages the new files, and replaces the installed application after the running process exits.

Self-updates require the published Linux apphost to be installed in a writable directory. Builds launched through `dotnet run`, or installations in read-only system directories, may need to be updated manually.

## Community mods and safety

Community projects are listed through the approved sources configuration. Review a mod's source and author before installing it: mods can execute code on your computer.

Downloads are checked against their published SHA-256 checksums. The launcher avoids changing game files while the game is running. Back up your saves before installing or removing mod support.

## Language

The launcher interface currently includes **English, German and French**. The automatic language option follows the desktop system language when a matching translation is available and otherwise falls back to English. You can also choose a language manually in **Settings**.

The Linux package embeds the German and French locale resources from `src/CoreLinux/lang/`. The Linux-specific German file overrides the upstream German resource only in the Linux assembly; `src/Core/lang/de.json` remains unchanged for the Windows project. English is provided by the original UI strings and remains the fallback. All locale files ship inside the normal Linux release archive, so no separate language download or updater change is required. Mod descriptions and settings continue to use the translations supplied by each mod, with English text as the fallback.

## What the launcher changes

| Location | Purpose |
|---|---|
| `AITycoon/Binaries/Win64` | UE4SS and DCT ModKit files |
| `DCTMods` | Installed mods, load order, code-patch permissions, and profiles |
| User documents directory / `ModRack Launcher` | Backups, removed mods, and recovery copies |
| XDG data directory / `ModRack Launcher` | Launcher settings, downloads, `mod-update-history.json`, and `mod-update-preferences.json` |

The exact user-data locations follow the Linux desktop environment's XDG directory settings.

## GitHub Actions releases

- `.github/workflows/linux-ci.yml` builds the Linux application on pushes and pull requests to `main`.
- `.github/workflows/linux-release.yml` builds and publishes a GitHub Release when a semantic version tag such as `v1.0.4` is pushed.
- The release workflow uploads `ModRack-Launcher-linux-x64.tar.gz` and its `.sha256` sidecar.

To publish a release:

```bash
git tag v1.0.4
git push origin v1.0.3
```

GitHub Actions then builds the Linux package and creates the release.

## License

[MIT](LICENSE). Third-party component notices are available in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
