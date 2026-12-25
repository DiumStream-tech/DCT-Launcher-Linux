use crate::common::{read_lines, Res};
use crate::game::Game;
use regex::Regex;
use std::collections::VecDeque;
use std::sync::LazyLock;

static TIME: LazyLock<Regex> = LazyLock::new(|| Regex::new(r"^\[\d{4}-\d\d-\d\d ").unwrap());

/// The last lines of the UE4SS log of the game, to see what mods do.
pub fn log_lines(game: &Game, only_mods: bool) -> Res<Vec<String>> {
    if !game.log().is_file() {
        return Ok(vec![]);
    }
    let mut lines = VecDeque::new();
    let mut from_mods = false;
    for line in read_lines(&game.log())? {
        // Every message starts with a time. Lines without one continue the message above.
        if TIME.is_match(&line) {
            from_mods = line.contains("[DCTModKit]");
        }
        if line.trim().is_empty() || (only_mods && !from_mods) {
            continue;
        }
        lines.push_back(line);
        if lines.len() > 400 {
            lines.pop_front();
        }
    }
    Ok(lines.into())
}
