//! The online protocol: JSON text frames tagged by `t`, snake_case.
//!
//! Both directions ignore message types and fields they do not know, so a
//! newer server never breaks an older client, nor a newer client an older
//! server. Golden samples of every message are written to `conformance/wire/`
//! by `examples/gen_wire_golden.rs`; the C# twin must parse each one and write
//! it back unchanged.
//!
//! The protocol has no version number of its own (the old, never-sent
//! `PROTOCOL_VERSION` is gone): messages only ever change additively, with new
//! fields optional, and the server's build floor retires builds. What must
//! match exactly between a phone and the server is the rules version,
//! [`crate::params::RULES_VERSION`], which the phone sends as `&rules=` when it
//! opens the socket (docs/api.md, "Rules versions").

use serde::{Deserialize, Serialize};

use crate::rules::{GameState, Mode, ShotInput, ShotOutcome};

/// WebSocket close codes. Same numbers as ChessMate so the shared gateway
/// treats every app alike; ChessMate stops at 4004.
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
    /// The server does not play the rules version the socket asked for. Not
    /// 4001: the build may be current and the server the one behind. The close
    /// reason is `{"required":R,"yours":Y}`; Y above R means the server is
    /// behind (try again later), Y below R that this app must update.
    pub const RULES_UNSUPPORTED: u16 = 4006;
}

/// What a match is, as `match_found` and `state_resume` say.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum MatchKind {
    /// From the quick-match queue: strangers, rated.
    Quick,
    /// A private room's game among friends.
    Friendly,
    /// A game in a tournament room's bracket. Reserved: none run yet.
    Tournament,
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
        /// 2 or 4, or 3 in Freestyle (`GameConfig::is_supported`).
        players: u8,
    },
    QueueLeave,
    /// Host starts a private room's next game: every seat filled, or 3 of a
    /// 4-seat room's seats, which play Freestyle.
    RoomStart {
        room_id: String,
        /// The mode of this game only. Absent plays the room's own mode. A host
        /// starting a 4-seat room with 3 present sends `freestyle`, so a
        /// Classic room never turns into Freestyle without being asked.
        #[serde(default, skip_serializing_if = "Option::is_none")]
        mode: Option<Mode>,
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
        /// Absent from older servers: a room code then means friendly.
        #[serde(default, skip_serializing_if = "Option::is_none")]
        kind: Option<MatchKind>,
        /// The rules version the server plays this match on. Absent from
        /// servers that predate versions, which play rules 1. A phone on
        /// another version cannot animate the match as the server decides it.
        #[serde(default, skip_serializing_if = "Option::is_none")]
        rules: Option<u32>,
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
        /// As in `match_found`.
        #[serde(default, skip_serializing_if = "Option::is_none")]
        kind: Option<MatchKind>,
        /// As in `match_found`.
        #[serde(default, skip_serializing_if = "Option::is_none")]
        rules: Option<u32>,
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

#[cfg(test)]
mod tests {
    use serde_json::{Value, json};

    use super::*;
    use crate::rules::GameConfig;

    fn match_found() -> ServerMsg {
        ServerMsg::MatchFound {
            match_id: "m1".into(),
            you: 0,
            players: Vec::new(),
            state: GameState::new(GameConfig::new(Mode::Freestyle, 3)),
            turn_seconds: 20,
            room_code: Some("QX7KD".into()),
            kind: Some(MatchKind::Friendly),
            rules: Some(crate::params::RULES_VERSION),
        }
    }

    #[test]
    fn an_older_apps_room_start_plays_the_rooms_own_mode() {
        let start: ClientMsg = serde_json::from_str(r#"{"t":"room_start","room_id":"r1"}"#)
            .expect("a room_start without a mode still parses");
        assert_eq!(
            start,
            ClientMsg::RoomStart {
                room_id: "r1".into(),
                mode: None
            },
            "no mode means the room's own"
        );
        assert_eq!(
            serde_json::to_value(&start).unwrap(),
            json!({"t": "room_start", "room_id": "r1"}),
            "an absent mode is left out, so the frame reads as it always did"
        );
    }

    #[test]
    fn an_older_servers_match_found_has_no_kind_or_rules() {
        let mut frame = serde_json::to_value(match_found()).unwrap();
        let fields = frame.as_object_mut().unwrap();
        fields.remove("kind");
        fields.remove("rules");
        let parsed: ServerMsg = serde_json::from_value(frame).expect("still parses");
        assert!(
            matches!(
                parsed,
                ServerMsg::MatchFound {
                    kind: None,
                    rules: None,
                    ..
                }
            ),
            "absent kind and rules read as absent (rules 1), not as an error"
        );
    }

    #[test]
    fn fields_from_a_newer_peer_are_ignored() {
        let mut frame = serde_json::to_value(match_found()).unwrap();
        frame["from_the_future"] = Value::from(1);
        let parsed: ServerMsg = serde_json::from_value(frame).expect("an unknown field is ignored");
        assert_eq!(parsed, match_found(), "and changes nothing else");
        let start: Result<ClientMsg, _> = serde_json::from_str(
            r#"{"t":"room_start","room_id":"r1","mode":"freestyle","seats":3}"#,
        );
        assert!(
            start.is_ok(),
            "a newer app's extra field must not make the server drop its start"
        );
    }
}
