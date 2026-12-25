//! Installs, repairs and removes UE4SS and the DCT ModKit.
use crate::backups::Backups;
use crate::common::*;
use crate::game::Game;
use crate::lang::{t, tf};
use crate::mods::{Zip, damaged, extract, is_folder, open_zip, safe_path};
use crate::releases::{Releases, UE4SS_DLL_SHA, ue4ss};
use regex::Regex;
use std::collections::HashSet;
use std::fs;
use std::path::{Path, PathBuf};
use std::sync::Arc;

#[derive(Clone, Copy, Debug, PartialEq, Default)]
pub enum State {
    Ok,
    #[default]
    Missing,
    /// Something we don't replace.
    Other,
}

#[derive(Clone, Debug, Default)]
pub struct Part {
    pub state: State,
    pub version: String,
}

fn part(state: State, version: impl Into<String>) -> Res<Part> {
    Ok(Part { state, version: version.into() })
}

/// The list of UE4SS files this launcher installed.
pub fn manifest_of(env: &Env) -> PathBuf {
    env.data_dir.join("ue4ss-files.txt")
}

pub fn ue4ss_state(g: &Game) -> Res<Part> {
    let dll = g.ue4ss().join("UE4SS.dll");
    let loader = g.win64().join("dwmapi.dll").is_file();
    if dll.is_file() {
        if !loader {
            return part(State::Missing, "");
        }
        if sha256(&dll)? == UE4SS_DLL_SHA {
            return part(State::Ok, ue4ss().version);
        }
        let v = log_version(g).unwrap_or_default();
        let old = !v.is_empty() && compare_versions(&v, "4.0.0").is_lt();
        return part(if old { State::Other } else { State::Ok }, v);
    }
    // UE4SS 3.x keeps its files directly in Win64.
    if g.win64().join("UE4SS.dll").is_file() {
        return part(State::Other, "3.x");
    }
    part(if loader { State::Other } else { State::Missing }, "")
}

fn log_version(g: &Game) -> Option<String> {
    let version = Regex::new(r"UE4SS - v(\d+\.\d+\.\d+)").unwrap();
    read_lines(&g.log()).ok()?.iter().take(10).find_map(|l| Some(version.captures(l)?[1].to_string()))
}

pub fn modkit_state(g: &Game) -> Res<Part> {
    let scripts = g.modkit().join("Scripts");
    let api = scripts.join("dctmk").join("api.lua");
    if !api.is_file() || !scripts.join("main.lua").is_file() {
        return part(State::Missing, "");
    }
    let version = Regex::new(r#"VERSION\s*=\s*"([^"]+)""#).unwrap();
    part(State::Ok, version.captures(&read_text(&api)?).map_or("", |m| m.get(1).unwrap().as_str()))
}

#[derive(Clone)]
pub struct Installer {
    pub env: Arc<Env>,
    pub releases: Arc<Releases>,
    pub backups: Backups,
}

const KIT_PREFIX: &str = "ue4ss/Mods/DCTModKit/";

/// Runs work for every ModKit file in the ZIP, with its path inside the ModKit folder.
fn kit_files(zip: &mut Zip, mut work: impl FnMut(&mut zip::read::ZipFile<'_, std::io::BufReader<fs::File>>, &str) -> Res<()>) -> Res<()> {
    for i in 0..zip.len() {
        let mut e = zip.by_index(i).map_err(damaged)?;
        let name = e.name().map_err(damaged)?.into_owned();
        if let Some(inner) = name.strip_prefix(KIT_PREFIX).filter(|n| !is_folder(n) && !n.is_empty()) {
            work(&mut e, inner)?;
        }
    }
    Ok(())
}

impl Installer {
    /// Runs the whole setup. Also used to repair and to update.
    pub fn install(&self, g: &Game, step: &dyn Fn(i32)) -> Res<()> {
        self.env.require_modkit_free(g)?;
        let ue = ue4ss_state(g)?;
        if ue.state == State::Other {
            return user(if ue.version.is_empty() {
                t("Another tool already uses dwmapi.dll in the game folder. Remove it first, then try again. Nothing was changed.")
            } else {
                tf("UE4SS {0} is installed, but the DCT ModKit needs 4.0.0 or newer. Remove the old version first. Nothing was changed.", &[&ue.version])
            });
        }

        step(0);
        self.backups.create("Before installing mod support")?;

        step(1);
        if ue.state == State::Missing {
            let zip = self.releases.download(&ue4ss())?;
            self.env.require_game_closed()?;
            self.unpack(&zip, &g.win64())?;
        }

        step(2);
        let Some(kit) = self.releases.modkit(false)? else {
            return user(t("No ModKit release was found on GitHub. Try again later."));
        };
        let installed = modkit_state(g)?;
        let kit_zip = self.releases.download(&kit)?;
        self.env.require_modkit_free(g)?;
        // A newer, self-built ModKit stays.
        let keep = installed.state == State::Ok && compare_versions(&installed.version, &kit.version).is_gt();
        if !keep {
            install_modkit(g, &kit_zip)?;
        }
        enable_in_mods_txt(&g.mods_txt())?;

        step(3);
        if ue4ss_state(g)?.state != State::Ok {
            return user(t("UE4SS is missing after the installation. An antivirus tool may have removed it."));
        }
        if !keep {
            kit_files(&mut open_zip(&kit_zip)?, |e, inner| {
                let f = g.modkit().join(inner);
                if f.metadata().is_ok_and(|m| m.len() == e.size()) {
                    return Ok(());
                }
                user(tf("{0} is missing after the installation. An antivirus tool may have removed it.", &[&name_of(&f)]))
            })?;
        }
        step(4);
        Ok(())
    }

    fn unpack(&self, zip_file: &Path, win64: &Path) -> Res<()> {
        let mut zip = open_zip(zip_file)?;
        let manifest = manifest_of(&self.env);
        // Files from an earlier installation still belong to the launcher.
        let mut written = if manifest.is_file() { read_lines(&manifest)? } else { vec![] };
        let done = (0..zip.len()).try_for_each(|i| {
            let mut e = zip.by_index(i).map_err(damaged)?;
            let name = e.name().map_err(damaged)?.into_owned();
            if is_folder(&name) {
                return Ok(());
            }
            let target = safe_path(win64, &name)?;
            let shown = target.display().to_string();
            // Keep settings the player may have changed after an earlier installation.
            if target.is_file() && !has_ending(&shown, ".dll") {
                return Ok(());
            }
            extract(&mut e, &target)?;
            written.retain(|l| !l.to_lowercase().ends_with(&format!(" {}", shown.to_lowercase())));
            written.push(format!("{} {shown}", sha256(&target)?));
            Ok(())
        });
        // Written even after a failure, so "Remove" knows what belongs to the launcher.
        write_text(&manifest, &join_lines(&written))?;
        done
    }

    /// Removes the ModKit, and UE4SS if this launcher installed it. Mods, their settings and files changed
    /// since the installation stay. Returns true if UE4SS was removed too.
    pub fn remove(&self, g: &Game) -> Res<bool> {
        self.env.require_modkit_free(g)?;
        if g.modkit().is_dir() {
            fs::remove_dir_all(g.modkit())?;
        }
        if g.mods_txt().is_file() {
            let lines = read_lines(&g.mods_txt())?;
            let kept: Vec<_> = lines.iter().filter(|l| !is_kit_line(l)).cloned().collect();
            if kept.len() != lines.len() {
                write_text(&g.mods_txt(), &join_lines(&kept))?;
            }
        }
        let manifest = manifest_of(&self.env);
        if !manifest.is_file() {
            return Ok(false);
        }
        let lines = read_lines(&manifest)?;
        let entries: Vec<(&str, PathBuf)> = lines.iter().filter_map(|l| Some((l.get(..64)?, full(Path::new(l.get(65..).filter(|f| !f.is_empty())?)))))
            .filter(|(_, f)| is_inside(f, &g.win64())).collect();
        if entries.is_empty() {
            return Ok(false); // it was installed into another copy of the game
        }
        // Other Lua mods still need UE4SS.
        let key = |f: &Path| full(f).to_string_lossy().to_lowercase();
        let own: HashSet<_> = entries.iter().map(|(_, f)| key(f)).collect();
        if files(&g.lua_mods())?.iter().any(|f| has_ending(&name_of(f), ".lua") && !own.contains(&key(f))) {
            return Ok(false);
        }
        for (sha, f) in &entries {
            if f.is_file() && (has_ending(&name_of(f), ".dll") || name_of(f) == "mods.txt" || sha256(f)? == *sha) {
                fs::remove_file(f)?;
            }
        }
        delete(&g.log())?;
        if g.ue4ss().is_dir() {
            // From the inside out. Only empty folders can go.
            for d in walk(&g.ue4ss())?.into_iter().rev().filter(|p| p.is_dir()).chain([g.ue4ss()]) {
                if fs::read_dir(&d)?.next().is_none() {
                    fs::remove_dir(&d)?;
                }
            }
        }
        delete(&manifest)?;
        Ok(true)
    }
}

fn install_modkit(g: &Game, zip_file: &Path) -> Res<()> {
    // Outside of Mods, so UE4SS never sees a half-finished copy.
    let staging = unique_dir(&g.ue4ss(), "_new-DCTModKit");
    let done = (|| {
        kit_files(&mut open_zip(zip_file)?, |e, inner| Ok(extract(e, &safe_path(&staging, inner)?).map(drop)?))?;
        if !staging.join("Scripts").join("main.lua").is_file() {
            return user(t("The ModKit download has an unexpected layout."));
        }
        fs::create_dir_all(g.lua_mods())?;
        Ok(swap_dir(&staging, &g.modkit())?)
    })();
    if staging.is_dir() {
        _ = fs::remove_dir_all(&staging);
    }
    done?;
    // The examples in the download change prices and bind keys, so players don't get them.
    Ok(fs::create_dir_all(g.mods())?)
}

fn is_kit_line(line: &str) -> bool {
    line.trim_start().strip_prefix("DCTModKit").is_some_and(|l| l.trim_start().starts_with(':'))
}

pub fn enable_in_mods_txt(file: &Path) -> Res<()> {
    if !file.is_file() {
        return Ok(()); // enabled.txt inside the ModKit is enough then
    }
    const ON: &str = "DCTModKit : 1";
    let mut lines = read_lines(file)?;
    match lines.iter().position(|l| is_kit_line(l)) {
        Some(own) if lines[own].split(':').nth(1).is_some_and(|v| v.trim() == "1") => return Ok(()),
        Some(own) => lines[own] = ON.into(),
        None => {
            // UE4SS wants its "Keybinds" entry, with its comment, to stay last.
            let last = Regex::new(r"^\s*(;\s*Built-in keybinds|Keybinds\s*:)").unwrap();
            lines.insert(lines.iter().position(|l| last.is_match(l)).unwrap_or(lines.len()), ON.into());
        }
    }
    Ok(write_text(file, &join_lines(&lines))?)
}
