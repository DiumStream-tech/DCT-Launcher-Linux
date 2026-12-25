//! Several sets of mods to switch between: what is on, the load order and the settings. The mods themselves are
//! installed once. What is in the game now is always the active profile, so a profile is only written when
//! the player leaves it. Permissions are not part of a profile, so switching never allows anything.
//! DCTMods/profiles.json holds them all. The ModKit ignores this file, and "Remove everything" keeps it with the mods.
use crate::backups::Backups;
use crate::common::*;
use crate::lang::{t, tf};
use crate::mods::{LoadOrder, Mod, ModFolder, is_id, order_file, usable};
use crate::settings::read_config;
use flate2::{Compression, read::DeflateDecoder, write::DeflateEncoder};
use serde::{Deserialize, Serialize};
use serde_json::{Map, Value};
use std::collections::BTreeMap;
use std::io::{Read, Write};
use std::path::{Path, PathBuf};

#[derive(Clone, Debug, Serialize, Deserialize)]
struct ProfileMod {
    /// Its code patches were not allowed. It comes back like that, without a new question.
    #[serde(default)]
    waiting: bool,
    /// The text of its config.json, or None if it had none and used its default values.
    #[serde(default)]
    config: Option<String>,
    /// Was not installed when the player left the profile. Only its settings are kept.
    #[serde(default)]
    gone: bool,
}

#[derive(Clone, Debug, Serialize, Deserialize)]
struct Profile {
    id: String,
    name: String,
    /// The text of load_order.txt, with the player's own comments.
    order: String,
    mods: BTreeMap<String, ProfileMod>,
}

#[derive(Clone, Serialize, Deserialize)]
struct Data {
    active: String,
    profiles: Vec<Profile>,
}

#[derive(Clone, Debug)]
pub struct ProfileInfo {
    pub id: String,
    pub name: String,
    /// How many mods are on in it.
    pub on: usize,
    /// Mods with new hardware parts or buildables that are on now and would go off.
    pub loses_parts: Vec<String>,
}

#[derive(Clone, Debug)]
pub struct ProfileList {
    pub active: String,
    pub all: Vec<ProfileInfo>,
}

#[derive(Clone, Debug, Default)]
pub struct ProfileChange {
    pub name: String,
    pub saved: bool,
    /// Mods that stay off because their code patches need permission again.
    pub ask: Vec<String>,
    /// Mods of a shared profile that are not installed, with the version the other player had.
    pub missing: Vec<SharedMod>,
}

/// One mod in a profile code.
#[derive(Clone, Debug, Serialize, Deserialize)]
pub struct SharedMod {
    pub id: String,
    #[serde(default)]
    pub on: bool,
    #[serde(default)]
    pub version: Option<String>,
    #[serde(default)]
    pub settings: Option<Map<String, Value>>,
}

#[derive(Serialize, Deserialize)]
struct Shared {
    #[serde(default)]
    name: Option<String>,
    mods: Vec<SharedMod>,
}

pub const MAX_NAME: usize = 40;
const CODE_START: &str = "MRL1-";
const MAX_CODE: usize = 60000;
const MAX_SHARED: usize = 500;

pub struct Profiles {
    pub mods: ModFolder,
    pub backups: Backups,
}

fn loses_parts(order: &LoadOrder, installed: &[Mod]) -> Vec<String> {
    installed.iter().filter(|m| m.on && m.in_saves() && !order.is_on(&m.id)).map(|m| m.id.clone()).collect()
}

fn read_or_none(file: &Path) -> Res<Option<String>> {
    read_config(file)
}

fn put(file: &Path, text: Option<&str>) -> Res<()> {
    Ok(match text {
        Some(text) => write_text(file, text)?,
        None => delete(file)?,
    })
}

fn find<'a>(d: &'a Option<Data>, id: &str) -> Res<(&'a Data, &'a Profile)> {
    let found = d.as_ref().and_then(|d| Some((d, d.profiles.iter().find(|p| p.id == id)?)));
    found.ok_or_else(|| Error::User(t("This profile no longer exists.")))
}

fn checked_name(name: &str, others: &[Profile], but: &str) -> Res<String> {
    let name = name.trim();
    if name.is_empty() {
        return user(t("Give the profile a name."));
    }
    if name.chars().count() > MAX_NAME || name.contains(char::is_control) {
        return user(tf("A profile name can have at most {0} characters.", &[&MAX_NAME]));
    }
    if others.iter().any(|p| p.id != but && eq_ci(&p.name, name)) {
        return user(tf("There is already a profile called {0}.", &[&name]));
    }
    Ok(name.to_string())
}

fn next_id(all: &[Profile]) -> String {
    (all.iter().filter_map(|p| p.id.parse::<u32>().ok()).max().unwrap_or(0) + 1).to_string()
}

fn to_json<T: Serialize>(x: &T) -> Res<String> {
    serde_json::to_string_pretty(x).map_err(|e| Error::Other(e.to_string()))
}

impl Profiles {
    pub fn file(&self) -> PathBuf {
        self.mods.game.mods().join("profiles.json")
    }

    fn read(&self) -> Res<Option<Data>> {
        let f = self.file();
        if !f.is_file() {
            return Ok(None);
        }
        match serde_json::from_str::<Data>(&read_text(&f)?) {
            Ok(d) if d.profiles.iter().filter(|p| p.id == d.active).count() == 1 => Ok(Some(d)),
            _ => user(t("The file profiles.json in DCTMods can't be read. Fix it, or delete it to start without profiles. Your mods are not affected.")),
        }
    }

    /// The active profile and all of them, or None if the player has none.
    pub fn list(&self, installed: &[Mod]) -> Res<Option<ProfileList>> {
        let Some(d) = self.read()? else { return Ok(None) };
        let all = d.profiles.iter().map(|p| {
            let (on, loses_parts) = if p.id == d.active {
                (installed.iter().filter(|m| m.on).count(), vec![])
            } else {
                let (order, _) = self.wanted(p, installed);
                let runs = |m: &&Mod| !m.blocked && order.is_on(&m.id) && !(m.only_patches && m.waits());
                (installed.iter().filter(runs).count(), loses_parts(&order, installed))
            };
            ProfileInfo { id: p.id.clone(), name: p.name.clone(), on, loses_parts }
        });
        Ok(Some(ProfileList { all: all.collect(), active: d.active.clone() }))
    }

    /// The text of load_order.txt, "" if there is none.
    fn order_text(&self) -> Res<String> {
        Ok(read_or_none(&order_file(&self.mods.game))?.unwrap_or_default())
    }

    /// What is in the game now.
    fn now(&self, id: &str, name: &str, installed: &[Mod]) -> Res<Profile> {
        let mut mods = BTreeMap::new();
        for m in usable(installed) {
            mods.insert(m.id.clone(), ProfileMod { waiting: m.waits(), config: read_or_none(&self.mods.config_file(m))?, gone: false });
        }
        Ok(Profile { id: id.into(), name: name.into(), order: self.order_text()?, mods })
    }

    /// The load order of a profile, fitted to the mods that are installed and allowed today, and the mods that have to ask first.
    fn wanted(&self, p: &Profile, installed: &[Mod]) -> (LoadOrder, Vec<String>) {
        let mut order = LoadOrder::read(&p.order);
        let mut ask = vec![];
        for m in usable(installed) {
            let was = p.mods.get(&m.id);
            // Installed while another profile was active.
            if was.is_none_or(|w| w.gone) && order.index_of(&m.id).is_none() {
                order.set(&m.id, false);
                continue;
            }
            // As after an update: new game code waits for permission, but parts must not vanish from the saves.
            if !order.is_on(&m.id) || !m.waits() || m.in_saves() || was.is_some_and(|w| w.waiting) {
                continue;
            }
            order.set(&m.id, false);
            ask.push(m.id.clone());
        }
        (order, ask)
    }

    // Changing --------------------------------------------------------------------

    /// All profiles, with what is in the game now written into the active one. The first time, it becomes a profile too.
    fn leave(&self, installed: &[Mod]) -> Res<Data> {
        let Some(mut d) = self.read()? else {
            return Ok(Data { active: "1".into(), profiles: vec![self.now("1", &t("Default"), installed)?] });
        };
        for p in d.profiles.iter_mut().filter(|p| p.id == d.active) {
            let mut now = self.now(&p.id, &p.name, installed)?;
            // Settings of mods that are not installed at the moment stay in the profile.
            for (id, m) in std::mem::take(&mut p.mods) {
                now.mods.entry(id).or_insert(ProfileMod { gone: true, ..m });
            }
            *p = now;
        }
        Ok(d)
    }

    /// Makes a profile and switches to it. It starts as a copy of what is in the game now, or with all mods off.
    pub fn create(&self, name: &str, all_off: bool) -> Res<ProfileChange> {
        self.mods.env.require_game_closed()?;
        let installed = self.mods.list()?;
        let mut d = self.leave(&installed)?;
        let mut added = self.now(&next_id(&d.profiles), &checked_name(name, &d.profiles, "")?, &installed)?;
        if all_off {
            let mut order = LoadOrder::read(&added.order);
            usable(&installed).iter().for_each(|m| order.set(&m.id, false));
            added.order = order.text();
        }
        d.profiles.push(added.clone());
        self.switch_to(d, &added, &installed)
    }

    pub fn switch(&self, id: &str) -> Res<ProfileChange> {
        self.mods.env.require_game_closed()?;
        let d = self.read()?;
        let (all, to) = find(&d, id)?;
        if all.active == id {
            return Ok(ProfileChange { name: to.name.clone(), ..ProfileChange::default() });
        }
        let installed = self.mods.list()?;
        self.switch_to(self.leave(&installed)?, to, &installed)
    }

    fn switch_to(&self, mut d: Data, to: &Profile, installed: &[Mod]) -> Res<ProfileChange> {
        let (order, ask) = self.wanted(to, installed);
        // Saves lose the new parts of mods that go off.
        let saved = !loses_parts(&order, installed).is_empty() && self.backups.create(&format!("Before switching to the profile {}", to.name))?.is_some();
        d.active = to.id.clone();
        let mut files = vec![(self.file(), Some(to_json(&d)?))];
        for m in usable(installed) {
            if let Some(was) = to.mods.get(&m.id) {
                files.push((self.mods.config_file(m), was.config.clone()));
            }
        }
        // Without a mod there is nothing to order, and a missing file stays missing.
        let of = order_file(&self.mods.game);
        if of.is_file() || order.text() != LoadOrder::read("").text() {
            files.push((of, Some(order.text())));
        }

        let mut before: Vec<(&Path, Option<String>)> = vec![];
        let result = files.iter().try_for_each(|(file, text)| {
            let now = read_or_none(file)?;
            if now == *text {
                return Ok(());
            }
            before.push((file, now));
            put(file, text.as_deref())
        });
        if let Err(e) = result {
            // All or nothing: half a profile would be taken for the player's choice.
            for (file, text) in before {
                if read_or_none(file).is_ok_and(|now| now != text) {
                    _ = put(file, text.as_deref());
                }
            }
            return Err(e);
        }
        Ok(ProfileChange { name: to.name.clone(), saved, ask, missing: vec![] })
    }

    pub fn rename(&self, id: &str, name: &str) -> Res<String> {
        self.mods.env.require_game_closed()?;
        let d = self.read()?;
        let (all, _) = find(&d, id)?;
        let name = checked_name(name, &all.profiles, id)?;
        let mut new = all.clone();
        new.profiles.iter_mut().filter(|p| p.id == id).for_each(|p| p.name = name.clone());
        write_text(&self.file(), &to_json(&new)?)?;
        Ok(name)
    }

    pub fn delete(&self, id: &str) -> Res<()> {
        self.mods.env.require_game_closed()?;
        let d = self.read()?;
        let (all, _) = find(&d, id)?;
        if all.active == id {
            return user(t("Switch to another profile first."));
        }
        let mut new = all.clone();
        new.profiles.retain(|p| p.id != id);
        Ok(write_text(&self.file(), &to_json(&new)?)?)
    }

    // Sharing ----------------------------------------------------------------------

    /// A text that holds which mods are on, their order and their settings. No paths, no names of the player.
    /// Profile "" or the active one: what is in the game now.
    pub fn code(&self, profile: &str) -> Res<String> {
        let installed = self.mods.list()?;
        let d = self.read()?;
        let other = if profile.is_empty() || d.as_ref().is_none_or(|d| d.active == profile) { None } else { Some(find(&d, profile)?.1) };
        let name = other.or(d.as_ref().and_then(|d| d.profiles.iter().find(|p| p.id == d.active))).map_or_else(|| t("Default"), |p| p.name.clone());
        let order = other.map(|p| self.wanted(p, &installed).0);
        let mut list = usable(&installed);
        if let Some(order) = &order {
            list.sort_by_key(|m| order.index_of(&m.id).unwrap_or(usize::MAX));
        }
        let mut mods = vec![];
        for m in list {
            let config = match other {
                Some(p) => p.mods.get(&m.id).and_then(|w| w.config.clone()),
                None => read_or_none(&self.mods.config_file(m))?,
            };
            let changed: Map<_, _> = self.mods.settings_from(m, config.as_deref())?.into_iter()
                .filter(|s| s.not_allowed.is_empty() && s.current != s.default).map(|s| (s.key, s.current.json())).collect();
            mods.push(SharedMod {
                id: m.id.clone(),
                on: order.as_ref().map_or(m.on, |o| o.is_on(&m.id)),
                version: Some(m.version.clone()),
                settings: Some(changed).filter(|c| !c.is_empty()),
            });
        }
        let json = serde_json::to_vec(&Shared { name: Some(name), mods }).map_err(|e| Error::Other(e.to_string()))?;
        let mut z = DeflateEncoder::new(vec![], Compression::best());
        z.write_all(&json)?;
        Ok(CODE_START.to_string() + &base64(&z.finish()?))
    }

    /// Makes a new profile from a code and switches to it. Mods that are missing are listed, the player can install them then.
    pub fn import(&self, code: &str) -> Res<ProfileChange> {
        let (shared_name, shared) = decode(code)?;
        self.mods.env.require_game_closed()?;
        let installed = self.mods.list()?;
        let mut d = self.leave(&installed)?;
        let cut = |s: &str, n: usize| s.chars().take(n).collect::<String>().trim().to_string();
        let start = if shared_name.is_empty() { t("Shared profile") } else { cut(&shared_name, MAX_NAME) };
        let taken = |name: &str| d.profiles.iter().any(|p| eq_ci(&p.name, name));
        let name = if taken(&start) { (2..).map(|n| format!("{} {n}", cut(&start, MAX_NAME - 4))).find(|n| !taken(n)).unwrap() } else { start };
        let usable = usable(&installed);
        let is_here = |m: &&SharedMod| usable.iter().any(|u| u.id == m.id);
        let mut order = LoadOrder::read("");
        shared.iter().filter(is_here).for_each(|m| order.set(&m.id, m.on));
        let mut mods = BTreeMap::new();
        for m in &usable {
            if order.index_of(&m.id).is_none() {
                order.set(&m.id, false);
            }
            let mut config = read_or_none(&self.mods.config_file(m))?;
            if let Some(s) = shared.iter().find(|s| m.has_settings && s.id == m.id) {
                config = self.mods.config_with(m, config, &s.settings.clone().unwrap_or_default())?;
            }
            mods.insert(m.id.clone(), ProfileMod { waiting: false, config, gone: false });
        }
        let added = Profile { id: next_id(&d.profiles), name, order: order.text(), mods };
        d.profiles.push(added.clone());
        let change = self.switch_to(d, &added, &installed)?;
        Ok(ProfileChange { missing: shared.iter().filter(|m| !is_here(m)).cloned().collect(), ..change })
    }
}

fn decode(code: &str) -> Res<(String, Vec<SharedMod>)> {
    let text: String = code.chars().filter(|c| !c.is_whitespace()).collect();
    if text.len() > MAX_CODE || !text.get(..CODE_START.len()).is_some_and(|s| s.eq_ignore_ascii_case(CODE_START)) {
        return user(t("This is not a profile code. It starts with MRL1-."));
    }
    let read = || -> Option<Shared> {
        const MAX: u64 = 4 * 1024 * 1024;
        let mut json = vec![];
        DeflateDecoder::new(unbase64(&text[CODE_START.len()..])?.as_slice()).take(MAX + 1).read_to_end(&mut json).ok()?;
        let s: Shared = if json.len() as u64 <= MAX { serde_json::from_slice(&json).ok()? } else { return None };
        (s.mods.len() <= MAX_SHARED && s.mods.iter().all(|m| is_id(&m.id))).then_some(s)
    };
    let Some(shared) = read() else {
        return user(t("This profile code is not complete or was changed. Copy it again."));
    };
    let mut mods: Vec<SharedMod> = vec![];
    for m in shared.mods {
        if !mods.iter().any(|x| x.id == m.id) {
            mods.push(m);
        }
    }
    Ok((shared.name.unwrap_or_default().replace(char::is_control, "").trim().to_string(), mods))
}

// Base64 for web addresses, without "=" at the end.
const SIGNS: &[u8; 64] = b"ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";

fn base64(bytes: &[u8]) -> String {
    let mut out = String::new();
    for c in bytes.chunks(3) {
        let n = (0..3).fold(0u32, |n, i| n << 8 | *c.get(i).unwrap_or(&0) as u32);
        (0..=c.len()).for_each(|i| out.push(SIGNS[(n >> (18 - 6 * i)) as usize & 63] as char));
    }
    out
}

fn unbase64(text: &str) -> Option<Vec<u8>> {
    let (mut out, mut n, mut bits) = (vec![], 0u32, 0);
    for c in text.trim_end_matches('=').bytes() {
        let c = match c {
            b'+' => b'-',
            b'/' => b'_',
            c => c,
        };
        n = n << 6 | SIGNS.iter().position(|s| *s == c)? as u32;
        bits += 6;
        if bits >= 8 {
            bits -= 8;
            out.push((n >> bits) as u8);
        }
    }
    Some(out)
}
