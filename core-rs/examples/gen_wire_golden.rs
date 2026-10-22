//! Writes one golden JSON sample per wire message to `conformance/wire/`.
//!
//! The C# twin parses every file and must write it back byte-for-byte
//! equivalent (as JSON values). That is the whole protocol test: if a field
//! is renamed here, the C# side fails by file name.
//!
//! Run with: `cargo run --example gen_wire_golden` (from core-rs/)

use std::path::PathBuf;

use carrom_core::bracket::{Bracket, Entry, MatchAt};
use carrom_core::params::RULES_VERSION;
use carrom_core::wire::{
    ClientMsg, EndReason, Grant, GrantReward, MatchKind, MatchStatus, PlayerView, RatingChange,
    Rewards, RoomKind, RoomScore, SeatView, ServerMsg, SpectateEndReason, TournamentEntrant,
    TournamentStatus, TournamentView,
};
use carrom_core::{GameConfig, GameState, Mode, ShotInput, apply_shot, state_hash};
use serde::Serialize;

fn main() -> Result<(), Box<dyn std::error::Error>> {
    let dir = PathBuf::from(env!("CARGO_MANIFEST_DIR")).join("../conformance/wire");
    std::fs::create_dir_all(&dir)?;
    for entry in std::fs::read_dir(&dir)? {
        let path = entry?.path();
        if path.extension().is_some_and(|e| e == "json") {
            std::fs::remove_file(path)?;
        }
    }

    let shot = ShotInput {
        place: 12_800_000,
        dir_x: -150,
        dir_y: 1000,
        power: 870,
    };
    let mut state = GameState::new(GameConfig::new(Mode::Classic, 2));
    let outcome = apply_shot(&mut state, &shot, |_, _| {})?;
    let hash = state_hash(&state);
    let players = vec![
        PlayerView {
            player: 0,
            public_id: "k7q2m9".into(),
            name: "Vicky".into(),
            striker_skin: Some("striker.gold".into()),
            tournament_trophies: 2,
        },
        PlayerView {
            player: 1,
            public_id: "p3x8n4".into(),
            name: "Guest 4821".into(),
            striker_skin: None,
            tournament_trophies: 0,
        },
    ];

    let client = vec![
        ClientMsg::QueueJoin {
            mode: Mode::Freestyle,
            players: 2,
        },
        ClientMsg::QueueLeave,
        ClientMsg::RoomStart {
            room_id: "r_01HZX".into(),
            mode: Some(Mode::Freestyle),
        },
        ClientMsg::Aim {
            turn: 4,
            place: -2_560_000,
            dir_x: 120,
            dir_y: 1000,
            power: 640,
        },
        ClientMsg::Shoot { turn: 4, shot },
        ClientMsg::Emote { id: 3 },
        ClientMsg::Resign,
        ClientMsg::StateRequest,
        ClientMsg::Ping,
        ClientMsg::TournamentReady {
            match_id: "m_01HZY".into(),
        },
        ClientMsg::Spectate {
            match_id: "m_01HZY".into(),
        },
        ClientMsg::SpectateStop,
    ];
    let shot_result = ServerMsg::ShotResult {
        turn: 0,
        player: 0,
        shot,
        outcome,
        state: state.clone(),
        hash: hash.clone(),
    };
    let server = vec![
        ServerMsg::MatchFound {
            match_id: "m_01HZX".into(),
            you: 1,
            players: players.clone(),
            state: GameState::new(GameConfig::new(Mode::Classic, 2)),
            turn_seconds: 20,
            room_code: Some("QX7KD".into()),
            kind: Some(MatchKind::Friendly),
            rules: Some(RULES_VERSION),
        },
        ServerMsg::RoomUpdate {
            room_id: "r_01HZX".into(),
            code: "QX7KD".into(),
            host: 0,
            seats: vec![
                SeatView {
                    seat: 0,
                    player: Some(players[0].clone()),
                    ready: true,
                },
                SeatView {
                    seat: 1,
                    player: None,
                    ready: false,
                },
            ],
            scoreboard: vec![RoomScore {
                public_id: "k7q2m9".into(),
                name: "Vicky".into(),
                wins: 2,
                games: 3,
            }],
            kind: Some(RoomKind::Friendly),
        },
        ServerMsg::Turn {
            turn: 4,
            player: 0,
            remaining_ms: 19_250,
        },
        ServerMsg::OpponentAim {
            player: 0,
            place: -2_560_000,
            dir_x: 120,
            dir_y: 1000,
            power: 640,
        },
        shot_result.clone(),
        ServerMsg::ShotRejected {
            turn: 4,
            reason: "overlap".into(),
        },
        ServerMsg::TurnSkipped {
            turn: 5,
            player: 1,
            state: state.clone(),
            hash,
        },
        ServerMsg::Emote { player: 1, id: 3 },
        ServerMsg::PlayerDisconnected {
            player: 1,
            grace_seconds: 60,
        },
        ServerMsg::PlayerReconnected { player: 1 },
        ServerMsg::StateResume {
            match_id: "m_01HZX".into(),
            you: 0,
            players: players.clone(),
            state: state.clone(),
            turn_seconds: 20,
            remaining_ms: 8_000,
            kind: Some(MatchKind::Quick),
            rules: Some(RULES_VERSION),
        },
        ServerMsg::GameOver {
            match_id: "m_01HZX".into(),
            winners: vec![0],
            reason: EndReason::Finished,
            rewards: Some(Rewards { coins: 50 }),
            rating: Some(RatingChange {
                before: 1290,
                after: 1306,
                division: "gold".into(),
            }),
            grants: vec![
                Grant {
                    source: "match".into(),
                    title: "Victory".into(),
                    reward: GrantReward {
                        coins: 0,
                        room_cards: 0,
                        xp: 145,
                        items: vec![],
                    },
                    badge: None,
                },
                Grant {
                    source: "division".into(),
                    title: "Gold Division".into(),
                    reward: GrantReward {
                        coins: 250,
                        ..GrantReward::default()
                    },
                    badge: Some("division_gold".into()),
                },
            ],
        },
        ServerMsg::WalletUpdate {
            coins: 1_250,
            room_cards: 3,
        },
        ServerMsg::OfferBotGame,
        ServerMsg::Pong,
        ServerMsg::Error {
            code: "not_your_turn".into(),
            message: "Wait for your turn.".into(),
        },
        ServerMsg::TournamentUpdate {
            room_id: "r_01HZT".into(),
            tournament: running_tournament()?,
        },
        ServerMsg::SpectateSnapshot {
            match_id: "m_01HZY".into(),
            players: players.clone(),
            state: state.clone(),
            turn_seconds: 20,
            remaining_ms: 12_500,
            rules: RULES_VERSION,
        },
        ServerMsg::Spectated {
            match_id: "m_01HZY".into(),
            event: Box::new(shot_result.clone()),
        },
        ServerMsg::SpectateEnd {
            match_id: "m_01HZY".into(),
            reason: SpectateEndReason::YourMatch,
        },
    ];
    // Second samples of a message, where one shape cannot show the rest.
    let variants = vec![
        (
            "server_room_update_tournament",
            ServerMsg::RoomUpdate {
                room_id: "r_01HZT".into(),
                code: "T4RN8".into(),
                host: 0,
                seats: (0..6u8)
                    .map(|seat| SeatView {
                        seat,
                        player: players.get(usize::from(seat)).cloned(),
                        ready: seat == 0,
                    })
                    .collect(),
                scoreboard: Vec::new(),
                kind: Some(RoomKind::Tournament),
            },
        ),
        (
            "server_tournament_update_finished",
            ServerMsg::TournamentUpdate {
                room_id: "r_01HZT".into(),
                tournament: finished_tournament()?,
            },
        ),
        (
            "server_spectated_game_over",
            ServerMsg::Spectated {
                match_id: "m_01HZY".into(),
                event: Box::new(ServerMsg::GameOver {
                    match_id: "m_01HZY".into(),
                    winners: vec![1],
                    reason: EndReason::Finished,
                    rewards: None,
                    rating: None,
                    grants: Vec::new(),
                }),
            },
        ),
    ];

    let mut n = 0;
    n += write_all(&dir, "client", &client)?;
    n += write_all(&dir, "server", &server)?;
    for (name, msg) in &variants {
        write_one(&dir, name, msg)?;
        n += 1;
    }
    println!("wrote {n} golden messages to {}", dir.display());
    Ok(())
}

/// Six friends: 1 and 2 had byes, 4 beat 5, and 6 left the room before
/// playing 3. In the semi-finals 1 is waiting for 4 to say ready, and 2 v 3
/// is being watched.
fn tournament(bracket: &Bracket, status: TournamentStatus) -> TournamentView {
    let names = ["Vicky", "Guest 4821", "Anu", "Karthik", "Meena", "Ravi"];
    TournamentView {
        id: "t_01HZT".into(),
        status,
        mode: carrom_core::Mode::Freestyle,
        entrants: (1..=bracket.entrants())
            .map(|seed| {
                let entrant = usize::from(bracket.entrant(seed).unwrap_or(0));
                TournamentEntrant {
                    seed,
                    public_id: format!("p{entrant}x8n4"),
                    name: names[entrant].into(),
                    left: seed == 6,
                }
            })
            .collect(),
        rounds: bracket.views(),
        round: bracket.current_round(),
        champion: bracket.champion(),
        standings: if bracket.is_over() {
            bracket.standings()
        } else {
            Vec::new()
        },
        ended: None,
    }
}

fn seed_at(bracket: &Bracket, at: MatchAt, a: bool) -> u8 {
    let m = bracket.get(at).expect("a match of the draw");
    match if a { m.a } else { m.b } {
        Entry::Seed(s) => s,
        other => panic!("{at:?} has {other:?}, not a player"),
    }
}

fn first_round(bracket: &mut Bracket) -> Result<(), Box<dyn std::error::Error>> {
    // 6 players in 8 places: 1 v bye, 4 v 5, 2 v bye, 3 v 6.
    let four_five = MatchAt { round: 0, index: 1 };
    bracket.start(four_five)?;
    bracket.record_played(
        four_five,
        seed_at(bracket, four_five, true),
        EndReason::Finished,
        [160, 70],
    )?;
    bracket.withdraw(6)?;
    Ok(())
}

fn running_tournament() -> Result<TournamentView, Box<dyn std::error::Error>> {
    let mut bracket = Bracket::draw(6, 20_261_022)?;
    first_round(&mut bracket)?;
    let watched = MatchAt { round: 1, index: 1 };
    bracket.start(watched)?;
    let mut view = tournament(&bracket, TournamentStatus::Running);
    // What the hub adds: the open gate, and the match being played.
    let gate = &mut view.rounds[1][0];
    gate.status = MatchStatus::ReadyCheck;
    gate.match_id = Some("m_01HZX".into());
    gate.ready = vec![1];
    gate.remaining_ms = Some(41_000);
    let live = &mut view.rounds[1][1];
    live.match_id = Some("m_01HZY".into());
    live.watchers = 3;
    Ok(view)
}

fn finished_tournament() -> Result<TournamentView, Box<dyn std::error::Error>> {
    let mut bracket = Bracket::draw(6, 20_261_022)?;
    first_round(&mut bracket)?;
    let semi = MatchAt { round: 1, index: 0 };
    bracket.start(semi)?;
    bracket.record_played(
        semi,
        seed_at(&bracket, semi, true),
        EndReason::Finished,
        [160, 120],
    )?;
    let semi = MatchAt { round: 1, index: 1 };
    bracket.start(semi)?;
    bracket.record_played(
        semi,
        seed_at(&bracket, semi, false),
        EndReason::Resigned,
        [40, 90],
    )?;
    let last = MatchAt { round: 2, index: 0 };
    bracket.start(last)?;
    bracket.record_played(
        last,
        seed_at(&bracket, last, false),
        EndReason::Finished,
        [130, 160],
    )?;
    let mut view = tournament(&bracket, TournamentStatus::Finished);
    for round in &mut view.rounds {
        for m in round.iter_mut().filter(|m| m.status == MatchStatus::Done) {
            if m.result.as_ref().is_some_and(|r| r.reason.is_some()) {
                m.match_id = Some(format!("m_{}{}", m.a.unwrap_or(0), m.b.unwrap_or(0)));
            }
        }
    }
    Ok(view)
}

fn write_all<T: Serialize>(
    dir: &std::path::Path,
    side: &str,
    msgs: &[T],
) -> Result<usize, Box<dyn std::error::Error>> {
    for msg in msgs {
        let value = serde_json::to_value(msg)?;
        let tag = value["t"].as_str().ok_or("message has no `t`")?.to_owned();
        write_one(dir, &format!("{side}_{tag}"), msg)?;
    }
    Ok(msgs.len())
}

/// The C# test tells client from server samples by the name's prefix.
fn write_one<T: Serialize>(
    dir: &std::path::Path,
    name: &str,
    msg: &T,
) -> Result<(), Box<dyn std::error::Error>> {
    let value = serde_json::to_value(msg)?;
    let path = dir.join(format!("{name}.json"));
    std::fs::write(path, format!("{}\n", serde_json::to_string_pretty(&value)?))?;
    Ok(())
}
