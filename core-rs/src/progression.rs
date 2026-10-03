//! Progression tables (XP curve, ranks, rewards, daily loop, missions),
//! embedded from the shared progression.json. Mirrored by
//! Carrom.Core/ProgressionTable.cs.
//!
//! The server grants from these functions, never from amounts a client sends;
//! the phone runs the C# twin to show the same numbers offline. Everything is
//! integer arithmetic, and `conformance/progression_corpus.json`
//! (`cargo run --example gen_progression_corpus`) holds the twin to this file.
//! Readings of the table that the JSON leaves open are written down in
//! `docs/design/overhaul.md` section 4b.

use std::collections::{BTreeMap, BTreeSet};
use std::fmt;
use std::str::FromStr;
use std::sync::OnceLock;

use serde::de::{self, DeserializeOwned, Deserializer, MapAccess, SeqAccess, Visitor};
use serde::{Deserialize, Serialize};

/// The shared table, exactly as the Unity client ships it.
pub const PROGRESSION_JSON: &str =
    include_str!("../../unity/Assets/Carrom/Resources/Carrom/Data/progression.json");

/// Levels saturate here so the C# twin, whose level is an `int`, agrees at
/// absurd totals too. Reaching it takes about 4.5e13 XP.
pub const MAX_LEVEL: u32 = 2_147_483_647;

/// Every amount in a table stays within this, so products such as
/// `per_level * level` and `own_piece * pieces` cannot overflow an i64.
pub const MAX_AMOUNT: i64 = 1_000_000_000;

/// Counts, levels and hours are `u32` here but `int` in the C# twin, so a
/// table may not exceed the largest `int`: what the server loads, the phone
/// must load too.
pub const MAX_COUNT: u32 = 2_147_483_647;

/// The badge event whose target is a division id rather than a count.
pub const DIVISION_EVENT: &str = "ranked.division";

/// A table that is not valid JSON for its shape, or breaks one of its rules.
#[derive(Debug, Clone, PartialEq, Eq, thiserror::Error)]
#[error("{0}")]
pub struct TableError(pub String);

pub(crate) fn ensure(ok: bool, msg: impl FnOnce() -> String) -> Result<(), TableError> {
    if ok { Ok(()) } else { Err(TableError(msg())) }
}

pub(crate) fn amount(value: i64, what: &str) -> Result<i64, TableError> {
    ensure((0..=MAX_AMOUNT).contains(&value), || {
        format!("{what} is {value}; amounts must be within 0..={MAX_AMOUNT}")
    })?;
    Ok(value)
}

pub(crate) fn count(value: u32, what: &str) -> Result<u32, TableError> {
    ensure(value <= MAX_COUNT, || {
        format!("{what} is {value}; counts must be within 0..={MAX_COUNT}")
    })?;
    Ok(value)
}

/// Reads one of the shared table files. Any object that repeats a key is an
/// error: serde rejects a repeated struct field but lets the last key win in
/// a map (and never looks at unknown fields), while the C# twin rejects every
/// repeat. Checking the whole document first gives both the same rule.
pub(crate) fn parse_json<T: DeserializeOwned>(json: &str, file: &str) -> Result<T, TableError> {
    serde_json::from_str::<UniqueKeys>(json)
        .and_then(|_| serde_json::from_str(json))
        .map_err(|e| TableError(format!("{file}: {e}")))
}

/// Any JSON value, accepted only if none of its objects repeats a key.
struct UniqueKeys;

impl<'de> Deserialize<'de> for UniqueKeys {
    fn deserialize<D: Deserializer<'de>>(d: D) -> Result<Self, D::Error> {
        d.deserialize_any(UniqueKeys)
    }
}

impl<'de> Visitor<'de> for UniqueKeys {
    type Value = UniqueKeys;

    fn expecting(&self, f: &mut fmt::Formatter) -> fmt::Result {
        f.write_str("any JSON value")
    }

    fn visit_bool<E: de::Error>(self, _: bool) -> Result<Self, E> {
        Ok(UniqueKeys)
    }

    fn visit_i64<E: de::Error>(self, _: i64) -> Result<Self, E> {
        Ok(UniqueKeys)
    }

    fn visit_u64<E: de::Error>(self, _: u64) -> Result<Self, E> {
        Ok(UniqueKeys)
    }

    fn visit_f64<E: de::Error>(self, _: f64) -> Result<Self, E> {
        Ok(UniqueKeys)
    }

    fn visit_str<E: de::Error>(self, _: &str) -> Result<Self, E> {
        Ok(UniqueKeys)
    }

    fn visit_unit<E: de::Error>(self) -> Result<Self, E> {
        Ok(UniqueKeys)
    }

    fn visit_seq<A: SeqAccess<'de>>(self, mut seq: A) -> Result<Self, A::Error> {
        while seq.next_element::<UniqueKeys>()?.is_some() {}
        Ok(UniqueKeys)
    }

    fn visit_map<A: MapAccess<'de>>(self, mut map: A) -> Result<Self, A::Error> {
        let mut seen = BTreeSet::new();
        while let Some(key) = map.next_key::<String>()? {
            if seen.contains(&key) {
                return Err(de::Error::custom(format_args!("duplicate key '{key}'")));
            }
            map.next_value::<UniqueKeys>()?;
            seen.insert(key);
        }
        Ok(UniqueKeys)
    }
}

/// What a grant contains. Empty fields mean "none of this".
#[derive(Debug, Clone, Default, PartialEq, Eq, Serialize, Deserialize)]
pub struct Reward {
    pub coins: i64,
    pub room_cards: i64,
    pub xp: i64,
    /// Cosmetic item ids, keys of progression.json `items`.
    pub items: Vec<String>,
    /// Badge ids, from progression.json `badges`.
    pub badges: Vec<String>,
    /// A player title shown on the profile, e.g. "National Champion".
    pub title: Option<String>,
}

impl Reward {
    pub fn is_empty(&self) -> bool {
        self.coins == 0
            && self.room_cards == 0
            && self.xp == 0
            && self.items.is_empty()
            && self.badges.is_empty()
            && self.title.is_none()
    }
}

/// A reward as the JSON files write it, before it is checked.
#[derive(Debug, Default, Deserialize)]
#[serde(default)]
pub(crate) struct RawReward {
    pub coins: i64,
    pub room_cards: i64,
    pub xp: i64,
    pub items: Vec<String>,
    pub badge: Option<String>,
    pub title: Option<String>,
    pub chapter_board: bool,
}

impl RawReward {
    /// Checks the amounts, and that every item and badge it names exists.
    pub(crate) fn into_reward(
        self,
        what: &str,
        items: &BTreeMap<String, Item>,
        badges: &[Badge],
    ) -> Result<Reward, TableError> {
        for id in &self.items {
            ensure(items.contains_key(id), || {
                format!("{what} grants item '{id}', which is not in progression.json items")
            })?;
        }
        if let Some(b) = &self.badge {
            ensure(badges.iter().any(|x| &x.id == b), || {
                format!("{what} grants badge '{b}', which is not in progression.json badges")
            })?;
        }
        Ok(Reward {
            coins: amount(self.coins, &format!("{what} coins"))?,
            room_cards: amount(self.room_cards, &format!("{what} room_cards"))?,
            xp: amount(self.xp, &format!("{what} xp"))?,
            items: self.items,
            badges: self.badge.into_iter().collect(),
            title: self.title,
        })
    }
}

/// How much XP each kind of play is worth.
#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
pub struct XpTable {
    /// From this level on, every level costs `cap_xp`.
    pub cap_level: u32,
    pub cap_xp: i64,
    pub online_win: i64,
    pub online_loss: i64,
    /// An online loss with fewer strikes than this (a quit) earns nothing.
    pub online_min_shots: u32,
    pub own_piece: i64,
    pub queen_cover: i64,
    pub match_bonus_cap: i64,
    pub first_win_of_day: i64,
    pub computer_win: i64,
    pub computer_loss: i64,
    pub computer_daily_cap: i64,
    pub stage_first_clear: i64,
    pub stage_star: i64,
    pub mission: i64,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
pub struct Rank {
    /// The first level of this band.
    pub from: u32,
    pub name: String,
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct LevelRewards {
    pub coins_base: i64,
    pub coins_per_level: i64,
    pub coins_cap: i64,
    pub room_card_every: u32,
    /// Level → the cosmetic earned on reaching it.
    pub items: BTreeMap<u32, String>,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize)]
pub struct FreeChest {
    pub cooldown_hours: u32,
    pub max_banked: u32,
    pub contents: Reward,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
pub struct MissionDef {
    pub id: String,
    pub text: String,
    /// The counter that advances it: "games", "wins", "pieces", …
    pub metric: String,
    pub target: u32,
    pub coins: i64,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize)]
pub struct Checkpoint {
    pub reward: Reward,
    /// Finishing this stage also unlocks the chapter's board (journey.json names it).
    pub chapter_board: bool,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
pub struct StarRoad {
    /// One road reward per this many Journey stars in total.
    pub every: u32,
    pub coins: i64,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize)]
pub struct Item {
    pub id: String,
    pub name: String,
    /// "striker", "coin_set" or "board".
    pub kind: String,
    /// Where it is earned when not by level ("career", "ranked").
    pub source: Option<String>,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
pub struct Division {
    pub id: String,
    pub name: String,
    /// The lowest rating in this division.
    pub from: i64,
}

/// What a badge waits for: a count of its event (1 when the file gives no
/// target), or, for `ranked.division`, a division id.
#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(untagged)]
pub enum BadgeTarget {
    Count(u32),
    Division(String),
}

fn once() -> BadgeTarget {
    BadgeTarget::Count(1)
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
pub struct Badge {
    pub id: String,
    pub name: String,
    /// "career", "online", "skill", "training", "level".
    pub group: String,
    pub text: String,
    /// The counter or milestone that earns it, e.g. "online.wins".
    pub event: String,
    #[serde(default = "once")]
    pub target: BadgeTarget,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum GameKind {
    Online,
    Computer,
    /// Two people on one phone: nothing to verify, so it earns nothing.
    PassAndPlay,
}

/// The facts of a finished game that its XP depends on.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
pub struct GameXpInput {
    pub kind: GameKind,
    pub won: bool,
    /// Pieces the player pocketed for themselves.
    pub own_pieces: u32,
    pub queens: u32,
    /// Strikes the player took.
    pub shots: u32,
    /// No online win has been credited yet today (UTC). Only the caller knows.
    pub first_win_today: bool,
    /// XP already earned from computer games today (UTC), for the daily cap.
    pub computer_xp_today: i64,
}

/// XP for one game, by source. `total` is what is credited: for a computer
/// game it can be less than the parts, because of the daily cap.
#[derive(Debug, Clone, Copy, Default, PartialEq, Eq, Serialize, Deserialize)]
pub struct GameXp {
    pub base: i64,
    pub bonus: i64,
    pub first_win: i64,
    pub total: i64,
}

/// Where a total of XP puts a player.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
pub struct LevelProgress {
    pub level: u32,
    pub xp_into_level: i64,
    pub xp_for_next: i64,
}

#[derive(Debug, Clone)]
pub struct ProgressionTable {
    pub xp: XpTable,
    pub ranks: Vec<Rank>,
    pub level_rewards: LevelRewards,
    pub daily: Vec<Reward>,
    pub free_chest: FreeChest,
    pub missions_per_day: usize,
    pub mission_pool: Vec<MissionDef>,
    pub first_clear_coins: i64,
    /// Stage number within a chapter → its checkpoint.
    pub checkpoints: BTreeMap<u32, Checkpoint>,
    pub star_road: StarRoad,
    pub items: BTreeMap<String, Item>,
    pub start_rating: i64,
    pub placement_games: u32,
    pub divisions: Vec<Division>,
    pub division_rewards: BTreeMap<String, Reward>,
    pub badges: Vec<Badge>,
}

/// The embedded table, parsed on first use.
pub fn table() -> &'static ProgressionTable {
    static TABLE: OnceLock<ProgressionTable> = OnceLock::new();
    TABLE.get_or_init(|| {
        PROGRESSION_JSON
            .parse()
            .unwrap_or_else(|e| panic!("embedded progression.json is invalid: {e}"))
    })
}

#[derive(Deserialize)]
struct RawTable {
    xp: XpTable,
    ranks: Vec<Rank>,
    level_rewards: RawLevelRewards,
    daily: RawDaily,
    free_chest: RawFreeChest,
    missions: RawMissions,
    journey: RawJourney,
    items: BTreeMap<String, RawItem>,
    ranked: RawRanked,
    badges: Vec<Badge>,
}

#[derive(Deserialize)]
struct RawLevelRewards {
    coins_base: i64,
    coins_per_level: i64,
    coins_cap: i64,
    room_card_every: u32,
    #[serde(default)]
    items: BTreeMap<String, String>,
}

#[derive(Deserialize)]
struct RawDaily {
    days: Vec<RawReward>,
}

#[derive(Deserialize)]
struct RawFreeChest {
    cooldown_hours: u32,
    max_banked: u32,
    contents: RawReward,
}

#[derive(Deserialize)]
struct RawMissions {
    per_day: usize,
    pool: Vec<MissionDef>,
}

#[derive(Deserialize)]
struct RawJourney {
    first_clear_coins: i64,
    #[serde(default)]
    checkpoints: BTreeMap<String, RawReward>,
    star_road: StarRoad,
}

#[derive(Deserialize)]
struct RawItem {
    name: String,
    kind: String,
    #[serde(default)]
    source: Option<String>,
}

#[derive(Deserialize)]
struct RawRanked {
    start_rating: i64,
    divisions: Vec<Division>,
    #[serde(default)]
    division_reward: BTreeMap<String, RawReward>,
    placement_games: u32,
}

/// A level or stage number used as a map key: plain digits with no leading
/// zero, within an `int`. Only one spelling per number is allowed, so "4" and
/// "04" cannot both name level 4 and leave the choice between them to each
/// twin's map order.
fn parse_key(key: &str, what: &str) -> Result<u32, TableError> {
    let err = || {
        TableError(format!(
            "{what} key '{key}' is not a whole number up to {MAX_COUNT} written in plain digits with no leading zero"
        ))
    };
    if key.is_empty() || !key.bytes().all(|b| b.is_ascii_digit()) {
        return Err(err());
    }
    match key.parse::<u32>() {
        Ok(n) if n <= MAX_COUNT && n.to_string() == key => Ok(n),
        _ => Err(err()),
    }
}

impl FromStr for ProgressionTable {
    type Err = TableError;

    fn from_str(json: &str) -> Result<Self, TableError> {
        let raw: RawTable = parse_json(json, "progression.json")?;

        let x = &raw.xp;
        ensure((1..=10_000).contains(&x.cap_level), || {
            format!(
                "xp.cap_level is {}; it must be within 1..=10000",
                x.cap_level
            )
        })?;
        ensure(x.cap_xp > 0, || "xp.cap_xp must be positive".into())?;
        for (name, v) in [
            ("cap_xp", x.cap_xp),
            ("online_win", x.online_win),
            ("online_loss", x.online_loss),
            ("own_piece", x.own_piece),
            ("queen_cover", x.queen_cover),
            ("match_bonus_cap", x.match_bonus_cap),
            ("first_win_of_day", x.first_win_of_day),
            ("computer_win", x.computer_win),
            ("computer_loss", x.computer_loss),
            ("computer_daily_cap", x.computer_daily_cap),
            ("stage_first_clear", x.stage_first_clear),
            ("stage_star", x.stage_star),
            ("mission", x.mission),
        ] {
            amount(v, &format!("xp.{name}"))?;
        }
        count(x.online_min_shots, "xp.online_min_shots")?;

        ensure(!raw.ranks.is_empty(), || "ranks is empty".into())?;
        ensure(raw.ranks[0].from == 1, || {
            "the first rank must start at level 1".into()
        })?;
        for r in &raw.ranks {
            count(r.from, &format!("rank '{}' from", r.name))?;
        }
        for w in raw.ranks.windows(2) {
            ensure(w[0].from < w[1].from, || {
                format!("rank '{}' must start after '{}'", w[1].name, w[0].name)
            })?;
        }

        let mut items = BTreeMap::new();
        for (id, it) in raw.items {
            let item = Item {
                id: id.clone(),
                name: it.name,
                kind: it.kind,
                source: it.source,
            };
            items.insert(id, item);
        }

        let mut badge_ids = BTreeSet::new();
        for b in &raw.badges {
            ensure(badge_ids.insert(b.id.as_str()), || {
                format!("badge '{}' is listed twice", b.id)
            })?;
            match &b.target {
                BadgeTarget::Division(d) => {
                    ensure(b.event == DIVISION_EVENT, || {
                        format!(
                            "badge '{}' has a text target, which only {DIVISION_EVENT} badges may have",
                            b.id
                        )
                    })?;
                    ensure(raw.ranked.divisions.iter().any(|x| &x.id == d), || {
                        format!(
                            "badge '{}' targets division '{d}', which does not exist",
                            b.id
                        )
                    })?;
                }
                BadgeTarget::Count(n) => {
                    ensure(b.event != DIVISION_EVENT, || {
                        format!("badge '{}' must target a division id", b.id)
                    })?;
                    ensure(*n >= 1, || format!("badge '{}' has a target of 0", b.id))?;
                    count(*n, &format!("badge '{}' target", b.id))?;
                }
            }
        }

        let lr = raw.level_rewards;
        ensure(lr.room_card_every >= 1, || {
            "level_rewards.room_card_every must be at least 1".into()
        })?;
        count(lr.room_card_every, "level_rewards.room_card_every")?;
        let mut level_items = BTreeMap::new();
        for (k, id) in lr.items {
            let level = parse_key(&k, "level_rewards.items")?;
            ensure(level >= 2, || {
                format!("level_rewards.items: level {level} is never reached by levelling up")
            })?;
            ensure(items.contains_key(&id), || {
                format!(
                    "level_rewards.items: level {level} grants item '{id}', which is not in items"
                )
            })?;
            level_items.insert(level, id);
        }
        let level_rewards = LevelRewards {
            coins_base: amount(lr.coins_base, "level_rewards.coins_base")?,
            coins_per_level: amount(lr.coins_per_level, "level_rewards.coins_per_level")?,
            coins_cap: amount(lr.coins_cap, "level_rewards.coins_cap")?,
            room_card_every: lr.room_card_every,
            items: level_items,
        };

        ensure(!raw.daily.days.is_empty(), || "daily.days is empty".into())?;
        let daily = raw
            .daily
            .days
            .into_iter()
            .enumerate()
            .map(|(i, r)| r.into_reward(&format!("daily day {}", i + 1), &items, &raw.badges))
            .collect::<Result<Vec<_>, _>>()?;

        let free_chest = FreeChest {
            cooldown_hours: count(raw.free_chest.cooldown_hours, "free_chest.cooldown_hours")?,
            max_banked: count(raw.free_chest.max_banked, "free_chest.max_banked")?,
            contents: raw
                .free_chest
                .contents
                .into_reward("free_chest", &items, &raw.badges)?,
        };

        let m = raw.missions;
        ensure((1..=m.pool.len()).contains(&m.per_day), || {
            format!(
                "missions.per_day is {} with a pool of {}; a day cannot repeat a mission",
                m.per_day,
                m.pool.len()
            )
        })?;
        for (i, mission) in m.pool.iter().enumerate() {
            ensure(!m.pool[..i].iter().any(|o| o.id == mission.id), || {
                format!("mission '{}' is listed twice", mission.id)
            })?;
            ensure(mission.target >= 1, || {
                format!("mission '{}' has a target of 0", mission.id)
            })?;
            count(mission.target, &format!("mission '{}' target", mission.id))?;
            amount(mission.coins, &format!("mission '{}' coins", mission.id))?;
        }

        let j = raw.journey;
        let mut checkpoints = BTreeMap::new();
        for (k, r) in j.checkpoints {
            let stage = parse_key(&k, "journey.checkpoints")?;
            let chapter_board = r.chapter_board;
            let reward = r.into_reward(&format!("checkpoint {stage}"), &items, &raw.badges)?;
            checkpoints.insert(
                stage,
                Checkpoint {
                    reward,
                    chapter_board,
                },
            );
        }
        ensure(j.star_road.every >= 1, || {
            "journey.star_road.every must be at least 1".into()
        })?;
        count(j.star_road.every, "journey.star_road.every")?;
        amount(j.star_road.coins, "journey.star_road.coins")?;

        let r = raw.ranked;
        ensure(!r.divisions.is_empty(), || {
            "ranked.divisions is empty".into()
        })?;
        for w in r.divisions.windows(2) {
            ensure(w[0].from < w[1].from, || {
                format!("division '{}' must start above '{}'", w[1].id, w[0].id)
            })?;
        }
        let mut division_rewards = BTreeMap::new();
        for (id, reward) in r.division_reward {
            ensure(r.divisions.iter().any(|d| d.id == id), || {
                format!("ranked.division_reward names division '{id}', which does not exist")
            })?;
            let reward = reward.into_reward(&format!("division {id}"), &items, &raw.badges)?;
            division_rewards.insert(id, reward);
        }

        Ok(ProgressionTable {
            xp: raw.xp,
            ranks: raw.ranks,
            level_rewards,
            daily,
            free_chest,
            missions_per_day: m.per_day,
            mission_pool: m.pool,
            first_clear_coins: amount(j.first_clear_coins, "journey.first_clear_coins")?,
            checkpoints,
            star_road: j.star_road,
            items,
            start_rating: r.start_rating,
            placement_games: count(r.placement_games, "ranked.placement_games")?,
            divisions: r.divisions,
            division_rewards,
            badges: raw.badges,
        })
    }
}

impl ProgressionTable {
    /// XP to go from `level` to the next: `3·L·(L+40)/2`, then a flat
    /// `cap_xp` from `cap_level` on. Levels start at 1; 0 reads as 1.
    pub fn xp_to_next(&self, level: u32) -> i64 {
        let level = level.max(1);
        if level >= self.xp.cap_level {
            return self.xp.cap_xp;
        }
        let l = i64::from(level);
        3 * l * (l + 40) / 2
    }

    /// Total XP a new player needs to reach `level` (0 for level 1).
    pub fn total_xp_to_reach(&self, level: u32) -> i64 {
        let level = level.max(1);
        let curved = level.min(self.xp.cap_level);
        let below: i64 = (1..curved).map(|l| self.xp_to_next(l)).sum();
        below + i64::from(level - curved) * self.xp.cap_xp
    }

    /// The level a total of XP reaches, and how far into it. Negative totals
    /// read as 0. The level saturates at [`MAX_LEVEL`], where the XP left
    /// over stays in `xp_into_level`.
    pub fn level_for_total_xp(&self, total: i64) -> LevelProgress {
        let mut rest = total.max(0);
        let mut level = 1u32;
        while level < self.xp.cap_level {
            let need = self.xp_to_next(level);
            if rest < need {
                return LevelProgress {
                    level,
                    xp_into_level: rest,
                    xp_for_next: need,
                };
            }
            rest -= need;
            level += 1;
        }
        let extra = (rest / self.xp.cap_xp).min(i64::from(MAX_LEVEL - level));
        rest -= extra * self.xp.cap_xp;
        LevelProgress {
            level: level + extra as u32,
            xp_into_level: rest,
            xp_for_next: self.xp.cap_xp,
        }
    }

    /// The rank band holding `level`: the last whose `from` is at most it.
    pub fn rank_for(&self, level: u32) -> &Rank {
        self.ranks
            .iter()
            .rev()
            .find(|r| r.from <= level)
            .unwrap_or(&self.ranks[0])
    }

    /// What reaching `level` pays: `min(base + per_level·L, cap)` coins, a
    /// room card every `room_card_every` levels, and that level's item.
    /// Everyone starts at level 1, so levels below 2 pay nothing.
    pub fn level_reward(&self, level: u32) -> Reward {
        if level < 2 {
            return Reward::default();
        }
        let lr = &self.level_rewards;
        Reward {
            coins: (lr.coins_base + lr.coins_per_level * i64::from(level)).min(lr.coins_cap),
            room_cards: i64::from(level.is_multiple_of(lr.room_card_every)),
            items: lr.items.get(&level).cloned().into_iter().collect(),
            ..Reward::default()
        }
    }

    /// The calendar reward for the `index`-th claim (0-based). The loop
    /// never resets, so the index wraps every 7 (Euclidean, for negatives).
    pub fn daily_reward(&self, index: i64) -> &Reward {
        &self.daily[index.rem_euclid(self.daily.len() as i64) as usize]
    }

    /// The missions of UTC day `day` (days since 1970-01-01): mission k is
    /// `pool[(d·7 + k·3) mod len]`, stepping +1 past any already picked that
    /// day. `mod` is Euclidean, so days before 1970 work too.
    pub fn missions_for_day(&self, day: i64) -> Vec<&MissionDef> {
        let len = self.mission_pool.len();
        let start = day.rem_euclid(len as i64) as usize * 7;
        let mut picked: Vec<usize> = Vec::with_capacity(self.missions_per_day);
        for k in 0..self.missions_per_day {
            let mut i = (start + k * 3) % len;
            while picked.contains(&i) {
                i = (i + 1) % len;
            }
            picked.push(i);
        }
        picked.into_iter().map(|i| &self.mission_pool[i]).collect()
    }

    pub fn mission(&self, id: &str) -> Option<&MissionDef> {
        self.mission_pool.iter().find(|m| m.id == id)
    }

    /// A finished mission pays its coins plus the table's mission XP.
    pub fn mission_reward(&self, id: &str) -> Option<Reward> {
        self.mission(id).map(|m| Reward {
            coins: m.coins,
            xp: self.xp.mission,
            ..Reward::default()
        })
    }

    /// The checkpoint at stage `stage` (1-based, within a chapter), if any.
    pub fn checkpoint_reward(&self, stage: u32) -> Option<&Checkpoint> {
        self.checkpoints.get(&stage)
    }

    /// What earning a stage's `star`-th star pays (granted once per star,
    /// ledger key `stage:{id}:star{n}`). The first star is the first clear.
    pub fn stage_star_reward(&self, star: u32) -> Reward {
        match star {
            1 => Reward {
                coins: self.first_clear_coins,
                xp: self.xp.stage_first_clear + self.xp.stage_star,
                ..Reward::default()
            },
            2 | 3 => Reward {
                xp: self.xp.stage_star,
                ..Reward::default()
            },
            _ => Reward::default(),
        }
    }

    /// How many Star Road rewards `stars` Journey stars in total have earned.
    pub fn star_road_steps(&self, stars: u32) -> u32 {
        stars / self.star_road.every
    }

    /// The `step`-th Star Road reward (1-based); nothing for step 0.
    pub fn star_road_reward(&self, step: u32) -> Reward {
        if step == 0 {
            return Reward::default();
        }
        Reward {
            coins: self.star_road.coins,
            ..Reward::default()
        }
    }

    /// XP for one finished game.
    ///
    /// * Online pays a win or a loss, but a loss with fewer than
    ///   `online_min_shots` strikes (a quit) pays nothing at all. The first
    ///   online win of the day adds `first_win_of_day`.
    /// * Computer pays a win or a loss, clipped so the day's computer XP
    ///   never passes `computer_daily_cap`.
    /// * Both add the match bonus (own pieces and queen covers), capped.
    /// * Pass and play pays nothing.
    pub fn game_xp(&self, g: &GameXpInput) -> GameXp {
        let x = &self.xp;
        let bonus = (x.own_piece * i64::from(g.own_pieces) + x.queen_cover * i64::from(g.queens))
            .min(x.match_bonus_cap);
        match g.kind {
            GameKind::PassAndPlay => GameXp::default(),
            GameKind::Online => {
                if !g.won && g.shots < x.online_min_shots {
                    return GameXp::default();
                }
                let base = if g.won { x.online_win } else { x.online_loss };
                let first_win = if g.won && g.first_win_today {
                    x.first_win_of_day
                } else {
                    0
                };
                GameXp {
                    base,
                    bonus,
                    first_win,
                    total: base + bonus + first_win,
                }
            }
            GameKind::Computer => {
                let base = if g.won {
                    x.computer_win
                } else {
                    x.computer_loss
                };
                let room = (x.computer_daily_cap - g.computer_xp_today.max(0)).max(0);
                GameXp {
                    base,
                    bonus,
                    first_win: 0,
                    total: (base + bonus).min(room),
                }
            }
        }
    }

    fn division_index(&self, rating: i64) -> usize {
        self.divisions
            .iter()
            .rposition(|d| d.from <= rating)
            .unwrap_or(0)
    }

    /// The division a rating sits in: the last whose `from` is at most it
    /// (the first division for anything lower).
    pub fn division_for(&self, rating: i64) -> &Division {
        &self.divisions[self.division_index(rating)]
    }

    /// Where the division above `rating`'s own starts; `None` at the top.
    pub fn next_division_from(&self, rating: i64) -> Option<i64> {
        self.divisions
            .get(self.division_index(rating) + 1)
            .map(|d| d.from)
    }

    pub fn division(&self, id: &str) -> Option<&Division> {
        self.divisions.iter().find(|d| d.id == id)
    }

    /// The reward for reaching a division, if it has one.
    pub fn division_reward(&self, id: &str) -> Option<&Reward> {
        self.division_rewards.get(id)
    }

    pub fn item(&self, id: &str) -> Option<&Item> {
        self.items.get(id)
    }

    pub fn badge(&self, id: &str) -> Option<&Badge> {
        self.badges.iter().find(|b| b.id == id)
    }

    /// Every badge earned through `event`, in table order.
    pub fn badges_for_event(&self, event: &str) -> Vec<&Badge> {
        self.badges.iter().filter(|b| b.event == event).collect()
    }

    /// The counted badges of `event` that a count of `count` has reached.
    pub fn badges_reached(&self, event: &str, count: i64) -> Vec<&Badge> {
        self.badges
            .iter()
            .filter(|b| b.event == event)
            .filter(|b| matches!(b.target, BadgeTarget::Count(t) if i64::from(t) <= count))
            .collect()
    }

    /// The division badges a rating has reached: its own division's and every
    /// one below (a jump from Bronze to Gold has passed Silver).
    pub fn division_badges_reached(&self, rating: i64) -> Vec<&Badge> {
        let current = self.division_for(rating).from;
        self.badges
            .iter()
            .filter(|b| match &b.target {
                BadgeTarget::Division(d) => self.division(d).is_some_and(|d| d.from <= current),
                BadgeTarget::Count(_) => false,
            })
            .collect()
    }
}

/// The C#↔Rust conformance corpus, built from the embedded tables. It lives
/// in the library so a test can tell when the committed file has gone stale.
/// Only rule outcomes go in, keyed by id: names, opponents and story text are
/// the owner's to edit and must not need a regeneration.
pub mod corpus {
    use serde_json::{Value, json};

    use super::{GameKind, GameXpInput, MAX_LEVEL, table};
    use crate::career::{self, Career, CareerProgress};

    pub const PATH: &str = "conformance/progression_corpus.json";

    pub fn build() -> Value {
        let t = table();

        let xp_to_next: Vec<Value> = (0..=120)
            .map(|l| json!({ "level": l, "xp": t.xp_to_next(l) }))
            .collect();
        let total_xp_to_reach: Vec<Value> = (0..=120)
            .chain([1000, MAX_LEVEL])
            .map(|l| json!({ "level": l, "total": t.total_xp_to_reach(l) }))
            .collect();

        let mut totals: Vec<i64> = vec![i64::MIN, -100, -1, 0, 1, 60];
        for l in 2..=120 {
            let at = t.total_xp_to_reach(l);
            totals.extend([at - 1, at, at + 1]);
        }
        let saturate = t.total_xp_to_reach(MAX_LEVEL);
        totals.extend([
            1_000_000,
            123_456_789,
            1_000_000_000_000,
            saturate - 1,
            saturate,
            saturate + 12_345,
            i64::MAX,
        ]);
        let level_for_total_xp: Vec<Value> = totals
            .iter()
            .map(|&total| {
                let p = t.level_for_total_xp(total);
                json!({
                    "total": total,
                    "level": p.level,
                    "xp_into_level": p.xp_into_level,
                    "xp_for_next": p.xp_for_next,
                })
            })
            .collect();

        let ranks: Vec<Value> = (0..=120)
            .chain([1000, MAX_LEVEL])
            .map(|l| json!({ "level": l, "rank": t.rank_for(l).name }))
            .collect();
        let level_rewards: Vec<Value> = (0..=120)
            .chain([1000, MAX_LEVEL])
            .map(|l| json!({ "level": l, "reward": t.level_reward(l) }))
            .collect();
        let daily: Vec<Value> = (-8..=20)
            .chain([i64::MIN, i64::MAX])
            .map(|i| json!({ "index": i, "reward": t.daily_reward(i) }))
            .collect();
        let missions: Vec<Value> = (-8..=400)
            .chain([20_000, 20_729, i64::MIN, i64::MAX])
            .map(|d| {
                let ids: Vec<&str> = t
                    .missions_for_day(d)
                    .iter()
                    .map(|m| m.id.as_str())
                    .collect();
                json!({ "day": d, "ids": ids })
            })
            .collect();
        let mut mission_ids: Vec<&str> = t.mission_pool.iter().map(|m| m.id.as_str()).collect();
        mission_ids.push("no_such_mission");
        let mission_rewards: Vec<Value> = mission_ids
            .iter()
            .map(|id| json!({ "id": id, "reward": t.mission_reward(id) }))
            .collect();

        let checkpoints: Vec<Value> = (0..=13)
            .map(|s| match t.checkpoint_reward(s) {
                Some(c) => {
                    json!({ "stage": s, "reward": c.reward, "chapter_board": c.chapter_board })
                }
                None => json!({ "stage": s, "reward": null, "chapter_board": false }),
            })
            .collect();
        let stage_stars: Vec<Value> = (0..=4)
            .map(|n| json!({ "star": n, "reward": t.stage_star_reward(n) }))
            .collect();
        let star_road_steps: Vec<Value> = (0..=200)
            .filter(|s| s % 5 == 0 || s % 15 == 14 || s % 15 == 1)
            .map(|s| json!({ "stars": s, "steps": t.star_road_steps(s) }))
            .collect();
        let star_road_rewards: Vec<Value> = (0..=4)
            .map(|k| json!({ "step": k, "reward": t.star_road_reward(k) }))
            .collect();

        let game_xp: Vec<Value> = game_inputs()
            .iter()
            .map(|g| json!({ "input": g, "xp": t.game_xp(g) }))
            .collect();

        let divisions: Vec<Value> = (-1..=60)
            .map(|k| k * 50)
            .chain([999, 1299, 1301, 2199, 2201, 100_000, i64::MIN, i64::MAX])
            .map(|r| {
                let badges: Vec<&str> = t
                    .division_badges_reached(r)
                    .iter()
                    .map(|b| b.id.as_str())
                    .collect();
                json!({
                    "rating": r,
                    "division": t.division_for(r).id,
                    "next_from": t.next_division_from(r),
                    "badges": badges,
                })
            })
            .collect();
        let mut division_ids: Vec<&str> = t.divisions.iter().map(|d| d.id.as_str()).collect();
        division_ids.push("no_such_division");
        let division_rewards: Vec<Value> = division_ids
            .iter()
            .map(|id| json!({ "id": id, "reward": t.division_reward(id) }))
            .collect();

        let mut events: Vec<&str> = Vec::new();
        for b in &t.badges {
            if !events.contains(&b.event.as_str()) {
                events.push(b.event.as_str());
            }
        }
        events.push("no.such.event");
        let mut badges_reached = Vec::new();
        for e in &events {
            for count in [-1, 0, 1, 2, 4, 5, 9, 10, 24, 25, 49, 50, 99, 100, 101] {
                let ids: Vec<&str> = t
                    .badges_reached(e, count)
                    .iter()
                    .map(|b| b.id.as_str())
                    .collect();
                badges_reached.push(json!({ "event": e, "count": count, "ids": ids }));
            }
        }

        json!({
            "generated_by": "cd core-rs && cargo run --example gen_progression_corpus",
            "authority": "carrom-core progression.rs and career.rs (Rust), reading progression.json, career.json, characters.json and story.json. The C# twin (ProgressionTable, CareerTable) must match every entry exactly.",
            "xp_table": t.xp,
            "xp_to_next": xp_to_next,
            "total_xp_to_reach": total_xp_to_reach,
            "level_for_total_xp": level_for_total_xp,
            "ranks": ranks,
            "level_rewards": level_rewards,
            "daily": daily,
            "missions": missions,
            "mission_rewards": mission_rewards,
            "free_chest": t.free_chest,
            "checkpoints": checkpoints,
            "stage_stars": stage_stars,
            "star_road_steps": star_road_steps,
            "star_road_rewards": star_road_rewards,
            "game_xp": game_xp,
            "divisions": divisions,
            "division_rewards": division_rewards,
            "badges": t.badges,
            "badges_reached": badges_reached,
            "career": career_section(career::career()),
        })
    }

    fn game_inputs() -> Vec<GameXpInput> {
        let mut games = Vec::new();
        for won in [false, true] {
            for own_pieces in [0, 1, 4, 9, 13] {
                for queens in [0, 1, 3] {
                    for shots in [0, 2, 3, 25] {
                        for first_win_today in [false, true] {
                            games.push(GameXpInput {
                                kind: GameKind::Online,
                                won,
                                own_pieces,
                                queens,
                                shots,
                                first_win_today,
                                computer_xp_today: 0,
                            });
                        }
                    }
                }
                for queens in [0, 1] {
                    for computer_xp_today in [-20, 0, 100, 120, 145, 150, 400] {
                        games.push(GameXpInput {
                            kind: GameKind::Computer,
                            won,
                            own_pieces,
                            queens,
                            shots: 12,
                            first_win_today: true,
                            computer_xp_today,
                        });
                    }
                }
            }
            games.push(GameXpInput {
                kind: GameKind::PassAndPlay,
                won,
                own_pieces: 9,
                queens: 1,
                shots: 20,
                first_win_today: true,
                computer_xp_today: 0,
            });
        }
        // Counts as large as the C# twin's int allows: the bonus must not overflow.
        games.push(GameXpInput {
            kind: GameKind::Online,
            won: true,
            own_pieces: 2_000_000_000,
            queens: 2_000_000_000,
            shots: 2_000_000_000,
            first_win_today: true,
            computer_xp_today: i64::MAX,
        });
        games.push(GameXpInput {
            kind: GameKind::Computer,
            won: true,
            own_pieces: 2_000_000_000,
            queens: 0,
            shots: 1,
            first_win_today: false,
            computer_xp_today: i64::MIN,
        });
        games
    }

    fn snapshot(c: &Career, p: &CareerProgress) -> Value {
        let won: Vec<&str> = c
            .all_events()
            .filter(|e| p.won.contains(&e.id))
            .map(|e| e.id.as_str())
            .collect();
        let unlocked: Vec<&str> = c
            .all_events()
            .filter(|e| c.is_unlocked(&e.id, p))
            .map(|e| e.id.as_str())
            .collect();
        let tiers: Vec<Value> = c
            .tiers
            .iter()
            .map(|t| {
                json!({
                    "id": t.id,
                    "unlocked": c.is_tier_unlocked(&t.id, p),
                    "completed": c.is_tier_completed(&t.id, p),
                    "titles": c.titles(&t.id, p),
                })
            })
            .collect();
        json!({
            "won": won,
            "unlocked": unlocked,
            "tiers": tiers,
            "total_titles": c.total_titles(p),
            "current_tier": c.current_tier(p).id,
        })
    }

    /// Wins in a scripted order: in order, out of order (locked events),
    /// repeats, and championships tried before and after qualifying.
    fn script(c: &Career) -> Vec<String> {
        let mut out: Vec<String> = Vec::new();
        let first = &c.tiers[0];
        let second = c.tiers.get(1);
        if let Some(ch) = second.and_then(|t| t.championship.as_ref()) {
            out.push(ch.id.clone());
        }
        if let Some(e) = first.events.get(1) {
            out.push(e.id.clone());
        }
        out.push(first.events[0].id.clone());
        out.push(first.events[0].id.clone());
        if let Some(e) = second.and_then(|t| t.events.first()) {
            out.push(e.id.clone());
        }
        out.extend(first.events.iter().skip(1).map(|e| e.id.clone()));
        if let Some(e) = first.events.last() {
            out.push(e.id.clone());
        }
        for (i, t) in c.tiers.iter().enumerate().skip(1) {
            let need = t.titles_needed as usize;
            out.extend(
                t.events
                    .iter()
                    .take(need.saturating_sub(1))
                    .map(|e| e.id.clone()),
            );
            if let Some(ch) = &t.championship {
                out.push(ch.id.clone());
            }
            if let Some(e) = c.tiers.get(i + 1).and_then(|n| n.events.first()) {
                out.push(e.id.clone());
            }
            if let Some(e) = t.events.get(need.saturating_sub(1)) {
                out.push(e.id.clone());
                out.push(e.id.clone());
            }
            if let Some(ch) = &t.championship {
                out.push(ch.id.clone());
                out.push(ch.id.clone());
            }
            if let Some(e) = t.events.get(need) {
                out.push(e.id.clone());
            }
        }
        out.push("no-such-event".to_string());
        if let Some(last) = c.tiers.last() {
            out.extend(last.events.iter().map(|e| e.id.clone()));
        }
        out
    }

    fn career_section(c: &Career) -> Value {
        let events: Vec<Value> = c
            .all_events()
            .map(|e| json!({ "id": e.id, "tier": e.tier, "kind": e.kind }))
            .collect();

        let mut p = CareerProgress::default();
        let steps: Vec<Value> = script(c)
            .into_iter()
            .map(|id| {
                let unlocked_before = c.is_unlocked(&id, &p);
                let grant = c.record_win(&id, &mut p);
                json!({
                    "event": id,
                    "unlocked_before": unlocked_before,
                    "grant": grant,
                    "after": snapshot(c, &p),
                })
            })
            .collect();

        // Won sets the script cannot reach, as a server might hold after a data
        // edit: they must still unlock by the same rules.
        let take = |tier: usize, skip: usize, n: usize| -> Vec<String> {
            c.tiers
                .get(tier)
                .map(|t| {
                    t.events
                        .iter()
                        .skip(skip)
                        .take(n)
                        .map(|e| e.id.clone())
                        .collect()
                })
                .unwrap_or_default()
        };
        let champ = |tier: usize| -> Vec<String> {
            c.tiers
                .get(tier)
                .and_then(|t| t.championship.as_ref())
                .map(|e| vec![e.id.clone()])
                .unwrap_or_default()
        };
        let boss = take(0, c.tiers[0].events.len().saturating_sub(1), 1);
        let sets: Vec<Vec<String>> = vec![
            vec![],
            take(0, 2, 1),
            boss.clone(),
            take(1, 0, 5),
            [boss.clone(), take(1, 0, 5)].concat(),
            [boss.clone(), take(1, 0, 4)].concat(),
            champ(1),
            [boss, champ(1), take(2, 0, 8)].concat(),
            c.all_events().map(|e| e.id.clone()).collect(),
        ];
        let states: Vec<Value> = sets
            .into_iter()
            .map(|won| {
                let p = CareerProgress {
                    won: won.iter().cloned().collect(),
                };
                json!({ "won": won, "after": snapshot(c, &p) })
            })
            .collect();

        json!({ "events": events, "script": steps, "states": states })
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn t() -> &'static ProgressionTable {
        table()
    }

    fn with(edit: impl FnOnce(&mut serde_json::Value)) -> Result<ProgressionTable, TableError> {
        let mut v: serde_json::Value = serde_json::from_str(PROGRESSION_JSON).unwrap();
        edit(&mut v);
        v.to_string().parse()
    }

    #[test]
    fn the_embedded_table_parses_and_passes_its_own_rules() {
        let parsed: Result<ProgressionTable, _> = PROGRESSION_JSON.parse();
        assert!(parsed.is_ok(), "progression.json: {}", parsed.unwrap_err());
    }

    #[test]
    fn xp_to_next_follows_the_curve_with_integer_division() {
        assert_eq!(t().xp_to_next(1), 61, "3·1·41/2 = 61.5 truncates to 61");
        assert_eq!(t().xp_to_next(2), 126);
        assert_eq!(t().xp_to_next(9), 661);
        assert_eq!(t().xp_to_next(99), 20_641);
    }

    #[test]
    fn xp_to_next_is_flat_from_the_cap_level() {
        assert_eq!(t().xp_to_next(100), 21_000);
        assert_eq!(t().xp_to_next(101), 21_000);
        assert_eq!(t().xp_to_next(5_000), 21_000);
    }

    #[test]
    fn level_zero_reads_as_level_one() {
        assert_eq!(t().xp_to_next(0), t().xp_to_next(1));
        assert_eq!(t().total_xp_to_reach(0), 0);
    }

    #[test]
    fn totals_to_reach_levels_match_the_research_pace_table() {
        // docs/research/progression.md section 3.1.
        assert_eq!(t().total_xp_to_reach(1), 0);
        assert_eq!(t().total_xp_to_reach(10), 3_125);
        assert_eq!(t().total_xp_to_reach(20), 15_100);
        assert_eq!(t().total_xp_to_reach(30), 38_925);
        assert_eq!(t().total_xp_to_reach(50), 134_125);
        assert_eq!(t().total_xp_to_reach(100), 789_500);
        assert_eq!(t().total_xp_to_reach(102), 789_500 + 2 * 21_000);
    }

    #[test]
    fn a_total_exactly_on_a_boundary_starts_the_next_level() {
        let p = t().level_for_total_xp(61);
        assert_eq!((p.level, p.xp_into_level, p.xp_for_next), (2, 0, 126));
        let p = t().level_for_total_xp(60);
        assert_eq!((p.level, p.xp_into_level, p.xp_for_next), (1, 60, 61));
        let p = t().level_for_total_xp(3_125);
        assert_eq!((p.level, p.xp_into_level), (10, 0));
    }

    #[test]
    fn level_for_total_xp_inverts_total_xp_to_reach() {
        for level in 1..=250 {
            let at = t().total_xp_to_reach(level);
            assert_eq!(t().level_for_total_xp(at).level, level, "at L{level}");
            if level > 1 {
                let before = t().level_for_total_xp(at - 1);
                assert_eq!(before.level, level - 1, "one XP short of L{level}");
                assert_eq!(before.xp_into_level, before.xp_for_next - 1);
            }
        }
    }

    #[test]
    fn negative_totals_read_as_zero() {
        assert_eq!(t().level_for_total_xp(-5), t().level_for_total_xp(0));
        assert_eq!(t().level_for_total_xp(i64::MIN).level, 1);
    }

    #[test]
    fn levels_past_the_cap_cost_cap_xp_each() {
        let p = t().level_for_total_xp(789_500 + 21_000 * 7 + 5);
        assert_eq!((p.level, p.xp_into_level, p.xp_for_next), (107, 5, 21_000));
    }

    #[test]
    fn the_level_saturates_at_max_level() {
        let p = t().level_for_total_xp(i64::MAX);
        assert_eq!(p.level, MAX_LEVEL);
        assert!(
            p.xp_into_level > p.xp_for_next,
            "the excess stays in xp_into_level"
        );
        assert_eq!(
            t().level_for_total_xp(t().total_xp_to_reach(MAX_LEVEL))
                .xp_into_level,
            0
        );
    }

    #[test]
    fn ranks_start_where_their_band_starts() {
        assert_eq!(t().rank_for(1).name, "Rookie");
        assert_eq!(t().rank_for(2).name, "Rookie");
        assert_eq!(t().rank_for(3).name, "Novice");
        assert_eq!(t().rank_for(10).name, "Striker");
        assert_eq!(t().rank_for(65).name, "Maestro");
        assert_eq!(t().rank_for(66).name, "Legend");
        assert_eq!(t().rank_for(MAX_LEVEL).name, "Legend");
        assert_eq!(
            t().rank_for(0).name,
            "Rookie",
            "below every band is the first"
        );
    }

    #[test]
    fn level_up_coins_grow_by_level_until_the_cap() {
        assert_eq!(t().level_reward(2).coins, 70);
        assert_eq!(t().level_reward(24).coins, 290);
        assert_eq!(t().level_reward(25).coins, 300);
        assert_eq!(t().level_reward(26).coins, 300);
        assert_eq!(t().level_reward(MAX_LEVEL).coins, 300);
    }

    #[test]
    fn a_room_card_comes_every_fifth_level() {
        for level in 2..=50u32 {
            let expected = i64::from(level.is_multiple_of(5));
            assert_eq!(t().level_reward(level).room_cards, expected, "L{level}");
        }
    }

    #[test]
    fn earned_cosmetics_come_at_their_levels_only() {
        assert_eq!(t().level_reward(4).items, vec!["striker.copper"]);
        assert_eq!(t().level_reward(100).items, vec!["board.royal"]);
        assert!(t().level_reward(5).items.is_empty());
    }

    #[test]
    fn nobody_levels_up_into_level_one() {
        assert!(t().level_reward(1).is_empty());
        assert!(t().level_reward(0).is_empty());
    }

    #[test]
    fn the_daily_loop_wraps_every_seven_claims() {
        assert_eq!(t().daily_reward(0).coins, 100);
        assert_eq!(t().daily_reward(6).coins, 300);
        assert_eq!(t().daily_reward(6).room_cards, 2);
        assert_eq!(t().daily_reward(6).xp, 100);
        assert_eq!(t().daily_reward(7), t().daily_reward(0));
        assert_eq!(t().daily_reward(20), t().daily_reward(6));
        assert_eq!(
            t().daily_reward(-1),
            t().daily_reward(6),
            "indices wrap Euclidean"
        );
    }

    fn mission_ids(table: &ProgressionTable, day: i64) -> Vec<String> {
        table
            .missions_for_day(day)
            .iter()
            .map(|m| m.id.clone())
            .collect()
    }

    #[test]
    fn missions_follow_the_documented_selection_rule() {
        // d = 0: pool[0], pool[3], pool[6].
        assert_eq!(mission_ids(t(), 0), ["play_3", "queen_1", "clean_win"]);
        // d = 1: 7, 10 mod 8 = 2, 13 mod 8 = 5.
        assert_eq!(
            mission_ids(t(), 1),
            ["pocket_30", "pocket_12", "win_online"]
        );
        assert_eq!(
            mission_ids(t(), -1),
            mission_ids(t(), 7),
            "Euclidean for old days"
        );
    }

    #[test]
    fn missions_never_repeat_within_a_day() {
        let tight = with(|v| v["missions"]["per_day"] = 8.into()).unwrap();
        for d in -20..400 {
            let mut ids = mission_ids(&tight, d);
            assert_eq!(ids.len(), 8);
            ids.sort();
            ids.dedup();
            assert_eq!(ids.len(), 8, "day {d} repeated a mission");
        }
    }

    #[test]
    fn a_repeat_steps_forward_to_the_next_free_mission() {
        // Three a day from a pool of three: offsets 0, 3 and 6 all land on 0.
        let small = with(|v| {
            let pool = v["missions"]["pool"].as_array().unwrap()[..3].to_vec();
            v["missions"]["pool"] = pool.into();
        })
        .unwrap();
        assert_eq!(mission_ids(&small, 0), ["play_3", "win_1", "pocket_12"]);
    }

    #[test]
    fn more_missions_a_day_than_the_pool_holds_is_rejected() {
        let err = with(|v| v["missions"]["per_day"] = 9.into()).unwrap_err();
        assert!(err.0.contains("per_day"), "{err}");
    }

    #[test]
    fn a_mission_pays_its_coins_and_the_mission_xp() {
        let r = t().mission_reward("queen_1").unwrap();
        assert_eq!((r.coins, r.xp), (60, 40));
        assert!(t().mission_reward("nope").is_none());
    }

    #[test]
    fn checkpoints_sit_at_stages_four_eight_and_twelve() {
        let stages: Vec<u32> = (0..=20)
            .filter(|&s| t().checkpoint_reward(s).is_some())
            .collect();
        assert_eq!(stages, [4, 8, 12]);
        let c12 = t().checkpoint_reward(12).unwrap();
        assert_eq!(
            (c12.reward.coins, c12.reward.room_cards, c12.reward.xp),
            (300, 1, 150)
        );
        assert!(c12.chapter_board, "stage 12 unlocks the chapter board");
        assert!(!t().checkpoint_reward(8).unwrap().chapter_board);
    }

    #[test]
    fn the_first_star_pays_the_first_clear_and_later_stars_pay_star_xp() {
        let first = t().stage_star_reward(1);
        assert_eq!((first.coins, first.xp), (30, 80));
        assert_eq!(t().stage_star_reward(2).xp, 20);
        assert_eq!(t().stage_star_reward(3).xp, 20);
        assert!(t().stage_star_reward(0).is_empty());
        assert!(t().stage_star_reward(4).is_empty());
    }

    #[test]
    fn the_star_road_pays_every_fifteen_stars() {
        assert_eq!(t().star_road_steps(14), 0);
        assert_eq!(t().star_road_steps(15), 1);
        assert_eq!(t().star_road_steps(44), 2);
        assert_eq!(t().star_road_steps(45), 3);
        assert_eq!(t().star_road_reward(1).coins, 100);
        assert!(t().star_road_reward(0).is_empty());
    }

    fn game(kind: GameKind, won: bool) -> GameXpInput {
        GameXpInput {
            kind,
            won,
            own_pieces: 0,
            queens: 0,
            shots: 10,
            first_win_today: false,
            computer_xp_today: 0,
        }
    }

    #[test]
    fn online_wins_and_losses_pay_their_base() {
        assert_eq!(t().game_xp(&game(GameKind::Online, true)).total, 100);
        assert_eq!(t().game_xp(&game(GameKind::Online, false)).total, 40);
    }

    #[test]
    fn an_online_loss_with_too_few_strikes_earns_nothing() {
        let quit = GameXpInput {
            shots: 2,
            own_pieces: 2,
            ..game(GameKind::Online, false)
        };
        assert_eq!(t().game_xp(&quit), GameXp::default());
        let stayed = GameXpInput { shots: 3, ..quit };
        assert_eq!(t().game_xp(&stayed).total, 50);
        let quick_win = GameXpInput {
            won: true,
            shots: 0,
            ..quit
        };
        assert_eq!(
            t().game_xp(&quick_win).base,
            100,
            "the strike floor is for losses"
        );
    }

    #[test]
    fn the_match_bonus_counts_pieces_and_queens_up_to_its_cap() {
        let g = GameXpInput {
            own_pieces: 4,
            queens: 1,
            ..game(GameKind::Online, true)
        };
        assert_eq!(t().game_xp(&g).bonus, 40);
        let g = GameXpInput { own_pieces: 9, ..g };
        assert_eq!(t().game_xp(&g).bonus, 60, "45 + 20 caps at 60");
    }

    #[test]
    fn the_first_online_win_of_the_day_adds_its_bonus() {
        let g = GameXpInput {
            first_win_today: true,
            ..game(GameKind::Online, true)
        };
        let xp = t().game_xp(&g);
        assert_eq!((xp.first_win, xp.total), (100, 200));
        let loss = GameXpInput { won: false, ..g };
        assert_eq!(t().game_xp(&loss).first_win, 0, "only a win is a first win");
        let computer = GameXpInput {
            kind: GameKind::Computer,
            ..g
        };
        assert_eq!(
            t().game_xp(&computer).first_win,
            0,
            "the first-win bonus is online only"
        );
    }

    #[test]
    fn computer_games_stop_paying_at_the_daily_cap() {
        let g = GameXpInput {
            own_pieces: 4,
            ..game(GameKind::Computer, true)
        };
        assert_eq!(t().game_xp(&g).total, 50);
        let near = GameXpInput {
            computer_xp_today: 130,
            ..g
        };
        let xp = t().game_xp(&near);
        assert_eq!(
            (xp.base, xp.bonus, xp.total),
            (30, 20, 20),
            "clipped to the 20 left today"
        );
        let over = GameXpInput {
            computer_xp_today: 400,
            ..g
        };
        assert_eq!(t().game_xp(&over).total, 0);
        let negative = GameXpInput {
            computer_xp_today: -100,
            ..g
        };
        assert_eq!(
            t().game_xp(&negative).total,
            50,
            "a negative tally reads as 0"
        );
    }

    #[test]
    fn pass_and_play_earns_no_xp() {
        let g = GameXpInput {
            own_pieces: 9,
            first_win_today: true,
            ..game(GameKind::PassAndPlay, true)
        };
        assert_eq!(t().game_xp(&g), GameXp::default());
    }

    #[test]
    fn divisions_start_at_their_rating() {
        assert_eq!(t().division_for(-10).id, "bronze");
        assert_eq!(t().division_for(999).id, "bronze");
        assert_eq!(t().division_for(1000).id, "silver");
        assert_eq!(t().division_for(t().start_rating).id, "silver");
        assert_eq!(t().division_for(2199).id, "diamond");
        assert_eq!(t().division_for(2200).id, "champion");
        assert_eq!(t().next_division_from(999), Some(1000));
        assert_eq!(t().next_division_from(-10), Some(1000));
        assert_eq!(t().next_division_from(2200), None);
    }

    #[test]
    fn division_rewards_are_looked_up_by_id() {
        assert_eq!(t().division_reward("gold").unwrap().coins, 250);
        assert_eq!(
            t().division_reward("champion").unwrap().items,
            vec!["striker.champion"]
        );
        assert!(t().division_reward("wood").is_none());
    }

    fn reached(event: &str, count: i64) -> Vec<String> {
        t().badges_reached(event, count)
            .iter()
            .map(|b| b.id.clone())
            .collect()
    }

    #[test]
    fn counted_badges_are_reached_at_their_target() {
        assert!(reached("online.wins", 9).is_empty());
        assert_eq!(reached("online.wins", 10), ["online_wins_10"]);
        assert_eq!(
            reached("online.wins", 100),
            ["online_wins_10", "online_wins_100"]
        );
        assert_eq!(
            reached("career.street", 1),
            ["street_king"],
            "no target means once"
        );
        assert_eq!(reached("career.titles", 24), ["first_title", "collector"]);
        assert!(
            reached(DIVISION_EVENT, 100).is_empty(),
            "division badges are not counted"
        );
    }

    #[test]
    fn division_badges_include_every_division_passed() {
        let ids: Vec<&str> = t()
            .division_badges_reached(1300)
            .iter()
            .map(|b| b.id.as_str())
            .collect();
        assert_eq!(ids, ["division_silver", "division_gold"]);
        assert!(t().division_badges_reached(999).is_empty());
    }

    #[test]
    fn badges_are_looked_up_by_id_and_event() {
        assert_eq!(
            t().badge("queen_hunter").unwrap().target,
            BadgeTarget::Count(25)
        );
        assert_eq!(t().badges_for_event("level").len(), 4);
        assert!(t().badge("nope").is_none());
    }

    #[test]
    fn a_reward_naming_an_unknown_item_is_rejected() {
        let err = with(|v| {
            v["ranked"]["division_reward"]["gold"]["items"] = serde_json::json!(["striker.nope"])
        })
        .unwrap_err();
        assert!(err.0.contains("striker.nope"), "{err}");
        let err = with(|v| v["level_rewards"]["items"]["7"] = "board.nope".into()).unwrap_err();
        assert!(err.0.contains("board.nope"), "{err}");
    }

    #[test]
    fn a_division_badge_naming_an_unknown_division_is_rejected() {
        let err = with(|v| v["badges"][10]["target"] = "wood".into()).unwrap_err();
        assert!(err.0.contains("wood"), "{err}");
    }

    #[test]
    fn out_of_range_amounts_are_rejected() {
        let err = with(|v| v["daily"]["days"][0]["coins"] = (-5).into()).unwrap_err();
        assert!(err.0.contains("daily day 1"), "{err}");
        let err = with(|v| v["xp"]["own_piece"] = 2_000_000_000i64.into()).unwrap_err();
        assert!(err.0.contains("own_piece"), "{err}");
    }

    #[test]
    fn map_keys_must_be_plain_level_numbers() {
        for key in ["+4", "4.0", "", "2147483648"] {
            let err = with(|v| v["level_rewards"]["items"][key] = "board.teak".into()).unwrap_err();
            assert!(err.0.contains("not a whole number"), "key '{key}': {err}");
        }
    }

    #[test]
    fn a_level_or_stage_key_with_a_leading_zero_is_rejected() {
        // With both "4" and "04", Rust's sorted map and C#'s document order
        // would keep different items for level 4.
        for key in ["04", "00", "004"] {
            let err = with(|v| v["level_rewards"]["items"][key] = "board.teak".into()).unwrap_err();
            assert!(err.0.contains("leading zero"), "level key '{key}': {err}");
            let err =
                with(|v| v["journey"]["checkpoints"][key] = serde_json::json!({ "coins": 1 }))
                    .unwrap_err();
            assert!(err.0.contains("leading zero"), "stage key '{key}': {err}");
        }
        let both = with(|v| v["level_rewards"]["items"]["04"] = "board.teak".into());
        assert!(
            both.is_err(),
            "\"4\" and \"04\" together must not load: the twins would pick different items"
        );
    }

    #[test]
    fn counts_above_the_largest_int_are_rejected_because_the_phone_could_not_load_them() {
        type Field = fn(&mut serde_json::Value) -> &mut serde_json::Value;
        let fields: [(&str, Field); 9] = [
            ("xp.online_min_shots", |v| &mut v["xp"]["online_min_shots"]),
            ("rank 'Legend' from", |v| &mut v["ranks"][10]["from"]),
            (
                "badge 'online_wins_10' target",
                |v| &mut v["badges"][7]["target"],
            ),
            ("mission 'play_3' target", |v| {
                &mut v["missions"]["pool"][0]["target"]
            }),
            ("level_rewards.room_card_every", |v| {
                &mut v["level_rewards"]["room_card_every"]
            }),
            (
                "free_chest.cooldown_hours",
                |v| &mut v["free_chest"]["cooldown_hours"],
            ),
            (
                "free_chest.max_banked",
                |v| &mut v["free_chest"]["max_banked"],
            ),
            ("journey.star_road.every", |v| {
                &mut v["journey"]["star_road"]["every"]
            }),
            (
                "ranked.placement_games",
                |v| &mut v["ranked"]["placement_games"],
            ),
        ];
        for (name, field) in fields {
            let err = with(|v| *field(v) = (u64::from(MAX_COUNT) + 1).into()).unwrap_err();
            assert!(
                err.0.contains(name) && err.0.contains("counts must be"),
                "{name} at 2^31 would load on the server and fail on the phone: {err}"
            );
            let largest = with(|v| *field(v) = MAX_COUNT.into());
            assert!(
                largest.is_ok(),
                "{name} at the largest int must load: {}",
                largest.unwrap_err()
            );
        }
    }

    fn with_text(find: &str, replace: &str) -> Result<ProgressionTable, TableError> {
        assert!(
            PROGRESSION_JSON.contains(find),
            "progression.json has no '{find}'"
        );
        PROGRESSION_JSON.replacen(find, replace, 1).parse()
    }

    #[test]
    fn a_repeated_key_is_rejected_anywhere_in_a_table() {
        // serde alone rejects the first (a struct field) but lets the last
        // key win in a map and skips unknown fields; C# rejects all of them.
        for (find, replace) in [
            (
                "\"cap_level\": 100,",
                "\"cap_level\": 100, \"cap_level\": 60,",
            ),
            (
                "\"4\": \"striker.copper\",",
                "\"4\": \"striker.copper\", \"4\": \"board.teak\",",
            ),
            (
                "\"4\": { \"coins\": 100, \"xp\": 50 },",
                "\"4\": { \"coins\": 100, \"xp\": 50 }, \"4\": { \"coins\": 1 },",
            ),
            ("\"version\": 1,", "\"version\": 1, \"version\": 2,"),
        ] {
            let err = with_text(find, replace).unwrap_err();
            assert!(err.0.contains("duplicate"), "{replace}: {err}");
        }
    }

    #[test]
    fn ranks_out_of_order_are_rejected() {
        let err = with(|v| v["ranks"][2]["from"] = 2.into()).unwrap_err();
        assert!(err.0.contains("Club Player"), "{err}");
    }

    #[test]
    fn the_committed_corpus_matches_the_tables() {
        let path = std::path::PathBuf::from(env!("CARGO_MANIFEST_DIR"))
            .join("..")
            .join(corpus::PATH);
        let text = std::fs::read_to_string(&path).unwrap_or_else(|_| {
            panic!(
                "{} is missing: run `cargo run --example gen_progression_corpus`",
                corpus::PATH
            )
        });
        let committed: serde_json::Value = serde_json::from_str(&text).unwrap();
        assert!(
            committed == corpus::build(),
            "{} is stale: a table or rule changed. Run `cd core-rs && cargo run --example gen_progression_corpus` and port the change to the C# twin.",
            corpus::PATH
        );
    }
}
