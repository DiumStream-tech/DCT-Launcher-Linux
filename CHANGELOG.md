# Changelog

## 1.0.4

### Proton launch reminder
- The Steam/Proton launch-command confirmation is now shown only until the player confirms it.
- The confirmation is saved locally and remains valid across launcher restarts.
- The reminder is shown again after a launcher update, because the saved confirmation is tied to the launcher version.
- Steam settings are still never read or modified automatically.

## 1.0.3

### Advanced mod update management
- Added a selectable update list so you can update only chosen mods or update all available mods.
- Added a persistent history of successful updates, downgrades and rollbacks, including old/new versions, date and source.
- Added per-mod controls to pause update notifications or ignore one exact release; newer releases are still offered.
- Added in-app notifications when a newer mod release is detected while the launcher is open. Mod updates remain manual and are never installed in the background.
- Kept the Linux-only update controls in `src/LinuxApp/Web/` and the update data manager in `src/LinuxApp/Updates/`; the shared Windows frontend and Core sources stay untouched.

### Steam / Proton launch reminder
- Added a permanent, localized Linux/Proton information note below the Play button. It displays `WINEDLLOVERRIDES="dwmapi=n,b" %command%` and the Steam Launch Options path.
- The Play button continues to launch the game directly through Steam; no confirmation dialog or clipboard step is required.
- The launcher does not read, edit, or automatically change Steam configuration; players add the option themselves.

### Languages
- Added the French (`fr`) translation and a Linux-specific German (`de`) override in `src/CoreLinux/lang/`; the original Windows German resource in `src/Core/lang/` remains unchanged.
- Kept the English, German, and French UI keys synchronized, including the advanced update manager and the inline Proton reminder.

### Linux updates
- Embedded Linux-only German and French locale resources in `DctLauncher.CoreLinux.dll`; both ship inside the regular Linux application package.
- Kept the existing Linux self-updater and its download, checksum verification, staging, replacement, backup and rollback flow unchanged. The translation is delivered as part of the normal application update.

### Linux desktop icon
- Fixed the generic Linux window/taskbar icon by using a Linux PNG derived from `src/App/app.ico`.
- Set the GLib application ID to `modrack-launcher` before GTK initialization and register a matching per-user `modrack-launcher.desktop` entry plus hicolor icon sizes.
- Added `StartupWMClass` for X11 desktop matching; no administrator privileges or Windows source changes are required.


## 1.0.2

### Linux Porting
- Organized Linux-specific code into dedicated folders by responsibility.
- Kept the original `src/App/` and `src/Core/` files untouched for easier synchronization with the Windows project.
- Continued using the shared frontend directly from `src/App/ui/`, without duplicating it in `src/LinuxApp/`.
- Grouped unchanged Core source files under `Shared/` in the Linux project view.

### Auto-Updater
- Separated the Linux self-update installer into its own `LinuxUpdater` class.
- Kept Linux update staging, SHA-256-verified package installation, backup, rollback, and restart behavior separate from general desktop integration.

### Build
- Updated the Linux application project version to 1.0.2.
- Updated the project documentation and release instructions for the new structure.

## 1.0.1

- **Linux support (Beta):** added a Linux version of ModRack Launcher. The Linux port is currently in Beta; some features and compatibility may vary depending on the Linux distribution, desktop environment and Proton setup.
- **Changelog** opens a window with what changed in every version of a mod, with the date and an Experimental or Installed mark. Before, the versions were squeezed into the side panel
- The launcher, the DCT ModKit and the mods now live in the GitHub organization **ModworksDCT**. The launcher looks there first, and the links in the app and the README point there

## 1.0.0

- **New name and look:** the launcher is now the **ModRack Launcher**, with a new design where your mods sit in a rack, slot by slot. New icon and the Sofia Sans fonts
- The file is now `ModRack-Launcher.exe`, and the folders in Documents and `%LOCALAPPDATA%` are now called `ModRack Launcher`. The update renames them for you, with everything in them. A shortcut to the old file has to be made again
- **Changes wait until you apply them:** turning mods on or off and changing their order collects in a bar at the top. **Apply changes** does all of it at once, with one backup if needed. **Discard** forgets it
- **Share code** turns a profile into a code with its mods, order and settings. **Add a code** makes a new profile from it and offers to install mods you don't have yet
- Mods that list other mods under `requires` bring them along. You see which ones before anything is installed
- **Get mods** shows how often each mod was downloaded and sorts by downloads, newest or name. If the author writes `Game build: 27393617` in the release text, you see whether the mod was tested with your game build
- **Back up saves every day you play** (on by default) and **Close the launcher when the game starts** (off by default) under Settings
- Backups show which saves they hold
- **Make mods** is gone. Finding game values is now in the game with DCT ModKit 0.6.1 (Ctrl+F6). **Watch the log** is now under Settings

## 0.10.2 (pre-release)

- Mods and the DCT ModKit can also come from the GitHub account **ModworksDCT**. They count as MajinBarx's own mods, not as community mods. Downloads from any other account are still refused, and every download still needs a matching checksum
- If a repo of MajinBarx moves to ModworksDCT, the launcher finds its mod list and releases there

## 0.10.1 (pre-release)

- **Mods with new buildables** (DCT ModKit 0.6.0): before such a mod goes off, is removed or a profile switch turns it off, the launcher warns you and backs up your saves. Without the mod, a save loses the placed buildables and their cables
- An update that brings new code patches keeps a mod with buildables on, like a mod with new parts. Only the patches wait for your permission
- While an AI assistant uses the DCT ModKit (`dctmk_mcp.exe`), **Update ModKit**, **Repair**, **Remove mod support** and **Remove everything** stop with a clear message and change nothing. Before, they failed with "access denied", and removing mod support could leave half a ModKit behind
- **Check this mod** checks `buildables/*.json` with the rules of the ModKit: ids, numbers, the picture and the 3D model with its `.mtl` file

## 0.10.0 (pre-release)

- **Profiles:** keep several sets of mods, for example "Solo" and "Co-op", and switch between them under **My mods**. A profile remembers which mods are on, their order and their settings. Your saves are the same in all profiles
- A new profile starts as a copy of your current mods or with all mods off
- If a switch turns off a mod with new hardware parts, the launcher warns you and backs up your saves first
- Switching never allows code patches. A mod that needs your permission again stays off until you give it
- Helper scripts that a mod brings in its `tools` folder are no longer copied into the game. Nothing in the game uses them

## 0.9.0 (pre-release)

- **How the last game went:** after you close the game, the launcher shows which mods reported errors and whether the game crashed. **Copy report** puts your mod list, the versions and the errors into a text for the mod's author, without your user name
- **What's new:** before you update a mod, you see what its author wrote about the changes
- **Go back:** if an update causes trouble, one click brings back the version you had before, with its settings
- **Remove everything** under Settings takes all mods, the DCT ModKit and UE4SS out of the game in one step. Your saves are backed up, and one click brings everything back
- Mods from MajinBarx's other GitHub projects are no longer shown as community mods
- The **Experimental** badge stays visible next to **Installed**, **New version** and **Community**

## 0.8.1 (pre-release)

- GitHub only answers 60 requests per hour. When they are used up, the launcher now says so and names the time when it works again, instead of blaming your connection
- **Look for new mods** uses fewer requests: a list that was loaded in the last two minutes is not loaded again
- **Look for new mods** no longer says that the list is up to date when GitHub did not answer

## 0.8.0 (pre-release)

- Ready for new hardware parts (DCT ModKit 0.3.0). Without their mod, such parts turn into normal parts in your save. Before you turn off or remove a mod with new parts, the launcher now explains this and backs up your saves
- Updating a mod with new parts keeps it on. If it also changes game code, only the code patches wait for your permission
- **Check this mod** finds mistakes in `parts/*.json`

## 0.7.2 (pre-release)

- A mod that was copied into the folder by hand and whose code patches are not allowed was shown as off, although the rest of it runs in the game. It is now shown as **Runs without code patches**, and you can allow the patches or turn the mod off completely

## 0.7.1 (pre-release)

- Fixed: a comment after a mod id in `code_patches.txt` made the launcher show the mod as not allowed, and updating the mod did not ask for permission again
- Fixed: **Watch the log** hid all but the first line of longer messages from mods

## 0.7.0 (pre-release)

- New, clearer layout: the menu and **Play** are on the left, and mods are shown as a list in load order instead of large cards
- Choose a mod to see its description, settings and load order next to the list. Mod settings are saved as soon as you change them
- Search and filters under **My mods** and **Get mods**, and **Update all** when several mods have an update
- Mods can also be moved down in the load order
- Repairing and removing mod support is now under **Settings**

## 0.6.0 (pre-release)

- Mod descriptions can be shown in the player's language. Modders add a line such as `DE: ...` to the release text and `descriptions` to `mod.json`. Without them, the English text is shown as before
- **Check this mod** finds mistakes in `descriptions`

## 0.5.0 (pre-release)

- New **Settings** tab: language, game folder, backup folder and a button that checks for launcher updates
- The launcher is available in German, including error messages and Windows dialogs. It starts in the language of Windows, and you can choose another one
- Mod settings use the same language, if the mod has texts in it

## 0.4.0 (pre-release)

- The launcher tells you when a new version is available. **Update launcher** downloads it, checks the checksum, replaces the old file and starts again. Nothing is updated without your click

## 0.3.0 (pre-release)

- **Settings:** mods can describe their settings in `mod.json` (type, default, limits, texts in several languages). The launcher shows them under **Settings** on the mod's card
- Only allowed values can be saved. Settings a mod does not describe stay hidden and untouched, and comments in `config.json` are kept
- **Check this mod** finds mistakes in the settings list. New Lua mods start with an example

## 0.2.0 (pre-release)

- **Get mods** also shows community mods from the approved projects in DCT-Mods (`sources.json`). New projects appear without a launcher update
- Every mod shows its author. Before you install a community mod, the launcher tells you who made it
- A download that contains a different mod than the one you chose is refused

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

### Linux window icon
- Bundled `src/App/app.ico` in the Linux application output and configured the Photino window to use it.
