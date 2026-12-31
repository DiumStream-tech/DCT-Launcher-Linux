# ModRack Launcher for Linux

An unofficial Linux launcher for **DataCenter Tycoon**. Install and manage UE4SS, the DCT ModKit, and game mods through a graphical interface.

This is an independent community project based on [ModworksDCT/DCT-Launcher](https://github.com/ModworksDCT/DCT-Launcher). It is not affiliated with or endorsed by the original developers.

This repository holds the Linux version of the launcher. From version 1.1.0 on it is written in Rust and shares its code with the Windows launcher; the Linux parts are in `src/linux.rs` and `src/linux_updater.rs`.

**Status:** Linux release 1.2.0 includes the Steam Workshop features and ModUplink introduced by Windows Launcher 1.3.0. The Linux version numbers are independent from the Windows ones.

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
- Checks downloads against their SHA-256 checksums before installation.

## Compatibility

- 64-bit Linux on x86-64 / AMD64 (`linux-x64`).
- A graphical desktop session is required.
- Steam version of DataCenter Tycoon is required.
- Steam must run the game through Proton.
- ARM / ARM64 and headless systems are not supported.

Debian/Ubuntu, Fedora/Bazzite, and Arch-based distributions are intended targets. Compatibility can vary with distribution versions, desktop environments, and available system libraries; not every configuration has been individually tested.

## Requirements

- A working Linux desktop session with Wayland or X11 and OpenGL.
- `xdg-utils` to open folders, web pages and Steam.
- A desktop portal (`xdg-desktop-portal`) for the file dialogs, and `zenity` for message boxes. Most desktops bring both.

.NET, GTK and WebKitGTK are no longer needed.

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

## Steam and Proton

**Required launch option for mods on Linux:**

```text
WINEDLLOVERRIDES="dwmapi=n,b" %command%
```

Add this manually in **Steam → Library → DataCenter Tycoon → Properties → General → Launch Options**. The launcher shows this reminder until Steam has saved the option. It reads Steam's configuration for that and never changes it. Play launches the game through Steam.

UE4SS and DCT ModKit compatibility can vary between Proton versions. Back up your saves before changing mod support.

## Updates

The launcher does not update itself on Linux yet. Download new versions from [GitHub Releases](https://github.com/DiumStream-tech/DCT-Launcher-Linux/releases) and replace the old files.

The launcher shows new versions of mods, and installs them only when you choose so.

## Languages

The interface includes **English, French, German, and Japanese**. Automatic language selection follows the desktop system language when a matching translation is available; otherwise, English is used. You can also select a language in **Settings**.

## Community mods and safety

Community mods may execute code on your computer. Review the source and author before installing a mod. Downloads are checked against published SHA-256 checksums. The launcher avoids changing game files while the game is running. Keep backups of your saves.

## Build from source

Requires [Rust](https://rustup.rs), a C compiler, `make` and Perl.

```bash
chmod +x build.sh
./build.sh
```

The executable is created at `target/release/ModRack-Launcher`.

To create a release archive and checksum locally:

```bash
./build.sh --package
```

The package is written to `dist/`.

## License

The original ModRack Launcher project is distributed under its updated license. The original project's licensing terms and restrictions apply to this Linux fork, alongside the explicit permission granted by MajinBarx to maintain and update the Linux version.

See the [original project's license](https://github.com/ModworksDCT/DCT-Launcher/blob/main/LICENSE) for the applicable terms. Third-party component notices are available in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
