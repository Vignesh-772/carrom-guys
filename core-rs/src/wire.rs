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

/// What an app can show beyond what every build understood, named in the
/// socket's `features` query and REST's `x-client-features` header as a
/// comma-separated list (docs/api.md, "Tournament rooms"). The rules version
/// says how a shot plays; this says which screens an app has. Unknown names
/// are ignored, and absent means none.
pub mod feature {
    /// Tournament rooms: their lobby, bracket, ready gates and spectating.
    /// Only a socket that names it is sent a tournament room's messages, and
    /// only an app that names it may join one.
    pub const TOURNAMENTS: &str = "tournaments";
}

/// What a match is, as `match_found` and `state_resume` say.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum MatchKind {
    /// From the quick-match queue: strangers, rated.
    Quick,
    /// A private room's game among friends.
    Friendly,
    /// A game in a tournament room's bracket. Settles like a friendly.
    Tournament,
}

/// What a room is, as `room_update` says.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum RoomKind {
    /// One game at a time among its members, with a scoreboard.
    Friendly,
    /// A knockout among its members: a bracket of 1-against-1 games.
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
    /// Tournaments this player has won (`tournament_trophies` on `/me`).
    /// Left out when 0, and by older servers.
    #[serde(default, skip_serializing_if = "is_zero")]
    pub tournament_trophies: u32,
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

/// A tournament room's knockout, whole, as `tournament_update` sends it.
/// Players are named by seed: `entrants[s - 1]` holds seed `s`.
#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
pub struct TournamentView {
    /// The tournament's own id: a room can run one after another.
    pub id: String,
    pub status: TournamentStatus,
    /// Every match's mode: the room's.
    pub mode: Mode,
    /// Seed order: seed 1 first.
    pub entrants: Vec<TournamentEntrant>,
    /// The first round first, the final last. Match `i` of a round is fed by
    /// matches `2i` (its `a`) and `2i + 1` (its `b`) of the round before.
    pub rounds: Vec<Vec<BracketMatchView>>,
    /// The round being played (0 is the first). Absent once it is over.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub round: Option<u8>,
    /// The seed who won it. Absent until then, and when nobody won the final.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub champion: Option<u8>,
    /// Everyone's place, best first, once it is finished.
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub standings: Vec<Standing>,
    /// Why an abandoned tournament stopped.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub ended: Option<TournamentEnded>,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum TournamentStatus {
    Running,
    /// The final is decided (`champion` absent only if nobody won it).
    Finished,
    /// Stopped before its final; `ended` says why. Nobody gets a trophy.
    Abandoned,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum TournamentEnded {
    /// The server restarted mid-tournament. The host's room card came back.
    ServerRestart,
    /// A moderator closed the room.
    Closed,
    /// Every entrant left the room.
    EveryoneLeft,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
pub struct TournamentEntrant {
    pub seed: u8,
    pub public_id: String,
    pub name: String,
    /// Left the room (or the tournament) after it started: every match of
    /// theirs not yet played is lost by walkover.
    #[serde(default, skip_serializing_if = "is_false")]
    pub left: bool,
}

/// One match of the bracket.
#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
pub struct BracketMatchView {
    /// Seeds. Null while not known yet, and for the empty side of a bye.
    pub a: Option<u8>,
    pub b: Option<u8>,
    pub status: MatchStatus,
    /// From `ready_check` on: the id `tournament_ready`, `spectate` and the
    /// match's own `match_found` use.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub match_id: Option<String>,
    /// `ready_check`: the seeds that have said they are ready.
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub ready: Vec<u8>,
    /// `ready_check`: time left before the gate closes. Relative, like a
    /// turn's, so clock skew does not matter.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub remaining_ms: Option<u64>,
    /// `playing`: how many are watching it.
    #[serde(default, skip_serializing_if = "is_zero")]
    pub watchers: u32,
    /// `done`: how it was decided.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub result: Option<MatchResultView>,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum MatchStatus {
    /// Its players are not both known yet, or its round has not opened.
    Waiting,
    /// Its ready gate is open: each player must send `tournament_ready`.
    ReadyCheck,
    /// Dealt and being played; it can be watched.
    Playing,
    Done,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
pub struct MatchResultView {
    /// The seed who went through. Null when nobody did.
    pub winner: Option<u8>,
    pub how: Decided,
    /// `played`: how the game ended.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub reason: Option<EndReason>,
    /// `played`: the final score, `a`'s then `b`'s, as the board showed it
    /// (`GameState::score_of`: Freestyle points, or coins of one's colour
    /// off the board).
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub score: Vec<i32>,
}

/// How a bracket match was decided.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum Decided {
    /// The game was played (or begun: a resignation, timeout or absence).
    Played,
    /// The other player did not come to the ready gate, or had left.
    Walkover,
    /// There was no other player.
    Bye,
    /// Neither came: nobody goes through, and the next opponent has a bye.
    NoWinner,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
pub struct Standing {
    pub seed: u8,
    /// 1 the champion, 2 the runner-up, 3 for both semi-final losers, 5 for
    /// every quarter-final loser.
    pub place: u8,
}

/// Why the server stopped sending a watched match.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum SpectateEndReason {
    /// The match ended (its `game_over` came just before).
    Over,
    /// The watcher's own match is being dealt (`match_found` follows).
    YourMatch,
    /// The watcher is no longer in the room, or the room closed.
    Left,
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
    /// 4-seat room's seats, which play Freestyle. In a tournament room it
    /// starts a tournament among every member (3 or more), and `mode` is
    /// ignored: every match plays the room's.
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
    /// A tournament player is at their match's ready gate. The match is
    /// dealt once both have said so; repeats and stale ids are ignored.
    TournamentReady {
        match_id: String,
    },
    /// Watch a live match of this player's tournament room, instead of any
    /// match watched before. Answered by `spectate_snapshot`, or by
    /// `error{code:"cannot_spectate"}`.
    Spectate {
        match_id: String,
    },
    /// Stop watching. Nothing is sent back.
    SpectateStop,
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
        /// before the first match, from older servers, and in a tournament
        /// room, whose bracket is its tally.
        #[serde(default, skip_serializing_if = "Vec::is_empty")]
        scoreboard: Vec<RoomScore>,
        /// Absent from servers before tournament rooms: a friendly room.
        #[serde(default, skip_serializing_if = "Option::is_none")]
        kind: Option<RoomKind>,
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
    /// A tournament room's knockout, whole. Sent only to members of a
    /// tournament room whose socket named `feature::TOURNAMENTS`: on every
    /// change, after the `room_update` it follows, and on connecting.
    TournamentUpdate {
        room_id: String,
        tournament: TournamentView,
    },
    /// The table of a match being watched, as it stands: what a watcher draws
    /// before the `spectated` events that follow.
    SpectateSnapshot {
        match_id: String,
        players: Vec<PlayerView>,
        state: GameState,
        turn_seconds: u32,
        /// Time left in the turn being played.
        remaining_ms: u64,
        rules: u32,
    },
    /// Something that happened in a watched match: `turn`, `opponent_aim`,
    /// `shot_result`, `turn_skipped`, `emote`, `player_disconnected`,
    /// `player_reconnected` or `game_over`, exactly as its players get it.
    /// Tagged with the match, so a frame from a match no longer watched is
    /// recognisably stale.
    Spectated {
        match_id: String,
        event: Box<ServerMsg>,
    },
    /// The server stopped sending a watched match.
    SpectateEnd {
        match_id: String,
        reason: SpectateEndReason,
    },
}

// serde's skip_serializing_if passes a reference.
const fn is_zero(n: &u32) -> bool {
    *n == 0
}

const fn is_false(b: &bool) -> bool {
    !*b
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

    fn player() -> PlayerView {
        PlayerView {
            player: 0,
            public_id: "k7q2m9".into(),
            name: "Vicky".into(),
            striker_skin: None,
            tournament_trophies: 0,
        }
    }

    #[test]
    fn an_older_servers_room_update_is_a_friendly_room_with_no_trophies() {
        let frame = json!({
            "t": "room_update", "room_id": "r1", "code": "QX7KD", "host": 0,
            "seats": [{"seat": 0, "ready": true, "player":
                {"player": 0, "public_id": "k7q2m9", "name": "Vicky", "striker_skin": null}}],
        });
        let parsed: ServerMsg = serde_json::from_value(frame.clone()).expect("still parses");
        let ServerMsg::RoomUpdate { kind, seats, .. } = &parsed else {
            panic!("a room_update, got {parsed:?}")
        };
        assert_eq!(
            *kind, None,
            "no kind is a friendly room from an older server"
        );
        assert_eq!(
            seats[0].player.as_ref().map(|p| p.tournament_trophies),
            Some(0),
            "no trophies field reads as none won"
        );
        assert_eq!(
            serde_json::to_value(&parsed).unwrap(),
            frame,
            "absent kind and zero trophies are left out, so the frame reads as it always did"
        );
    }

    #[test]
    fn a_spectated_event_carries_its_match_and_reads_back_whole() {
        let watched = ServerMsg::Spectated {
            match_id: "m7".into(),
            event: Box::new(ServerMsg::Turn {
                turn: 12,
                player: 1,
                remaining_ms: 19_000,
            }),
        };
        let value = serde_json::to_value(&watched).unwrap();
        assert_eq!(
            value,
            json!({"t": "spectated", "match_id": "m7",
                   "event": {"t": "turn", "turn": 12, "player": 1, "remaining_ms": 19_000}}),
            "the event is the players' own message, inside a frame naming its match"
        );
        let back: ServerMsg = serde_json::from_value(value).expect("parses");
        assert_eq!(back, watched);
    }

    #[test]
    fn the_tournament_messages_an_app_sends_parse() {
        for (text, msg) in [
            (
                r#"{"t":"tournament_ready","match_id":"m1"}"#,
                ClientMsg::TournamentReady {
                    match_id: "m1".into(),
                },
            ),
            (
                r#"{"t":"spectate","match_id":"m2"}"#,
                ClientMsg::Spectate {
                    match_id: "m2".into(),
                },
            ),
            (r#"{"t":"spectate_stop"}"#, ClientMsg::SpectateStop),
        ] {
            let parsed: ClientMsg = serde_json::from_str(text).expect(text);
            assert_eq!(parsed, msg, "{text}");
        }
    }

    #[test]
    fn a_waiting_bracket_match_says_only_who_plays_whom() {
        let waiting = BracketMatchView {
            a: Some(1),
            b: None,
            status: MatchStatus::Waiting,
            match_id: None,
            ready: Vec::new(),
            remaining_ms: None,
            watchers: 0,
            result: None,
        };
        assert_eq!(
            serde_json::to_value(&waiting).unwrap(),
            json!({"a": 1, "b": null, "status": "waiting"}),
            "an unknown side is null; gate, watchers and result are left out until they apply"
        );
        let view = TournamentView {
            id: "t1".into(),
            status: TournamentStatus::Running,
            mode: Mode::Freestyle,
            entrants: vec![TournamentEntrant {
                seed: 1,
                public_id: player().public_id,
                name: player().name,
                left: false,
            }],
            rounds: vec![vec![waiting]],
            round: Some(0),
            champion: None,
            standings: Vec::new(),
            ended: None,
        };
        let value = serde_json::to_value(&view).unwrap();
        for absent in ["champion", "standings", "ended"] {
            assert!(
                value.get(absent).is_none(),
                "a running tournament has no {absent}"
            );
        }
        assert!(
            value["entrants"][0].get("left").is_none(),
            "an entrant still in is not marked"
        );
    }

    #[test]
    fn a_tournament_from_a_newer_server_still_reads() {
        let frame = json!({
            "t": "tournament_update", "room_id": "r1", "from_the_future": true,
            "tournament": {"id": "t1", "status": "running", "mode": "classic", "entrants": [],
                           "rounds": [[{"a": 1, "b": 2, "status": "playing", "match_id": "m1",
                                        "watchers": 2, "spin": 3}]],
                           "round": 0, "prize": "glory"},
        });
        let parsed: ServerMsg = serde_json::from_value(frame).expect("unknown fields are ignored");
        let ServerMsg::TournamentUpdate { tournament, .. } = parsed else {
            panic!("a tournament_update")
        };
        assert_eq!(tournament.rounds[0][0].watchers, 2);
    }
}
