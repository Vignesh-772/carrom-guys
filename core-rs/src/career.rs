//! Career ("From the Harbour"): the ladder, the cast and the story beats,
//! embedded from career.json, characters.json and story.json, and the unlock
//! and grant rules the server enforces. Spec: docs/design/career.md.
//! Mirrored by Carrom.Core/CareerTable.cs; the corpus written by
//! `cargo run --example gen_progression_corpus` holds the two together.
//!
//! The owner rewrites names, opponents and dialogue freely, so loading checks
//! every reference (opponents and speakers are characters, beats exist,
//! rewards name real items and badges) and fails with a message naming it.

use std::collections::{BTreeMap, BTreeSet};
use std::sync::OnceLock;

use serde::{Deserialize, Serialize};

use crate::progression::{
    self, ProgressionTable, RawReward, Reward, TableError, ensure, parse_json,
};
use crate::rules::Mode;

pub const CAREER_JSON: &str =
    include_str!("../../unity/Assets/Carrom/Resources/Carrom/Data/career.json");
pub const CHARACTERS_JSON: &str =
    include_str!("../../unity/Assets/Carrom/Resources/Carrom/Data/characters.json");
pub const STORY_JSON: &str =
    include_str!("../../unity/Assets/Carrom/Resources/Carrom/Data/story.json");

/// The speaker id of the player's own cards.
pub const PLAYER_SPEAKER: &str = "you";
/// The speaker id of captions.
pub const NARRATOR_SPEAKER: &str = "narrator";
/// Beats the client shows by id rather than from an event: the first launch
/// of the career and the end of it.
pub const FIXED_BEATS: [&str; 2] = ["intro", "epilogue"];

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum EventKind {
    /// A single Street match.
    Match,
    /// A knockout tournament; winning its last round is a title.
    Tournament,
    /// A tier's championship, opened by enough titles.
    Championship,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum Style {
    Aggressive,
    Defensive,
    Trickster,
    Steady,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize)]
pub struct Round {
    /// "Quarter-final", "Semi-final", "Final", or the match name on the Street.
    pub name: String,
    pub opponent: String,
    /// The computer's strength, 1–10.
    pub strength: u8,
    /// Boards in the match: 1, or 3 for a best of 3.
    pub boards: u8,
    pub beat_before: Option<String>,
    pub beat_after: Option<String>,
    pub beat_win: Option<String>,
    pub beat_loss: Option<String>,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize)]
pub struct Event {
    pub id: String,
    /// The id of the tier it belongs to.
    pub tier: String,
    pub kind: EventKind,
    pub name: String,
    pub venue: String,
    pub mode: Mode,
    pub boss: bool,
    pub rounds: Vec<Round>,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize)]
pub struct Tier {
    pub id: String,
    pub name: String,
    pub place: String,
    pub beat_start: String,
    /// Street matches (opened one after another) or the tier's tournaments.
    pub events: Vec<Event>,
    pub championship: Option<Event>,
    /// For a tier of matches: the match whose win promotes to the next tier.
    pub promote_on: Option<String>,
    /// Titles that open the championship; 0 for a tier without one.
    pub titles_needed: u32,
    pub qualify_beat: Option<String>,
    pub win_reward: Option<Reward>,
    pub title_reward: Option<Reward>,
    pub champion_reward: Option<Reward>,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize)]
pub struct Character {
    pub id: String,
    pub name: String,
    pub title: String,
    pub home: String,
    /// `None` for someone who never plays.
    pub style: Option<Style>,
    pub strength: u8,
    pub portrait_seed: String,
    pub bio: String,
}

/// One dialogue card of a story beat.
#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
pub struct Card {
    /// A character id, [`PLAYER_SPEAKER`] or [`NARRATOR_SPEAKER`].
    pub speaker: String,
    pub text: String,
}

/// What a player has won: Street matches, titles and championships, by id.
/// Everything else (unlocks, titles, the current tier) follows from it.
#[derive(Debug, Clone, Default, PartialEq, Eq, Serialize, Deserialize)]
pub struct CareerProgress {
    pub won: BTreeSet<String>,
}

#[derive(Debug, Clone)]
pub struct Career {
    pub tiers: Vec<Tier>,
    pub characters: Vec<Character>,
    pub beats: BTreeMap<String, Vec<Card>>,
}

/// The embedded career, parsed and checked against the embedded progression
/// table on first use.
pub fn career() -> &'static Career {
    static CAREER: OnceLock<Career> = OnceLock::new();
    CAREER.get_or_init(|| {
        Career::from_strs(
            CAREER_JSON,
            CHARACTERS_JSON,
            STORY_JSON,
            progression::table(),
        )
        .unwrap_or_else(|e| panic!("embedded career data is invalid: {e}"))
    })
}

#[derive(Deserialize)]
struct RawCareer {
    tiers: Vec<RawTier>,
}

#[derive(Deserialize)]
struct RawTier {
    id: String,
    name: String,
    place: String,
    beat_start: String,
    #[serde(default)]
    matches: Vec<RawMatch>,
    #[serde(default)]
    tournaments: Vec<RawTournament>,
    promote: Option<RawPromote>,
    qualify: Option<RawQualify>,
    championship: Option<RawTournament>,
    win_reward: Option<RawReward>,
    title_reward: Option<RawReward>,
    champion_reward: Option<RawReward>,
}

#[derive(Deserialize)]
struct RawMatch {
    id: String,
    name: String,
    venue: String,
    opponent: String,
    mode: Mode,
    strength: u8,
    #[serde(default)]
    boss: bool,
    beat_before: Option<String>,
    beat_after: Option<String>,
}

#[derive(Deserialize)]
struct RawTournament {
    id: String,
    name: String,
    venue: String,
    mode: Mode,
    #[serde(default)]
    boss: bool,
    rounds: Vec<RawRound>,
}

fn one() -> u8 {
    1
}

#[derive(Deserialize)]
struct RawRound {
    round: String,
    opponent: String,
    strength: u8,
    #[serde(default = "one")]
    boards: u8,
    beat_before: Option<String>,
    beat_after: Option<String>,
    beat_win: Option<String>,
    beat_loss: Option<String>,
}

#[derive(Deserialize)]
struct RawPromote {
    /// The match to beat (not a story beat).
    beat: String,
}

#[derive(Deserialize)]
struct RawQualify {
    titles: u32,
    beat: Option<String>,
}

#[derive(Deserialize)]
struct RawCharacters {
    characters: Vec<RawCharacter>,
}

#[derive(Deserialize)]
struct RawCharacter {
    id: String,
    name: String,
    #[serde(default)]
    title: String,
    #[serde(default)]
    home: String,
    style: Option<String>,
    strength: u8,
    #[serde(default)]
    portrait_seed: String,
    #[serde(default)]
    bio: String,
}

#[derive(Deserialize)]
struct RawStory {
    beats: BTreeMap<String, Vec<Card>>,
}

fn parse_style(s: &str) -> Option<Style> {
    match s {
        "aggressive" => Some(Style::Aggressive),
        "defensive" => Some(Style::Defensive),
        "trickster" => Some(Style::Trickster),
        "steady" => Some(Style::Steady),
        _ => None,
    }
}

/// Checks references while the ladder is built.
struct Refs<'a> {
    characters: &'a [Character],
    beats: &'a BTreeMap<String, Vec<Card>>,
    progression: &'a ProgressionTable,
}

impl Refs<'_> {
    fn beat(&self, at: &str, beat: Option<&String>) -> Result<(), TableError> {
        match beat {
            Some(b) => ensure(self.beats.contains_key(b), || {
                format!("{at} uses story beat '{b}', which is not in story.json")
            }),
            None => Ok(()),
        }
    }

    fn opponent(&self, at: &str, id: &str, strength: u8) -> Result<(), TableError> {
        ensure(self.characters.iter().any(|c| c.id == id), || {
            format!("{at} is against '{id}', who is not in characters.json")
        })?;
        ensure((1..=10).contains(&strength), || {
            format!("{at} has strength {strength}; the scale is 1 to 10")
        })
    }

    fn reward(&self, at: &str, r: Option<RawReward>) -> Result<Reward, TableError> {
        let r = r.ok_or_else(|| TableError(format!("{at} is missing")))?;
        r.into_reward(at, &self.progression.items, &self.progression.badges)
    }

    fn round(&self, at: &str, r: RawRound) -> Result<Round, TableError> {
        self.opponent(at, &r.opponent, r.strength)?;
        ensure(r.boards >= 1, || format!("{at} has no boards"))?;
        for b in [&r.beat_before, &r.beat_after, &r.beat_win, &r.beat_loss] {
            self.beat(at, b.as_ref())?;
        }
        Ok(Round {
            name: r.round,
            opponent: r.opponent,
            strength: r.strength,
            boards: r.boards,
            beat_before: r.beat_before,
            beat_after: r.beat_after,
            beat_win: r.beat_win,
            beat_loss: r.beat_loss,
        })
    }

    fn tournament(
        &self,
        tier: &str,
        kind: EventKind,
        t: RawTournament,
    ) -> Result<Event, TableError> {
        let at = format!("event '{}'", t.id);
        ensure(!t.rounds.is_empty(), || format!("{at} has no rounds"))?;
        let rounds = t
            .rounds
            .into_iter()
            .enumerate()
            .map(|(i, r)| self.round(&format!("{at} round {}", i + 1), r))
            .collect::<Result<Vec<_>, _>>()?;
        Ok(Event {
            id: t.id,
            tier: tier.to_string(),
            kind,
            name: t.name,
            venue: t.venue,
            mode: t.mode,
            boss: t.boss,
            rounds,
        })
    }

    fn street_match(&self, tier: &str, m: RawMatch) -> Result<Event, TableError> {
        let at = format!("match '{}'", m.id);
        self.opponent(&at, &m.opponent, m.strength)?;
        self.beat(&at, m.beat_before.as_ref())?;
        self.beat(&at, m.beat_after.as_ref())?;
        Ok(Event {
            id: m.id,
            tier: tier.to_string(),
            kind: EventKind::Match,
            name: m.name.clone(),
            venue: m.venue,
            mode: m.mode,
            boss: m.boss,
            rounds: vec![Round {
                name: m.name,
                opponent: m.opponent,
                strength: m.strength,
                boards: 1,
                beat_before: m.beat_before,
                beat_after: m.beat_after,
                beat_win: None,
                beat_loss: None,
            }],
        })
    }

    fn tier(&self, t: RawTier) -> Result<Tier, TableError> {
        let at = format!("tier '{}'", t.id);
        self.beat(&at, Some(&t.beat_start))?;
        if !t.matches.is_empty() {
            ensure(
                t.tournaments.is_empty()
                    && t.qualify.is_none()
                    && t.championship.is_none()
                    && t.title_reward.is_none()
                    && t.champion_reward.is_none(),
                || {
                    format!(
                        "{at} has Street matches and tournament fields; a tier is one or the other"
                    )
                },
            )?;
            let promote = t
                .promote
                .ok_or_else(|| TableError(format!("{at} has matches but no promote")))?;
            ensure(t.matches.iter().any(|m| m.id == promote.beat), || {
                format!(
                    "{at} promotes on '{}', which is not one of its matches",
                    promote.beat
                )
            })?;
            let win_reward = self.reward(&format!("{at} win_reward"), t.win_reward)?;
            let events = t
                .matches
                .into_iter()
                .map(|m| self.street_match(&t.id, m))
                .collect::<Result<Vec<_>, _>>()?;
            return Ok(Tier {
                id: t.id,
                name: t.name,
                place: t.place,
                beat_start: t.beat_start,
                events,
                championship: None,
                promote_on: Some(promote.beat),
                titles_needed: 0,
                qualify_beat: None,
                win_reward: Some(win_reward),
                title_reward: None,
                champion_reward: None,
            });
        }

        ensure(!t.tournaments.is_empty(), || {
            format!("{at} has neither matches nor tournaments")
        })?;
        ensure(t.promote.is_none() && t.win_reward.is_none(), || {
            format!(
                "{at} has tournaments, so it promotes by its championship: drop promote and win_reward"
            )
        })?;
        let qualify = t
            .qualify
            .ok_or_else(|| TableError(format!("{at} has tournaments but no qualify")))?;
        ensure(
            (1..=t.tournaments.len()).contains(&(qualify.titles as usize)),
            || {
                format!(
                    "{at} needs {} titles for its championship but has {} tournaments",
                    qualify.titles,
                    t.tournaments.len()
                )
            },
        )?;
        self.beat(&format!("{at} qualify"), qualify.beat.as_ref())?;
        let championship = t
            .championship
            .ok_or_else(|| TableError(format!("{at} has tournaments but no championship")))?;
        let title_reward = self.reward(&format!("{at} title_reward"), t.title_reward)?;
        let champion_reward = self.reward(&format!("{at} champion_reward"), t.champion_reward)?;
        let events = t
            .tournaments
            .into_iter()
            .map(|e| self.tournament(&t.id, EventKind::Tournament, e))
            .collect::<Result<Vec<_>, _>>()?;
        let championship = self.tournament(&t.id, EventKind::Championship, championship)?;
        Ok(Tier {
            id: t.id,
            name: t.name,
            place: t.place,
            beat_start: t.beat_start,
            events,
            championship: Some(championship),
            promote_on: None,
            titles_needed: qualify.titles,
            qualify_beat: qualify.beat,
            win_reward: None,
            title_reward: Some(title_reward),
            champion_reward: Some(champion_reward),
        })
    }
}

impl Career {
    /// Parses the three career files and checks every reference, including
    /// reward items and badges against `progression`.
    pub fn from_strs(
        career: &str,
        characters: &str,
        story: &str,
        progression: &ProgressionTable,
    ) -> Result<Self, TableError> {
        let raw: RawCareer = parse_json(career, "career.json")?;
        let cast: RawCharacters = parse_json(characters, "characters.json")?;
        let story: RawStory = parse_json(story, "story.json")?;

        let mut people: Vec<Character> = Vec::with_capacity(cast.characters.len());
        for c in cast.characters {
            let at = format!("character '{}'", c.id);
            ensure(c.id != PLAYER_SPEAKER && c.id != NARRATOR_SPEAKER, || {
                format!("{at}: that id is reserved for story cards")
            })?;
            ensure(!people.iter().any(|o| o.id == c.id), || {
                format!("{at} is listed twice")
            })?;
            ensure((1..=10).contains(&c.strength), || {
                format!("{at} has strength {}; the scale is 1 to 10", c.strength)
            })?;
            let style = match c.style.as_deref() {
                None | Some("") => None,
                Some(s) => Some(parse_style(s).ok_or_else(|| {
                    TableError(format!(
                        "{at} has style '{s}'; use aggressive, defensive, trickster or steady"
                    ))
                })?),
            };
            people.push(Character {
                id: c.id,
                name: c.name,
                title: c.title,
                home: c.home,
                style,
                strength: c.strength,
                portrait_seed: c.portrait_seed,
                bio: c.bio,
            });
        }

        for (beat, cards) in &story.beats {
            for (i, card) in cards.iter().enumerate() {
                let s = card.speaker.as_str();
                ensure(
                    s == PLAYER_SPEAKER
                        || s == NARRATOR_SPEAKER
                        || people.iter().any(|c| c.id == s),
                    || {
                        format!(
                            "story beat '{beat}' card {}: speaker '{s}' is not in characters.json (nor 'you' or 'narrator')",
                            i + 1
                        )
                    },
                )?;
            }
        }
        for b in FIXED_BEATS {
            ensure(story.beats.contains_key(b), || {
                format!("story.json has no '{b}' beat, which the career shows by id")
            })?;
        }

        ensure(!raw.tiers.is_empty(), || "career.json has no tiers".into())?;
        let refs = Refs {
            characters: &people,
            beats: &story.beats,
            progression,
        };
        let mut tiers: Vec<Tier> = Vec::with_capacity(raw.tiers.len());
        let mut event_ids = BTreeSet::new();
        for rt in raw.tiers {
            ensure(!tiers.iter().any(|t| t.id == rt.id), || {
                format!("tier '{}' is listed twice", rt.id)
            })?;
            let tier = refs.tier(rt)?;
            for e in tier.events.iter().chain(tier.championship.iter()) {
                ensure(event_ids.insert(e.id.clone()), || {
                    format!("event id '{}' is used twice; ids are progress keys", e.id)
                })?;
            }
            tiers.push(tier);
        }

        Ok(Career {
            tiers,
            characters: people,
            beats: story.beats,
        })
    }

    pub fn tier(&self, id: &str) -> Option<&Tier> {
        self.tiers.iter().find(|t| t.id == id)
    }

    /// Every event, tier by tier: its matches or tournaments, then its
    /// championship.
    pub fn all_events(&self) -> impl Iterator<Item = &Event> {
        self.tiers
            .iter()
            .flat_map(|t| t.events.iter().chain(t.championship.iter()))
    }

    pub fn event(&self, id: &str) -> Option<&Event> {
        self.all_events().find(|e| e.id == id)
    }

    pub fn character(&self, id: &str) -> Option<&Character> {
        self.characters.iter().find(|c| c.id == id)
    }

    /// The cards of a story beat; empty when the beat has none.
    pub fn story(&self, beat: &str) -> &[Card] {
        self.beats.get(beat).map(Vec::as_slice).unwrap_or(&[])
    }

    fn completed_at(&self, i: usize, p: &CareerProgress) -> bool {
        let t = &self.tiers[i];
        match (&t.promote_on, &t.championship) {
            (Some(id), _) => p.won.contains(id),
            (None, Some(ch)) => p.won.contains(&ch.id),
            (None, None) => false,
        }
    }

    fn unlocked_at(&self, i: usize, p: &CareerProgress) -> bool {
        i == 0 || self.completed_at(i - 1, p)
    }

    fn titles_at(&self, i: usize, p: &CareerProgress) -> u32 {
        self.tiers[i]
            .events
            .iter()
            .filter(|e| e.kind == EventKind::Tournament && p.won.contains(&e.id))
            .count() as u32
    }

    fn tier_index(&self, id: &str) -> Option<usize> {
        self.tiers.iter().position(|t| t.id == id)
    }

    /// The first tier is always open; each later one opens when the one
    /// before is completed (its promoting match or its championship won).
    pub fn is_tier_unlocked(&self, tier_id: &str, p: &CareerProgress) -> bool {
        self.tier_index(tier_id)
            .is_some_and(|i| self.unlocked_at(i, p))
    }

    pub fn is_tier_completed(&self, tier_id: &str, p: &CareerProgress) -> bool {
        self.tier_index(tier_id)
            .is_some_and(|i| self.completed_at(i, p))
    }

    /// Tournament titles held in a tier. Championships are not titles.
    pub fn titles(&self, tier_id: &str, p: &CareerProgress) -> u32 {
        self.tier_index(tier_id).map_or(0, |i| self.titles_at(i, p))
    }

    pub fn total_titles(&self, p: &CareerProgress) -> u32 {
        (0..self.tiers.len()).map(|i| self.titles_at(i, p)).sum()
    }

    /// The highest unlocked tier: where the career map opens.
    pub fn current_tier(&self, p: &CareerProgress) -> &Tier {
        let i = (0..self.tiers.len())
            .rev()
            .find(|&i| self.unlocked_at(i, p))
            .unwrap_or(0);
        &self.tiers[i]
    }

    /// Whether an event can be played (won events stay playable).
    ///
    /// * A match opens when its tier is open and the match before it is won.
    /// * Every tournament of an open tier is open.
    /// * A championship opens when its tier is open and holds enough titles.
    pub fn is_unlocked(&self, event_id: &str, p: &CareerProgress) -> bool {
        for (i, t) in self.tiers.iter().enumerate() {
            if let Some(k) = t.events.iter().position(|e| e.id == event_id) {
                return self.unlocked_at(i, p)
                    && match t.events[k].kind {
                        EventKind::Match => k == 0 || p.won.contains(&t.events[k - 1].id),
                        _ => true,
                    };
            }
            if t.championship.as_ref().is_some_and(|c| c.id == event_id) {
                return self.unlocked_at(i, p) && self.titles_at(i, p) >= t.titles_needed;
            }
        }
        false
    }

    /// What winning an event pays now: the tier's `win_reward` for a match,
    /// `title_reward` for a tournament, `champion_reward` for its
    /// championship. `None` when the event is unknown, locked or already won:
    /// each is granted once.
    pub fn grant_for(&self, event_id: &str, p: &CareerProgress) -> Option<Reward> {
        if p.won.contains(event_id) || !self.is_unlocked(event_id, p) {
            return None;
        }
        let event = self.event(event_id)?;
        let tier = self.tier(&event.tier)?;
        match event.kind {
            EventKind::Match => tier.win_reward.clone(),
            EventKind::Tournament => tier.title_reward.clone(),
            EventKind::Championship => tier.champion_reward.clone(),
        }
    }

    /// [`Career::grant_for`], and on a grant the event is recorded as won.
    pub fn record_win(&self, event_id: &str, p: &mut CareerProgress) -> Option<Reward> {
        let reward = self.grant_for(event_id, p)?;
        p.won.insert(event_id.to_string());
        Some(reward)
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use serde_json::{Value, json};

    fn c() -> &'static Career {
        career()
    }

    fn won(ids: &[&str]) -> CareerProgress {
        CareerProgress {
            won: ids.iter().map(|s| s.to_string()).collect(),
        }
    }

    fn ids(prefix: &str, n: usize) -> Vec<String> {
        (1..=n).map(|k| format!("{prefix}{k}")).collect()
    }

    fn progress_of(ids: &[String]) -> CareerProgress {
        CareerProgress {
            won: ids.iter().cloned().collect(),
        }
    }

    /// The embedded files with one of them edited.
    fn edited(
        career: impl FnOnce(&mut Value),
        cast: impl FnOnce(&mut Value),
        story: impl FnOnce(&mut Value),
    ) -> Result<Career, TableError> {
        let mut a: Value = serde_json::from_str(CAREER_JSON).unwrap();
        let mut b: Value = serde_json::from_str(CHARACTERS_JSON).unwrap();
        let mut s: Value = serde_json::from_str(STORY_JSON).unwrap();
        career(&mut a);
        cast(&mut b);
        story(&mut s);
        Career::from_strs(
            &a.to_string(),
            &b.to_string(),
            &s.to_string(),
            progression::table(),
        )
    }

    fn none(_: &mut Value) {}

    #[test]
    fn the_embedded_career_data_is_valid() {
        let parsed = Career::from_strs(
            CAREER_JSON,
            CHARACTERS_JSON,
            STORY_JSON,
            progression::table(),
        );
        assert!(
            parsed.is_ok(),
            "career.json, characters.json or story.json has a bad reference: {}",
            parsed.unwrap_err()
        );
    }

    #[test]
    fn the_ladder_has_the_documented_shape() {
        let tiers: Vec<&str> = c().tiers.iter().map(|t| t.id.as_str()).collect();
        assert_eq!(tiers, ["street", "district", "state", "national"]);
        assert_eq!(c().tiers[0].events.len(), 6, "six Street matches");
        for t in &c().tiers[1..] {
            assert_eq!(t.events.len(), 8, "{}: eight tournaments", t.id);
            assert_eq!(t.titles_needed, 5, "{}: five titles to qualify", t.id);
            for e in &t.events {
                assert_eq!(e.rounds.len(), 3, "{}: a 3-round knockout", e.id);
            }
            let ch = t.championship.as_ref().unwrap();
            assert_eq!(
                ch.rounds.last().unwrap().boards,
                3,
                "{}: final is best of 3",
                ch.id
            );
        }
    }

    #[test]
    fn every_opponent_and_speaker_is_a_character() {
        for e in c().all_events() {
            for r in &e.rounds {
                assert!(
                    c().character(&r.opponent).is_some(),
                    "{}: {}",
                    e.id,
                    r.opponent
                );
            }
        }
        for (beat, cards) in &c().beats {
            for card in cards {
                let s = card.speaker.as_str();
                assert!(
                    s == PLAYER_SPEAKER || s == NARRATOR_SPEAKER || c().character(s).is_some(),
                    "{beat}: {s}"
                );
            }
        }
    }

    #[test]
    fn a_round_against_an_unknown_character_is_rejected() {
        let err = edited(
            |v| v["tiers"][1]["tournaments"][0]["rounds"][2]["opponent"] = "nobody".into(),
            none,
            none,
        )
        .unwrap_err();
        assert!(
            err.0.contains("'d1' round 3") && err.0.contains("nobody"),
            "{err}"
        );
    }

    #[test]
    fn a_street_match_against_an_unknown_character_is_rejected() {
        let err = edited(
            |v| v["tiers"][0]["matches"][0]["opponent"] = "nobody".into(),
            none,
            none,
        )
        .unwrap_err();
        assert!(err.0.contains("street-1"), "{err}");
    }

    #[test]
    fn a_card_by_an_unknown_speaker_is_rejected() {
        let err = edited(none, none, |v| {
            v["beats"]["intro"][1]["speaker"] = "ghost".into()
        })
        .unwrap_err();
        assert!(
            err.0.contains("'intro' card 2") && err.0.contains("ghost"),
            "{err}"
        );
    }

    #[test]
    fn removing_a_character_who_still_plays_is_rejected() {
        let err = edited(
            none,
            |v| {
                let cast = v["characters"].as_array_mut().unwrap();
                cast.retain(|c| c["id"] != "stanley");
            },
            none,
        )
        .unwrap_err();
        assert!(err.0.contains("stanley"), "{err}");
    }

    #[test]
    fn a_beat_missing_from_the_story_is_rejected() {
        for beat in [
            "district.final.win",
            "street.boss.before",
            "rival.street",
            "state.qualified",
            "national.start",
            "intro",
        ] {
            let err = edited(none, none, |v| {
                v["beats"].as_object_mut().unwrap().remove(beat);
            })
            .unwrap_err();
            assert!(err.0.contains(beat), "removing '{beat}': {err}");
        }
    }

    #[test]
    fn editing_story_text_needs_no_code_change() {
        let edited = edited(
            none,
            |v| v["characters"][0]["name"] = "Velu Thatha".into(),
            |v| v["beats"]["intro"][0]["text"] = "A new first line.".into(),
        )
        .unwrap();
        assert_eq!(edited.story("intro")[0].text, "A new first line.");
        assert_eq!(edited.character("mentor").unwrap().name, "Velu Thatha");
    }

    #[test]
    fn a_reward_naming_an_unknown_item_or_badge_is_rejected() {
        let err = edited(
            |v| v["tiers"][2]["champion_reward"]["items"][0] = "board.nowhere".into(),
            none,
            none,
        )
        .unwrap_err();
        assert!(err.0.contains("board.nowhere"), "{err}");
        let err = edited(
            |v| v["tiers"][3]["champion_reward"]["badge"] = "no_badge".into(),
            none,
            none,
        )
        .unwrap_err();
        assert!(err.0.contains("no_badge"), "{err}");
    }

    #[test]
    fn a_duplicate_event_id_is_rejected() {
        let err = edited(
            |v| v["tiers"][2]["tournaments"][0]["id"] = "d1".into(),
            none,
            none,
        )
        .unwrap_err();
        assert!(err.0.contains("'d1' is used twice"), "{err}");
    }

    #[test]
    fn a_repeated_key_in_a_career_file_is_rejected() {
        // A repeated beat would otherwise keep the last copy in Rust's map;
        // C# rejects every repeated key, so Rust must too.
        let story = STORY_JSON.replacen("\"beats\": {", "\"beats\": { \"intro\": [],", 1);
        let cast =
            CHARACTERS_JSON.replacen("\"version\": 1,", "\"version\": 1, \"version\": 2,", 1);
        let career = CAREER_JSON.replacen("\"version\": 1,", "\"version\": 1, \"version\": 2,", 1);
        for (file, a, b, s) in [
            ("story.json", CAREER_JSON, CHARACTERS_JSON, story.as_str()),
            ("characters.json", CAREER_JSON, cast.as_str(), STORY_JSON),
            ("career.json", career.as_str(), CHARACTERS_JSON, STORY_JSON),
        ] {
            let err = Career::from_strs(a, b, s, progression::table()).unwrap_err();
            assert!(
                err.0.starts_with(file) && err.0.contains("duplicate"),
                "{file}: {err}"
            );
        }
    }

    #[test]
    fn a_strength_off_the_scale_is_rejected() {
        let err = edited(
            |v| v["tiers"][3]["championship"]["rounds"][1]["strength"] = 11.into(),
            none,
            none,
        )
        .unwrap_err();
        assert!(err.0.contains("national-champ"), "{err}");
    }

    #[test]
    fn needing_more_titles_than_tournaments_is_rejected() {
        let err = edited(
            |v| v["tiers"][1]["qualify"]["titles"] = 9.into(),
            none,
            none,
        )
        .unwrap_err();
        assert!(err.0.contains("district"), "{err}");
    }

    #[test]
    fn street_matches_unlock_one_after_another() {
        let p = CareerProgress::default();
        assert!(c().is_unlocked("street-1", &p));
        assert!(!c().is_unlocked("street-2", &p));
        let p = won(&["street-1"]);
        assert!(
            c().is_unlocked("street-1", &p),
            "a won match stays playable"
        );
        assert!(c().is_unlocked("street-2", &p));
        assert!(!c().is_unlocked("street-3", &p));
    }

    #[test]
    fn beating_the_street_boss_unlocks_district() {
        let street = ids("street-", 5);
        let p = progress_of(&street);
        assert!(!c().is_tier_unlocked("district", &p));
        assert!(!c().is_unlocked("d1", &p));
        let p = progress_of(&ids("street-", 6));
        assert!(c().is_tier_unlocked("district", &p));
        assert!(c().is_tier_completed("street", &p));
        assert_eq!(c().current_tier(&p).id, "district");
    }

    #[test]
    fn all_tournaments_of_an_unlocked_tier_are_open() {
        let p = progress_of(&ids("street-", 6));
        for e in &c().tier("district").unwrap().events {
            assert!(c().is_unlocked(&e.id, &p), "{}", e.id);
        }
        for e in &c().tier("state").unwrap().events {
            assert!(
                !c().is_unlocked(&e.id, &p),
                "{} belongs to a locked tier",
                e.id
            );
        }
    }

    #[test]
    fn the_championship_opens_at_five_titles() {
        let street = ids("street-", 6);
        let four = progress_of(&[street.clone(), ids("d", 4)].concat());
        assert_eq!(c().titles("district", &four), 4);
        assert!(!c().is_unlocked("district-champ", &four));
        let five = progress_of(&[street, vec!["d8".to_string()], ids("d", 4)].concat());
        assert_eq!(c().titles("district", &five), 5);
        assert!(
            c().is_unlocked("district-champ", &five),
            "any five titles qualify"
        );
    }

    #[test]
    fn titles_in_a_locked_tier_do_not_open_its_championship() {
        let p = progress_of(&ids("d", 8));
        assert_eq!(c().titles("district", &p), 8);
        assert!(!c().is_unlocked("district-champ", &p));
    }

    #[test]
    fn winning_a_championship_unlocks_the_next_tier() {
        let mut won_ids = [ids("street-", 6), ids("d", 5)].concat();
        let p = progress_of(&won_ids);
        assert!(!c().is_tier_unlocked("state", &p));
        won_ids.push("district-champ".into());
        let p = progress_of(&won_ids);
        assert!(c().is_tier_unlocked("state", &p));
        assert!(c().is_unlocked("s1", &p));
        assert_eq!(c().current_tier(&p).id, "state");
    }

    #[test]
    fn championships_are_not_titles() {
        let p = progress_of(
            &[
                ids("street-", 6),
                ids("d", 5),
                vec!["district-champ".into()],
            ]
            .concat(),
        );
        assert_eq!(c().titles("district", &p), 5);
        assert_eq!(c().total_titles(&p), 5);
        assert_eq!(c().titles("street", &p), 0, "street matches are not titles");
    }

    #[test]
    fn the_current_tier_is_the_highest_unlocked() {
        assert_eq!(c().current_tier(&CareerProgress::default()).id, "street");
        let all = progress_of(&c().all_events().map(|e| e.id.clone()).collect::<Vec<_>>());
        assert_eq!(c().current_tier(&all).id, "national");
        assert!(c().is_tier_completed("national", &all));
    }

    #[test]
    fn grants_follow_the_tier_rewards() {
        let p = CareerProgress::default();
        let street = c().grant_for("street-1", &p).unwrap();
        assert_eq!((street.coins, street.xp), (60, 40));

        let p = progress_of(&ids("street-", 6));
        let title = c().grant_for("d3", &p).unwrap();
        assert_eq!((title.coins, title.xp), (200, 150));

        let p = progress_of(&[ids("street-", 6), ids("d", 5)].concat());
        let champ = c().grant_for("district-champ", &p).unwrap();
        assert_eq!(champ.coins, 1000);
        assert_eq!(champ.items, ["board.chennai", "striker.district"]);
        assert_eq!(champ.badges, ["district_champion"]);
        assert_eq!(champ.title, None);

        let all_but = c()
            .all_events()
            .filter(|e| e.id != "national-champ")
            .map(|e| e.id.clone())
            .collect::<Vec<_>>();
        let national = c()
            .grant_for("national-champ", &progress_of(&all_but))
            .unwrap();
        assert_eq!(national.coins, 4000);
        assert_eq!(national.title.as_deref(), Some("National Champion"));
    }

    #[test]
    fn a_won_event_is_granted_only_once() {
        let mut p = CareerProgress::default();
        assert!(c().record_win("street-1", &mut p).is_some());
        assert!(c().record_win("street-1", &mut p).is_none());
        assert!(c().grant_for("street-1", &p).is_none());
        assert_eq!(p.won.len(), 1);
    }

    #[test]
    fn a_locked_or_unknown_event_grants_nothing() {
        let mut p = CareerProgress::default();
        assert!(c().record_win("street-3", &mut p).is_none());
        assert!(c().record_win("district-champ", &mut p).is_none());
        assert!(c().record_win("no-such-event", &mut p).is_none());
        assert!(p.won.is_empty(), "a refused win is not recorded");
        assert!(!c().is_unlocked("no-such-event", &p));
    }

    #[test]
    fn lookups_find_characters_events_and_beats() {
        assert_eq!(
            c().character("harbour_raja").unwrap().style,
            Some(Style::Trickster)
        );
        assert!(c().character("nobody").is_none());
        let boss = c().event("street-6").unwrap();
        assert!(boss.boss);
        assert_eq!(boss.kind, EventKind::Match);
        assert_eq!(
            boss.rounds[0].beat_after.as_deref(),
            Some("street.boss.after")
        );
        assert_eq!(
            c().event("national-champ").unwrap().kind,
            EventKind::Championship
        );
        assert!(!c().story("intro").is_empty());
        assert!(c().story("no.such.beat").is_empty());
    }

    #[test]
    fn a_character_without_a_style_never_plays_a_style() {
        let edited = edited(
            none,
            |v| {
                v["characters"][0]["style"] = "".into();
                v["characters"][1].as_object_mut().unwrap().remove("style");
            },
            none,
        )
        .unwrap();
        assert_eq!(edited.character("mentor").unwrap().style, None);
        assert_eq!(edited.character("rival").unwrap().style, None);
        let err = edited_style("sneaky").unwrap_err();
        assert!(err.0.contains("sneaky"), "{err}");
    }

    fn edited_style(style: &str) -> Result<Career, TableError> {
        let style = json!(style);
        edited(none, |v| v["characters"][0]["style"] = style, none)
    }
}
