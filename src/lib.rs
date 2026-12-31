//! The launcher: `core` runs the commands, `ui` shows them. Tests use the same modules with a made-up game folder.
pub mod app;
pub mod backups;
pub mod common;
pub mod game;
pub mod game_log;
pub mod installer;
pub mod json;
pub mod lang;
pub mod mods;
pub mod options;
pub mod profiles;
pub mod releases;
pub mod report;
pub mod resets;
pub mod settings;
pub mod ui;
pub mod uplink;
#[cfg(windows)]
pub mod updater;
#[cfg(target_os = "linux")]
#[path = "linux_updater.rs"]
pub mod updater;
#[cfg(windows)]
pub mod win;
#[cfg(target_os = "linux")]
#[path = "linux.rs"]
pub mod win;
