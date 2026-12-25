//! The language of the launcher. The English texts in the code are the keys of lang/de.json.
//! A text without a translation is shown in English.
use crate::common::{Env, Res, read_text, write_text};
use crate::win;
use std::collections::HashMap;
use std::fmt::Display;
use std::path::PathBuf;
use std::sync::{LazyLock, RwLock};

pub const LIKE_WINDOWS: &str = "auto";

/// To add a language, add its file here.
const SOURCES: &[(&str, &str)] = &[
    ("de", include_str!("../lang/de.json")),
    ("ja", include_str!("../lang/ja.json")),
    ("fr", include_str!("../lang/fr.json")),
];
type Texts = HashMap<String, String>;
static FILES: LazyLock<Vec<(&str, Texts)>> =
    LazyLock::new(|| SOURCES.iter().map(|(code, json)| (*code, serde_json::from_str(json).expect("language file"))).collect());

struct Now {
    chosen: String,
    shown: &'static str,
}
static NOW: RwLock<Now> = RwLock::new(Now { chosen: String::new(), shown: "en" });

/// Code and name of every language the launcher can show.
pub fn all() -> Vec<(&'static str, String)> {
    std::iter::once(("en", "English".to_string())).chain(FILES.iter().map(|(code, texts)| (*code, texts["_name"].clone()))).collect()
}
pub fn knows(code: &str) -> bool {
    code == "en" || SOURCES.iter().any(|(c, _)| *c == code)
}
/// What the player chose: "auto" or a code from all().
pub fn chosen() -> String {
    NOW.read().unwrap().chosen.clone()
}
pub fn shown() -> &'static str {
    NOW.read().unwrap().shown
}
/// Mods may have texts in languages the launcher does not know.
pub fn for_mods() -> String {
    let c = chosen();
    if c == LIKE_WINDOWS { win::language() } else if c.is_empty() { "en".into() } else { c }
}
pub fn texts(code: &str) -> Option<&'static Texts> {
    FILES.iter().find(|(c, _)| *c == code).map(|(_, texts)| texts)
}

pub fn choose(choice: &str) {
    let chosen = if knows(choice) { choice } else { LIKE_WINDOWS }.to_string();
    let wanted = if chosen == LIKE_WINDOWS { win::language() } else { chosen.clone() };
    let shown = SOURCES.iter().map(|(c, _)| *c).find(|c| *c == wanted).unwrap_or("en");
    *NOW.write().unwrap() = Now { chosen, shown };
}

fn settings_file(env: &Env) -> PathBuf {
    env.data_dir.join("language.txt")
}
pub fn load(env: &Env) {
    choose(read_text(&settings_file(env)).unwrap_or_default().trim());
}
pub fn save(env: &Env, choice: &str) -> Res<()> {
    write_text(&settings_file(env), if knows(choice) { choice } else { LIKE_WINDOWS })?;
    choose(choice);
    Ok(())
}

/// Translates a fixed text.
pub fn t(text: &str) -> String {
    texts(shown()).and_then(|x| x.get(text)).cloned().unwrap_or_else(|| text.to_string())
}

/// Translates a text with values: {0} is the first one.
pub fn tf(text: &str, values: &[&dyn Display]) -> String {
    let text = t(text);
    let mut out = String::new();
    let mut rest = text.as_str();
    while let Some(i) = rest.find('{') {
        out += &rest[..i];
        let n = rest[i + 1..].strip_prefix(|c: char| c.is_ascii_digit()).filter(|r| r.starts_with('}'));
        match n.and_then(|_| values.get((rest.as_bytes()[i + 1] - b'0') as usize)) {
            Some(v) => {
                out += &v.to_string();
                rest = &rest[i + 3..];
            }
            None => {
                out.push('{');
                rest = &rest[i + 1..];
            }
        }
    }
    out + rest
}

/// Marks a text that is translated later with t.
pub const fn mark(text: &'static str) -> &'static str {
    text
}
