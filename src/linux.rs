//! What win.rs asks Windows, answered by Linux. The game itself is the Windows version and runs in Proton.
use crate::game::STEAM_APP_ID;
use regex::Regex;
use std::fs;
use std::io;
use std::path::{Path, PathBuf};
use std::process::{Command, Stdio};
use std::time::SystemTime;

/// Wine takes its own dwmapi.dll without this, and UE4SS never starts.
pub const LAUNCH_OPTION: &str = r#"WINEDLLOVERRIDES="dwmapi=n,b" %command%"#;

fn answer(program: &str, args: &[&str]) -> Option<String> {
    let out = Command::new(program).args(args).stderr(Stdio::null()).output().ok().filter(|o| o.status.success())?;
    Some(String::from_utf8_lossy(&out.stdout).trim().to_string()).filter(|s| !s.is_empty())
}

// Programs -----------------------------------------------------------------------------

/// How a program was started. Wine puts the Windows path there, such as Z:\home\me\game.exe.
fn started_as(id: u32) -> Option<String> {
    let all = fs::read(format!("/proc/{id}/cmdline")).ok()?;
    Some(String::from_utf8_lossy(all.split(|b| *b == 0).next()?).into_owned())
}

pub fn process_ids(exe: &str) -> impl Iterator<Item = u32> {
    let all = fs::read_dir("/proc").into_iter().flatten().flatten().filter_map(|e| e.file_name().to_str()?.parse().ok());
    all.filter(move |id| started_as(*id).is_some_and(|p| p.rsplit(['/', '\\']).next().is_some_and(|n| n.eq_ignore_ascii_case(exe))))
}

pub fn process_path(id: u32) -> Option<PathBuf> {
    let path = started_as(id)?.replace('\\', "/");
    Some(path.strip_prefix("Z:").or(path.strip_prefix("z:")).unwrap_or(&path).into())
}

/// None if another launcher holds it already.
pub fn only_one(name: &str) -> Option<fs::File> {
    let dir = std::env::var_os("XDG_RUNTIME_DIR").map_or_else(std::env::temp_dir, PathBuf::from);
    let file = fs::File::create(dir.join(format!("{name}.lock"))).ok()?;
    file.try_lock().ok().map(|_| file)
}

/// Opens a folder, a web page or a steam:// address with the program the desktop uses for it.
pub fn open(target: impl AsRef<std::ffi::OsStr>) -> io::Result<()> {
    let mut p = Command::new("xdg-open").arg(target).stdin(Stdio::null()).stdout(Stdio::null()).stderr(Stdio::null()).spawn()?;
    std::thread::spawn(move || p.wait());
    Ok(())
}

/// Wayland lets no program bring another window to the front, so the second start says why it ends.
pub fn show_window(_: &str) {
    crate::ui::message(&crate::lang::t("The launcher is already open."), false);
}

// Folders and settings of the desktop -------------------------------------------------------

pub fn user_profile() -> PathBuf {
    std::env::home_dir().unwrap_or_else(std::env::temp_dir)
}
pub fn documents() -> PathBuf {
    answer("xdg-user-dir", &["DOCUMENTS"]).map_or_else(|| user_profile().join("Documents"), PathBuf::from)
}
pub fn local_app_data() -> PathBuf {
    std::env::var_os("XDG_DATA_HOME").filter(|d| !d.is_empty()).map_or_else(|| user_profile().join(".local/share"), PathBuf::from)
}

/// ureq reads the usual variables such as https_proxy itself.
pub fn proxy() -> Option<String> {
    None
}

pub fn system() -> String {
    let release = fs::read_to_string("/etc/os-release").unwrap_or_default();
    let name = release.lines().find_map(|l| l.strip_prefix("PRETTY_NAME=")).unwrap_or("Linux").trim_matches('"').to_string();
    format!("{name}, kernel {}", fs::read_to_string("/proc/sys/kernel/osrelease").unwrap_or_default().trim())
}

/// The language of the desktop, such as "de".
pub fn language() -> String {
    let set = ["LC_ALL", "LC_MESSAGES", "LANG"].iter().find_map(|v| std::env::var(v).ok().filter(|v| !v.is_empty())).unwrap_or_default();
    let code = set.split(['_', '.', '@']).next().unwrap_or("").to_lowercase();
    if code.is_empty() || code == "c" || code == "posix" { "en".into() } else { code }
}

/// How a language writes decimals and thousands. Linux has no answer without its locale files, so the launcher's own languages are here.
pub fn separators(locale: &str) -> (String, String) {
    let (decimal, thousand) = if locale == "de" { (",", ".") } else { (".", ",") };
    (decimal.into(), thousand.into())
}

/// The picture is for Windows. The launcher's languages each use only one.
pub fn date(locale: &str, _: &str, d: chrono::NaiveDate) -> String {
    use chrono::Datelike;
    const DE: [&str; 12] = ["Januar", "Februar", "März", "April", "Mai", "Juni", "Juli", "August", "September", "Oktober", "November", "Dezember"];
    match locale {
        "de" => format!("{}. {} {}", d.day(), DE[d.month0() as usize], d.year()),
        "ja" => format!("{}年{}月{}日", d.year(), d.month(), d.day()),
        _ => d.format("%-d %B %Y").to_string(),
    }
}

/// The file of a font and its place in it, for a fontconfig pattern.
pub fn font(pattern: &str) -> Option<(PathBuf, u32)> {
    let found = answer("fc-match", &["-f", "%{index} %{file}", pattern])?;
    let (index, file) = found.split_once(' ')?;
    Some((file.into(), index.parse::<u32>().ok()? & 0xffff))
}

/// Linux gives every new folder a new creation time by itself, and lets no one change it.
pub fn set_created(_: &Path, _: SystemTime) -> io::Result<()> {
    Ok(())
}

// Steam and Proton ---------------------------------------------------------------------------

/// Where Steam may be: from the distribution, or as a Flatpak.
pub fn steam_folders() -> Vec<PathBuf> {
    let home = user_profile();
    let mut all = vec![];
    for dir in [home.join(".steam/steam"), local_app_data().join("Steam"), home.join(".var/app/com.valvesoftware.Steam/.local/share/Steam")] {
        // The first is mostly a link to the second.
        if let Ok(dir) = dir.canonicalize() && !all.contains(&dir) {
            all.push(dir);
        }
    }
    all
}

/// The saves are in the Windows folders that Proton made for the game, next to "common".
pub fn proton_saves(game: &Path) -> Option<PathBuf> {
    let user = game.parent()?.parent()?.join("compatdata").join(STEAM_APP_ID).join("pfx/drive_c/users/steamuser");
    Some(user.join("AppData/Local/AITycoon/Saved/SaveGames"))
}

/// True if no Steam account on this PC starts the game with LAUNCH_OPTION.
pub fn launch_option_missing(steam: &[PathBuf]) -> bool {
    let accounts = steam.iter().flat_map(|s| crate::common::dirs(&s.join("userdata")).unwrap_or_default());
    !accounts.filter_map(|a| crate::common::read_text(&a.join("config/localconfig.vdf")).ok()).any(|text| has_launch_option(&text))
}

fn has_launch_option(config: &str) -> bool {
    // The id stands in more than one place, and only the block with the start options counts.
    let game = Regex::new(&format!(r#""{STEAM_APP_ID}"\s*\{{"#)).unwrap();
    let option = Regex::new(r#"^\s*"LaunchOptions"\s+"((?:[^"\\]|\\.)*)""#).unwrap();
    game.find_iter(config).any(|m| {
        let mut depth = 1;
        for line in config[m.end()..].lines() {
            match line.trim() {
                "{" => depth += 1,
                "}" => depth -= 1,
                _ => {}
            }
            if depth == 0 {
                return false;
            }
            if let Some(o) = option.captures(line).filter(|_| depth == 1) {
                let set = o[1].to_lowercase();
                return set.contains("winedlloverrides") && set.contains("dwmapi") && set.contains("%command%");
            }
        }
        false
    })
}


#[derive(Clone, Debug)]
pub struct ProtonCheck {
    pub name: &'static str,
    pub ok: bool,
    pub detail: String,
}

pub fn proton_diagnostics() -> Vec<ProtonCheck> {
    let steam = steam_folders();
    let steam_ok = !steam.is_empty();
    let game = crate::game::Game::find();
    let game_ok = game.as_ref().is_some_and(|p| crate::game::Game::is_game(p));
    let prefix = game.as_ref().and_then(|g| g.parent()?.parent()).map(|apps| apps.join("compatdata").join(STEAM_APP_ID).join("pfx"));
    let prefix_ok = prefix.as_ref().is_some_and(|p| p.join("drive_c").is_dir());
    let ue4ss_ok = game.as_ref().is_some_and(|g| g.join("AITycoon/Binaries/Win64/ue4ss").is_dir());
    let modkit_ok = game.as_ref().is_some_and(|g| g.join("AITycoon/Binaries/Win64/ue4ss/Mods/DCTModKit").is_dir());
    let launch_ok = !launch_option_missing(&steam);
    vec![
        ProtonCheck { name: "Steam installation", ok: steam_ok, detail: if steam_ok { steam.first().unwrap().display().to_string() } else { crate::lang::t("Steam installation was not found.") } },
        ProtonCheck { name: "DataCenter Tycoon", ok: game_ok, detail: game.as_ref().map(|p| p.display().to_string()).unwrap_or_else(|| crate::lang::t("Game directory was not found in Steam libraries.")) },
        ProtonCheck { name: "Proton prefix", ok: prefix_ok, detail: prefix.map(|p| p.display().to_string()).unwrap_or_else(|| crate::lang::t("The game's Proton prefix was not found.")) },
        ProtonCheck { name: "UE4SS", ok: ue4ss_ok, detail: if ue4ss_ok { crate::lang::t("UE4SS folder found.") } else { crate::lang::t("UE4SS installation was not found.") } },
        ProtonCheck { name: "DCT ModKit", ok: modkit_ok, detail: if modkit_ok { crate::lang::t("DCT ModKit folder found.") } else { crate::lang::t("DCT ModKit installation was not found.") } },
        ProtonCheck { name: "Steam launch option", ok: launch_ok, detail: if launch_ok { crate::lang::t("Required launch option is present.") } else { crate::lang::tf("Add this in Steam Properties → Launch Options: {0}", &[&LAUNCH_OPTION]) } },
    ]
}

pub fn proton_diagnostics_healthy() -> bool {
    proton_diagnostics().iter().all(|c| c.ok)
}

pub fn save_proton_diagnostics_state(healthy: bool) {
    let root = std::env::var_os("XDG_CONFIG_HOME").map(PathBuf::from)
        .unwrap_or_else(|| user_profile().join(".config"));
    let file = root.join("modrack-launcher").join("proton-diagnostics-ok");
    if healthy {
        if let Some(parent) = file.parent() { let _ = fs::create_dir_all(parent); }
        let _ = fs::write(file, b"ok");
    } else {
        let _ = fs::remove_file(file);
    }
}
