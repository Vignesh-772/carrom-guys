//! The online protocol: JSON text frames tagged by `t`, snake_case.
//!
//! Both directions ignore message types they do not know, so a newer server
//! never breaks an older client. Golden samples of every message are written
//! to `conformance/wire/` by `examples/gen_wire_golden.rs`; the C# twin must
//! parse each one and write it back unchanged.

use serde::{Deserialize, Serialize};

use crate::rules::{GameState, Mode, ShotInput, ShotOutcome};

pub const PROTOCOL_VERSION: u32 = 1;

/// WebSocket close codes. Same numbers as ChessMate so the shared gateway
/// treats every app alike.
pub mod close_code {
    /// The client build is below `min_supported_build`.
    pub const UPDATE_REQUIRED: u16 = 4001;
    /// The access token expired or was revoked; refresh and reconnect.
    pub const SESSION_EXPIRED: u16 = 4002;
    /// The account is restricted from online play.
    pub const RESTRICTED: u16 = 4003;
    /// Device attestation failed.
    pub const ATTESTATION: u16 = 4004;
    /// The same account connected from somewhere else.
    pub const REPLACED: u16 = 4005;
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
pub struct PlayerView {
    /// Seating index, which is also the index into `GameState` arrays.
    pub player: u8,
    pub public_id: String,
    pub name: String,
    /// Cosmetic striker skin, if any.
    pub striker_skin: Option<String>,
}

/// One player's record across the matches of a room (the room scoreboard).
#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
pub struct RoomScore {
    pub public_id: String,
    pub name: String,
    pub wins: u32,
    pub games: u32,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
pub struct SeatView {
    pub seat: u8,
    pub player: Option<PlayerView>,
    pub ready: bool,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum EndReason {
    Finished,
    Resigned,
    Abandoned,
    TimedOut,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
pub struct Rewards {
    pub coins: i64,
}

/// A ranked game's rating change, sent with `game_over`.
#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
pub struct RatingChange {
    pub before: i32,
    pub after: i32,
    /// Division id after the game, e.g. "gold".
    pub division: String,
}

/// Something granted by the server, to celebrate on screen. Same shape as
/// the REST `Grant` in docs/api.md.
#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
pub struct Grant {
    /// "match", "level_up", "division", "badge", "mission", ...
    pub source: String,
    pub title: String,
    pub reward: GrantReward,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub badge: Option<String>,
}

#[derive(Debug, Clone, Default, PartialEq, Eq, Serialize, Deserialize)]
pub struct GrantReward {
    pub coins: i64,
    pub room_cards: i64,
    pub xp: i64,
    pub items: Vec<String>,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(tag = "t", rename_all = "snake_case")]
pub enum ClientMsg {
    QueueJoin {
        mode: Mode,
        players: u8,
    },
    QueueLeave,
    /// Host starts a private room once the seats are filled.
    RoomStart {
        room_id: String,
    },
    /// Live aim, at most ten a second. Relayed, never trusted.
    Aim {
        turn: u32,
        place: i64,
        dir_x: i64,
        dir_y: i64,
        power: i32,
    },
    Shoot {
        turn: u32,
        shot: ShotInput,
    },
    Emote {
        id: u16,
    },
    Resign,
    StateRequest,
    Ping,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(tag = "t", rename_all = "snake_case")]
pub enum ServerMsg {
    MatchFound {
        match_id: String,
        you: u8,
        players: Vec<PlayerView>,
        state: GameState,
        turn_seconds: u32,
        room_code: Option<String>,
    },
    RoomUpdate {
        room_id: String,
        code: String,
        host: u8,
        seats: Vec<SeatView>,
        /// Wins and games of everyone in the room, across its matches. Absent
        /// before the first match and from older servers.
        #[serde(default, skip_serializing_if = "Vec::is_empty")]
        scoreboard: Vec<RoomScore>,
    },
    Turn {
        turn: u32,
        player: u8,
        /// Time left for this turn. Relative, so client clock skew does not matter.
        remaining_ms: u64,
    },
    OpponentAim {
        player: u8,
        place: i64,
        dir_x: i64,
        dir_y: i64,
        power: i32,
    },
    ShotResult {
        turn: u32,
        player: u8,
        shot: ShotInput,
        outcome: ShotOutcome,
        state: GameState,
        hash: String,
    },
    ShotRejected {
        turn: u32,
        reason: String,
    },
    TurnSkipped {
        turn: u32,
        player: u8,
        state: GameState,
        hash: String,
    },
    Emote {
        player: u8,
        id: u16,
    },
    PlayerDisconnected {
        player: u8,
        grace_seconds: u32,
    },
    PlayerReconnected {
        player: u8,
    },
    StateResume {
        match_id: String,
        you: u8,
        players: Vec<PlayerView>,
        state: GameState,
        turn_seconds: u32,
        remaining_ms: u64,
    },
    GameOver {
        match_id: String,
        winners: Vec<u8>,
        reason: EndReason,
        rewards: Option<Rewards>,
        /// Ranked games only. Absent from older servers, so it stays optional.
        #[serde(default, skip_serializing_if = "Option::is_none")]
        rating: Option<RatingChange>,
        /// XP, level-ups, badges and divisions this game earned.
        #[serde(default, skip_serializing_if = "Vec::is_empty")]
        grants: Vec<Grant>,
    },
    WalletUpdate {
        coins: i64,
        room_cards: i64,
    },
    OfferBotGame,
    Pong,
    Error {
        code: String,
        message: String,
    },
}
