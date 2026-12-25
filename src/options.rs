use crate::common::{Env, Res, read_text, write_text};
use serde::{Deserialize, Serialize};
use std::path::PathBuf;

/// Choices of the player about the launcher itself, in options.json next to the other settings.
#[derive(Clone, Copy, Debug, PartialEq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase", default)]
pub struct Options {
    /// Before the game starts, back up the saves if there is no backup from today yet.
    pub daily_backup: bool,
    /// Close the launcher once the game was started.
    pub close_on_play: bool,
}

impl Default for Options {
    fn default() -> Self {
        Options { daily_backup: true, close_on_play: false }
    }
}

impl Options {
    fn file(env: &Env) -> PathBuf {
        env.data_dir.join("options.json")
    }
    pub fn load(env: &Env) -> Options {
        read_text(&Options::file(env)).ok().and_then(|x| serde_json::from_str(&x).ok()).unwrap_or_default()
    }
    pub fn save(&self, env: &Env) -> Res<()> {
        Ok(write_text(&Options::file(env), &serde_json::to_string_pretty(self).unwrap())?)
    }
}
