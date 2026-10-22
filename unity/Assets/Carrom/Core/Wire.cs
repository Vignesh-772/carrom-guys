// Mirror of core-rs/src/wire.rs: the online protocol. JSON text frames
// tagged by "t". Unknown server message types parse to null and unknown
// fields are skipped, so a newer server never breaks this build. There is no
// protocol version: what must match the server is Params.RulesVersion, sent
// as &rules= when the socket opens (docs/api.md, "Rules versions").
//
// conformance/wire/*.json are golden samples written by the Rust side; the
// dotnet test parses each and writes it back, which must reproduce it exactly.
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Carrom.Core
{
    public static class CloseCode
    {
        public const int UpdateRequired = 4001;
        public const int SessionExpired = 4002;
        public const int Restricted = 4003;
        public const int Attestation = 4004;
        public const int Replaced = 4005;
        /// <summary>
        /// The server does not play the rules version this app sent. Not 4001: the
        /// build may be current and the server the one behind. The close reason is
        /// {"required":R,"yours":Y}; Y above R means try again later, Y below R update.
        /// </summary>
        public const int RulesUnsupported = 4006;
    }

    /// <summary>
    /// What this app can show beyond what every build understood: sent as the socket's
    /// &amp;features= and REST's x-client-features (comma-separated). Mirror of wire.rs's
    /// feature module; the rules version says how a shot plays, this which screens an app has.
    /// </summary>
    public static class ClientFeature
    {
        /// <summary>Tournament rooms. Only an app that names it may join one or is sent one's messages.</summary>
        public const string Tournaments = "tournaments";
    }

    /// <summary>What a match is, as match_found and state_resume say. Null from older servers.</summary>
    public enum MatchKind
    {
        Quick,
        Friendly,
        /// <summary>A tournament room's bracket match. Settles like a friendly.</summary>
        Tournament,
    }

    /// <summary>What a room is, as room_update says. Null from servers before tournament rooms: friendly.</summary>
    public enum RoomKind
    {
        Friendly,
        Tournament,
    }

    public sealed class PlayerView
    {
        public int Player;
        public string PublicId;
        public string Name;
        public string StrikerSkin;
        /// <summary>Tournaments this player has won; 0 when the server leaves it out.</summary>
        public int TournamentTrophies;
    }

    /// <summary>A tournament room's knockout, whole. Players are named by seed: Entrants[s - 1] holds seed s.</summary>
    public sealed class TournamentView
    {
        public string Id;
        /// <summary>Null for a status this build does not know.</summary>
        public TournamentStatus? Status;
        public Mode Mode;
        /// <summary>Seed order: seed 1 first.</summary>
        public List<TournamentEntrant> Entrants = new List<TournamentEntrant>();
        /// <summary>First round first. Match i of a round is fed by matches 2i (its A) and 2i + 1 (its B) of the round before.</summary>
        public List<List<BracketMatchView>> Rounds = new List<List<BracketMatchView>>();
        /// <summary>The round being played (0 is the first); null once over.</summary>
        public int? Round;
        /// <summary>The winning seed; null until then, and when nobody won the final.</summary>
        public int? Champion;
        /// <summary>Everyone's place, best first, once finished.</summary>
        public List<Standing> Standings = new List<Standing>();
        /// <summary>Why an abandoned tournament stopped.</summary>
        public TournamentEnded? Ended;
    }

    public enum TournamentStatus
    {
        Running,
        Finished,
        /// <summary>Stopped before its final (see <see cref="TournamentView.Ended"/>). Nobody gets a trophy.</summary>
        Abandoned,
    }

    public enum TournamentEnded
    {
        /// <summary>The server restarted mid-tournament; the host's room card came back.</summary>
        ServerRestart,
        /// <summary>A moderator closed the room.</summary>
        Closed,
        EveryoneLeft,
    }

    public sealed class TournamentEntrant
    {
        public int Seed;
        public string PublicId;
        public string Name;
        /// <summary>Left after the start: every match of theirs not yet played is lost by walkover.</summary>
        public bool Left;
    }

    public sealed class BracketMatchView
    {
        /// <summary>Seeds; null while not known, and for the empty side of a bye.</summary>
        public int? A, B;
        /// <summary>Null for a status this build does not know.</summary>
        public MatchStatus? Status;
        /// <summary>From ReadyCheck on: what tournament_ready, spectate and the match's match_found use.</summary>
        public string MatchId;
        /// <summary>ReadyCheck: the seeds that said they are ready.</summary>
        public List<int> Ready = new List<int>();
        /// <summary>ReadyCheck: time left before the gate closes.</summary>
        public long? RemainingMs;
        /// <summary>Playing: how many are watching.</summary>
        public int Watchers;
        /// <summary>Done: how it was decided.</summary>
        public MatchResultView Result;
    }

    public enum MatchStatus
    {
        /// <summary>Its players are not both known, or its round has not opened.</summary>
        Waiting,
        /// <summary>Its ready gate is open: each player must send tournament_ready.</summary>
        ReadyCheck,
        Playing,
        Done,
    }

    public sealed class MatchResultView
    {
        /// <summary>The seed who went through; null when nobody did.</summary>
        public int? Winner;
        public Decided? How;
        /// <summary>Played: how the game ended.</summary>
        public EndReason? Reason;
        /// <summary>Played: A's then B's final score, as the board showed it (<see cref="GameState.ScoreOf"/>).</summary>
        public List<int> Score = new List<int>();
    }

    public enum Decided
    {
        Played,
        /// <summary>The other player missed the ready gate, or had left.</summary>
        Walkover,
        /// <summary>There was no other player.</summary>
        Bye,
        /// <summary>Neither came: nobody goes through, and the next opponent has a bye.</summary>
        NoWinner,
    }

    public sealed class Standing
    {
        public int Seed;
        /// <summary>1 champion, 2 runner-up, 3 both semi-final losers, 5 every quarter-final loser.</summary>
        public int Place;
    }

    public enum SpectateEndReason
    {
        /// <summary>The match ended (its game_over came just before).</summary>
        Over,
        /// <summary>This player's own match is being dealt (match_found follows).</summary>
        YourMatch,
        /// <summary>No longer in the room, or the room closed.</summary>
        Left,
    }

    public sealed class RoomScore
    {
        public string PublicId;
        public string Name;
        public int Wins;
        public int Games;
    }

    public sealed class SeatView
    {
        public int Seat;
        public PlayerView Player;
        public bool Ready;
    }

    public enum EndReason
    {
        Finished,
        Resigned,
        Abandoned,
        TimedOut,
    }

    public abstract class ClientMsg
    {
        public sealed class QueueJoin : ClientMsg { public Mode Mode; public int Players; }
        public sealed class QueueLeave : ClientMsg { }
        public sealed class RoomStart : ClientMsg
        {
            public string RoomId;
            /// <summary>This game's mode; null plays the room's own. 3 of a 4-seat room's seats start only as Freestyle.</summary>
            public Mode? Mode;
        }
        public sealed class Aim : ClientMsg { public long Turn; public long Place; public long DirX; public long DirY; public int Power; }
        public sealed class Shoot : ClientMsg { public long Turn; public ShotInput Shot; }
        public sealed class Emote : ClientMsg { public int Id; }
        public sealed class Resign : ClientMsg { }
        public sealed class StateRequest : ClientMsg { }
        public sealed class Ping : ClientMsg { }
        /// <summary>At this match's ready gate; it is dealt once both players have said so.</summary>
        public sealed class TournamentReady : ClientMsg { public string MatchId; }
        /// <summary>Watch a live match of this player's tournament room, instead of any watched before.</summary>
        public sealed class Spectate : ClientMsg { public string MatchId; }
        public sealed class SpectateStop : ClientMsg { }
    }

    public abstract class ServerMsg
    {
        public sealed class MatchFound : ServerMsg
        {
            public string MatchId; public int You; public List<PlayerView> Players; public GameState State;
            public int TurnSeconds; public string RoomCode;
            /// <summary>Null from older servers (a room code then means friendly) and for kinds this build does not know.</summary>
            public MatchKind? Kind;
            /// <summary>The rules version the server plays this match on; null from servers before versions, which play 1.</summary>
            public int? Rules;
        }
        public sealed class RoomUpdate : ServerMsg
        {
            public string RoomId; public string Code; public int Host; public List<SeatView> Seats;
            /// <summary>Wins and games across the room's matches; empty before the first, and in a tournament room.</summary>
            public List<RoomScore> Scoreboard = new List<RoomScore>();
            /// <summary>Null from servers before tournament rooms (a friendly room), and for kinds this build does not know.</summary>
            public RoomKind? Kind;
        }
        public sealed class TurnStarted : ServerMsg { public long TurnNumber; public int Player; public long RemainingMs; }
        public sealed class OpponentAim : ServerMsg { public int Player; public long Place; public long DirX; public long DirY; public int Power; }
        public sealed class ShotResult : ServerMsg
        {
            public long Turn; public int Player; public ShotInput Shot; public ShotOutcome Outcome; public GameState State; public string Hash;
        }
        public sealed class ShotRejected : ServerMsg { public long Turn; public string Reason; }
        public sealed class TurnSkipped : ServerMsg { public long Turn; public int Player; public GameState State; public string Hash; }
        public sealed class Emote : ServerMsg { public int Player; public int Id; }
        public sealed class PlayerDisconnected : ServerMsg { public int Player; public int GraceSeconds; }
        public sealed class PlayerReconnected : ServerMsg { public int Player; }
        public sealed class StateResume : ServerMsg
        {
            public string MatchId; public int You; public List<PlayerView> Players; public GameState State;
            public int TurnSeconds; public long RemainingMs;
            /// <summary>As in <see cref="MatchFound.Kind"/>.</summary>
            public MatchKind? Kind;
            /// <summary>As in <see cref="MatchFound.Rules"/>.</summary>
            public int? Rules;
        }
        public sealed class GameOver : ServerMsg
        {
            public string MatchId; public List<int> Winners; public EndReason Reason; public long? RewardCoins;
            /// <summary>Ranked games only; null from older servers.</summary>
            public RatingChange Rating;
            /// <summary>XP, level-ups, badges and divisions the game earned; empty from older servers.</summary>
            public List<WireGrant> Grants = new List<WireGrant>();
        }
        public sealed class WalletUpdate : ServerMsg { public long Coins; public long RoomCards; }
        public sealed class OfferBotGame : ServerMsg { }
        public sealed class Pong : ServerMsg { }
        public sealed class Error : ServerMsg { public string Code; public string Message; }
        /// <summary>A tournament room's knockout, whole; only to members whose socket named tournaments.</summary>
        public sealed class TournamentUpdate : ServerMsg { public string RoomId; public TournamentView Tournament; }
        /// <summary>A watched match's table as it stands, before the Spectated events that follow.</summary>
        public sealed class SpectateSnapshot : ServerMsg
        {
            public string MatchId; public List<PlayerView> Players; public GameState State;
            public int TurnSeconds; public long RemainingMs; public int Rules;
        }
        /// <summary>
        /// Something that happened in a watched match, exactly as its players get it. Event is null
        /// for a message this build does not know; a MatchId no longer watched is stale.
        /// </summary>
        public sealed class Spectated : ServerMsg { public string MatchId; public ServerMsg Event; }
        public sealed class SpectateEnd : ServerMsg { public string MatchId; public SpectateEndReason? Reason; }
    }

    public sealed class RatingChange
    {
        public int Before;
        public int After;
        public string Division;
    }

    /// <summary>The REST <c>Grant</c> shape (docs/api.md), as sent on the socket.</summary>
    public sealed class WireGrant
    {
        public string Source;
        public string Title;
        public long Coins, RoomCards, Xp;
        public List<string> Items = new List<string>();
        public string Badge;
    }

    public static class Wire
    {
        // ---- client messages ----

        public static JObject ToJson(ClientMsg m) => m switch
        {
            ClientMsg.QueueJoin q => Tag("queue_join", new JObject { ["mode"] = CoreJson.ModeName(q.Mode), ["players"] = q.Players }),
            ClientMsg.QueueLeave _ => Tag("queue_leave"),
            // No mode is left out, not null: a server before modes reads the frame as it always did.
            ClientMsg.RoomStart r => Tag("room_start", new JObject { ["room_id"] = r.RoomId }.Also(o =>
            {
                if (r.Mode.HasValue) o["mode"] = CoreJson.ModeName(r.Mode.Value);
            })),
            ClientMsg.Aim a => Tag("aim", new JObject
            {
                ["turn"] = a.Turn, ["place"] = a.Place, ["dir_x"] = a.DirX, ["dir_y"] = a.DirY, ["power"] = a.Power,
            }),
            ClientMsg.Shoot s => Tag("shoot", new JObject { ["turn"] = s.Turn, ["shot"] = CoreJson.ToJson(s.Shot) }),
            ClientMsg.Emote e => Tag("emote", new JObject { ["id"] = e.Id }),
            ClientMsg.Resign _ => Tag("resign"),
            ClientMsg.StateRequest _ => Tag("state_request"),
            ClientMsg.Ping _ => Tag("ping"),
            ClientMsg.TournamentReady r => Tag("tournament_ready", new JObject { ["match_id"] = r.MatchId }),
            ClientMsg.Spectate s => Tag("spectate", new JObject { ["match_id"] = s.MatchId }),
            ClientMsg.SpectateStop _ => Tag("spectate_stop"),
            _ => throw new ArgumentException($"unknown client message {m.GetType().Name}"),
        };

        public static string Serialize(ClientMsg m) => ToJson(m).ToString(Formatting.None);

        public static ClientMsg ParseClient(JObject o) => (string)o["t"] switch
        {
            "queue_join" => new ClientMsg.QueueJoin { Mode = CoreJson.ParseMode((string)o["mode"]), Players = (int)o["players"] },
            "queue_leave" => new ClientMsg.QueueLeave(),
            "room_start" => new ClientMsg.RoomStart
            {
                RoomId = (string)o["room_id"],
                Mode = o["mode"] is JValue m && m.Type == JTokenType.String ? CoreJson.ParseMode((string)m) : (Mode?)null,
            },
            "aim" => new ClientMsg.Aim
            {
                Turn = (long)o["turn"], Place = (long)o["place"], DirX = (long)o["dir_x"], DirY = (long)o["dir_y"], Power = (int)o["power"],
            },
            "shoot" => new ClientMsg.Shoot { Turn = (long)o["turn"], Shot = CoreJson.ShotFrom(o["shot"]) },
            "emote" => new ClientMsg.Emote { Id = (int)o["id"] },
            "resign" => new ClientMsg.Resign(),
            "state_request" => new ClientMsg.StateRequest(),
            "ping" => new ClientMsg.Ping(),
            "tournament_ready" => new ClientMsg.TournamentReady { MatchId = (string)o["match_id"] },
            "spectate" => new ClientMsg.Spectate { MatchId = (string)o["match_id"] },
            "spectate_stop" => new ClientMsg.SpectateStop(),
            _ => null,
        };

        // ---- server messages ----

        /// <summary>Parse a server frame. Unknown types return null and must be ignored.</summary>
        public static ServerMsg ParseServer(string json) => ParseServer(JObject.Parse(json));

        public static ServerMsg ParseServer(JObject o) => (string)o["t"] switch
        {
            "match_found" => new ServerMsg.MatchFound
            {
                MatchId = (string)o["match_id"],
                You = (int)o["you"],
                Players = o["players"].Select(PlayerFrom).ToList(),
                State = CoreJson.StateFrom(o["state"]),
                TurnSeconds = (int)o["turn_seconds"],
                RoomCode = (string)o["room_code"],
                Kind = ParseKind(o["kind"]),
                Rules = (int?)o["rules"],
            },
            "room_update" => new ServerMsg.RoomUpdate
            {
                RoomId = (string)o["room_id"],
                Code = (string)o["code"],
                Host = (int)o["host"],
                Seats = o["seats"].Select(s => new SeatView
                {
                    Seat = (int)s["seat"],
                    Player = s["player"].Type == JTokenType.Null ? null : PlayerFrom(s["player"]),
                    Ready = (bool)s["ready"],
                }).ToList(),
                Scoreboard = o["scoreboard"] is JArray sb
                    ? sb.Select(r => new RoomScore { PublicId = (string)r["public_id"], Name = (string)r["name"], Wins = (int)r["wins"], Games = (int)r["games"] }).ToList()
                    : new List<RoomScore>(),
                Kind = Named<RoomKind>(o["kind"], RoomKindNames),
            },
            "turn" => new ServerMsg.TurnStarted { TurnNumber = (long)o["turn"], Player = (int)o["player"], RemainingMs = (long)o["remaining_ms"] },
            "opponent_aim" => new ServerMsg.OpponentAim
            {
                Player = (int)o["player"], Place = (long)o["place"], DirX = (long)o["dir_x"], DirY = (long)o["dir_y"], Power = (int)o["power"],
            },
            "shot_result" => new ServerMsg.ShotResult
            {
                Turn = (long)o["turn"],
                Player = (int)o["player"],
                Shot = CoreJson.ShotFrom(o["shot"]),
                Outcome = CoreJson.OutcomeFrom(o["outcome"]),
                State = CoreJson.StateFrom(o["state"]),
                Hash = (string)o["hash"],
            },
            "shot_rejected" => new ServerMsg.ShotRejected { Turn = (long)o["turn"], Reason = (string)o["reason"] },
            "turn_skipped" => new ServerMsg.TurnSkipped
            {
                Turn = (long)o["turn"], Player = (int)o["player"], State = CoreJson.StateFrom(o["state"]), Hash = (string)o["hash"],
            },
            "emote" => new ServerMsg.Emote { Player = (int)o["player"], Id = (int)o["id"] },
            "player_disconnected" => new ServerMsg.PlayerDisconnected { Player = (int)o["player"], GraceSeconds = (int)o["grace_seconds"] },
            "player_reconnected" => new ServerMsg.PlayerReconnected { Player = (int)o["player"] },
            "state_resume" => new ServerMsg.StateResume
            {
                MatchId = (string)o["match_id"],
                You = (int)o["you"],
                Players = o["players"].Select(PlayerFrom).ToList(),
                State = CoreJson.StateFrom(o["state"]),
                TurnSeconds = (int)o["turn_seconds"],
                RemainingMs = (long)o["remaining_ms"],
                Kind = ParseKind(o["kind"]),
                Rules = (int?)o["rules"],
            },
            "game_over" => new ServerMsg.GameOver
            {
                MatchId = (string)o["match_id"],
                Winners = o["winners"].Select(x => (int)x).ToList(),
                Reason = ParseReason((string)o["reason"]),
                RewardCoins = o["rewards"].Type == JTokenType.Null ? (long?)null : (long)o["rewards"]["coins"],
                Rating = o["rating"] is JObject r ? new RatingChange { Before = (int)r["before"], After = (int)r["after"], Division = (string)r["division"] } : null,
                Grants = o["grants"] is JArray g ? g.Select(ParseGrant).ToList() : new List<WireGrant>(),
            },
            "wallet_update" => new ServerMsg.WalletUpdate { Coins = (long)o["coins"], RoomCards = (long)o["room_cards"] },
            "offer_bot_game" => new ServerMsg.OfferBotGame(),
            "pong" => new ServerMsg.Pong(),
            "error" => new ServerMsg.Error { Code = (string)o["code"], Message = (string)o["message"] },
            "tournament_update" => new ServerMsg.TournamentUpdate { RoomId = (string)o["room_id"], Tournament = TournamentFrom(o["tournament"]) },
            "spectate_snapshot" => new ServerMsg.SpectateSnapshot
            {
                MatchId = (string)o["match_id"],
                Players = o["players"].Select(PlayerFrom).ToList(),
                State = CoreJson.StateFrom(o["state"]),
                TurnSeconds = (int)o["turn_seconds"],
                RemainingMs = (long)o["remaining_ms"],
                Rules = (int)o["rules"],
            },
            // The event is the players' own message, so it reads with the same parser.
            "spectated" => new ServerMsg.Spectated { MatchId = (string)o["match_id"], Event = o["event"] is JObject e ? ParseServer(e) : null },
            "spectate_end" => new ServerMsg.SpectateEnd { MatchId = (string)o["match_id"], Reason = Named<SpectateEndReason>(o["reason"], SpectateEndNames) },
            _ => null,
        };

        public static JObject ToJson(ServerMsg m) => m switch
        {
            ServerMsg.MatchFound x => Tag("match_found", new JObject
            {
                ["match_id"] = x.MatchId, ["you"] = x.You, ["players"] = Players(x.Players), ["state"] = CoreJson.ToJson(x.State),
                ["turn_seconds"] = x.TurnSeconds, ["room_code"] = Str(x.RoomCode),
            }.Also(o => KindAndRules(o, x.Kind, x.Rules))),
            ServerMsg.RoomUpdate x => Tag("room_update", new JObject
            {
                ["room_id"] = x.RoomId, ["code"] = x.Code, ["host"] = x.Host,
                ["seats"] = new JArray(x.Seats.Select(s => new JObject
                {
                    ["seat"] = s.Seat, ["player"] = s.Player == null ? JValue.CreateNull() : PlayerJson(s.Player), ["ready"] = s.Ready,
                })),
            }.Also(o =>
            {
                // Omitted when empty, exactly as the server's serde does.
                if (x.Scoreboard != null && x.Scoreboard.Count > 0)
                    o["scoreboard"] = new JArray(x.Scoreboard.Select(r => new JObject { ["public_id"] = r.PublicId, ["name"] = r.Name, ["wins"] = r.Wins, ["games"] = r.Games }));
                if (x.Kind.HasValue) o["kind"] = RoomKindNames[(int)x.Kind.Value];
            })),
            ServerMsg.TurnStarted x => Tag("turn", new JObject { ["turn"] = x.TurnNumber, ["player"] = x.Player, ["remaining_ms"] = x.RemainingMs }),
            ServerMsg.OpponentAim x => Tag("opponent_aim", new JObject
            {
                ["player"] = x.Player, ["place"] = x.Place, ["dir_x"] = x.DirX, ["dir_y"] = x.DirY, ["power"] = x.Power,
            }),
            ServerMsg.ShotResult x => Tag("shot_result", new JObject
            {
                ["turn"] = x.Turn, ["player"] = x.Player, ["shot"] = CoreJson.ToJson(x.Shot), ["outcome"] = CoreJson.ToJson(x.Outcome),
                ["state"] = CoreJson.ToJson(x.State), ["hash"] = x.Hash,
            }),
            ServerMsg.ShotRejected x => Tag("shot_rejected", new JObject { ["turn"] = x.Turn, ["reason"] = x.Reason }),
            ServerMsg.TurnSkipped x => Tag("turn_skipped", new JObject
            {
                ["turn"] = x.Turn, ["player"] = x.Player, ["state"] = CoreJson.ToJson(x.State), ["hash"] = x.Hash,
            }),
            ServerMsg.Emote x => Tag("emote", new JObject { ["player"] = x.Player, ["id"] = x.Id }),
            ServerMsg.PlayerDisconnected x => Tag("player_disconnected", new JObject { ["player"] = x.Player, ["grace_seconds"] = x.GraceSeconds }),
            ServerMsg.PlayerReconnected x => Tag("player_reconnected", new JObject { ["player"] = x.Player }),
            ServerMsg.StateResume x => Tag("state_resume", new JObject
            {
                ["match_id"] = x.MatchId, ["you"] = x.You, ["players"] = Players(x.Players), ["state"] = CoreJson.ToJson(x.State),
                ["turn_seconds"] = x.TurnSeconds, ["remaining_ms"] = x.RemainingMs,
            }.Also(o => KindAndRules(o, x.Kind, x.Rules))),
            ServerMsg.GameOver x => Tag("game_over", new JObject
            {
                ["match_id"] = x.MatchId, ["winners"] = new JArray(x.Winners), ["reason"] = ReasonName(x.Reason),
                ["rewards"] = x.RewardCoins.HasValue ? new JObject { ["coins"] = x.RewardCoins.Value } : (JToken)JValue.CreateNull(),
            }.Also(o =>
            {
                // Optional fields are omitted when empty, exactly as the server's serde does.
                if (x.Rating != null) o["rating"] = new JObject { ["before"] = x.Rating.Before, ["after"] = x.Rating.After, ["division"] = x.Rating.Division };
                if (x.Grants != null && x.Grants.Count > 0) o["grants"] = new JArray(x.Grants.Select(GrantJson));
            })),
            ServerMsg.WalletUpdate x => Tag("wallet_update", new JObject { ["coins"] = x.Coins, ["room_cards"] = x.RoomCards }),
            ServerMsg.OfferBotGame _ => Tag("offer_bot_game"),
            ServerMsg.Pong _ => Tag("pong"),
            ServerMsg.Error x => Tag("error", new JObject { ["code"] = x.Code, ["message"] = x.Message }),
            ServerMsg.TournamentUpdate x => Tag("tournament_update", new JObject { ["room_id"] = x.RoomId, ["tournament"] = TournamentJson(x.Tournament) }),
            ServerMsg.SpectateSnapshot x => Tag("spectate_snapshot", new JObject
            {
                ["match_id"] = x.MatchId, ["players"] = Players(x.Players), ["state"] = CoreJson.ToJson(x.State),
                ["turn_seconds"] = x.TurnSeconds, ["remaining_ms"] = x.RemainingMs, ["rules"] = x.Rules,
            }),
            ServerMsg.Spectated x => Tag("spectated", new JObject
            {
                ["match_id"] = x.MatchId, ["event"] = x.Event == null ? JValue.CreateNull() : (JToken)ToJson(x.Event),
            }),
            ServerMsg.SpectateEnd x => Tag("spectate_end", new JObject
            {
                ["match_id"] = x.MatchId, ["reason"] = x.Reason.HasValue ? SpectateEndNames[(int)x.Reason.Value] : (JToken)JValue.CreateNull(),
            }),
            _ => throw new ArgumentException($"unknown server message {m.GetType().Name}"),
        };

        // ---- tournaments ----
        // Name tables in each enum's declaration order, as wire.rs's serde names them.

        static readonly string[] RoomKindNames = { "friendly", "tournament" };
        static readonly string[] TournamentStatusNames = { "running", "finished", "abandoned" };
        static readonly string[] TournamentEndedNames = { "server_restart", "closed", "everyone_left" };
        static readonly string[] MatchStatusNames = { "waiting", "ready_check", "playing", "done" };
        static readonly string[] DecidedNames = { "played", "walkover", "bye", "no_winner" };
        static readonly string[] SpectateEndNames = { "over", "your_match", "left" };

        /// <summary>A name this build does not know reads as absent rather than failing the whole frame.</summary>
        static T? Named<T>(JToken t, string[] names) where T : struct, Enum
        {
            if (!(t is JValue v) || v.Type != JTokenType.String) return null;
            int i = Array.IndexOf(names, (string)v);
            return i < 0 ? (T?)null : (T)Enum.ToObject(typeof(T), i);
        }

        static void PutNamed<T>(JObject o, string key, T? value, string[] names) where T : struct, Enum
        {
            if (value.HasValue) o[key] = names[Convert.ToInt32(value.Value)];
        }

        static TournamentView TournamentFrom(JToken t) => new TournamentView
        {
            Id = (string)t["id"],
            Status = Named<TournamentStatus>(t["status"], TournamentStatusNames),
            Mode = CoreJson.ParseMode((string)t["mode"]),
            Entrants = t["entrants"].Select(e => new TournamentEntrant
            {
                Seed = (int)e["seed"], PublicId = (string)e["public_id"], Name = (string)e["name"], Left = (bool?)e["left"] ?? false,
            }).ToList(),
            Rounds = t["rounds"].Select(r => r.Select(BracketMatchFrom).ToList()).ToList(),
            Round = (int?)t["round"],
            Champion = (int?)t["champion"],
            Standings = t["standings"] is JArray s
                ? s.Select(x => new Standing { Seed = (int)x["seed"], Place = (int)x["place"] }).ToList()
                : new List<Standing>(),
            Ended = Named<TournamentEnded>(t["ended"], TournamentEndedNames),
        };

        static BracketMatchView BracketMatchFrom(JToken m) => new BracketMatchView
        {
            A = (int?)m["a"],
            B = (int?)m["b"],
            Status = Named<MatchStatus>(m["status"], MatchStatusNames),
            MatchId = (string)m["match_id"],
            Ready = m["ready"] is JArray r ? r.Select(x => (int)x).ToList() : new List<int>(),
            RemainingMs = (long?)m["remaining_ms"],
            Watchers = (int?)m["watchers"] ?? 0,
            Result = m["result"] is JObject res
                ? new MatchResultView
                {
                    Winner = (int?)res["winner"],
                    How = Named<Decided>(res["how"], DecidedNames),
                    Reason = res["reason"] is JValue reason && reason.Type == JTokenType.String ? ParseReason((string)reason) : (EndReason?)null,
                    Score = res["score"] is JArray sc ? sc.Select(x => (int)x).ToList() : new List<int>(),
                }
                : null,
        };

        /// <summary>Optional fields omitted when empty, exactly as the server's serde does.</summary>
        static JObject TournamentJson(TournamentView t)
        {
            var o = new JObject
            {
                ["id"] = t.Id,
                ["mode"] = CoreJson.ModeName(t.Mode),
                ["entrants"] = new JArray(t.Entrants.Select(e =>
                {
                    var j = new JObject { ["seed"] = e.Seed, ["public_id"] = e.PublicId, ["name"] = e.Name };
                    if (e.Left) j["left"] = true;
                    return j;
                })),
                ["rounds"] = new JArray(t.Rounds.Select(r => new JArray(r.Select(BracketMatchJson)))),
            };
            PutNamed(o, "status", t.Status, TournamentStatusNames);
            if (t.Round.HasValue) o["round"] = t.Round.Value;
            if (t.Champion.HasValue) o["champion"] = t.Champion.Value;
            if (t.Standings != null && t.Standings.Count > 0)
                o["standings"] = new JArray(t.Standings.Select(s => new JObject { ["seed"] = s.Seed, ["place"] = s.Place }));
            PutNamed(o, "ended", t.Ended, TournamentEndedNames);
            return o;
        }

        static JObject BracketMatchJson(BracketMatchView m)
        {
            var o = new JObject { ["a"] = Int(m.A), ["b"] = Int(m.B) };
            PutNamed(o, "status", m.Status, MatchStatusNames);
            if (m.MatchId != null) o["match_id"] = m.MatchId;
            if (m.Ready != null && m.Ready.Count > 0) o["ready"] = new JArray(m.Ready);
            if (m.RemainingMs.HasValue) o["remaining_ms"] = m.RemainingMs.Value;
            if (m.Watchers != 0) o["watchers"] = m.Watchers;
            if (m.Result != null)
            {
                var r = new JObject { ["winner"] = Int(m.Result.Winner) };
                PutNamed(r, "how", m.Result.How, DecidedNames);
                if (m.Result.Reason.HasValue) r["reason"] = ReasonName(m.Result.Reason.Value);
                if (m.Result.Score != null && m.Result.Score.Count > 0) r["score"] = new JArray(m.Result.Score);
                o["result"] = r;
            }
            return o;
        }

        /// <summary>A number or JSON null, as serde writes an Option that is always present.</summary>
        static JToken Int(int? n) => n.HasValue ? new JValue(n.Value) : JValue.CreateNull();

        public static WireGrant ParseGrant(JToken t)
        {
            var r = t["reward"];
            return new WireGrant
            {
                Source = (string)t["source"],
                Title = (string)t["title"],
                Coins = (long)r["coins"],
                RoomCards = (long)r["room_cards"],
                Xp = (long)r["xp"],
                Items = r["items"].Select(i => (string)i).ToList(),
                Badge = t["badge"] == null || t["badge"].Type == JTokenType.Null ? null : (string)t["badge"],
            };
        }

        static JObject GrantJson(WireGrant g)
        {
            var o = new JObject
            {
                ["source"] = g.Source, ["title"] = g.Title,
                ["reward"] = new JObject { ["coins"] = g.Coins, ["room_cards"] = g.RoomCards, ["xp"] = g.Xp, ["items"] = new JArray(g.Items) },
            };
            if (g.Badge != null) o["badge"] = g.Badge;
            return o;
        }

        static JObject Also(this JObject o, Action<JObject> edit)
        {
            edit(o);
            return o;
        }

        static JObject Tag(string t, JObject body = null)
        {
            var o = new JObject { ["t"] = t };
            if (body != null) foreach (var p in body.Properties()) o[p.Name] = p.Value;
            return o;
        }

        static PlayerView PlayerFrom(JToken p) => new PlayerView
        {
            Player = (int)p["player"],
            PublicId = (string)p["public_id"],
            Name = (string)p["name"],
            StrikerSkin = (string)p["striker_skin"],
            TournamentTrophies = (int?)p["tournament_trophies"] ?? 0,
        };

        static JObject PlayerJson(PlayerView p) => new JObject
        {
            ["player"] = p.Player,
            ["public_id"] = p.PublicId,
            ["name"] = p.Name,
            ["striker_skin"] = Str(p.StrikerSkin),
        }.Also(o =>
        {
            // Left out when 0, as the server's serde does.
            if (p.TournamentTrophies != 0) o["tournament_trophies"] = p.TournamentTrophies;
        });

        /// <summary>A string or JSON null — never a String-typed null, which compares unequal to null.</summary>
        static JToken Str(string s) => s == null ? JValue.CreateNull() : new JValue(s);

        static JArray Players(IEnumerable<PlayerView> ps) => new JArray(ps.Select(PlayerJson));

        static string ReasonName(EndReason r) => r switch
        {
            EndReason.Finished => "finished",
            EndReason.Resigned => "resigned",
            EndReason.Abandoned => "abandoned",
            _ => "timed_out",
        };

        static EndReason ParseReason(string s) => s switch
        {
            "finished" => EndReason.Finished,
            "resigned" => EndReason.Resigned,
            "abandoned" => EndReason.Abandoned,
            "timed_out" => EndReason.TimedOut,
            _ => EndReason.Finished,
        };

        /// <summary>A kind this build does not know reads as absent rather than failing the whole frame.</summary>
        static MatchKind? ParseKind(JToken t) => t is JValue v && v.Type == JTokenType.String
            ? (string)v switch
            {
                "quick" => MatchKind.Quick,
                "friendly" => MatchKind.Friendly,
                "tournament" => MatchKind.Tournament,
                _ => (MatchKind?)null,
            }
            : null;

        static string KindName(MatchKind k) => k switch
        {
            MatchKind.Quick => "quick",
            MatchKind.Friendly => "friendly",
            _ => "tournament",
        };

        /// <summary>Omitted when absent, exactly as the server's serde does.</summary>
        static void KindAndRules(JObject o, MatchKind? kind, int? rules)
        {
            if (kind.HasValue) o["kind"] = KindName(kind.Value);
            if (rules.HasValue) o["rules"] = rules.Value;
        }
    }
}
