// What a tournament room's knockout means for the people looking at it, read
// from the server's tournament_update. The server alone decides every result
// (core-rs/src/bracket.rs, ADR 0007); nothing here works one out. It only
// finds a member in the view the server sent (their seed, their latest match,
// whether they are at a gate, through or out), names rounds by how far they
// are from the final, and puts results into words.
//
// Pure managed code over Carrom.Core: dotnet/Carrom.Game.Tests runs its tests
// without Unity.
using System;
using System.Collections.Generic;
using System.Linq;
using Carrom.Core;

namespace Carrom.Game.Net
{
    /// <summary>Where one member stands in a tournament, as the bracket shows it.</summary>
    public enum MemberState
    {
        /// <summary>Not one of the entrants: joined after the start, or no tournament yet.</summary>
        NotEntrant,
        /// <summary>Their match's ready gate is open and they have not said ready.</summary>
        AtGate,
        /// <summary>At the gate, ready, waiting for the other player.</summary>
        Ready,
        Playing,
        /// <summary>Through, or given a bye: waiting for the next round to open.</summary>
        Waiting,
        /// <summary>Knocked out, or left the room.</summary>
        Out,
        Champion,
    }

    /// <summary>A member's place in the bracket: their seed, latest match and state.</summary>
    public sealed class MemberView
    {
        public int Seed;
        public MemberState State;
        /// <summary>The round of their latest match (0 first); -1 when they have none.</summary>
        public int Round = -1;
        public BracketMatchView Match;
        /// <summary>The other side of their latest match, when known.</summary>
        public int? Opponent;
        /// <summary>Their final place once the tournament is finished.</summary>
        public int? Place;
    }

    public static class TournamentBracket
    {
        /// <summary>A tournament has 3 to 8 entrants (docs/api.md, Tournament rooms).</summary>
        public const int MinPlayers = 3, MaxPlayers = 8;

        public const string KnockedOut = "Knocked out — watch the rest";
        public const string ChampionLine = "You're the champion!";
        public const string RunnerUpLine = "Runner-up. What a final!";
        public const string NoMatch = "Waiting…";

        /// <summary>Whether the host may start: at least 3 members present.</summary>
        public static bool CanStart(int present) => present >= MinPlayers;

        /// <summary>Members sitting in a room_update.</summary>
        public static int Present(ServerMsg.RoomUpdate room) => room?.Seats?.Count(s => s.Player != null) ?? 0;

        /// <summary>"Final", "Semi-final", "Quarter-final", then "Round 1"… counting from the first.</summary>
        public static string RoundName(int round, int rounds)
        {
            int fromEnd = rounds - 1 - round;
            return fromEnd switch
            {
                0 => "Final",
                1 => "Semi-final",
                2 => "Quarter-final",
                _ => $"Round {round + 1}",
            };
        }

        /// <summary>A round as a section heading: "FINAL", "SEMI-FINALS", "QUARTER-FINALS", "ROUND 1".</summary>
        public static string RoundTitle(int round, int rounds)
        {
            string name = RoundName(round, rounds);
            return (rounds - 1 - round == 0 ? name : name.StartsWith("Round", StringComparison.Ordinal) ? name : name + "s").ToUpperInvariant();
        }

        /// <summary>The entrant with this seed; null for none (an empty side, or a seed the view does not hold).</summary>
        public static TournamentEntrant Entrant(TournamentView t, int? seed)
        {
            if (t?.Entrants == null || !(seed is int s)) return null;
            // entrants[s - 1] holds seed s; looked up by the field all the same, in case a server sends them otherwise.
            if (s >= 1 && s <= t.Entrants.Count && t.Entrants[s - 1]?.Seed == s) return t.Entrants[s - 1];
            return t.Entrants.FirstOrDefault(e => e != null && e.Seed == s);
        }

        /// <summary>A side's name: the entrant's, "Bye" for the empty side of a bye, "Waiting…" while not known.</summary>
        public static string SideName(TournamentView t, BracketMatchView m, int? seed)
        {
            var e = Entrant(t, seed);
            if (e != null) return e.Name ?? "Player";
            return m?.Result?.How == Decided.Bye ? "Bye" : NoMatch;
        }

        public static int? SeedOf(TournamentView t, string publicId)
        {
            if (t?.Entrants == null || string.IsNullOrEmpty(publicId)) return null;
            var e = t.Entrants.FirstOrDefault(x => x?.PublicId == publicId);
            return e?.Seed;
        }

        /// <summary>The round and place in it of the match with this id; null when it is not in the view.</summary>
        public static (int Round, int Index, BracketMatchView Match)? Find(TournamentView t, string matchId)
        {
            if (t?.Rounds == null || string.IsNullOrEmpty(matchId)) return null;
            for (int r = 0; r < t.Rounds.Count; r++)
            {
                var round = t.Rounds[r];
                if (round == null) continue;
                for (int i = 0; i < round.Count; i++)
                    if (round[i]?.MatchId == matchId) return (r, i, round[i]);
            }
            return null;
        }

        /// <summary>How many watch the match with this id (0 when unknown).</summary>
        public static int WatchersOf(TournamentView t, string matchId) => Find(t, matchId)?.Match.Watchers ?? 0;

        /// <summary>Every live match, first round first: the ones a member may watch.</summary>
        public static List<(int Round, int Index, BracketMatchView Match)> Live(TournamentView t)
        {
            var live = new List<(int, int, BracketMatchView)>();
            if (t?.Rounds == null) return live;
            for (int r = 0; r < t.Rounds.Count; r++)
            {
                var round = t.Rounds[r];
                if (round == null) continue;
                for (int i = 0; i < round.Count; i++)
                    if (round[i]?.Status == MatchStatus.Playing && !string.IsNullOrEmpty(round[i].MatchId)) live.Add((r, i, round[i]));
            }
            return live;
        }

        /// <summary>The latest match with this seed in it (the furthest round), or null.</summary>
        public static (int Round, int Index, BracketMatchView Match)? LatestOf(TournamentView t, int seed)
        {
            if (t?.Rounds == null) return null;
            for (int r = t.Rounds.Count - 1; r >= 0; r--)
            {
                var round = t.Rounds[r];
                if (round == null) continue;
                for (int i = 0; i < round.Count; i++)
                {
                    var m = round[i];
                    if (m != null && (m.A == seed || m.B == seed)) return (r, i, m);
                }
            }
            return null;
        }

        /// <summary>Where the member with this public id stands. NotEntrant when they are not in it.</summary>
        public static MemberView Where(TournamentView t, string publicId)
        {
            var view = new MemberView { State = MemberState.NotEntrant };
            var seed = SeedOf(t, publicId);
            if (!(seed is int me)) return view;
            view.Seed = me;
            view.Place = t.Standings?.FirstOrDefault(s => s.Seed == me)?.Place;
            if (t.Champion == me)
            {
                view.State = MemberState.Champion;
                FillLatest(t, view);
                return view;
            }
            var latest = FillLatest(t, view);
            if (latest == null)
            {
                view.State = t.Status == TournamentStatus.Running && !Entrant(t, me).Left ? MemberState.Waiting : MemberState.Out;
                return view;
            }
            var m = latest.Value.Match;
            switch (m.Status)
            {
                case MatchStatus.ReadyCheck:
                    view.State = m.Ready != null && m.Ready.Contains(me) ? MemberState.Ready : MemberState.AtGate;
                    break;
                case MatchStatus.Playing:
                    view.State = MemberState.Playing;
                    break;
                case MatchStatus.Done:
                    bool won = m.Result?.Winner == me;
                    view.State = won && t.Status == TournamentStatus.Running ? MemberState.Waiting : MemberState.Out;
                    break;
                default:
                    view.State = MemberState.Waiting;
                    break;
            }
            // Leaving withdraws: whatever is left of their run is lost by walkover.
            if (Entrant(t, me).Left && view.State != MemberState.Out) view.State = MemberState.Out;
            // A stopped tournament has no next round to wait for.
            if (t.Status != TournamentStatus.Running && view.State != MemberState.Out) view.State = MemberState.Out;
            return view;
        }

        static (int Round, int Index, BracketMatchView Match)? FillLatest(TournamentView t, MemberView view)
        {
            var latest = LatestOf(t, view.Seed);
            if (latest == null) return null;
            view.Round = latest.Value.Round;
            view.Match = latest.Value.Match;
            view.Opponent = latest.Value.Match.A == view.Seed ? latest.Value.Match.B : latest.Value.Match.A;
            return latest;
        }

        /// <summary>
        /// The line under a player's own result, said as the game_over arrives (the bracket with
        /// that result comes just after it): through to the next round by name, champion, or out.
        /// </summary>
        public static string AfterMyMatch(TournamentView t, string matchId, bool won)
        {
            var at = Find(t, matchId);
            int rounds = t?.Rounds?.Count ?? 0;
            if (at == null) return won ? "You go through" : KnockedOut;
            int r = at.Value.Round;
            bool final = r >= rounds - 1;
            if (won) return final ? ChampionLine : $"You go through to the {RoundName(r + 1, rounds).ToLowerInvariant()}";
            return final ? RunnerUpLine : KnockedOut;
        }

        /// <summary>The line under a watched match's result: who goes through, or who won it all.</summary>
        public static string AfterWatchedMatch(TournamentView t, string matchId, string winnerName)
        {
            var at = Find(t, matchId);
            if (string.IsNullOrEmpty(winnerName)) return "Nobody goes through";
            int rounds = t?.Rounds?.Count ?? 0;
            if (at == null) return $"{winnerName} goes through";
            int r = at.Value.Round;
            return r >= rounds - 1 ? $"{winnerName} is the champion!" : $"{winnerName} goes through to the {RoundName(r + 1, rounds).ToLowerInvariant()}";
        }

        /// <summary>"Watching Asha vs Bilal".</summary>
        public static string Watching(string a, string b) => $"Watching {a ?? "Player"} vs {b ?? "Player"}";

        /// <summary>"3 watching", "1 watching", or nothing at 0.</summary>
        public static string WatcherLine(int watchers) => watchers <= 0 ? "" : $"{watchers} watching";

        /// <summary>
        /// A decided match in a few words: "160–92" for a played one (A's score first, as the
        /// board showed it), else how it was decided. Empty while it is not decided.
        /// </summary>
        public static string ResultLine(BracketMatchView m)
        {
            var r = m?.Result;
            if (m?.Status != MatchStatus.Done || r == null) return "";
            switch (r.How)
            {
                case Decided.Played:
                    return r.Score != null && r.Score.Count >= 2 ? $"{r.Score[0]}–{r.Score[1]}" : "Played";
                case Decided.Walkover: return "Walkover";
                case Decided.Bye: return "Bye";
                case Decided.NoWinner: return "Nobody came";
                default: return "Decided";
            }
        }

        /// <summary>A match's status for its card: "Waiting", "Ready check", "Live", or the result.</summary>
        public static string StatusLine(BracketMatchView m) => m?.Status switch
        {
            MatchStatus.Waiting => "Waiting",
            MatchStatus.ReadyCheck => "Ready check",
            MatchStatus.Playing => "Live",
            MatchStatus.Done => ResultLine(m),
            _ => "",
        };

        /// <summary>Seconds left on a gate, from the clock the server sent and how long ago it arrived.</summary>
        public static int GateSecondsLeft(BracketMatchView m, long elapsedMs)
        {
            if (m?.Status != MatchStatus.ReadyCheck || !(m.RemainingMs is long left)) return 0;
            long ms = Math.Max(0, left - Math.Max(0, elapsedMs));
            return (int)((ms + 999) / 1000);
        }

        /// <summary>Everyone's final place, best first, with their names. Empty until finished.</summary>
        public static List<(int Place, TournamentEntrant Entrant)> Places(TournamentView t)
        {
            var list = new List<(int, TournamentEntrant)>();
            if (t?.Standings == null) return list;
            foreach (var s in t.Standings.Where(s => s != null).OrderBy(s => s.Place).ThenBy(s => s.Seed))
            {
                var e = Entrant(t, s.Seed);
                if (e != null) list.Add((s.Place, e));
            }
            return list;
        }

        /// <summary>"1st", "2nd", "3rd", "5th".</summary>
        public static string Ordinal(int n)
        {
            int tens = n % 100;
            string suffix = tens >= 11 && tens <= 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" };
            return n + suffix;
        }

        /// <summary>
        /// How a tournament that is no longer running ended, in words for the room; null while it
        /// runs. A restart says that results are kept and the card came back (ADR 0007).
        /// </summary>
        public static string EndedLine(TournamentView t)
        {
            if (t == null) return null;
            switch (t.Status)
            {
                case TournamentStatus.Finished:
                    var champ = Entrant(t, t.Champion);
                    return champ != null ? $"{champ.Name} won the tournament!" : "Nobody won the final, so nobody takes the trophy.";
                case TournamentStatus.Abandoned:
                    return t.Ended switch
                    {
                        TournamentEnded.ServerRestart => ServerRestartLine,
                        TournamentEnded.Closed => "A moderator closed this room, so the tournament stopped.",
                        TournamentEnded.EveryoneLeft => "Everyone left, so the tournament stopped.",
                        _ => "This tournament stopped before its final.",
                    };
                default:
                    return null;
            }
        }

        public const string ServerRestartLine =
            "Our server restarted, so this tournament stopped. Results so far are kept, nobody gets a trophy, and the host's room card came back. The host can start a new one.";

        /// <summary>Whether a tournament is being played now.</summary>
        public static bool Running(TournamentView t) => t?.Status == TournamentStatus.Running;
    }
}
