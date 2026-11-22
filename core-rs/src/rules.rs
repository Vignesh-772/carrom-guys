//! Game state and the three rule sets.
//!
//! `apply_shot` is the whole of a turn: validate the input, simulate it, and
//! resolve what the pocketed pieces mean under the mode's rules. The server
//! runs it to decide; clients run it to animate and to predict. Rules never
//! read a clock — turn timeouts arrive as [`skip_turn`] from whoever owns time.

use serde::{Deserialize, Serialize};
use thiserror::Error;

use crate::fixed::{Q16, V2, isqrt};
use crate::layout::{
    BODY_COUNT, COINS_PER_COLOUR, Kind, QUEEN, STRIKER, centre_candidates, kind, opening, radius,
    seat_to_world, striker_position,
};
use crate::params::PARAMS;
use crate::physics::{self, Body, SimResult};

/// Largest component allowed in an aim direction. Keeps `dir²` far from overflow.
pub const DIR_LIMIT: i64 = 1 << 20;
pub const MAX_POWER: i32 = 1000;

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum Mode {
    /// Pocket anything. White 20, black 10, queen 50 once covered.
    Freestyle,
    /// ICF rules, simplified: own colour only, the queen needs cover and may
    /// only fall after your first coin, fouls cost a coin (owed if you have none).
    Classic,
    /// Classic without the "queen after your first coin" rule and without dues.
    DiscPool,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
pub struct GameConfig {
    pub mode: Mode,
    /// 2 or 4, or 3 in Freestyle: see [`GameConfig::is_supported`].
    pub players: u8,
    /// Freestyle ends when someone reaches this many points.
    pub target_points: i32,
}

impl GameConfig {
    #[must_use]
    pub const fn new(mode: Mode, players: u8) -> Self {
        Self {
            mode,
            players,
            target_points: 160,
        }
    }

    /// Whether this many players can play this mode. Classic and Disc Pool are
    /// white against black with partners opposite (`team_of` is `player % 2`),
    /// so 3 would be two against one: they take 2 or 4. Freestyle is each for
    /// themselves and takes 3 as well. The one rule every count check uses:
    /// both cores, the server's queues and rooms, and the app's pickers.
    #[must_use]
    pub const fn is_supported(&self) -> bool {
        matches!((self.mode, self.players), (_, 2 | 4) | (Mode::Freestyle, 3))
    }
}

/// Who a queen is waiting on, or who covered it. The owner is a player in
/// Freestyle and a team (0 white, 1 black) in Classic and Disc Pool.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
#[serde(tag = "state", content = "by", rename_all = "snake_case")]
pub enum Queen {
    OnBoard,
    Pending(u8),
    Covered(u8),
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(tag = "state", rename_all = "snake_case")]
pub enum Status {
    Playing,
    /// Players (not teams) who won. More than one on a Freestyle tie or a team win.
    Over {
        winners: Vec<u8>,
    },
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
pub struct Piece {
    pub x: i64,
    pub y: i64,
    pub on_board: bool,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
pub struct GameState {
    pub config: GameConfig,
    /// Indexed by piece id. The striker (0) is on the board only mid-shot.
    pub pieces: [Piece; BODY_COUNT],
    /// Player whose shot it is (0-based, in seating order).
    pub turn: u8,
    /// Increments on every shot and every skipped turn. Shots name the number
    /// they were aimed at, which is what makes a duplicate harmless.
    pub shot_number: u32,
    /// Freestyle points per player.
    pub scores: [i32; 4],
    /// Freestyle: which player a pocketed coin is credited to (-1 for none).
    pub credited_to: [i8; BODY_COUNT],
    pub queen: Queen,
    /// Penalty coins owed, per player (Freestyle) or team (Classic).
    pub dues: [u8; 4],
    pub status: Status,
}

/// A shot, in the shooter's own frame: `place` along their baseline, and a
/// direction whose `dir_y` points away from them.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
pub struct ShotInput {
    pub place: i64,
    pub dir_x: i64,
    pub dir_y: i64,
    /// 1..=1000, per mille of full power.
    pub power: i32,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Error, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum ShotError {
    #[error("the game is over")]
    GameOver,
    #[error("power must be between 1 and 1000")]
    BadPower,
    #[error("the striker must be aimed forward")]
    BadDirection,
    #[error("the striker must sit on the baseline")]
    OffBaseline,
    #[error("the striker overlaps a coin")]
    Overlap,
}

impl ShotError {
    #[must_use]
    pub const fn code(self) -> &'static str {
        match self {
            ShotError::GameOver => "game_over",
            ShotError::BadPower => "bad_power",
            ShotError::BadDirection => "bad_direction",
            ShotError::OffBaseline => "off_baseline",
            ShotError::Overlap => "overlap",
        }
    }
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
pub struct ShotOutcome {
    pub shooter: u8,
    /// Everything that fell, in order, including the striker.
    pub pocketed: Vec<u8>,
    /// Coins the rules put back in the centre.
    pub returned: Vec<u8>,
    pub foul: bool,
    /// Whether the shooter shoots again.
    pub continues: bool,
    pub first_contact: Option<u8>,
    pub steps: u32,
}

impl GameState {
    #[must_use]
    pub fn new(config: GameConfig) -> Self {
        assert!(
            config.is_supported(),
            "carrom is played by 2 or 4, or by 3 in Freestyle"
        );
        let open = opening();
        let mut pieces = [Piece {
            x: 0,
            y: 0,
            on_board: false,
        }; BODY_COUNT];
        for id in 1..BODY_COUNT {
            pieces[id] = Piece {
                x: open[id].x,
                y: open[id].y,
                on_board: true,
            };
        }
        Self {
            config,
            pieces,
            turn: 0,
            shot_number: 0,
            scores: [0; 4],
            credited_to: [-1; BODY_COUNT],
            queen: Queen::OnBoard,
            dues: [0; 4],
            status: Status::Playing,
        }
    }

    /// Board seat of a player: 2 players sit opposite; 3 and 4 go round from
    /// the bottom (bottom, right, top, left), so with 3 the left side is empty.
    #[must_use]
    pub const fn seat_of(&self, player: u8) -> u8 {
        if self.config.players == 2 {
            player * 2
        } else {
            player
        }
    }

    /// Team of a player in Classic and Disc Pool: 0 plays white, 1 black.
    /// Those modes are never played by 3 ([`GameConfig::is_supported`]).
    #[must_use]
    pub const fn team_of(&self, player: u8) -> u8 {
        player % 2
    }

    /// A player's score as the board shows it: Freestyle points, or in
    /// Classic and Disc Pool the coins of their colour off the board, out of
    /// 9. A tournament bracket shows each match's final score this way, so it
    /// reads as the table did. Mirrored by `GameState.ScoreOf` in C#.
    #[must_use]
    pub fn score_of(&self, player: u8) -> i32 {
        match self.config.mode {
            Mode::Freestyle => self.scores.get(usize::from(player)).copied().unwrap_or(0),
            Mode::Classic | Mode::DiscPool => self.own_pocketed(self.team_of(player)) as i32,
        }
    }

    #[must_use]
    pub fn next_player(&self) -> u8 {
        (self.turn + 1) % self.config.players
    }

    /// Whether `place` is a legal striker spot for the player to move.
    pub fn check_placement(&self, place: i64) -> Result<(), ShotError> {
        check_placement_on(&self.pieces, self.seat_of(self.turn), place)
    }

    pub fn validate(&self, shot: &ShotInput) -> Result<(), ShotError> {
        if self.status != Status::Playing {
            return Err(ShotError::GameOver);
        }
        check_aim(shot)?;
        self.check_placement(shot.place)
    }

    /// Bodies ready to simulate this shot: the coins as they lie, plus the
    /// striker on the shooter's baseline moving at the requested velocity.
    pub fn launch(&self, shot: &ShotInput) -> Result<[Body; BODY_COUNT], ShotError> {
        self.validate(shot)?;
        Ok(launch_bodies(&self.pieces, self.seat_of(self.turn), shot))
    }

    /// Resolve a finished simulation under this game's rules and advance the turn.
    pub fn settle(&mut self, bodies: &[Body; BODY_COUNT], sim: &SimResult) -> ShotOutcome {
        for (piece, body) in self.pieces.iter_mut().zip(bodies.iter()).skip(1) {
            *piece = Piece {
                x: body.pos.x,
                y: body.pos.y,
                on_board: body.on_board,
            };
        }
        self.pieces[STRIKER] = Piece {
            x: 0,
            y: 0,
            on_board: false,
        };

        let shooter = self.turn;
        let mut outcome = ShotOutcome {
            shooter,
            pocketed: sim.pocketed.clone(),
            returned: Vec::new(),
            foul: sim.pocketed.contains(&(STRIKER as u8)),
            continues: false,
            first_contact: sim.first_contact,
            steps: sim.steps,
        };
        let fallen: Vec<usize> = sim
            .pocketed
            .iter()
            .map(|&id| id as usize)
            .filter(|&id| id != STRIKER)
            .collect();

        match self.config.mode {
            Mode::Freestyle => self.resolve_freestyle(&fallen, &mut outcome),
            Mode::Classic | Mode::DiscPool => self.resolve_colours(&fallen, &mut outcome),
        }

        self.shot_number += 1;
        self.decide_winner();
        if self.status == Status::Playing && !outcome.continues {
            self.turn = self.next_player();
        }
        outcome
    }

    /// A turn that ran out of time: nothing moves, a pending queen goes back.
    pub fn skip_turn(&mut self) {
        if self.status != Status::Playing {
            return;
        }
        let owner = self.owner_of(self.turn);
        if self.queen == Queen::Pending(owner) {
            self.return_to_centre(QUEEN, &mut Vec::new());
            self.queen = Queen::OnBoard;
        }
        self.shot_number += 1;
        self.turn = self.next_player();
    }

    fn owner_of(&self, player: u8) -> u8 {
        match self.config.mode {
            Mode::Freestyle => player,
            Mode::Classic | Mode::DiscPool => self.team_of(player),
        }
    }

    fn coins_on_board(&self) -> usize {
        (1..QUEEN).filter(|&id| self.pieces[id].on_board).count()
    }

    fn resolve_freestyle(&mut self, fallen: &[usize], outcome: &mut ShotOutcome) {
        let p = outcome.shooter;
        let pu = p as usize;
        let queen_fell = fallen.contains(&QUEEN);
        let coins: Vec<usize> = fallen.iter().copied().filter(|&id| id != QUEEN).collect();

        if outcome.foul {
            for &id in fallen {
                self.return_to_centre(id, &mut outcome.returned);
            }
            if self.queen == Queen::Pending(p) {
                self.return_to_centre(QUEEN, &mut outcome.returned);
                self.queen = Queen::OnBoard;
            }
            // Penalty: give back a coin you already scored (blacks first), or owe one.
            let paid = (1..QUEEN).rev().find(|&id| self.credited_to[id] == p as i8);
            match paid {
                Some(id) => {
                    self.scores[pu] -= coin_points(id);
                    self.credited_to[id] = -1;
                    self.return_to_centre(id, &mut outcome.returned);
                }
                None => self.dues[pu] = self.dues[pu].saturating_add(1),
            }
            return;
        }

        let mut credited = Vec::new();
        for &id in &coins {
            if self.dues[pu] > 0 {
                self.dues[pu] -= 1;
                self.return_to_centre(id, &mut outcome.returned);
            } else {
                self.scores[pu] += coin_points(id);
                self.credited_to[id] = p as i8;
                credited.push(id);
            }
        }

        if queen_fell {
            if !coins.is_empty() || self.coins_on_board() == 0 {
                self.cover_queen_freestyle(p);
            } else {
                self.queen = Queen::Pending(p);
            }
        } else if self.queen == Queen::Pending(p) {
            if coins.is_empty() {
                self.return_to_centre(QUEEN, &mut outcome.returned);
                self.queen = Queen::OnBoard;
            } else {
                self.cover_queen_freestyle(p);
            }
        }
        outcome.continues = !fallen.is_empty();
    }

    fn cover_queen_freestyle(&mut self, p: u8) {
        self.queen = Queen::Covered(p);
        self.scores[p as usize] += 50;
        self.credited_to[QUEEN] = p as i8;
    }

    fn resolve_colours(&mut self, fallen: &[usize], outcome: &mut ShotOutcome) {
        let team = self.team_of(outcome.shooter);
        let own_kind = if team == 0 { Kind::White } else { Kind::Black };
        let strict = self.config.mode == Mode::Classic;
        let own: Vec<usize> = fallen
            .iter()
            .copied()
            .filter(|&id| kind(id) == own_kind)
            .collect();
        let own_before = self.own_pocketed(team) - own.len();
        let queen_fell = fallen.contains(&QUEEN);
        let mut own_kept = 0;
        let mut queen_counts = false;

        if outcome.foul {
            for &id in &own {
                self.return_to_centre(id, &mut outcome.returned);
            }
            if queen_fell {
                self.return_to_centre(QUEEN, &mut outcome.returned);
            }
            if self.queen == Queen::Pending(team) {
                self.return_to_centre(QUEEN, &mut outcome.returned);
                self.queen = Queen::OnBoard;
            }
            let penalty = (1..QUEEN)
                .rev()
                .find(|&id| kind(id) == own_kind && !self.pieces[id].on_board);
            match penalty {
                Some(id) => self.return_to_centre(id, &mut outcome.returned),
                None if strict => {
                    self.dues[team as usize] = self.dues[team as usize].saturating_add(1)
                }
                None => {}
            }
        } else {
            own_kept = own.len();
            if strict {
                for &id in &own {
                    if self.dues[team as usize] == 0 {
                        break;
                    }
                    self.dues[team as usize] -= 1;
                    self.return_to_centre(id, &mut outcome.returned);
                    own_kept -= 1;
                }
            }

            if queen_fell {
                if strict && own_before == 0 && own_kept == 0 {
                    // Classic: the queen may not fall before your first coin.
                    self.return_to_centre(QUEEN, &mut outcome.returned);
                } else if own_kept > 0 {
                    self.queen = Queen::Covered(team);
                    queen_counts = true;
                } else {
                    self.queen = Queen::Pending(team);
                    queen_counts = true;
                }
            } else if self.queen == Queen::Pending(team) {
                if own_kept > 0 {
                    self.queen = Queen::Covered(team);
                } else {
                    self.return_to_centre(QUEEN, &mut outcome.returned);
                    self.queen = Queen::OnBoard;
                }
            }
        }

        // Nobody may finish a colour while the queen is still to be covered —
        // not by their own shot and not by a foul that sinks the other side's
        // last coin. Otherwise a side could be left with nothing to cover with.
        let mut last_coin_returned = false;
        if !matches!(self.queen, Queen::Covered(_)) {
            for (colour, colour_team) in [(Kind::White, 0), (Kind::Black, 1)] {
                if self.own_pocketed(colour_team) != COINS_PER_COLOUR {
                    continue;
                }
                if let Some(id) = fallen.iter().rev().copied().find(|&id| kind(id) == colour) {
                    self.return_to_centre(id, &mut outcome.returned);
                    last_coin_returned |= colour == own_kind;
                }
            }
        }

        outcome.continues = !outcome.foul && (own_kept > 0 || queen_counts) && !last_coin_returned;
    }

    /// Coins of a team's colour that are off the board.
    fn own_pocketed(&self, team: u8) -> usize {
        let ids = if team == 0 { 1..10 } else { 10..19 };
        ids.filter(|&id| !self.pieces[id].on_board).count()
    }

    fn decide_winner(&mut self) {
        if self.status != Status::Playing {
            return;
        }
        match self.config.mode {
            Mode::Freestyle => {
                let n = self.config.players as usize;
                let best = *self.scores[..n].iter().max().unwrap_or(&0);
                let board_clear = self.coins_on_board() == 0 && !self.pieces[QUEEN].on_board;
                if best >= self.config.target_points || board_clear {
                    let winners = (0..n as u8)
                        .filter(|&p| self.scores[p as usize] == best)
                        .collect();
                    self.status = Status::Over { winners };
                }
            }
            Mode::Classic | Mode::DiscPool => {
                if !matches!(self.queen, Queen::Covered(_)) {
                    return;
                }
                for team in 0..2 {
                    if self.own_pocketed(team) == COINS_PER_COLOUR {
                        let winners = (0..self.config.players)
                            .filter(|&p| self.team_of(p) == team)
                            .collect();
                        self.status = Status::Over { winners };
                        return;
                    }
                }
            }
        }
    }

    /// Put a coin back at the centre, or the nearest free spot to it.
    fn return_to_centre(&mut self, id: usize, returned: &mut Vec<u8>) {
        let spot = free_centre_spot(&self.pieces, id);
        self.pieces[id] = Piece {
            x: spot.x,
            y: spot.y,
            on_board: true,
        };
        if self.config.mode == Mode::Freestyle && id != QUEEN {
            self.credited_to[id] = -1;
        }
        returned.push(id as u8);
    }
}

// The pieces of a shot that do not depend on match rules. Journey stages
// (`challenge.rs`) launch, validate and return coins through these same
// functions, so a stage and a match can never disagree about a strike.

/// Power and aim checks for any strike, in the order a match reports them.
pub(crate) fn check_aim(shot: &ShotInput) -> Result<(), ShotError> {
    if !(1..=MAX_POWER).contains(&shot.power) {
        return Err(ShotError::BadPower);
    }
    // `!contains` rather than `abs()`: i64::MIN has no absolute value, and
    // in a release build `abs()` wraps it to itself, which then passes.
    if shot.dir_y < 0
        || (shot.dir_x == 0 && shot.dir_y == 0)
        || !(-DIR_LIMIT..=DIR_LIMIT).contains(&shot.dir_x)
        || shot.dir_y > DIR_LIMIT
    {
        return Err(ShotError::BadDirection);
    }
    Ok(())
}

/// Whether a striker at `place` on `seat`'s baseline is on the line and clear of every piece.
pub(crate) fn check_placement_on(
    pieces: &[Piece; BODY_COUNT],
    seat: u8,
    place: i64,
) -> Result<(), ShotError> {
    if !(-PARAMS.baseline_half..=PARAMS.baseline_half).contains(&place) {
        return Err(ShotError::OffBaseline);
    }
    let at = striker_position(seat, place);
    let reach = PARAMS.striker_radius + PARAMS.coin_radius;
    for piece in &pieces[1..] {
        if piece.on_board && V2::new(piece.x, piece.y).sub(at).len2() < reach * reach {
            return Err(ShotError::Overlap);
        }
    }
    Ok(())
}

/// The striker's starting velocity for a shot from `seat`, in board coordinates.
pub(crate) fn launch_velocity(seat: u8, shot: &ShotInput) -> V2 {
    let len = isqrt(shot.dir_x * shot.dir_x + shot.dir_y * shot.dir_y);
    let unit_local = V2::new(shot.dir_x * Q16 / len, shot.dir_y * Q16 / len);
    let speed = PARAMS.max_speed * i64::from(shot.power) / i64::from(MAX_POWER);
    seat_to_world(seat, unit_local).scale_q16(speed)
}

/// Bodies at rest where the pieces lie, plus the striker launched from `seat`.
/// The shot must already be valid.
pub(crate) fn launch_bodies(
    pieces: &[Piece; BODY_COUNT],
    seat: u8,
    shot: &ShotInput,
) -> [Body; BODY_COUNT] {
    let mut bodies = [Body::default(); BODY_COUNT];
    for (body, piece) in bodies.iter_mut().zip(pieces.iter()) {
        *body = Body {
            pos: V2::new(piece.x, piece.y),
            vel: V2::ZERO,
            on_board: piece.on_board,
        };
    }
    bodies[STRIKER] = Body {
        pos: striker_position(seat, shot.place),
        vel: launch_velocity(seat, shot),
        on_board: true,
    };
    bodies
}

/// Where a coin returned to the centre goes: the centre, or the nearest
/// candidate spot that overlaps no other piece on the board.
pub(crate) fn free_centre_spot(pieces: &[Piece; BODY_COUNT], id: usize) -> V2 {
    let r = radius(id);
    for spot in centre_candidates() {
        let free = (1..BODY_COUNT).all(|other| {
            if other == id || !pieces[other].on_board {
                return true;
            }
            let reach = r + radius(other);
            V2::new(pieces[other].x, pieces[other].y).sub(spot).len2() >= reach * reach
        });
        if free {
            return spot;
        }
    }
    unreachable!("the centre candidates cover far more room than nineteen coins need");
}

#[must_use]
pub const fn coin_points(id: usize) -> i32 {
    match kind(id) {
        Kind::White => 20,
        Kind::Black => 10,
        Kind::Queen => 50,
        Kind::Striker => 0,
    }
}

/// Validate, simulate and resolve one shot. `on_step` receives the bodies
/// after every physics step (clients record frames; the server ignores it).
pub fn apply_shot(
    state: &mut GameState,
    shot: &ShotInput,
    on_step: impl FnMut(u32, &[Body; BODY_COUNT]),
) -> Result<ShotOutcome, ShotError> {
    let mut bodies = state.launch(shot)?;
    let sim = physics::simulate(&mut bodies, on_step);
    Ok(state.settle(&bodies, &sim))
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::fixed::mm;

    fn sim_with(pocketed: &[u8]) -> SimResult {
        SimResult {
            pocketed: pocketed.to_vec(),
            ..SimResult::default()
        }
    }

    /// Settle a synthetic shot: the listed ids are taken off the board as if
    /// they fell, everything else stays where it is.
    fn settle_fake(state: &mut GameState, pocketed: &[u8]) -> ShotOutcome {
        let mut bodies = [Body::default(); BODY_COUNT];
        for (id, p) in state.pieces.iter().enumerate() {
            bodies[id] = Body {
                pos: V2::new(p.x, p.y),
                vel: V2::ZERO,
                on_board: p.on_board,
            };
        }
        for &id in pocketed {
            bodies[id as usize].on_board = false;
        }
        state.settle(&bodies, &sim_with(pocketed))
    }

    #[test]
    fn freestyle_pocketing_a_coin_scores_and_keeps_the_turn() {
        let mut g = GameState::new(GameConfig::new(Mode::Freestyle, 2));
        let o = settle_fake(&mut g, &[1]);
        assert_eq!(g.scores[0], 20, "a white is worth 20");
        assert!(o.continues, "pocketing keeps the turn");
        assert_eq!(g.turn, 0, "still player 0");
    }

    #[test]
    fn freestyle_striker_in_the_pocket_costs_a_scored_coin() {
        let mut g = GameState::new(GameConfig::new(Mode::Freestyle, 2));
        settle_fake(&mut g, &[12]);
        assert_eq!(g.scores[0], 10, "black scored");
        let o = settle_fake(&mut g, &[0]);
        assert!(o.foul, "striker pocketed is a foul");
        assert_eq!(g.scores[0], 0, "the black is given back");
        assert!(
            g.pieces[12].on_board,
            "the penalty coin is back on the board"
        );
        assert_eq!(g.turn, 1, "a foul ends the turn");
    }

    #[test]
    fn freestyle_foul_with_nothing_scored_is_owed_and_paid_later() {
        let mut g = GameState::new(GameConfig::new(Mode::Freestyle, 2));
        settle_fake(&mut g, &[0]);
        assert_eq!(g.dues[0], 1, "player 0 owes a coin");
        settle_fake(&mut g, &[]); // player 1 misses
        settle_fake(&mut g, &[3]);
        assert_eq!(
            g.scores[0], 0,
            "the next coin pays the due instead of scoring"
        );
        assert_eq!(g.dues[0], 0, "due paid");
        assert!(
            g.pieces[3].on_board,
            "the paying coin goes back to the centre"
        );
    }

    #[test]
    fn freestyle_queen_needs_cover_on_the_next_shot() {
        let mut g = GameState::new(GameConfig::new(Mode::Freestyle, 2));
        let o = settle_fake(&mut g, &[19]);
        assert_eq!(g.queen, Queen::Pending(0), "queen alone waits for cover");
        assert!(o.continues, "pocketing the queen earns another shot");
        settle_fake(&mut g, &[5]);
        assert_eq!(g.queen, Queen::Covered(0), "the next coin covers it");
        assert_eq!(g.scores[0], 70, "queen 50 plus white 20");
    }

    #[test]
    fn freestyle_uncovered_queen_goes_back() {
        let mut g = GameState::new(GameConfig::new(Mode::Freestyle, 2));
        settle_fake(&mut g, &[19]);
        let o = settle_fake(&mut g, &[]);
        assert_eq!(g.queen, Queen::OnBoard, "missed cover returns the queen");
        assert!(g.pieces[QUEEN].on_board, "queen is back on the board");
        assert!(
            o.returned.contains(&(QUEEN as u8)),
            "outcome reports the return"
        );
    }

    #[test]
    fn classic_opponent_coin_ends_the_turn() {
        let mut g = GameState::new(GameConfig::new(Mode::Classic, 2));
        let o = settle_fake(&mut g, &[11]);
        assert!(!o.continues, "a black pocketed by white ends white's turn");
        assert!(!g.pieces[11].on_board, "but it stays pocketed, for black");
        assert_eq!(g.turn, 1);
    }

    #[test]
    fn classic_queen_before_first_coin_is_returned() {
        let mut g = GameState::new(GameConfig::new(Mode::Classic, 2));
        let o = settle_fake(&mut g, &[19]);
        assert_eq!(g.queen, Queen::OnBoard, "too early for the queen");
        assert!(g.pieces[QUEEN].on_board, "queen back on the board");
        assert!(!o.continues, "an early queen earns nothing");
    }

    #[test]
    fn disc_pool_allows_the_queen_first() {
        let mut g = GameState::new(GameConfig::new(Mode::DiscPool, 2));
        let o = settle_fake(&mut g, &[19]);
        assert_eq!(
            g.queen,
            Queen::Pending(0),
            "disc pool has no first-coin rule"
        );
        assert!(o.continues, "queen earns a cover shot");
    }

    #[test]
    fn classic_last_coin_before_the_queen_goes_back() {
        let mut g = GameState::new(GameConfig::new(Mode::Classic, 2));
        settle_fake(&mut g, &[1, 2, 3, 4, 5, 6, 7, 8]);
        let o = settle_fake(&mut g, &[9]);
        assert!(
            g.pieces[9].on_board,
            "the last white returns while the queen is uncovered"
        );
        assert!(!o.continues, "and the turn ends");
        assert_eq!(g.status, Status::Playing);
    }

    #[test]
    fn classic_all_coins_and_covered_queen_wins() {
        let mut g = GameState::new(GameConfig::new(Mode::Classic, 2));
        settle_fake(&mut g, &[1]);
        settle_fake(&mut g, &[19, 2]);
        assert_eq!(g.queen, Queen::Covered(0), "queen covered in the same shot");
        settle_fake(&mut g, &[3, 4, 5, 6, 7, 8, 9]);
        assert_eq!(
            g.status,
            Status::Over { winners: vec![0] },
            "white cleared with the queen covered"
        );
    }

    #[test]
    fn a_foul_cannot_finish_the_other_colour_before_the_queen() {
        let mut g = GameState::new(GameConfig::new(Mode::Classic, 2));
        for id in 10..18 {
            g.pieces[id].on_board = false;
        }
        let o = settle_fake(&mut g, &[18, 0]);
        assert!(o.foul, "striker in the pocket");
        assert!(
            g.pieces[18].on_board,
            "black's last coin returns while the queen is uncovered"
        );
        assert_eq!(g.status, Status::Playing, "nobody has won");
    }

    #[test]
    fn four_player_classic_wins_as_a_team() {
        let mut g = GameState::new(GameConfig::new(Mode::Classic, 4));
        settle_fake(&mut g, &[1]);
        settle_fake(&mut g, &[19, 2]);
        settle_fake(&mut g, &[3, 4, 5, 6, 7, 8, 9]);
        assert_eq!(
            g.status,
            Status::Over {
                winners: vec![0, 2]
            },
            "partners opposite share the win"
        );
    }

    #[test]
    fn three_players_are_freestyle_only() {
        for (mode, players, ok) in [
            (Mode::Freestyle, 2, true),
            (Mode::Freestyle, 3, true),
            (Mode::Freestyle, 4, true),
            (Mode::Classic, 2, true),
            (Mode::Classic, 3, false),
            (Mode::Classic, 4, true),
            (Mode::DiscPool, 3, false),
            (Mode::DiscPool, 4, true),
            (Mode::Freestyle, 1, false),
            (Mode::Freestyle, 5, false),
        ] {
            assert_eq!(
                GameConfig::new(mode, players).is_supported(),
                ok,
                "{mode:?} with {players}: white against black needs 2 or 4; only Freestyle takes 3"
            );
        }
    }

    #[test]
    #[should_panic(expected = "or by 3 in Freestyle")]
    fn three_player_classic_is_refused() {
        let _ = GameState::new(GameConfig::new(Mode::Classic, 3));
    }

    #[test]
    fn three_player_freestyle_turns_go_round_three_sides() {
        let mut g = GameState::new(GameConfig::new(Mode::Freestyle, 3));
        assert_eq!(
            [g.seat_of(0), g.seat_of(1), g.seat_of(2)],
            [0, 1, 2],
            "three players sit bottom, right and top; the left side stays empty"
        );
        for expected in [1, 2, 0] {
            settle_fake(&mut g, &[]);
            assert_eq!(g.turn, expected, "a miss passes the turn round three seats");
        }
        settle_fake(&mut g, &[]);
        settle_fake(&mut g, &[]);
        g.skip_turn();
        assert_eq!(
            g.turn, 0,
            "a timed-out third player passes back to the first"
        );
    }

    #[test]
    fn three_player_freestyle_is_won_by_the_best_of_the_three() {
        let mut g = GameState::new(GameConfig::new(Mode::Freestyle, 3));
        g.scores = [60, 150, 90, 0];
        g.turn = 1;
        settle_fake(&mut g, &[2]);
        assert_eq!(
            g.status,
            Status::Over { winners: vec![1] },
            "the second player reaches 160 first"
        );

        // A cleared board with a tie: both leaders win, and the empty fourth
        // side never counts, whatever its (unreachable) score says.
        let mut g = GameState::new(GameConfig::new(Mode::Freestyle, 3));
        for id in 3..BODY_COUNT {
            g.pieces[id].on_board = false;
        }
        g.queen = Queen::Covered(2);
        g.scores = [40, 60, 80, 500];
        settle_fake(&mut g, &[1, 2]);
        assert_eq!(
            g.status,
            Status::Over {
                winners: vec![0, 2]
            },
            "a cleared board goes to the best of the three seats, ties sharing"
        );
    }

    #[test]
    fn skip_turn_returns_a_pending_queen() {
        let mut g = GameState::new(GameConfig::new(Mode::Freestyle, 2));
        settle_fake(&mut g, &[19]);
        g.skip_turn();
        assert_eq!(
            g.queen,
            Queen::OnBoard,
            "a timed-out cover returns the queen"
        );
        assert_eq!(g.turn, 1, "and passes the turn");
    }

    #[test]
    fn placement_on_a_coin_is_rejected() {
        let mut g = GameState::new(GameConfig::new(Mode::Freestyle, 2));
        let spot = striker_position(0, 0);
        g.pieces[4] = Piece {
            x: spot.x,
            y: spot.y,
            on_board: true,
        };
        assert_eq!(g.check_placement(0), Err(ShotError::Overlap));
        assert_eq!(
            g.check_placement(mm(100)),
            Ok(()),
            "further along the baseline is clear"
        );
        assert_eq!(
            g.check_placement(PARAMS.baseline_half + 1),
            Err(ShotError::OffBaseline)
        );
    }

    #[test]
    fn backward_aim_is_rejected() {
        let g = GameState::new(GameConfig::new(Mode::Freestyle, 2));
        let shot = ShotInput {
            place: 0,
            dir_x: 1,
            dir_y: -1,
            power: 500,
        };
        assert_eq!(g.validate(&shot), Err(ShotError::BadDirection));
    }

    #[test]
    fn follow_up_shots_settle_quickly() {
        // The snappy-feel guard: players called the old tuning floaty when
        // follow-ups averaged ~2 s. At least 95% of random legal follow-up
        // shots from post-break boards must come to rest within 1.5 s.
        struct Lcg(u64);
        impl Lcg {
            fn next(&mut self) -> u64 {
                self.0 = self
                    .0
                    .wrapping_mul(6_364_136_223_846_793_005)
                    .wrapping_add(1_442_695_040_888_963_407);
                self.0 >> 33
            }
            fn range(&mut self, lo: i64, hi: i64) -> i64 {
                lo + (self.next() % ((hi - lo + 1) as u64)) as i64
            }
        }
        let mut rng = Lcg(2026);
        let (mut total, mut slow) = (0, 0);
        for (place, dx) in [
            (0, 0),
            (-60, 40),
            (60, -40),
            (-120, 90),
            (120, -90),
            (30, 0),
        ] {
            let mut board = GameState::new(GameConfig::new(Mode::Freestyle, 2));
            let brk = ShotInput {
                place: mm(place),
                dir_x: dx,
                dir_y: 1000,
                power: 1000,
            };
            apply_shot(&mut board, &brk, |_, _| {}).expect("legal break");
            // Forty legal shots a board: how many random placements a board
            // refuses depends on the piece sizes, not on the settling.
            let mut legal = 0;
            for _ in 0..200 {
                if legal == 40 {
                    break;
                }
                let mut g = board.clone();
                let shot = ShotInput {
                    place: rng.range(-mm(200), mm(200)),
                    dir_x: rng.range(-1700, 1700),
                    dir_y: 1000,
                    power: rng.range(100, 1000) as i32,
                };
                if let Ok(o) = apply_shot(&mut g, &shot, |_, _| {}) {
                    legal += 1;
                    total += 1;
                    if o.steps > 1500 {
                        slow += 1;
                    }
                }
            }
        }
        assert!(
            total >= 200,
            "need a meaningful sample of legal shots, got {total}"
        );
        assert!(
            slow * 20 <= total,
            "{slow} of {total} follow-ups took over 1.5 s to settle (allowed: 5%) — shots feel floaty"
        );
    }

    #[test]
    fn a_real_break_is_legal_and_changes_the_board() {
        let mut g = GameState::new(GameConfig::new(Mode::Freestyle, 2));
        let before = g.pieces;
        let shot = ShotInput {
            place: 0,
            dir_x: 0,
            dir_y: 1000,
            power: 1000,
        };
        let o = apply_shot(&mut g, &shot, |_, _| {}).expect("a straight full-power break is legal");
        assert!(
            o.first_contact.is_some(),
            "a straight break must touch a coin"
        );
        assert_ne!(g.pieces, before, "the break scatters the coins");
        assert_eq!(g.shot_number, 1);
    }

    #[test]
    fn the_score_shown_is_points_in_freestyle_and_own_coins_off_the_board_otherwise() {
        let mut g = GameState::new(GameConfig::new(Mode::Freestyle, 2));
        g.scores = [70, 20, 0, 0];
        assert_eq!(
            (g.score_of(0), g.score_of(1)),
            (70, 20),
            "Freestyle shows points"
        );
        assert_eq!(
            g.score_of(7),
            0,
            "a seat that does not exist scores nothing"
        );

        let mut g = GameState::new(GameConfig::new(Mode::Classic, 2));
        g.scores = [500, 500, 0, 0];
        // Whites are 1..10 and blacks 10..19; the queen (19) is nobody's.
        for id in [1, 2, 3, 10, 19] {
            g.pieces[id].on_board = false;
        }
        assert_eq!(
            (g.score_of(0), g.score_of(1)),
            (3, 1),
            "Classic shows coins of one's colour off the board, never points"
        );
    }
}
