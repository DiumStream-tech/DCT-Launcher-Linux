use crate::common::{Res, read_text, short, user, write_text};
use crate::json;
use crate::lang::{t, tf};
use regex::Regex;
use serde_json::{Map, Value};
use std::path::Path;
use std::sync::LazyLock;

/// A value of a setting. Every number is a f64, so 5 and 5.0 are the same.
#[derive(Clone, Debug, PartialEq)]
pub enum Val {
    Bool(bool),
    Num(f64),
    Text(String),
}

impl Val {
    pub fn of(v: &Value) -> Option<Val> {
        match v {
            Value::Bool(b) => Some(Val::Bool(*b)),
            Value::Number(n) => n.as_f64().filter(|n| n.is_finite()).map(Val::Num),
            Value::String(s) => Some(Val::Text(s.clone())),
            _ => None,
        }
    }
    pub fn json(&self) -> Value {
        match self {
            Val::Bool(b) => (*b).into(),
            Val::Num(n) if n.fract() == 0.0 && n.abs() < 1e15 => (*n as i64).into(),
            Val::Num(n) => (*n).into(),
            Val::Text(s) => s.as_str().into(),
        }
    }
    fn show(&self) -> String {
        match self {
            Val::Text(s) => s.clone(),
            other => other.json().to_string(),
        }
    }
}

#[derive(Clone, Copy, Debug, PartialEq)]
pub enum Kind {
    Bool,
    Number,
    Choice,
    Key,
}

/// One setting a mod describes under "settings" in its mod.json.
#[derive(Clone, Debug, PartialEq)]
pub struct Setting {
    pub key: String,
    pub kind: Kind,
    pub label: String,
    pub help: String,
    pub default: Val,
    pub min: f64,
    pub max: f64,
    pub step: Option<f64>,
    pub unit: String,
    pub options: Vec<(Val, String)>,
    /// What config.json holds now.
    pub current: Val,
    /// A value in config.json that the mod does not allow, or "".
    pub not_allowed: String,
}

impl Setting {
    /// The value if the mod allows it.
    pub fn accept(&self, v: &Value) -> Option<Val> {
        let v = Val::of(v)?;
        match (self.kind, &v) {
            (Kind::Bool, Val::Bool(_)) => Some(v),
            (Kind::Number, Val::Num(n)) if *n >= self.min && *n <= self.max && self.on_step(*n) => Some(v),
            (Kind::Choice | Kind::Key, _) if self.options.iter().any(|o| o.0 == v) => Some(v),
            _ => None,
        }
    }

    // The last value may be off by a rounding error: 0.1 + 0.2 is not exactly 0.3.
    fn on_step(&self, n: f64) -> bool {
        self.step.is_none_or(|s| ((n - self.min) / s - ((n - self.min) / s).round()).abs() < 1e-6)
    }

    /// The nearest allowed number.
    pub fn snap(&self, n: f64) -> f64 {
        let mut n = n.clamp(self.min, self.max);
        if let Some(s) = self.step {
            n = self.min + ((n - self.min) / s).round().min(((self.max - self.min) / s + 1e-6).floor()) * s;
        }
        format!("{n:.10}").parse().unwrap_or(n)
    }
}

const MAX_SETTINGS: usize = 60;
const MAX_OPTIONS: usize = 60;
static KEY: LazyLock<Regex> = LazyLock::new(|| Regex::new(r"^[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*){0,2}\z").unwrap());

/// Reads the list "settings" of a mod.json. Entries with mistakes are left out.
pub fn parse(manifest: &Value, lang: &str) -> Vec<Setting> {
    let mut list: Vec<Setting> = vec![];
    for s in manifest.get("settings").and_then(Value::as_array).into_iter().flatten().filter_map(|e| one(e, lang)) {
        let clash = |a: &str, b: &str| a == b || a.starts_with(&format!("{b}.")) || b.starts_with(&format!("{a}."));
        if list.len() < MAX_SETTINGS && !list.iter().any(|o| clash(&o.key, &s.key)) {
            list.push(s);
        }
    }
    list
}

fn one(e: &Value, lang: &str) -> Option<Setting> {
    let key = json::text(e, "key").filter(|k| KEY.is_match(k))?.to_string();
    let kind = match json::text(e, "type")? {
        "bool" => Kind::Bool,
        "number" => Kind::Number,
        "choice" => Kind::Choice,
        "key" => Kind::Key,
        _ => return None,
    };
    let (mut min, mut max, mut step) = (0.0, 0.0, None);
    let mut options = vec![];
    match kind {
        Kind::Bool => {}
        Kind::Number => {
            (min, max) = (e.get("min")?.as_f64()?, e.get("max")?.as_f64()?);
            if let Some(s) = e.get("step") {
                step = Some(s.as_f64().filter(|s| *s > 0.0)?);
            }
            if min >= max {
                return None;
            }
        }
        Kind::Key => options = keys().into_iter().map(|k| (Val::Text(k.clone()), key_name(&k))).collect(),
        Kind::Choice => {
            for o in e.get("options")?.as_array()?.iter().take(MAX_OPTIONS) {
                let value = Val::of(o.get("value").unwrap_or(o))?;
                let label = text(o, "label", lang, 80);
                options.push((value.clone(), if label.is_empty() { value.show() } else { label }));
            }
            if options.len() < 2 {
                return None;
            }
        }
    }
    let label = text(e, "label", lang, 80);
    let mut s = Setting {
        label: if label.is_empty() { key.clone() } else { label },
        help: text(e, "help", lang, 400),
        unit: text(e, "unit", lang, 12),
        default: Val::Bool(false),
        current: Val::Bool(false),
        not_allowed: String::new(),
        key,
        kind,
        min,
        max,
        step,
        options,
    };
    s.default = s.accept(e.get("default")?)?;
    s.current = s.default.clone();
    Some(s)
}

/// A text, or one per language: { "en": "...", "de": "..." }. English is used if the language is missing.
fn text(e: &Value, name: &str, lang: &str, max: usize) -> String {
    let found = e.get(name).and_then(|o| {
        o.as_str().or_else(|| json::text(o, lang)).or_else(|| json::text(o, "en")).or_else(|| o.as_object()?.values().find_map(Value::as_str))
    });
    short(found.unwrap_or("").trim(), max)
}

// config.json ----------------------------------------------------------------------

/// Fills in what the text of the player's config.json holds.
pub fn with_current(mut settings: Vec<Setting>, config: Option<&str>) -> Res<Vec<Setting>> {
    let Some(config) = config else { return Ok(settings) };
    let root = read(config)?;
    for s in &mut settings {
        let Some(e) = s.key.split('.').try_fold(&root, |e, part| e.get(part)) else { continue };
        match s.accept(e) {
            Some(v) => s.current = v,
            None => s.not_allowed = short(&e.to_string(), 40),
        }
    }
    Ok(settings)
}

fn read(config: &str) -> Res<Value> {
    match json::parse(config) {
        Ok(v) if v.is_object() => Ok(v),
        Ok(_) => user(t("The config.json of this mod is not valid. Fix it, or delete it to use the default values.")),
        Err(e) => user(tf("The config.json of this mod has a mistake near line {0}. Fix it, or delete it to use the default values.", &[&e.line()])),
    }
}

pub fn read_config(file: &Path) -> Res<Option<String>> {
    Ok(if file.is_file() { Some(read_text(file)?) } else { None })
}

/// The text of config.json with changed values. Comments, order and everything the mod does not describe stay.
/// Values that are not allowed are refused. None if nothing changes.
pub fn changed(settings: Vec<Setting>, values: &Map<String, Value>, config: Option<&str>) -> Res<Option<String>> {
    let now = with_current(settings, config)?;
    let mut wanted: Vec<Val> = now.iter().map(|s| s.current.clone()).collect();
    for (key, value) in values {
        let Some(i) = now.iter().position(|s| s.key == *key) else {
            return user(tf("This mod has no setting called {0}.", &[key]));
        };
        match now[i].accept(value) {
            Some(v) => wanted[i] = v,
            None => return user(tf("{0}: this value is not allowed. Nothing was saved.", &[&now[i].label])),
        }
    }
    let before = config.unwrap_or("{}");
    let mut text = before.to_string();
    let put = |text: &str, i: usize| json::set(text, &now[i].key.split('.').collect::<Vec<_>>(), &wanted[i].json().to_string());
    for (i, s) in now.iter().enumerate() {
        if s.not_allowed.is_empty() && wanted[i] == s.current {
            continue;
        }
        // The ModKit replaces a whole default table with the one in config.json. A new table must be complete.
        if let Some((parent, _)) = s.key.rsplit_once('.')
            && !json::has(&text, &parent.split('.').collect::<Vec<_>>())
        {
            for (j, o) in now.iter().enumerate().filter(|(j, _)| *j != i) {
                if o.key.starts_with(&format!("{parent}.")) {
                    text = put(&text, j);
                }
            }
        }
        text = put(&text, i);
    }
    Ok((text != before).then_some(text))
}

pub fn save(settings: Vec<Setting>, values: &Map<String, Value>, file: &Path) -> Res<()> {
    if let Some(text) = changed(settings, values, read_config(file)?.as_deref())? {
        write_text(file, &text)?;
    }
    Ok(())
}

// Keys --------------------------------------------------------------------------------

const DIGITS: [&str; 10] = ["ZERO", "ONE", "TWO", "THREE", "FOUR", "FIVE", "SIX", "SEVEN", "EIGHT", "NINE"];

/// Names as in UE4SS' Key table.
fn keys() -> Vec<String> {
    let named = ["PAGE_UP", "PAGE_DOWN", "HOME", "END", "INS", "DEL", "UP_ARROW", "DOWN_ARROW", "LEFT_ARROW", "RIGHT_ARROW"];
    (1..=12).map(|i| format!("F{i}")).chain(('A'..='Z').map(String::from)).chain(DIGITS.map(String::from)).chain(named.map(String::from))
        .chain(DIGITS.map(|d| format!("NUM_{d}"))).collect()
}

fn key_name(k: &str) -> String {
    let digit = |k: &str| DIGITS.iter().position(|d| *d == k);
    if let Some(d) = digit(k) {
        return d.to_string();
    }
    if let Some(d) = k.strip_prefix("NUM_").and_then(digit) {
        return format!("{} {d}", t("Numpad"));
    }
    if k.len() <= 3 && !["INS", "DEL", "END"].contains(&k) {
        return k.to_string();
    }
    k.split('_').map(|w| w[..1].to_string() + &w[1..].to_lowercase()).collect::<Vec<_>>().join(" ")
}
