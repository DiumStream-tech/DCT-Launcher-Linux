# ModRack Launcher for Linux

An unofficial, independent Linux launcher for **DataCenter Tycoon**. It helps install and manage UE4SS, the DCT ModKit, and game mods.

This project is an independent community fork of [ModworksDCT/DCT-Launcher](https://github.com/ModworksDCT/DCT-Launcher). It has its own Linux-focused development and release schedule and is not affiliated with or endorsed by the original project's developers.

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

## Download

Download the latest Linux x64 release from the [GitHub Releases page](https://github.com/DiumStream-tech/DCT-Launcher-Linux/releases).

The release contains:

- `ModRack-Launcher-linux-x64.tar.gz` — Linux x64 application package.
- `ModRack-Launcher-linux-x64.tar.gz.sha256` — SHA-256 checksum for the package.

Extract the archive into a directory owned by your user, then launch `ModRack-Launcher`. The application needs write access to its installation directory to install self-updates.

## Requirements

- 64-bit Linux.
- .NET 10 runtime.
- GTK 3 and WebKitGTK 4.1 runtime libraries.
- Steam version of DataCenter Tycoon.
- Steam with Proton configured for the game.

### Bazzite

Install the build and runtime dependencies:

```bash
sudo rpm-ostree install dotnet-sdk-10.0 gtk3 webkit2gtk4.1 zenity wl-clipboard xdg-utils
systemctl reboot
```

On KDE, `kdialog` can be used for desktop dialogs. For clipboard support under X11, install `xclip` or `xsel`.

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
- `.github/workflows/linux-release.yml` builds and publishes a GitHub Release when a semantic version tag such as `v1.0.1` is pushed.
- The release workflow uploads `ModRack-Launcher-linux-x64.tar.gz` and its `.sha256` sidecar.

To publish a release:

```bash
git tag v1.0.1
git push origin v1.0.1
```

GitHub Actions then builds the Linux package and creates the release.

## License

[MIT](LICENSE). Third-party component notices are available in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
