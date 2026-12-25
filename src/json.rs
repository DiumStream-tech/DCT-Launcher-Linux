//! JSON as the ModKit reads it: with // comments and trailing commas. Edits keep everything they don't change.
use crate::common::Res;
use serde_json::Value;

/// The same text with spaces instead of comments and trailing commas, so every other character keeps its place.
fn plain(text: &str) -> String {
    let mut b = text.as_bytes().to_vec();
    let (mut i, mut comma) = (0, None);
    while i < b.len() {
        match b[i] {
            b'"' => {
                comma = None;
                i = string_end(&b, i);
                continue;
            }
            b'/' if matches!(b.get(i + 1), Some(b'/' | b'*')) => {
                let block = b[i + 1] == b'*';
                let mut end = i + 2;
                while end < b.len() && if block { !b[end..].starts_with(b"*/") } else { !matches!(b[end], b'\n' | b'\r') } {
                    end += 1;
                }
                if block {
                    // A comment without an end is a mistake, so it stays one.
                    if end >= b.len() {
                        break;
                    }
                    end += 2;
                }
                b[i..end].iter_mut().filter(|c| !matches!(c, b'\n' | b'\r')).for_each(|c| *c = b' ');
                i = end;
                continue;
            }
            b',' => comma = Some(i),
            b'}' | b']' => {
                if let Some(c) = comma.take()
                    && b[..c].iter().rev().find(|x| !x.is_ascii_whitespace()).is_some_and(|x| !matches!(x, b'{' | b'[' | b',' | b':'))
                {
                    b[c] = b' ';
                }
            }
            c if !c.is_ascii_whitespace() => comma = None,
            _ => {}
        }
        i += 1;
    }
    String::from_utf8(b).unwrap_or_default()
}

/// Behind the closing quote of the string that starts at i.
fn string_end(b: &[u8], mut i: usize) -> usize {
    i += 1;
    while i < b.len() && b[i] != b'"' {
        i += if b[i] == b'\\' { 2 } else { 1 };
    }
    (i + 1).min(b.len())
}

pub fn parse(text: &str) -> serde_json::Result<Value> {
    serde_json::from_str(&plain(text))
}

/// The text of a property, or None if it is missing or something else.
pub fn text<'a>(e: &'a Value, name: &str) -> Option<&'a str> {
    e.get(name)?.as_str()
}

fn space(b: &[u8], mut i: usize) -> usize {
    while b.get(i).is_some_and(u8::is_ascii_whitespace) {
        i += 1;
    }
    i
}

fn value_end(b: &[u8], mut i: usize) -> usize {
    let mut depth = 0;
    loop {
        match b.get(i) {
            None => return i,
            Some(b'"') => i = string_end(b, i),
            Some(b'{' | b'[') => (depth, i) = (depth + 1, i + 1),
            Some(b'}' | b']') if depth > 0 => (depth, i) = (depth - 1, i + 1),
            _ => {
                while b.get(i).is_some_and(|c| if depth > 0 { !b"\"{}[]".contains(c) } else { !b",}] \t\r\n".contains(c) }) {
                    i += 1;
                }
            }
        }
        if depth == 0 {
            return i;
        }
    }
}

/// Where the value of a property lies, and whether the object has any property. The last one counts, like in every JSON reader.
fn find(b: &[u8], at: usize, name: &str) -> (Option<(usize, usize)>, bool) {
    let (mut found, mut any, mut i) = (None, false, space(b, at + 1));
    while b.get(i) == Some(&b'"') {
        any = true;
        let end = string_end(b, i);
        let hit = serde_json::from_slice::<String>(&b[i..end]).is_ok_and(|k| k == name);
        let start = space(b, space(b, end) + 1);
        let stop = value_end(b, start);
        if hit {
            found = Some((start, stop));
        }
        i = space(b, stop);
        if b.get(i) == Some(&b',') {
            i = space(b, i + 1);
        }
    }
    (found, any)
}

pub fn has(text: &str, path: &[&str]) -> bool {
    let b = plain(text).into_bytes();
    let mut at = space(&b, 0);
    path.iter().all(|name| match find(&b, at, name).0 {
        Some((start, _)) if b[at] == b'{' => {
            at = start;
            true
        }
        _ => false,
    })
}

/// Changes one value in JSON text that was parsed before, and keeps everything else, including comments.
pub fn set(text: &str, path: &[&str], value: &str) -> String {
    let b = plain(text).into_bytes();
    let line = if text.contains('\n') && !text.contains("\r\n") { "\n" } else { "\r\n" };
    let nest = |path: &[&str]| path.iter().rev().fold(value.to_string(), |inner, p| format!("{{ \"{p}\": {inner} }}"));
    let mut at = space(&b, 0);
    for (i, name) in path.iter().enumerate() {
        let (found, any) = find(&b, at, name);
        match found {
            Some((start, _)) if i + 1 < path.len() && b[start] == b'{' => at = start,
            Some((start, end)) => return format!("{}{}{}", &text[..start], nest(&path[i + 1..]), &text[end..]),
            None => {
                let pad = "  ".repeat(i + 1);
                let end = if any { ",".to_string() } else { format!("{line}{}", &pad[2..]) };
                return format!("{}{line}{pad}\"{name}\": {}{end}{}", &text[..=at], nest(&path[i + 1..]), &text[at + 1..]);
            }
        }
    }
    text.to_string()
}

pub fn read(path: &std::path::Path) -> Res<Result<Value, serde_json::Error>> {
    Ok(parse(&crate::common::read_text(path)?))
}
