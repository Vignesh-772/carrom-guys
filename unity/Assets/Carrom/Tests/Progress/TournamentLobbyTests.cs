// Tournament rooms on this phone (docs/api.md, Tournament rooms): the entry
// stays hidden until the server's flag says on (an older server serves none),
// on Android and iOS alike; this build names its tournament screens on the
// socket and over REST, or the server would refuse it a tournament room; the
// newest bracket is the room's; a watch starts only from the snapshot of the
// match asked for, drops frames of any match it has left, and cannot act; and
// a tournament match settles like a friendly yet leads back to the bracket.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Carrom.Core;
using Carrom.Game;
using Carrom.Game.Net;
using Carrom.Game.Play;
using Carrom.Game.Services;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace Carrom.Progress.Tests
{
    public class TournamentLobbyTests
    {
        static ServerMsg Golden(string name) => Wire.ParseServer(TournamentBracketTests.Golden(name));

        [Test]
        public void TheTournamentEntryIsHiddenUntilTheServersFlagSaysOnOnBothStores()
        {
            Assert.That(AppConfig.Defaults.Tournaments, Is.False,
                "an older server serves no tournaments flag, and the entry must stay hidden against it (unknown flags are otherwise on)");
            Assert.That(AppConfig.From(JObject.Parse("{\"flags\":{\"rooms\":true}}")).Tournaments, Is.False, "nor does any other flag open it");
            Assert.That(AppConfig.From(JObject.Parse("{\"flags\":{\"tournaments\":true}}")).Tournaments, Is.True, "served on, it opens");
            Assert.That(AppConfig.From(JObject.Parse("{\"flags\":{\"tournaments\":false}}")).Tournaments, Is.False, "served off, it stays shut");
            Assert.That(AppConfig.Defaults.Flag("rooms"), Is.True, "an unknown flag is still on, as the shared server reads it");
            bool ios = PlatformRules.Ios;
            try
            {
                foreach (bool onIos in new[] { false, true })
                {
                    PlatformRules.Ios = onIos;
                    Assert.That(PlatformRules.TournamentEntry(true), Is.True, $"on (ios={onIos}), the entry shows: it works on both stores");
                    Assert.That(PlatformRules.TournamentEntry(false), Is.False, $"off (ios={onIos}), it is hidden, never a Coming soon");
                }
            }
            finally
            {
                PlatformRules.Ios = ios;
            }
        }

        [Test]
        public void ThisBuildNamesItsTournamentScreensOnTheSocketAndOverRest()
        {
            string url = ServerConfig.SocketUrl("tok");
            Assert.That(url, Does.Contain("&features=" + ClientFeature.Tournaments),
                "the server sends tournament messages only to a socket that names the feature");
            Assert.That(url, Does.EndWith("&rules=" + Params.RulesVersion), "and the rules version still closes the URL");
            Assert.That(Api.ClientHeaders(), Does.Contain(("x-client-features", ClientFeature.Tournaments)),
                "and joining a tournament room by code without the header is refused as needing an update");
        }

        [Test]
        public void RestAnswersReadTheRoomKindAndTrophiesAndOlderShapesReadAsBefore()
        {
            var made = RoomInfo.From(JObject.Parse("{\"room_id\":\"r1\",\"code\":\"T4RN8\",\"expires_at\":\"2026-10-31T10:00:00Z\",\"kind\":\"tournament\"}"));
            Assert.That(made.IsTournament, Is.True, "the answer's kind says it is a tournament room");
            var old = RoomInfo.From(JObject.Parse("{\"room_id\":\"r1\",\"code\":\"K7Q2P\"}"));
            Assert.That(old.Kind, Is.Null, "a server before tournament rooms sends no kind");
            Assert.That(old.IsTournament, Is.False,
                "and is never taken for a tournament: a create that comes back without the kind made a friendly room, which is left again");
            Assert.That(MeInfo.From(JObject.Parse("{\"tournament_trophies\":3}")).TournamentTrophies, Is.EqualTo(3), "/me counts the trophies won");
            Assert.That(MeInfo.From(JObject.Parse("{}")).TournamentTrophies, Is.EqualTo(0), "absent from older servers: 0");
            Assert.That(MeInfo.From(JObject.Parse("{\"tournament_trophies\":\"lots\"}")).TournamentTrophies, Is.EqualTo(0), "the wrong shape costs only that field");
            Assert.That(MeInfo.From(JObject.Parse("{\"tournament_trophies\":-2}")).TournamentTrophies, Is.EqualTo(0), "and a count is never below 0");
            Assert.That(Friend.From(JObject.Parse("{\"public_id\":\"a\",\"name\":\"Asha\",\"tournament_trophies\":1}")).TournamentTrophies, Is.EqualTo(1),
                "each friend carries theirs");
        }

        [Test]
        public void ATournamentRoomsBracketReachesTheLobbyAndTheNewestOneIsTheRooms()
        {
            using var lobby = new OnlineLobby();
            var seen = new List<TournamentView>();
            lobby.TournamentUpdated += seen.Add;
            lobby.Receive(Golden("server_room_update_tournament.json"));
            Assert.That(lobby.InTournamentRoom, Is.True, "a room_update of kind tournament puts the player in a tournament room");
            lobby.Receive(Golden("server_tournament_update.json"));
            Assert.That(lobby.Tournament?.Status, Is.EqualTo(TournamentStatus.Running), "its bracket is kept");
            lobby.Receive(Golden("server_tournament_update_finished.json"));
            Assert.That(lobby.Tournament.Status, Is.EqualTo(TournamentStatus.Finished), "the newest one replaces it whole");
            Assert.That(seen.Count, Is.EqualTo(2), "each one is announced");
            lobby.Receive(new ServerMsg.TournamentUpdate { RoomId = "another_room", Tournament = new TournamentView { Id = "t_x", Status = TournamentStatus.Running } });
            Assert.That(lobby.Tournament.Id, Is.EqualTo("t_01HZT"), "a straggler from another room is not this room's");

            lobby.Receive(new ServerMsg.RoomUpdate { RoomId = "r_friendly", Code = "K7Q2P", Host = 0, Seats = new List<SeatView>() });
            Assert.That(lobby.InTournamentRoom, Is.False, "a room_update without a kind is a friendly room");
            Assert.That(lobby.Tournament, Is.Null, "and the last room's bracket is not carried into it");
        }

        [Test]
        public void AWatchStartsFromTheSnapshotAskedForAndDropsFramesOfAMatchItLeft()
        {
            using var lobby = new OnlineLobby();
            lobby.Receive(Golden("server_room_update_tournament.json"));
            lobby.Receive(Golden("server_tournament_update.json"));
            var started = new List<SpectatorSession>();
            lobby.SpectateStarted += started.Add;

            lobby.Receive(Golden("server_spectate_snapshot.json"));
            Assert.That(started, Is.Empty, "a snapshot nobody asked for starts nothing");

            lobby.Spectate("m_01HZY");
            lobby.Receive(Golden("server_spectate_snapshot.json"));
            Assert.That(started.Count, Is.EqualTo(1), "the snapshot of the match asked for starts the watch");
            var watch = started[0];
            Assert.That(watch.MatchId, Is.EqualTo("m_01HZY"));
            Assert.That(watch.Watchers, Is.EqualTo(3), "and it carries the bracket's count of watchers");
            Assert.That(watch.Headline, Is.EqualTo("Watching Vicky vs Guest 4821"), "the table says whose match it is");

            var turns = new List<int>();
            watch.TurnStarted += (p, _) => turns.Add(p);
            watch.Tick(0);
            Assert.That(turns, Is.EqualTo(new[] { watch.State.Turn }), "the snapshot's turn is shown first");

            lobby.Spectate("m_other");
            lobby.Receive(new ServerMsg.Spectated { MatchId = "m_01HZY", Event = new ServerMsg.TurnStarted { TurnNumber = 1, Player = 0, RemainingMs = 20000 } });
            watch.Tick(0);
            Assert.That(turns.Count, Is.EqualTo(1), "after switching, frames of the old match are dropped: no spectate_end comes for a switch");
            lobby.Receive(Golden("server_spectate_snapshot.json"));
            Assert.That(started.Count, Is.EqualTo(1), "nor does its late snapshot start it again");
        }

        [Test]
        public void AWatcherCannotActAndSeesTheMatchInOrderToItsResult()
        {
            var snapshot = (ServerMsg.SpectateSnapshot)Golden("server_spectate_snapshot.json");
            string released = null;
            var watch = new SpectatorSession(snapshot, -1, s => released = s.MatchId);
            Assert.That(watch.Viewer, Is.EqualTo(-1), "nobody's view: this phone is not at the table");
            Assert.That(watch.Seats.All(s => s.Kind == SeatKind.Remote), Is.True, "every seat is someone else's, so the table hands the striker to nobody");
            Assert.That(watch.SubmitShot(new ShotInput { Place = 0, DirX = 0, DirY = 1000, Power = 500 }), Is.False, "a watcher's shot is never taken");
            Assert.That(watch, Is.InstanceOf<ISpectatorSession>(), "the table and the HUD know it is a watch");
            Assert.That(GameEvents.KindOf(watch), Is.EqualTo("spectate"), "and telemetry never counts it as a match played");

            var steps = new List<string>();
            GameOverInfo ended = null;
            watch.TurnStarted += (p, _) => steps.Add("turn " + p);
            watch.Notice += n => steps.Add("notice");
            watch.Ended += i =>
            {
                steps.Add("over");
                ended = i;
            };
            watch.ResultHeadline = winner => winner + " goes through";
            watch.Tick(0);
            watch.Push(new ServerMsg.PlayerDisconnected { Player = 1, GraceSeconds = 30 }, -1);
            watch.Push(new ServerMsg.TurnStarted { TurnNumber = watch.State.ShotNumber, Player = 0, RemainingMs = 20000 }, -1);
            watch.Push(((ServerMsg.Spectated)Golden("server_spectated_game_over.json")).Event, -1);
            Assert.That(steps.Count, Is.EqualTo(1), "nothing pushed plays until the table ticks the watch");
            watch.Tick(0);
            Assert.That(steps, Is.EqualTo(new[] { "turn " + snapshot.State.Turn, "notice", "turn 0", "over" }), "everything plays in the order it came");
            Assert.That(ended.Winners, Is.EqualTo(new[] { 1 }));
            Assert.That(ended.Tournament, Is.True, "a watched result says it was a tournament match, which paid nothing");
            Assert.That(ended.ContinueLabel, Is.EqualTo(OnlineSession.BackToBracket), "and leads back to the bracket");
            Assert.That(ended.Headline, Is.EqualTo("Guest 4821 goes through"), "with who goes through");

            watch.Dispose();
            Assert.That(released, Is.EqualTo("m_01HZY"), "letting go of the table tells the lobby, which stops the watch on the server");
        }

        [Test]
        public void AWatchCutByTheServerEndsQuietlyUnlessItsMatchIsOver()
        {
            var snapshot = (ServerMsg.SpectateSnapshot)Golden("server_spectate_snapshot.json");
            var mine = new SpectatorSession(snapshot, -1);
            int results = 0;
            mine.Ended += _ => results++;
            mine.EndWatch(SpectateEndReason.YourMatch);
            mine.Tick(0);
            Assert.That(mine.IsOver, Is.True);
            Assert.That(results, Is.EqualTo(0), "the player's own match is being dealt: no result screen for the one they watched");

            var over = new SpectatorSession(snapshot, -1);
            GameOverInfo info = null;
            over.Ended += i => info = i;
            over.EndWatch(SpectateEndReason.Over);
            over.Tick(0);
            Assert.That(info, Is.Not.Null, "a match over without its game_over reaching this phone still ends on the table");
            Assert.That(info.Winners, Is.Empty, "with no winner it does not know");
        }

        [Test]
        public void ATournamentMatchSettlesLikeAFriendlyButLeadsBackToTheBracket()
        {
            var session = OnlineSession.FromMatchFound(new MatchSocket(() => Task.FromResult("ws://127.0.0.1:9/ws"), null), new ServerMsg.MatchFound
            {
                MatchId = "m_14", You = 0, State = new GameState(new GameConfig(Mode.Freestyle, 2)), TurnSeconds = 20,
                RoomCode = "T4RN8", Kind = MatchKind.Tournament, Rules = Params.RulesVersion,
                Players = new List<PlayerView>
                {
                    new PlayerView { Player = 0, PublicId = "a", Name = "Ann" },
                    new PlayerView { Player = 1, PublicId = "b", Name = "Bob" },
                },
            });
            try
            {
                bool? told = null;
                session.TournamentHeadline = won =>
                {
                    told = won;
                    return won ? "You go through to the final" : TournamentBracket.KnockedOut;
                };
                int watchers = -1;
                session.WatchersChanged += n => watchers = n;
                session.SetWatchers(2);
                Assert.That(session.Watchers, Is.EqualTo(2), "a player's match knows how many watch it");
                Assert.That(watchers, Is.EqualTo(2), "and says so when it changes");
                GameOverInfo ended = null;
                session.Ended += i => ended = i;
                session.Handle(new ServerMsg.GameOver { MatchId = "m_14", Winners = new List<int> { 0 }, Reason = EndReason.Finished });
                Assert.That(ended.Tournament, Is.True, "its result says it was a tournament match: no rewards, no XP bar");
                Assert.That(ended.Friendly, Is.False, "which is not called a friendly");
                Assert.That(ended.ContinueLabel, Is.EqualTo(OnlineSession.BackToBracket), "and its main button goes back to the bracket");
                Assert.That(told, Is.True, "the headline is asked with whether this player won");
                Assert.That(ended.Headline, Is.EqualTo("You go through to the final"));
                Assert.That(App.ReportedFromThePhone(session), Is.False, "the server settles it; the phone reports nothing");
            }
            finally
            {
                session.Dispose();
            }
        }
    }
}
