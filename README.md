# ModRack Launcher for Linux

An unofficial Linux launcher for **DataCenter Tycoon**. Install and manage UE4SS, the DCT ModKit, and game mods through a graphical interface.

This is an independent community project based on [ModworksDCT/DCT-Launcher](https://github.com/ModworksDCT/DCT-Launcher). It is not affiliated with or endorsed by the original developers.

This repository is a Linux port of the Windows launcher. It is kept in sync with updates to the original Windows project, with Linux-specific adaptations maintained in this repository.

## Authorization

This Linux fork is maintained and updated with the explicit permission of MajinBarx, the original ModRack Launcher author. This permission specifically covers the maintenance and continued development of the Linux version.

The authorization was given directly by MajinBarx in the project's community Discord. The message below is included as a record of that permission.

![Permission from MajinBarx to maintain and update the Linux fork](docs/images/majinbarx-linux-fork-permission.webp)

The original project's licensing terms and restrictions remain applicable. This permission does not grant permission to redistribute the source code or launcher outside GitHub forks, or to reuse it in other projects, without written permission from MajinBarx.

**Original project:** [ModworksDCT/DCT-Launcher](https://github.com/ModworksDCT/DCT-Launcher)

## Features

- Detects DataCenter Tycoon in supported Steam libraries, including native and Flatpak Steam.
- Installs, repairs, and removes UE4SS and the DCT ModKit.
- Installs and updates mods from supported sources or ZIP archives.
- Enables, disables, reorders, and manages mod dependencies.
- Supports multiple mod profiles and save backups.
- Displays mod and DCT ModKit logs and creates diagnostic reports.
- Supports mod settings and reverting to previous mod versions.
- Offers selective mod updates, update-all, update history, and per-mod notification preferences.
- Checks for launcher updates and verifies downloaded packages before installation.

## Compatibility

- 64-bit Linux on x86-64 / AMD64 (`linux-x64`).
- A graphical desktop session is required.
- Steam version of DataCenter Tycoon is required.
- Steam must run the game through Proton.
- ARM / ARM64 and headless systems are not supported.

Debian/Ubuntu, Fedora/Bazzite, and Arch-based distributions are intended targets. Compatibility can vary with distribution versions, desktop environments, and available system libraries; not every configuration has been individually tested.

## Requirements

- .NET 10 runtime.
- GTK 3 runtime libraries.
- WebKitGTK 4.1 runtime libraries.
- A working Linux desktop session.

Install the runtime libraries using your distribution's package manager. On Ubuntu releases that provide these package names:

```bash
sudo apt update
sudo apt install libgtk-3-0 libwebkit2gtk-4.1-0 zenity xdg-utils
```

On Fedora, package names are typically:

```bash
sudo dnf install gtk3 webkit2gtk4.1 zenity xdg-utils
```

Install the .NET 10 runtime by following Microsoft's [official Linux instructions](https://learn.microsoft.com/dotnet/core/install/linux). Package names and availability may differ on other distributions. Bazzite users should use a method compatible with its image-based system.

## Download and launch

Download the latest Linux x64 package from [GitHub Releases](https://github.com/DiumStream-tech/DCT-Launcher-Linux/releases).

The release provides a portable `ModRack-Launcher-linux-x64.tar.gz` archive and its `.sha256` checksum. It is not a `.deb` or `.rpm` installer.

```bash
mkdir -p "$HOME/Applications/ModRack"
tar -xzf ModRack-Launcher-linux-x64.tar.gz -C "$HOME/Applications/ModRack"
cd "$HOME/Applications/ModRack"
chmod +x ModRack-Launcher
./ModRack-Launcher
```

Verify the downloaded archive before extracting it:

```bash
sha256sum -c ModRack-Launcher-linux-x64.tar.gz.sha256
```

The launcher needs write access to its installation directory to install self-updates. If it is installed in a read-only location, update it manually.

## Steam and Proton

**Required launch option for mods on Linux:**

```text
WINEDLLOVERRIDES="dwmapi=n,b" %command%
```

Add this manually in **Steam → Library → DataCenter Tycoon → Properties → General → Launch Options**. The launcher displays this reminder below the Play button. It does not read or modify Steam configuration, and Play continues to launch the game through Steam.

UE4SS and DCT ModKit compatibility can vary between Proton versions. Back up your saves before changing mod support.

## Updates

The launcher checks this repository for Linux launcher releases. It verifies downloaded packages using SHA-256 before staging and installing them. Self-updates require a writable installation directory.

Mod updates remain manual. You can update selected mods or all notified mods, pause notifications for a mod, or ignore a specific release. A newer release can trigger a new notification. Successful updates and rollbacks are recorded in the local update history.

## Languages

The interface includes **English, French, and German**. Automatic language selection follows the desktop system language when a matching translation is available; otherwise, English is used. You can also select a language in **Settings**.

## Community mods and safety

Community mods may execute code on your computer. Review the source and author before installing a mod. Downloads are checked against published SHA-256 checksums. The launcher avoids changing game files while the game is running. Keep backups of your saves.

## Build from source

Requires the .NET 10 SDK and the Linux desktop development dependencies.

```bash
chmod +x build.sh
./build.sh
```

The executable is created at `publish/linux-x64/ModRack-Launcher`.

To create a release archive and checksum locally:

```bash
./build.sh --package
```

The package is written to `dist/`.

## License

The original ModRack Launcher project is distributed under its updated license. The original project's licensing terms and restrictions apply to this Linux fork, alongside the explicit permission granted by MajinBarx to maintain and update the Linux version.

See the [original project's license](https://github.com/ModworksDCT/DCT-Launcher/blob/main/LICENSE) for the applicable terms. Third-party component notices are available in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
