# ModRack Launcher for Linux

An unofficial, independent Linux launcher for **DataCenter Tycoon**. It helps install and manage UE4SS, the DCT ModKit, and game mods.

This project is an independent community fork of [ModworksDCT/DCT-Launcher](https://github.com/ModworksDCT/DCT-Launcher). It has its own Linux-focused development and release schedule and is not affiliated with or endorsed by the original project's developers.

## Porting architecture

This repository keeps the original Windows implementation as the source of truth. `src/App/` and `src/Core/` are not modified for Linux. When the original project changes, those folders are synchronized from upstream, then only the Linux compatibility layer is reviewed and updated.

- `src/App/` and `src/Core/`: original Windows project files; do not edit in this fork.
- `src/LinuxApp/Application/`: Linux application entry point and UI command bridge.
- `src/LinuxApp/Platform/`: Linux desktop services, dialogs, clipboard, and file opening.
- `src/LinuxApp/Updater/`: Linux-specific self-update installation, backup, and rollback.
- `src/LinuxApp/Web/`: local HTTP server and compatibility bridge for the shared frontend.
- `src/CoreLinux/Platform/`: Linux filesystem, environment, and process helpers.
- `src/CoreLinux/Game/`, `Releases/`, and `Reports/`: Linux-specific game detection, launcher release handling, and diagnostics.
- `src/CoreLinux/CoreLinux.csproj`: links unchanged business logic directly from `src/Core/` under the `Shared/` project folder.
- `src/App/ui/`: the single shared frontend. Linux publishes this exact directory; it is not copied into `src/LinuxApp/`.
- Windows self-update is not used by the Linux application. Linux uses its own updater implementation.

The word “port” here means adapting platform APIs, libraries, filesystem paths, process handling, dialogs, clipboard, and update behavior—not translating the interface languages.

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
- Checks for Linux launcher updates, verifies downloaded release assets, and installs updates.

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

## Steam and Proton

**Required Steam launch option for mods on Linux:** to make the UE4SS / DCT ModKit mods load correctly through Proton, set the following launch option for DataCenter Tycoon:

```text
WINEDLLOVERRIDES="dwmapi=n,b" %command%
```

To set it:

1. Open Steam and go to your Library.
2. Right-click **DataCenter Tycoon**, then select **Properties**.
3. In **General**, find **Launch Options**.
4. Paste the exact line above. Do not remove `%command%`.
5. Close the Properties window and launch the game through Steam.

- Steam libraries are discovered from supported native and Flatpak locations and `libraryfolders.vdf`.
- The game runs as a Windows title through Steam/Proton.
- Save paths are resolved through the game's Proton prefix (`steamapps/compatdata/5458740/pfx`).
- UE4SS and DCT ModKit behavior can vary between Proton versions. Their compatibility has not been validated on every Proton release. Back up your saves before installing or changing mod support.

## Updates

The Linux launcher checks releases from this repository:

`DiumStream-tech/DCT-Launcher-Linux`

When an update is available, the launcher downloads the Linux x64 archive, verifies its SHA-256 checksum, stages the new files, and replaces the installed application after the running process exits.

Self-updates require the published Linux apphost to be installed in a writable directory. Builds launched through `dotnet run`, or installations in read-only system directories, may need to be updated manually.

## Community mods and safety

Community projects are listed through the approved sources configuration. Review a mod's source and author before installing it: mods can execute code on your computer.

Downloads are checked against their published SHA-256 checksums. The launcher avoids changing game files while the game is running. Back up your saves before installing or removing mod support.

## Language

The launcher currently includes the languages provided by its language resources. Mod descriptions and settings use the available translation supplied by each mod, with English text as the fallback.

## What the launcher changes

| Location | Purpose |
|---|---|
| `AITycoon/Binaries/Win64` | UE4SS and DCT ModKit files |
| `DCTMods` | Installed mods, load order, code-patch permissions, and profiles |
| User documents directory / `ModRack Launcher` | Backups, removed mods, and recovery copies |
| XDG data directory / `ModRack Launcher` | Launcher settings and downloaded files |

The exact user-data locations follow the Linux desktop environment's XDG directory settings.

## GitHub Actions releases

- `.github/workflows/linux-ci.yml` builds the Linux application on pushes and pull requests to `main`.
- `.github/workflows/linux-release.yml` builds and publishes a GitHub Release when a semantic version tag such as `v1.0.2` is pushed.
- The release workflow uploads `ModRack-Launcher-linux-x64.tar.gz` and its `.sha256` sidecar.

To publish a release:

```bash
git tag v1.0.2
git push origin v1.0.2
```

GitHub Actions then builds the Linux package and creates the release.

## License

[MIT](LICENSE). Third-party component notices are available in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
