# Changelog

## 0.1.1 (pre-release)

- Fixed a possible crash at start, before the window appears
- Fixed "The requested resource is in use" when the app is reopened right after closing it
- `load_order.txt` keeps comments, blank lines and groups where they are
- ModKit pre-releases are no longer installed. Mods use a pre-release only if there is no finished version

## 0.1.0 (pre-release)

- Finds the game, installs, repairs and removes UE4SS and the DCT ModKit
- Installs mods from DCT-Mods or a ZIP, turns them on and off, changes their order
- Asks before a mod may change game code and backs up saves first
- Save backups and restore
- Tools for modders: templates, value search, checks, log, ZIP packing
