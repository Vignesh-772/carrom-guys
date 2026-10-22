//! Knockout brackets for tournament rooms (docs/api.md, "Tournament rooms";
//! ADR 0007): the draw, byes, who goes through, and the final places.
//!
//! Pure and deterministic, like the server's hub: no clock and no randomness
//! of its own. The draw is a function of the entrant count and a seed the
//! server picks, so a bracket is plain data the server can keep as JSON, and
//! every rule here is tested by name. The ready gates, their deadlines and the
//! matches themselves belong to the hub, which tells the bracket what
//! happened.
//!
//! The server is the only authority: the app renders the `tournament_update`
//! built from this and computes nothing, so there is no C# twin and no corpus.
//! Seeds are 1-based, as a printed bracket numbers them.

use serde::{Deserialize, Serialize};
use thiserror::Error;

use crate::wire::{BracketMatchView, Decided, EndReason, MatchResultView, MatchStatus, Standing};

/// The fewest players a tournament starts with (owner, 22 October 2026).
pub const MIN_ENTRANTS: u8 = 3;
/// The most a tournament room seats.
pub const MAX_ENTRANTS: u8 = 8;

/// One side of a match in the bracket.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum Entry {
    /// The winner of an earlier match that is not decided yet.
    Pending,
    /// Nobody: a bye in the first round, or an earlier match nobody won.
    Empty,
    /// The entrant holding this seed.
    Seed(u8),
}

/// How a match was decided.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
pub struct Outcome {
    /// The seed that goes through. `None` only for [`Decided::NoWinner`].
    pub winner: Option<u8>,
    pub how: Decided,
    /// How a played match ended. `None` unless played.
    pub reason: Option<EndReason>,
    /// A played match's final score, `a`'s then `b`'s, as the board showed it
    /// ([`crate::GameState::score_of`]). `None` unless played.
    pub score: Option<[i32; 2]>,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
pub struct BracketMatch {
    pub a: Entry,
    pub b: Entry,
    /// Dealt and being played: set by [`Bracket::start`], cleared when its
    /// result is recorded.
    pub live: bool,
    pub outcome: Option<Outcome>,
}

impl BracketMatch {
    const fn pending() -> Self {
        Self {
            a: Entry::Pending,
            b: Entry::Pending,
            live: false,
            outcome: None,
        }
    }
}

/// Where a match sits: its round (0 is the first) and its place in that
/// round, top to bottom. Match `i` of round `r + 1` is fed by matches `2i`
/// (its `a`) and `2i + 1` (its `b`) of round `r`.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash, PartialOrd, Ord)]
pub struct MatchAt {
    pub round: u8,
    pub index: u8,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Error)]
pub enum BracketError {
    #[error("a tournament has 3 to 8 players")]
    BadEntrants,
    #[error("no such match in this bracket")]
    NoSuchMatch,
    #[error("no such seed in this bracket")]
    NoSuchSeed,
    #[error("that match is not one of the round's to play")]
    NotPlayable,
    #[error("that match is not being played")]
    NotLive,
    #[error("the winner must be one of the match's two players")]
    NotInMatch,
}

/// A single-elimination bracket of 1-against-1 matches.
#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
pub struct Bracket {
    /// `order[s - 1]` is the entrant (an index into the caller's own list)
    /// who holds seed `s`.
    order: Vec<u8>,
    /// The first round first, the final last.
    rounds: Vec<Vec<BracketMatch>>,
    /// By seed - 1: this entrant left the tournament, so they lose every
    /// match of theirs not yet played.
    left: Vec<bool>,
}

impl Bracket {
    /// Draws `entrants` players into a bracket of the next power of two (4
    /// or 8), seeded in an order shuffled by `seed`, which the server picks at
    /// random. Seeds sit at the standard places (1 and 2 can only meet in the
    /// final) and the places beyond the entrants are byes, which therefore go
    /// to the top seeds and never meet each other. Byes are decided at once.
    pub fn draw(entrants: u8, seed: u64) -> Result<Self, BracketError> {
        if !(MIN_ENTRANTS..=MAX_ENTRANTS).contains(&entrants) {
            return Err(BracketError::BadEntrants);
        }
        let size = entrants.next_power_of_two().max(4);
        let mut order: Vec<u8> = (0..entrants).collect();
        let mut rng = SplitMix64(seed);
        for i in (1..order.len()).rev() {
            // A modulo of 64 random bits by at most 8: no bias worth a loop.
            let j = (rng.next() % (i as u64 + 1)) as usize;
            order.swap(i, j);
        }
        let entry = |s: u8| {
            if s <= entrants {
                Entry::Seed(s)
            } else {
                Entry::Empty
            }
        };
        let first = places(size)
            .chunks(2)
            .map(|pair| BracketMatch {
                a: entry(pair[0]),
                b: entry(pair[1]),
                live: false,
                outcome: None,
            })
            .collect();
        let mut rounds = vec![first];
        let mut matches = size / 4;
        while matches >= 1 {
            rounds.push(vec![BracketMatch::pending(); usize::from(matches)]);
            matches /= 2;
        }
        let mut bracket = Self {
            order,
            rounds,
            left: vec![false; usize::from(entrants)],
        };
        bracket.settle();
        Ok(bracket)
    }

    #[must_use]
    pub fn entrants(&self) -> u8 {
        self.order.len() as u8
    }

    /// 4 or 8: the entrants and their byes.
    #[must_use]
    pub fn size(&self) -> u8 {
        (self.rounds[0].len() * 2) as u8
    }

    /// The first round first, the final last.
    #[must_use]
    pub fn rounds(&self) -> &[Vec<BracketMatch>] {
        &self.rounds
    }

    #[must_use]
    pub fn get(&self, at: MatchAt) -> Option<&BracketMatch> {
        self.rounds
            .get(usize::from(at.round))?
            .get(usize::from(at.index))
    }

    /// The caller's entrant who holds `seed`.
    #[must_use]
    pub fn entrant(&self, seed: u8) -> Option<u8> {
        self.order.get(usize::from(seed).checked_sub(1)?).copied()
    }

    /// The seed the caller's `entrant` was drawn.
    #[must_use]
    pub fn seed_of(&self, entrant: u8) -> Option<u8> {
        let at = self.order.iter().position(|&e| e == entrant)?;
        Some(at as u8 + 1)
    }

    #[must_use]
    pub fn has_left(&self, seed: u8) -> bool {
        usize::from(seed)
            .checked_sub(1)
            .and_then(|i| self.left.get(i))
            .copied()
            .unwrap_or(false)
    }

    /// The round being played: the first with a match not yet decided.
    /// `None` once the final is decided.
    #[must_use]
    pub fn current_round(&self) -> Option<u8> {
        self.rounds
            .iter()
            .position(|round| round.iter().any(|m| m.outcome.is_none()))
            .map(|r| r as u8)
    }

    /// The current round's matches that have two players still in and are
    /// neither being played nor decided: the ones whose ready gates open now.
    /// A later round has none until every match before it is decided, which
    /// is what makes each round start together.
    #[must_use]
    pub fn playable(&self) -> Vec<MatchAt> {
        let Some(round) = self.current_round() else {
            return Vec::new();
        };
        self.rounds[usize::from(round)]
            .iter()
            .enumerate()
            .filter(|(_, m)| {
                m.outcome.is_none()
                    && !m.live
                    && matches!((m.a, m.b), (Entry::Seed(_), Entry::Seed(_)))
            })
            .map(|(i, _)| MatchAt {
                round,
                index: i as u8,
            })
            .collect()
    }

    /// The earliest match of `seed`'s not yet decided: the one they play
    /// next, or are playing.
    #[must_use]
    pub fn next_match(&self, seed: u8) -> Option<MatchAt> {
        self.rounds.iter().enumerate().find_map(|(r, round)| {
            round.iter().enumerate().find_map(|(i, m)| {
                (m.outcome.is_none() && (m.a == Entry::Seed(seed) || m.b == Entry::Seed(seed)))
                    .then_some(MatchAt {
                        round: r as u8,
                        index: i as u8,
                    })
            })
        })
    }

    /// Both players came through the ready gate: the match is dealt.
    pub fn start(&mut self, at: MatchAt) -> Result<(), BracketError> {
        self.get(at).ok_or(BracketError::NoSuchMatch)?;
        if !self.playable().contains(&at) {
            return Err(BracketError::NotPlayable);
        }
        self.at_mut(at).live = true;
        Ok(())
    }

    /// A dealt match ended with `winner` (a seed) going through: finished,
    /// resigned, abandoned or timed out, as the hub decided it. A player who
    /// left the tournament mid-match is resigned by the hub and lands here.
    pub fn record_played(
        &mut self,
        at: MatchAt,
        winner: u8,
        reason: EndReason,
        score: [i32; 2],
    ) -> Result<(), BracketError> {
        let m = *self.get(at).ok_or(BracketError::NoSuchMatch)?;
        if !m.live {
            return Err(BracketError::NotLive);
        }
        if m.a != Entry::Seed(winner) && m.b != Entry::Seed(winner) {
            return Err(BracketError::NotInMatch);
        }
        self.decide(
            at,
            Outcome {
                winner: Some(winner),
                how: Decided::Played,
                reason: Some(reason),
                score: Some(score),
            },
        );
        self.settle();
        Ok(())
    }

    /// The ready gate closed before the match could be dealt: `winner` came
    /// and the other did not (a walkover), or neither came (`None`), and then
    /// nobody goes through.
    pub fn record_walkover(&mut self, at: MatchAt, winner: Option<u8>) -> Result<(), BracketError> {
        self.get(at).ok_or(BracketError::NoSuchMatch)?;
        if !self.playable().contains(&at) {
            return Err(BracketError::NotPlayable);
        }
        let m = self.get(at).copied().ok_or(BracketError::NoSuchMatch)?;
        if let Some(w) = winner
            && m.a != Entry::Seed(w)
            && m.b != Entry::Seed(w)
        {
            return Err(BracketError::NotInMatch);
        }
        self.decide(
            at,
            Outcome {
                winner,
                how: if winner.is_some() {
                    Decided::Walkover
                } else {
                    Decided::NoWinner
                },
                reason: None,
                score: None,
            },
        );
        self.settle();
        Ok(())
    }

    /// `seed` left the tournament (left the room, or their app moved to
    /// another rules version). Every match of theirs not being played is lost
    /// by walkover, now or as soon as its other side is known. A match they
    /// are playing is left alone: the hub resigns them from it. Returns the
    /// matches this decided.
    pub fn withdraw(&mut self, seed: u8) -> Result<Vec<MatchAt>, BracketError> {
        let i = usize::from(seed)
            .checked_sub(1)
            .filter(|&i| i < self.left.len())
            .ok_or(BracketError::NoSuchSeed)?;
        if self.left[i] {
            return Ok(Vec::new());
        }
        self.left[i] = true;
        Ok(self.settle())
    }

    #[must_use]
    pub fn is_over(&self) -> bool {
        self.current_round().is_none()
    }

    /// The seed who won the final. `None` while it is undecided, or when
    /// nobody won it (neither finalist came to its gate).
    #[must_use]
    pub fn champion(&self) -> Option<u8> {
        self.rounds.last()?.first()?.outcome?.winner
    }

    /// Everyone's place so far, best first, ties by seed. Losing in a round
    /// shares that round's place: the runner-up is 2nd, semi-final losers are
    /// 3rd, quarter-final losers 5th. Two players who both missed a gate both
    /// lose there. A player still in has no place yet, so a finished bracket
    /// places everyone.
    #[must_use]
    pub fn standings(&self) -> Vec<Standing> {
        let size = self.size();
        let mut out = Vec::new();
        for (r, round) in self.rounds.iter().enumerate() {
            for m in round {
                let Some(outcome) = m.outcome else {
                    continue;
                };
                for entry in [m.a, m.b] {
                    if let Entry::Seed(seed) = entry
                        && outcome.winner != Some(seed)
                    {
                        out.push(Standing {
                            seed,
                            place: (size >> (r + 1)) + 1,
                        });
                    }
                }
            }
        }
        if let Some(seed) = self.champion() {
            out.push(Standing { seed, place: 1 });
        }
        out.sort_by_key(|s| (s.place, s.seed));
        out
    }

    /// The bracket as `tournament_update` shows it, without what only the hub
    /// knows: a match not decided is `playing` while live and `waiting`
    /// otherwise. The hub turns open gates into `ready_check` and fills in
    /// match ids, who is ready, the time left and the watchers.
    #[must_use]
    pub fn views(&self) -> Vec<Vec<BracketMatchView>> {
        let seat = |e: Entry| match e {
            Entry::Seed(s) => Some(s),
            Entry::Pending | Entry::Empty => None,
        };
        self.rounds
            .iter()
            .map(|round| {
                round
                    .iter()
                    .map(|m| BracketMatchView {
                        a: seat(m.a),
                        b: seat(m.b),
                        status: match (m.outcome, m.live) {
                            (Some(_), _) => MatchStatus::Done,
                            (None, true) => MatchStatus::Playing,
                            (None, false) => MatchStatus::Waiting,
                        },
                        match_id: None,
                        ready: Vec::new(),
                        remaining_ms: None,
                        watchers: 0,
                        result: m.outcome.map(|o| MatchResultView {
                            winner: o.winner,
                            how: o.how,
                            reason: o.reason,
                            score: o.score.map(Vec::from).unwrap_or_default(),
                        }),
                    })
                    .collect()
            })
            .collect()
    }

    fn at_mut(&mut self, at: MatchAt) -> &mut BracketMatch {
        &mut self.rounds[usize::from(at.round)][usize::from(at.index)]
    }

    /// Records an outcome and moves its winner, or nobody, into the match it
    /// feeds.
    fn decide(&mut self, at: MatchAt, outcome: Outcome) {
        let m = self.at_mut(at);
        m.live = false;
        m.outcome = Some(outcome);
        let next = usize::from(at.round) + 1;
        if next < self.rounds.len() {
            let entry = outcome.winner.map_or(Entry::Empty, Entry::Seed);
            let parent = &mut self.rounds[next][usize::from(at.index / 2)];
            if at.index.is_multiple_of(2) {
                parent.a = entry;
            } else {
                parent.b = entry;
            }
        }
    }

    /// Decides every match that needs no play: a player against nobody goes
    /// through (a bye, or a walkover when the other side left), and nobody
    /// against nobody sends nobody through. Rounds are walked in order, so a
    /// decision feeding a later round is seen in the same pass.
    fn settle(&mut self) -> Vec<MatchAt> {
        let mut decided = Vec::new();
        for r in 0..self.rounds.len() {
            for i in 0..self.rounds[r].len() {
                let m = self.rounds[r][i];
                if m.outcome.is_some() || m.live {
                    continue;
                }
                let Some(outcome) = self.unplayed(m.a, m.b) else {
                    continue;
                };
                let at = MatchAt {
                    round: r as u8,
                    index: i as u8,
                };
                self.decide(at, outcome);
                decided.push(at);
            }
        }
        decided
    }

    /// The outcome of a match that will not be played, if its sides already
    /// settle it.
    fn unplayed(&self, a: Entry, b: Entry) -> Option<Outcome> {
        // None: not known yet. Some(None): nobody will play this side.
        let side = |e: Entry| match e {
            Entry::Pending => None,
            Entry::Empty => Some(None),
            Entry::Seed(s) => Some((!self.has_left(s)).then_some(s)),
        };
        let walked = |gone: Entry| {
            if matches!(gone, Entry::Seed(_)) {
                Decided::Walkover
            } else {
                Decided::Bye
            }
        };
        let (winner, how) = match (side(a)?, side(b)?) {
            (Some(_), Some(_)) => return None,
            (Some(s), None) => (Some(s), walked(b)),
            (None, Some(s)) => (Some(s), walked(a)),
            (None, None) => (None, Decided::NoWinner),
        };
        Some(Outcome {
            winner,
            how,
            reason: None,
            score: None,
        })
    }
}

/// Seeds in bracket order for a power-of-two `size`: each round of doubling
/// pairs seed `s` with `2n + 1 - s`, so for 8 the order is 1 8 4 5 2 7 3 6.
fn places(size: u8) -> Vec<u8> {
    let mut order = vec![1u8, 2];
    while order.len() < usize::from(size) {
        let mirror = order.len() as u8 * 2 + 1;
        order = order.iter().flat_map(|&s| [s, mirror - s]).collect();
    }
    order
}

/// SplitMix64: a few lines, fully specified, and the same everywhere, which
/// is all a draw needs. Not for anything secret.
struct SplitMix64(u64);

impl SplitMix64 {
    fn next(&mut self) -> u64 {
        self.0 = self.0.wrapping_add(0x9E37_79B9_7F4A_7C15);
        let mut z = self.0;
        z = (z ^ (z >> 30)).wrapping_mul(0xBF58_476D_1CE4_E5B9);
        z = (z ^ (z >> 27)).wrapping_mul(0x94D0_49BB_1331_11EB);
        z ^ (z >> 31)
    }
}

#[cfg(test)]
mod tests {
    use std::collections::BTreeSet;

    use super::*;

    fn at(round: u8, index: u8) -> MatchAt {
        MatchAt { round, index }
    }

    /// Plays every playable match of the current round, the `a` side winning.
    fn play_round(b: &mut Bracket) {
        for m in b.playable() {
            let Entry::Seed(a) = b.get(m).unwrap().a else {
                unreachable!("playable matches have two seeds")
            };
            b.start(m).unwrap();
            b.record_played(m, a, EndReason::Finished, [160, 40])
                .unwrap();
        }
    }

    #[test]
    fn a_tournament_takes_three_to_eight_players() {
        for n in 0..=10u8 {
            let ok = (3..=8).contains(&n);
            assert_eq!(
                Bracket::draw(n, 1).is_ok(),
                ok,
                "{n} players: a tournament is 3 to 8"
            );
        }
    }

    #[test]
    fn the_bracket_is_the_next_power_of_two_with_a_round_per_halving() {
        for (n, size, rounds) in [(3, 4, 2), (4, 4, 2), (5, 8, 3), (8, 8, 3)] {
            let b = Bracket::draw(n, 7).unwrap();
            assert_eq!(b.size(), size, "{n} players fill a bracket of {size}");
            assert_eq!(b.rounds().len(), rounds, "{n} players play {rounds} rounds");
            assert_eq!(b.rounds().last().unwrap().len(), 1, "one final");
        }
    }

    #[test]
    fn every_entrant_is_drawn_once_and_the_draw_is_a_function_of_the_seed() {
        for n in 3..=8u8 {
            let mut orders = BTreeSet::new();
            for seed in 0..40u64 {
                let b = Bracket::draw(n, seed).unwrap();
                let order: Vec<u8> = (1..=n).map(|s| b.entrant(s).unwrap()).collect();
                let mut sorted = order.clone();
                sorted.sort_unstable();
                assert_eq!(
                    sorted,
                    (0..n).collect::<Vec<_>>(),
                    "each entrant holds exactly one seed"
                );
                for (s, &e) in order.iter().enumerate() {
                    assert_eq!(b.seed_of(e), Some(s as u8 + 1), "seed_of inverts entrant");
                }
                assert_eq!(b, Bracket::draw(n, seed).unwrap(), "same seed, same draw");
                orders.insert(order);
            }
            assert!(
                orders.len() > 1,
                "{n} players: different seeds shuffle differently"
            );
        }
    }

    #[test]
    fn byes_go_to_the_top_seeds_and_never_meet_each_other() {
        for n in 3..=8u8 {
            let b = Bracket::draw(n, 3).unwrap();
            let byes: Vec<u8> = b.rounds()[0]
                .iter()
                .filter_map(|m| {
                    let o = m.outcome?;
                    assert_eq!(
                        o.how,
                        Decided::Bye,
                        "the only first-round decisions are byes"
                    );
                    o.winner
                })
                .collect();
            assert_eq!(
                byes.len(),
                usize::from(b.size() - n),
                "{n} players: one bye per empty place"
            );
            assert_eq!(
                byes.iter().copied().collect::<BTreeSet<u8>>(),
                (1..=b.size() - n).collect::<BTreeSet<u8>>(),
                "{n} players: the byes are the top seeds"
            );
            for m in &b.rounds()[0] {
                assert!(
                    !(m.a == Entry::Empty && m.b == Entry::Empty),
                    "{n} players: two byes never meet"
                );
            }
        }
    }

    #[test]
    fn seeds_one_and_two_can_only_meet_in_the_final() {
        let b = Bracket::draw(8, 11).unwrap();
        let top_half: Vec<Entry> = b.rounds()[0][..2].iter().flat_map(|m| [m.a, m.b]).collect();
        assert!(top_half.contains(&Entry::Seed(1)) && !top_half.contains(&Entry::Seed(2)));
        assert_eq!(b.rounds()[0][0].a, Entry::Seed(1));
        assert_eq!(b.rounds()[0][0].b, Entry::Seed(8));
        assert_eq!(b.rounds()[0][2].a, Entry::Seed(2), "1 8 4 5 | 2 7 3 6");
    }

    #[test]
    fn a_round_opens_only_when_the_one_before_is_done() {
        let mut b = Bracket::draw(8, 5).unwrap();
        assert_eq!(b.current_round(), Some(0));
        assert_eq!(
            b.playable().len(),
            4,
            "every first-round match starts together"
        );
        let first = b.playable()[0];
        b.start(first).unwrap();
        b.record_played(first, 1, EndReason::Finished, [160, 20])
            .unwrap();
        assert_eq!(
            b.current_round(),
            Some(0),
            "one result does not open the semi-finals"
        );
        assert!(
            b.playable().iter().all(|m| m.round == 0),
            "only first-round matches are playable while any is undecided"
        );
        assert_eq!(
            b.start(at(1, 0)),
            Err(BracketError::NotPlayable),
            "a semi-final cannot start while the first round is being played"
        );
        play_round(&mut b);
        assert_eq!(b.current_round(), Some(1));
        assert_eq!(b.playable().len(), 2, "the semi-finals open together");
    }

    #[test]
    fn the_winner_goes_through_to_the_match_their_side_feeds() {
        let mut b = Bracket::draw(8, 9).unwrap();
        let m = at(0, 3);
        let Entry::Seed(winner) = b.get(m).unwrap().b else {
            unreachable!()
        };
        b.start(m).unwrap();
        b.record_played(m, winner, EndReason::Resigned, [10, 70])
            .unwrap();
        assert_eq!(
            b.get(at(1, 1)).unwrap().b,
            Entry::Seed(winner),
            "match 3 feeds the b side of semi-final 1"
        );
        let o = b.get(m).unwrap().outcome.unwrap();
        assert_eq!(
            (o.how, o.reason, o.score),
            (Decided::Played, Some(EndReason::Resigned), Some([10, 70]))
        );
    }

    #[test]
    fn only_a_dealt_match_takes_a_result_and_only_from_its_players() {
        let mut b = Bracket::draw(4, 2).unwrap();
        let m = b.playable()[0];
        assert_eq!(
            b.record_played(m, 1, EndReason::Finished, [0, 0]),
            Err(BracketError::NotLive),
            "a result needs a dealt match"
        );
        b.start(m).unwrap();
        let outsider = (1..=4u8)
            .find(|&s| {
                let x = b.get(m).unwrap();
                x.a != Entry::Seed(s) && x.b != Entry::Seed(s)
            })
            .unwrap();
        assert_eq!(
            b.record_played(m, outsider, EndReason::Finished, [0, 0]),
            Err(BracketError::NotInMatch),
            "only one of the two players can win it"
        );
        assert_eq!(
            b.start(m),
            Err(BracketError::NotPlayable),
            "a match is dealt once"
        );
    }

    #[test]
    fn a_ready_player_wins_a_walkover_and_two_absent_players_send_nobody_through() {
        let mut b = Bracket::draw(8, 4).unwrap();
        let [first, second, ..] = b.playable()[..] else {
            unreachable!()
        };
        let Entry::Seed(ready) = b.get(first).unwrap().b else {
            unreachable!()
        };
        b.record_walkover(first, Some(ready)).unwrap();
        let o = b.get(first).unwrap().outcome.unwrap();
        assert_eq!((o.winner, o.how), (Some(ready), Decided::Walkover));
        assert_eq!(
            b.get(at(1, 0)).unwrap().a,
            Entry::Seed(ready),
            "the ready player goes through"
        );

        b.record_walkover(second, None).unwrap();
        let o = b.get(second).unwrap().outcome.unwrap();
        assert_eq!((o.winner, o.how), (None, Decided::NoWinner));
        assert_eq!(
            b.get(at(1, 0)).unwrap().b,
            Entry::Empty,
            "nobody goes through"
        );

        let semi = b.get(at(1, 0)).unwrap().outcome.unwrap();
        assert_eq!(
            (semi.winner, semi.how),
            (Some(ready), Decided::Bye),
            "a match nobody won is a bye for the next opponent, decided at once"
        );
        assert_eq!(
            b.current_round(),
            Some(0),
            "the first round is still being played"
        );
        play_round(&mut b);
        assert_eq!(
            b.playable(),
            vec![at(1, 1)],
            "the semi-finals open together, less the one already decided"
        );
    }

    #[test]
    fn a_final_nobody_won_has_no_champion_and_both_finalists_are_second() {
        let mut b = Bracket::draw(4, 8).unwrap();
        play_round(&mut b);
        let finalists: Vec<u8> = {
            let f = b.get(at(1, 0)).unwrap();
            [f.a, f.b]
                .iter()
                .filter_map(|e| match e {
                    Entry::Seed(s) => Some(*s),
                    _ => None,
                })
                .collect()
        };
        b.record_walkover(at(1, 0), None).unwrap();
        assert!(b.is_over());
        assert_eq!(b.champion(), None, "a final nobody came to crowns nobody");
        let places: Vec<(u8, u8)> = b.standings().iter().map(|s| (s.seed, s.place)).collect();
        for f in finalists {
            assert!(
                places.contains(&(f, 2)),
                "finalist {f} is second: {places:?}"
            );
        }
    }

    #[test]
    fn a_withdrawn_player_loses_their_next_match_by_walkover() {
        let mut b = Bracket::draw(4, 6).unwrap();
        // 4 players, no byes: 1 v 4 and 2 v 3. Seed 1 wins, then leaves
        // before the final is known.
        let m = at(0, 0);
        b.start(m).unwrap();
        b.record_played(m, 1, EndReason::Finished, [160, 30])
            .unwrap();
        assert_eq!(
            b.withdraw(1).unwrap(),
            Vec::<MatchAt>::new(),
            "the final is not known yet"
        );
        let other = at(0, 1);
        b.start(other).unwrap();
        b.record_played(other, 3, EndReason::Finished, [90, 160])
            .unwrap();
        let fin = b.get(at(1, 0)).unwrap().outcome.unwrap();
        assert_eq!(
            (fin.winner, fin.how),
            (Some(3), Decided::Walkover),
            "the final is decided as soon as its other side is known"
        );
        assert_eq!(b.champion(), Some(3));
        assert_eq!(b.standings()[1].seed, 1, "the one who left is runner-up");
    }

    #[test]
    fn withdrawing_mid_match_leaves_the_match_to_the_hub() {
        let mut b = Bracket::draw(4, 6).unwrap();
        let m = at(0, 0);
        b.start(m).unwrap();
        assert_eq!(b.withdraw(4).unwrap(), Vec::<MatchAt>::new());
        assert!(
            b.get(m).unwrap().live,
            "the hub resigns them; the bracket waits for the result"
        );
        b.record_played(m, 1, EndReason::Resigned, [20, 0]).unwrap();
        assert_eq!(b.get(at(1, 0)).unwrap().a, Entry::Seed(1));
    }

    #[test]
    fn withdrawing_at_the_gate_is_an_immediate_walkover() {
        let mut b = Bracket::draw(4, 6).unwrap();
        let decided = b.withdraw(4).unwrap();
        assert_eq!(decided, vec![at(0, 0)], "1 v 4 is decided at once");
        let o = b.get(at(0, 0)).unwrap().outcome.unwrap();
        assert_eq!((o.winner, o.how), (Some(1), Decided::Walkover));
        assert_eq!(
            b.withdraw(4).unwrap(),
            Vec::<MatchAt>::new(),
            "leaving twice changes nothing"
        );
        assert_eq!(b.withdraw(9), Err(BracketError::NoSuchSeed));
    }

    #[test]
    fn places_follow_the_round_a_player_went_out_in() {
        let mut b = Bracket::draw(8, 1).unwrap();
        while !b.is_over() {
            play_round(&mut b);
        }
        let places: Vec<(u8, u8)> = b.standings().iter().map(|s| (s.seed, s.place)).collect();
        // The a side always wins: 1 beats 8, 4 beats 5, 2 beats 7, 3 beats 6;
        // 1 beats 4 and 2 beats 3; 1 beats 2.
        assert_eq!(
            places,
            vec![
                (1, 1),
                (2, 2),
                (3, 3),
                (4, 3),
                (5, 5),
                (6, 5),
                (7, 5),
                (8, 5)
            ],
            "champion 1st, runner-up 2nd, semi-finalists 3rd, quarter-finalists 5th"
        );
        assert_eq!(b.champion(), Some(1));
    }

    #[test]
    fn a_bye_is_not_a_loss_and_byes_place_by_where_their_holder_went_out() {
        let mut b = Bracket::draw(3, 2).unwrap();
        // 3 players: 1 has a bye, 2 v 3.
        let o = b.get(at(0, 0)).unwrap().outcome.unwrap();
        assert_eq!((o.winner, o.how), (Some(1), Decided::Bye));
        play_round(&mut b);
        play_round(&mut b);
        let places: Vec<(u8, u8)> = b.standings().iter().map(|s| (s.seed, s.place)).collect();
        assert_eq!(places, vec![(1, 1), (2, 2), (3, 3)]);
    }

    #[test]
    fn a_bracket_survives_json_mid_tournament() {
        let mut b = Bracket::draw(6, 77).unwrap();
        let m = b.playable()[0];
        b.start(m).unwrap();
        let text = serde_json::to_string(&b).unwrap();
        let mut back: Bracket = serde_json::from_str(&text).unwrap();
        assert_eq!(back, b, "the server keeps a bracket as JSON");
        let Entry::Seed(a) = back.get(m).unwrap().a else {
            unreachable!()
        };
        back.record_played(m, a, EndReason::Finished, [1, 0])
            .unwrap();
    }

    #[test]
    fn the_view_shows_who_plays_whom_and_how_each_match_went() {
        let mut b = Bracket::draw(3, 2).unwrap();
        let live = b.playable()[0];
        b.start(live).unwrap();
        let views = b.views();
        assert_eq!(views.len(), 2);
        let bye = &views[0][0];
        assert_eq!(
            (bye.a, bye.b, bye.status),
            (Some(1), None, MatchStatus::Done)
        );
        let r = bye.result.as_ref().unwrap();
        assert_eq!((r.winner, r.how), (Some(1), Decided::Bye));
        assert_eq!(views[0][1].status, MatchStatus::Playing);
        assert_eq!(views[1][0].status, MatchStatus::Waiting);
        assert_eq!(
            (views[1][0].a, views[1][0].b),
            (Some(1), None),
            "the final's b is not known yet"
        );
    }
}
