// The bracket as members read it (docs/api.md, Tournament rooms): the server
// decides every result and the app only finds people in what it was sent.
// These read the server's own samples (conformance/wire, written by core-rs)
// and pin what each member is shown: at a gate, ready, playing, through, out
// or champion; rounds named from the final back; results as the board showed
// them; the gate's clock; who may be watched; and why a stopped tournament
// stopped, a restart's card given back included.
//
// Engine-free: dotnet/Carrom.Game.Tests runs these in tool/check.sh too.
using System;
using System.IO;
using System.Linq;
using Carrom.Core;
using Carrom.Game.Net;
using NUnit.Framework;

namespace Carrom.Progress.Tests
{
    public class TournamentBracketTests
    {
        // Seeds in the samples: 1 Ravi, 2 Guest 4821, 3 Vicky, 4 Meena, 5 Anu, 6 Karthik (left).
        const string Ravi = "p5x8n4", Guest = "p1x8n4", Vicky = "p0x8n4", Meena = "p4x8n4", Anu = "p2x8n4", Karthik = "p3x8n4";

        internal static string Golden(string name)
        {
            var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "conformance", "wire", name))) dir = dir.Parent;
            Assert.That(dir, Is.Not.Null, $"conformance/wire/{name} is found above the working directory");
            return File.ReadAllText(Path.Combine(dir.FullName, "conformance", "wire", name));
        }

        static TournamentView Running() => ((ServerMsg.TournamentUpdate)Wire.ParseServer(Golden("server_tournament_update.json"))).Tournament;
        static TournamentView Finished() => ((ServerMsg.TournamentUpdate)Wire.ParseServer(Golden("server_tournament_update_finished.json"))).Tournament;

        [Test]
        public void EachMemberIsFoundByPublicIdAndShownWhereTheBracketPutsThem()
        {
            var t = Running();
            Assert.That(TournamentBracket.Where(t, Ravi).State, Is.EqualTo(MemberState.Ready), "seed 1 said ready at the open semi-final gate");
            var meena = TournamentBracket.Where(t, Meena);
            Assert.That(meena.State, Is.EqualTo(MemberState.AtGate), "seed 4 has not, so they are asked");
            Assert.That(meena.Round, Is.EqualTo(1), "their latest match is the semi-final, round 1");
            Assert.That(meena.Opponent, Is.EqualTo(1), "against seed 1");
            Assert.That(TournamentBracket.Where(t, Guest).State, Is.EqualTo(MemberState.Playing), "seed 2's semi-final is live");
            Assert.That(TournamentBracket.Where(t, Anu).State, Is.EqualTo(MemberState.Out), "seed 5 lost their quarter-final");
            Assert.That(TournamentBracket.Where(t, Karthik).State, Is.EqualTo(MemberState.Out), "seed 6 left the room, which is out");
            Assert.That(TournamentBracket.Where(t, "nobody").State, Is.EqualTo(MemberState.NotEntrant), "a member who joined after the start is not in it");
            Assert.That(TournamentBracket.Where(null, Ravi).State, Is.EqualTo(MemberState.NotEntrant), "and nobody is in a tournament not yet sent");
        }

        [Test]
        public void RoundsAreNamedCountingBackFromTheFinal()
        {
            Assert.That(Enumerable.Range(0, 3).Select(r => TournamentBracket.RoundName(r, 3)), Is.EqualTo(new[] { "Quarter-final", "Semi-final", "Final" }),
                "an 8-place bracket plays quarter-finals, semi-finals and the final");
            Assert.That(Enumerable.Range(0, 2).Select(r => TournamentBracket.RoundName(r, 2)), Is.EqualTo(new[] { "Semi-final", "Final" }),
                "a 4-place bracket (3 or 4 players) starts at the semi-finals");
            Assert.That(TournamentBracket.RoundName(0, 4), Is.EqualTo("Round 1"), "anything earlier is numbered");
            Assert.That(TournamentBracket.RoundTitle(1, 3), Is.EqualTo("SEMI-FINALS"), "a section heading is the round in the plural");
            Assert.That(TournamentBracket.RoundTitle(2, 3), Is.EqualTo("FINAL"), "and there is one final");
        }

        [Test]
        public void APlayersResultSaysWhereItLeavesThem()
        {
            var t = Running();
            Assert.That(TournamentBracket.AfterMyMatch(t, "m_01HZY", won: true), Is.EqualTo("You go through to the final"),
                "a semi-final won goes through to the final, by name");
            Assert.That(TournamentBracket.AfterMyMatch(t, "m_01HZY", won: false), Is.EqualTo(TournamentBracket.KnockedOut),
                "a match lost before the final is out, with the rest to watch");
            var done = Finished();
            Assert.That(TournamentBracket.AfterMyMatch(done, "m_13", won: true), Is.EqualTo(TournamentBracket.ChampionLine), "the final won is the title");
            Assert.That(TournamentBracket.AfterMyMatch(done, "m_13", won: false), Is.EqualTo(TournamentBracket.RunnerUpLine), "the final lost is runner-up");
            Assert.That(TournamentBracket.AfterMyMatch(t, "unknown", won: true), Is.EqualTo("You go through"),
                "a match the last bracket does not hold yet still reads right");
            Assert.That(TournamentBracket.AfterWatchedMatch(t, "m_01HZY", "Vicky"), Is.EqualTo("Vicky goes through to the final"),
                "a watched match names who goes through");
        }

        [Test]
        public void AFinishedTournamentNamesItsChampionAndListsPlacesBestFirst()
        {
            var t = Finished();
            var vicky = TournamentBracket.Where(t, Vicky);
            Assert.That(vicky.State, Is.EqualTo(MemberState.Champion), "the champion seed is the champion");
            Assert.That(vicky.Place, Is.EqualTo(1));
            Assert.That(TournamentBracket.Where(t, Ravi).State, Is.EqualTo(MemberState.Out), "the runner-up is out once it is over");
            Assert.That(TournamentBracket.Where(t, Ravi).Place, Is.EqualTo(2));
            var places = TournamentBracket.Places(t);
            Assert.That(places.Select(p => p.Entrant.Name), Is.EqualTo(new[] { "Vicky", "Ravi", "Guest 4821", "Meena", "Anu", "Karthik" }),
                "standings are best first, ties in seed order");
            Assert.That(places.Select(p => p.Place), Is.EqualTo(new[] { 1, 2, 3, 3, 5, 5 }), "both semi-final losers are third, every quarter-final loser fifth");
            Assert.That(TournamentBracket.EndedLine(t), Is.EqualTo("Vicky won the tournament!"));
            Assert.That(TournamentBracket.Ordinal(1) + TournamentBracket.Ordinal(2) + TournamentBracket.Ordinal(3) + TournamentBracket.Ordinal(5) + TournamentBracket.Ordinal(11),
                Is.EqualTo("1st2nd3rd5th11th"));
        }

        [Test]
        public void AStoppedTournamentSaysWhyAndARestartSaysTheCardCameBack()
        {
            var t = Running();
            t.Status = TournamentStatus.Abandoned;
            t.Ended = TournamentEnded.ServerRestart;
            Assert.That(TournamentBracket.EndedLine(t), Is.EqualTo(TournamentBracket.ServerRestartLine), "a restart ends it, and the room is told so");
            Assert.That(TournamentBracket.ServerRestartLine, Does.Contain("card came back").And.Contain("Results so far are kept"),
                "with what a restart keeps and gives back (ADR 0007)");
            Assert.That(TournamentBracket.Where(t, Meena).State, Is.EqualTo(MemberState.Out), "a gate in a stopped tournament asks nobody");
            Assert.That(TournamentBracket.Running(t), Is.False);
            t.Ended = TournamentEnded.Closed;
            Assert.That(TournamentBracket.EndedLine(t), Does.Contain("moderator"));
            t.Ended = null;
            Assert.That(TournamentBracket.EndedLine(t), Is.Not.Empty, "an end this build does not know still reads as stopped");
            Assert.That(TournamentBracket.EndedLine(Running()), Is.Null, "a running tournament has not ended");
        }

        [Test]
        public void OnlyLiveMatchesAreOfferedToWatchWithHowManyWatch()
        {
            var t = Running();
            var live = TournamentBracket.Live(t);
            Assert.That(live.Select(l => l.Match.MatchId), Is.EqualTo(new[] { "m_01HZY" }), "the gate and the decided matches are not live");
            Assert.That(live[0].Round, Is.EqualTo(1));
            Assert.That(TournamentBracket.WatchersOf(t, "m_01HZY"), Is.EqualTo(3), "the bracket counts its watchers");
            Assert.That(TournamentBracket.WatcherLine(3), Is.EqualTo("3 watching"));
            Assert.That(TournamentBracket.WatcherLine(0), Is.Empty, "nobody watching says nothing");
            Assert.That(TournamentBracket.Live(Finished()), Is.Empty, "a finished tournament has nothing live");
        }

        [Test]
        public void ResultsReadAsTheBoardShowedThemAndByesAsByes()
        {
            var t = Running();
            var quarter = t.Rounds[0];
            Assert.That(TournamentBracket.ResultLine(quarter[1]), Is.EqualTo("160–70"), "a played match shows A's score then B's");
            Assert.That(TournamentBracket.ResultLine(quarter[3]), Is.EqualTo("Walkover"), "a walkover says so");
            Assert.That(TournamentBracket.ResultLine(quarter[0]), Is.EqualTo("Bye"));
            Assert.That(TournamentBracket.SideName(t, quarter[0], quarter[0].B), Is.EqualTo("Bye"), "the empty side of a bye reads as a bye");
            Assert.That(TournamentBracket.SideName(t, t.Rounds[2][0], t.Rounds[2][0].A), Is.EqualTo(TournamentBracket.NoMatch),
                "a final whose players are not known yet waits");
            Assert.That(TournamentBracket.ResultLine(t.Rounds[1][1]), Is.Empty, "a live match has no result");
            Assert.That(TournamentBracket.StatusLine(t.Rounds[1][1]), Is.EqualTo("Live"));
        }

        [Test]
        public void AGateCountsDownFromWhenTheBracketArrived()
        {
            var gate = Running().Rounds[1][0];
            Assert.That(gate.RemainingMs, Is.EqualTo(41000), "the sample's gate has 41 s left as sent");
            Assert.That(TournamentBracket.GateSecondsLeft(gate, 0), Is.EqualTo(41));
            Assert.That(TournamentBracket.GateSecondsLeft(gate, 40500), Is.EqualTo(1), "half a second left still shows a second");
            Assert.That(TournamentBracket.GateSecondsLeft(gate, 60000), Is.EqualTo(0), "and a closed gate shows none");
            Assert.That(TournamentBracket.GateSecondsLeft(Running().Rounds[1][1], 0), Is.EqualTo(0), "a match past its gate has no gate clock");
        }

        [Test]
        public void TheHostMayStartWithThreeOrMorePresent()
        {
            Assert.That(TournamentBracket.CanStart(2), Is.False, "two is a friendly, not a tournament");
            Assert.That(TournamentBracket.CanStart(3), Is.True, "three is the fewest a tournament takes");
            var room = (ServerMsg.RoomUpdate)Wire.ParseServer(Golden("server_room_update_tournament.json"));
            Assert.That(room.Kind, Is.EqualTo(RoomKind.Tournament), "a tournament room says so");
            Assert.That(room.Seats.Count, Is.EqualTo(6), "with one seat per place it takes");
            Assert.That(TournamentBracket.Present(room), Is.EqualTo(2), "two members are in it so far");
            Assert.That(room.Seats[0].Player.TournamentTrophies, Is.EqualTo(2), "and each carries the trophies they have won");
        }
    }
}
