# Maintenance and updates

## Project structure

- `src/App/` and `src/Core/` are the upstream Windows source. Keep them synchronized with the original project and do not edit them for Linux compatibility.
- `src/LinuxApp/` contains the Linux application, WebView integration, desktop services and launcher updater.
- `src/CoreLinux/` contains Linux platform behavior and compiles the unchanged shared business logic directly from `src/Core/`.
- `src/LinuxBuild.props` is the single source for the .NET target framework, version and shared compiler settings.

## Updating the Windows upstream

1. Review the upstream changes and release notes.
2. Synchronize only `src/App/` and `src/Core/`.
3. Do not overwrite `src/LinuxApp/`, `src/CoreLinux/` or Linux locale overrides.
4. Review API changes used by `CoreLinux.csproj` and `Bridge.cs`.
5. Run the translation validator when locale files change.
6. Build and test the Linux application.

## Linux build

Run:

```bash
./build.sh
```

Create the release archive and SHA-256 file:

```bash
./build.sh --package
```

The build script recreates `publish/linux-x64/` from source. Build output folders must not be committed or included in source archives.

## Version and release

Change the version only in `src/LinuxBuild.props`. The Linux application and CoreLinux assembly inherit the same version.

Update `CHANGELOG.md`, build and test the Linux package, then publish the matching stable `vX.Y.Z` tag using the single Linux release workflow on `main`.

## Launcher self-update

The launcher update flow:

1. Reads the stable Linux release metadata from GitHub.
2. Downloads the Linux archive.
3. Verifies its SHA-256 digest before installation.
4. Validates archive paths and required application files.
5. Extracts into a temporary staging directory.
6. Keeps the current installation as a backup before swapping.
7. Starts the new launcher and checks that it remains running.
8. Restores the previous installation automatically if the new launcher fails during startup.

Keep the release asset name and checksum metadata aligned with `LinuxApp/Updater/LinuxUpdater.cs` and `CoreLinux/Releases/Releases.cs`.
