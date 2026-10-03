//! The story is original: no name from the film that inspired it, no real
//! player, no federation mark. The owner edits the story data freely, so this
//! check runs on every string in it rather than on a fixed list of fields.

use serde_json::Value;

const DENYLIST: &str = include_str!("../../docs/design/name-denylist.txt");
const DATA: &[(&str, &str)] = &[
    (
        "career.json",
        include_str!("../../unity/Assets/Carrom/Resources/Carrom/Data/career.json"),
    ),
    (
        "characters.json",
        include_str!("../../unity/Assets/Carrom/Resources/Carrom/Data/characters.json"),
    ),
    (
        "story.json",
        include_str!("../../unity/Assets/Carrom/Resources/Carrom/Data/story.json"),
    ),
    (
        "journey.json",
        include_str!("../../unity/Assets/Carrom/Resources/Carrom/Data/journey.json"),
    ),
    (
        "progression.json",
        include_str!("../../unity/Assets/Carrom/Resources/Carrom/Data/progression.json"),
    ),
];

fn words(text: &str) -> Vec<String> {
    text.split(|c: char| !c.is_alphanumeric())
        .filter(|w| !w.is_empty())
        .map(|w| w.to_lowercase())
        .collect()
}

fn denied() -> Vec<Vec<String>> {
    DENYLIST
        .lines()
        .map(str::trim)
        .filter(|l| !l.is_empty() && !l.starts_with('#'))
        .map(words)
        .collect()
}

fn strings<'a>(v: &'a Value, path: String, out: &mut Vec<(String, &'a str)>) {
    match v {
        Value::String(s) => out.push((path, s)),
        Value::Array(a) => a
            .iter()
            .enumerate()
            .for_each(|(i, x)| strings(x, format!("{path}[{i}]"), out)),
        Value::Object(o) => o.iter().for_each(|(k, x)| {
            out.push((format!("{path}.{k} (key)"), k));
            strings(x, format!("{path}.{k}"), out)
        }),
        _ => {}
    }
}

fn hits(text: &str, denied: &[Vec<String>]) -> Vec<String> {
    let w = words(text);
    denied
        .iter()
        .filter(|d| w.windows(d.len()).any(|win| win == d.as_slice()))
        .map(|d| d.join(" "))
        .collect()
}

#[test]
fn story_data_uses_no_name_from_the_film_real_players_or_federations() {
    let denied = denied();
    let mut problems = Vec::new();
    for (file, text) in DATA {
        let json: Value = serde_json::from_str(text).unwrap_or_else(|e| panic!("{file}: {e}"));
        let mut all = Vec::new();
        strings(&json, String::new(), &mut all);
        for (path, s) in all {
            for name in hits(s, &denied) {
                problems.push(format!("{file}{path}: \"{name}\" in {s:?}"));
            }
        }
    }
    assert!(
        problems.is_empty(),
        "the story must be original (docs/design/name-denylist.txt):\n{}",
        problems.join("\n")
    );
}

#[test]
fn the_check_matches_whole_words_and_phrases_only() {
    let denied = denied();
    assert_eq!(hits("Tea with Mani", &denied), vec!["mani"]);
    assert!(
        hits("Manikandan's board", &denied).is_empty(),
        "a longer name that starts the same is allowed"
    );
    assert_eq!(hits("the CM-Trophy final", &denied), vec!["cm trophy"]);
}
