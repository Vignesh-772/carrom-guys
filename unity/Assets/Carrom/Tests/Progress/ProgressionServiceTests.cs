// The progression service against an in-memory server: what it shows offline
// must be exactly what ProgressionTable says the server will credit, what it
// queues must reach the server in order with the same local_ids however often
// the app restarts, and only the server's answers may raise a grant.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Carrom.Core;
using Carrom.Game.Net;
using Carrom.Game.Progression;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace Carrom.Progress.Tests
{
    public class ProgressionServiceTests
    {
        static readonly DateTime Now = new DateTime(2026, 10, 3, 12, 0, 0, DateTimeKind.Utc);
        static GameData Data => GameData.FromResources();

        TempDir _dir;
        readonly List<IDisposable> _services = new List<IDisposable>();

        [SetUp]
        public void SetUp() => _dir = new TempDir();

        [TearDown]
        public void TearDown()
        {
            foreach (var s in _services) s.Dispose();
            _services.Clear();
            _dir.Dispose();
        }

        ProgressionService Service(FakeServer server)
        {
            var s = new ProgressionService(Data, server.Api, _dir.Path, () => Now);
            _services.Add(s);
            return s;
        }

        static GameReport ComputerWin(int pieces = 5, int queens = 1) => new GameReport
        {
            Kind = "computer", Won = true, PiecesPocketed = pieces, QueensCovered = queens, ShotsTaken = 30, ComputerLevel = 4,
        };

        static StageResult Solved(string stageId)
        {
            var stage = Data.Journey.Stage(stageId);
            return new StageResult { StageId = stageId, Shots = stage.Solution.ToList(), Stars = Challenge.Replay(stage, stage.Solution).Status.Stars };
        }

        [Test]
        public void OfflineComputerGamesShowTheTablesXpAndLevelUpToTheDailyCap()
        {
            var p = Service(new FakeServer { Online = false });
            var t = p.Table;
            long expected = 0, today = 0;
            for (int i = 0; i < 4; i++)
            {
                p.ReportGame(ComputerWin());
                long xp = t.GameXpFor(new ProgressionTable.GameXpInput
                {
                    Kind = ProgressionTable.GameKind.Computer, Won = true, OwnPieces = 5, Queens = 1, Shots = 30, ComputerXpToday = today,
                }).Total;
                today += xp;
                expected += xp;
                Assert.That(p.View.XpTotal, Is.EqualTo(expected),
                    $"after game {i + 1} the XP shown must be ProgressionTable.GameXpFor with the day's computer XP so far");
            }
            Assert.That(today, Is.EqualTo(t.Xp.ComputerDailyCap), "four wins in a day must reach the computer's daily cap and stop there");

            var level = t.LevelForTotalXp(expected);
            Assert.That(p.Level.Level, Is.EqualTo(level.Level), "the level follows the projected XP by the table's curve");
            Assert.That(p.Level.XpIntoLevel, Is.EqualTo(level.XpIntoLevel), "XP into the level follows the table's curve");
            Assert.That(p.Level.XpForNext, Is.EqualTo(level.XpForNext), "XP for the next level follows the table's curve");
            Assert.That(p.Level.Rank, Is.EqualTo(t.RankFor(level.Level).Name), "the rank is the table's band for the level");

            p.ReportGame(new GameReport { Kind = "pass_and_play", Won = true, ShotsTaken = 40 });
            Assert.That(p.View.XpTotal, Is.EqualTo(expected), "pass and play earns no XP");
            Assert.That(p.Stats.Games, Is.EqualTo(4), "only computer games count as games played: the server counts no pass and play");
            Assert.That(p.Stats.Wins, Is.EqualTo(4), "a pass-and-play win is not a win the server counts");

            p.ReportGame(new GameReport { Kind = "online", Won = true });
            Assert.That(p.Pending.Count, Is.EqualTo(5), "online games are settled by the server and never reported from the phone");
        }

        [Test]
        public void MissionsAreTodaysFromTheTableAndAdvanceWithOfflineGames()
        {
            var p = Service(new FakeServer { Online = false });
            var t = p.Table;
            var defs = t.MissionsForDay(ProgressionService.DayOf(Now));
            Assert.That(p.Missions.Select(m => m.Id), Is.EqualTo(defs.Select(d => d.Id)),
                "with no snapshot for today, the missions are ProgressionTable.MissionsForDay(today)");

            p.ReportGame(ComputerWin(pieces: 5, queens: 1));
            p.ReportGame(ComputerWin(pieces: 5, queens: 1));
            var by = new Dictionary<string, int> { ["games"] = 2, ["wins"] = 2, ["pieces"] = 10, ["queens"] = 2 };
            foreach (var m in p.Missions)
            {
                var def = t.Mission(m.Id);
                int want = Math.Min(def.Target, by.TryGetValue(def.Metric, out int v) ? v : 0);
                Assert.That(m.Progress, Is.EqualTo(want), $"mission {m.Id} ({def.Metric}) advances by what the games did, up to its target");
                Assert.That(m.Target, Is.EqualTo(def.Target), $"mission {m.Id} keeps the table's target");
                Assert.That(m.Reward.Coins, Is.EqualTo(def.Coins), $"mission {m.Id} shows the table's coins");
                Assert.That(m.Reward.Xp, Is.EqualTo(t.Xp.Mission), $"mission {m.Id} shows the table's mission XP");
                Assert.That(m.Claimed, Is.False, "nothing is claimed offline");
            }
        }

        [Test]
        public void TodaysMissionsAreTheServersAndANewDayBringsTheTablesNext()
        {
            long today = ProgressionService.DayOf(Now);
            var snapshot = FakeServer.Snapshot(missionDay: today);
            snapshot["missions"]["list"] = new JArray(new JObject { ["id"] = "win_1", ["progress"] = 1, ["target"] = 1, ["claimed"] = true });
            var server = new FakeServer { Progress = snapshot };
            var clock = Now;
            var p = new ProgressionService(Data, server.Api, _dir.Path, () => clock);
            _services.Add(p);
            p.Refresh();
            Assert.That(p.Missions.Select(m => m.Id), Is.EqualTo(new[] { "win_1" }), "the server's list for today is shown as it is");
            Assert.That(p.Missions[0].Claimed, Is.True, "with its claimed state");

            server.Online = false;
            clock = Now.AddDays(1);
            p.Refresh();
            Assert.That(p.Missions.Select(m => m.Id), Is.EqualTo(p.Table.MissionsForDay(today + 1).Select(m => m.Id)),
                "after midnight UTC the next day's missions come from the table, offline too");
            Assert.That(p.Missions.All(m => m.Progress == 0 && !m.Claimed), Is.True, "and start from nothing");
        }

        [Test]
        public void AWonStageShowsItsStarsAndXpAtOnceAndOpensTheNextStage()
        {
            var p = Service(new FakeServer { Online = false });
            var t = p.Table;
            var result = Solved("1-1");
            Assert.That(result.Stars, Is.GreaterThan(0), "journey.json's solution for 1-1 must win it");
            p.ReportStage(result);

            var chapter = p.Chapters[0];
            Assert.That(chapter.Stages[0].Stars, Is.EqualTo(result.Stars), "the stars show before the server has verified them");
            Assert.That(chapter.Stages[0].Status, Is.EqualTo(StageStatus.Cleared), "a stage with stars is cleared");
            Assert.That(chapter.Stages[1].Status, Is.EqualTo(StageStatus.Open), "clearing a stage opens the next");
            Assert.That(chapter.Stages[2].Status, Is.EqualTo(StageStatus.Locked), "the stage after that stays locked");
            Assert.That(p.Chapters[1].Unlocked, Is.False, "chapter 2 opens only once chapter 1's last stage is cleared");
            long xp = Enumerable.Range(1, result.Stars).Sum(star => t.StageStarReward(star).Xp);
            Assert.That(p.View.XpTotal, Is.EqualTo(xp), "each new star tier adds the table's stage XP");
            Assert.That(p.Stats.JourneyStars, Is.EqualTo(result.Stars), "Journey stars are counted in the stats");

            p.ReportStage(result);
            Assert.That(p.View.XpTotal, Is.EqualTo(xp), "a star already held is never counted twice");
        }

        [Test]
        public void ChaptersComeFromJourneyDataWithTheTablesCheckpoints()
        {
            var p = Service(new FakeServer { Online = false });
            var journey = Data.Journey;
            Assert.That(p.Chapters.Count, Is.EqualTo(journey.Chapters.Count), "one chapter per journey.json chapter");
            for (int c = 0; c < journey.Chapters.Count; c++)
            {
                var want = journey.Chapters[c];
                var got = p.Chapters[c];
                Assert.That(got.Name, Is.EqualTo(want.Name), $"chapter {want.Number} name");
                Assert.That(got.Board, Is.EqualTo(want.Board), $"chapter {want.Number} board");
                Assert.That(got.Stages.Select(s => s.Id), Is.EqualTo(want.Stages.Select(s => s.Id)), $"chapter {want.Number} stages in order");
                foreach (var (s, w) in got.Stages.Zip(want.Stages, (a, b) => (a, b)))
                {
                    Assert.That(s.Goal, Is.EqualTo(w.Brief), $"stage {w.Id} goal is its brief");
                    Assert.That(s.Shots, Is.EqualTo(w.Shots), $"stage {w.Id} strike limit");
                    Assert.That(s.Par, Is.EqualTo(w.Par), $"stage {w.Id} par");
                    var cp = p.Table.CheckpointReward(w.Number);
                    Assert.That(s.IsCheckpoint, Is.EqualTo(w.IsCheckpoint && cp != null), $"stage {w.Id} checkpoint");
                    if (s.IsCheckpoint)
                    {
                        Assert.That(s.CheckpointReward.Coins, Is.EqualTo(cp.Reward.Coins), $"stage {w.Id} checkpoint coins come from the table");
                        Assert.That(s.CheckpointReward.Items.Contains(want.Board), Is.EqualTo(cp.ChapterBoard),
                            $"stage {w.Id}: the chapter's board is in the checkpoint exactly when the table says it unlocks it");
                    }
                }
            }
        }

        [Test]
        public void TheDailyCalendarAndFreeChestComeFromTheSnapshot()
        {
            var server = new FakeServer { Progress = FakeServer.Snapshot(claims: 9, claimable: false) };
            var p = Service(server);
            p.Refresh();
            var daily = p.Daily;
            Assert.That(daily.Days.Count, Is.EqualTo(p.Table.Daily.Count), "the calendar shows the table's seven days");
            Assert.That(daily.Days[2].Coins, Is.EqualTo(p.Table.Daily[2].Coins), "each day shows the table's reward");
            Assert.That(daily.NextDay, Is.EqualTo(9 % 7), "the next day is claims mod 7");
            Assert.That(daily.TotalClaimed, Is.EqualTo(9), "the total comes from the snapshot");
            Assert.That(daily.ClaimableNow, Is.False, "not claimable before next_at");
            var chest = p.Chest;
            Assert.That(chest.Banked, Is.EqualTo(1), "banked chests come from the snapshot");
            Assert.That(chest.MaxBanked, Is.EqualTo(2), "the bank limit comes from the snapshot");
            Assert.That(chest.Contents.Coins, Is.EqualTo(p.Table.FreeChest.Contents.Coins), "the chest shows the table's contents");
        }

        [Test]
        public void OfflineProjectionsNeverRaiseAGrantOrPayCoins()
        {
            var p = Service(new FakeServer { Online = false });
            int grants = 0;
            p.Granted += _ => grants++;
            var wallet = Economy.LastWallet;
            p.ReportGame(ComputerWin());
            p.ReportStage(Solved("1-1"));
            p.ReportCareerWin("street-1");
            Assert.That(grants, Is.EqualTo(0), "only the server's answers may raise Granted");
            Assert.That(Economy.LastWallet, Is.SameAs(wallet), "nothing offline may touch the wallet");
            Assert.That(p.Pending.Count, Is.EqualTo(3), "all three wait for the server");
        }

        [Test]
        public void TheQueueSurvivesARestartAndFlushesInOrderWithStableLocalIds()
        {
            var server = new FakeServer { Online = false };
            var first = Service(server);
            first.ReportGame(ComputerWin());
            first.ReportCareerWin("street-1");
            first.ReportStage(Solved("1-1"));
            first.ReportGame(new GameReport { Kind = "pass_and_play", ShotsTaken = 50 });
            var ids = first.Pending.Select(q => q.LocalId).ToList();
            Assert.That(ids.Distinct().Count(), Is.EqualTo(4), "every report gets its own local_id");
            Assert.That(server.Attempts.Select(a => (string)a.Body?["local_id"]).Where(x => x != null).Distinct(), Is.EqualTo(new[] { ids[0] }),
                "offline, only the head of the queue is tried, and always with the same local_id");
            first.Dispose();

            server.Online = true;
            var again = Service(server);
            Assert.That(again.Pending.Select(q => q.LocalId), Is.EqualTo(ids), "the queue and its local_ids survive a restart");
            Assert.That(again.View.CareerWon, Does.Contain("street-1"), "the restored queue is projected at once");

            again.Refresh();
            Assert.That(server.Paths, Is.EqualTo(new[] { "/games/report", "/career/result", "/journey/verify", "/games/report", "/progress" }),
                "the queue is sent in the order it happened, then the snapshot is fetched");
            Assert.That((string)server.Requests[0].Body["local_id"], Is.EqualTo(ids[0]), "the first game keeps its local_id");
            Assert.That((string)server.Requests[1].Body["local_id"], Is.EqualTo(ids[1]), "the career win keeps its local_id");
            Assert.That((string)server.Requests[1].Body["event_id"], Is.EqualTo("street-1"), "career/result names the event");
            Assert.That((string)server.Requests[2].Body["stage_id"], Is.EqualTo("1-1"), "journey/verify names the stage");
            Assert.That(server.Requests[2].Body["shots"].Count(), Is.EqualTo(Data.Journey.Stage("1-1").Solution.Count), "journey/verify sends the exact strikes");
            Assert.That((string)server.Requests[3].Body["local_id"], Is.EqualTo(ids[3]), "the second game keeps its local_id");
            Assert.That((string)server.Requests[3].Body["kind"], Is.EqualTo("pass_and_play"), "the kind is reported as played");
            Assert.That(again.Pending, Is.Empty, "a confirmed report leaves the queue");
            Assert.That(again.Level.Level, Is.EqualTo(7), "the server's snapshot is adopted as the truth");
            Assert.That(again.View.XpTotal, Is.EqualTo(2310), "nothing confirmed is projected twice on top of the server's snapshot");

            var third = Service(server);
            Assert.That(third.Pending, Is.Empty, "a flushed queue stays flushed after a restart");
            Assert.That(third.Level.Level, Is.EqualTo(7), "the adopted snapshot is kept for offline use");
        }

        [Test]
        public void GameReportsCarryWhatTheContractAsksAndNoPersonalData()
        {
            var server = new FakeServer();
            var p = Service(server);
            p.ReportGame(new GameReport { Kind = "computer", Won = true, PiecesPocketed = 40, QueensCovered = 3, ShotsTaken = 900, ComputerLevel = 6 });
            var body = server.Requests[0].Body;
            Assert.That(body.Properties().Select(x => x.Name),
                Is.EquivalentTo(new[] { "local_id", "kind", "won", "pieces", "queens", "cushion_pots", "multi_pots", "clean_sweep", "fouled", "shots", "computer_level" }),
                "games/report sends exactly docs/api.md's fields (no name, nothing personal)");
            Assert.That((int)body["pieces"], Is.EqualTo(19), "pieces are clamped to 19 as the server clamps them");
            Assert.That((int)body["queens"], Is.EqualTo(1), "queens are clamped to 1");
            Assert.That((int)body["shots"], Is.EqualTo(500), "shots are clamped to 500");
            Assert.That((int)body["computer_level"], Is.EqualTo(6), "the computer's strength is reported");
        }

        [Test]
        public void AReportClaimsNoMoreOfEachCountThanTheServerCredits()
        {
            var wild = new GameReportBody
            {
                LocalId = "wild", Kind = "computer", Won = false, Pieces = 5, Queens = 2, CushionPots = 9, MultiPots = 4, CleanSweep = true, Shots = 30,
            };
            var body = wild.ToJson();
            Assert.That((int)body["cushion_pots"], Is.EqualTo(5), "cushion pots are clamped to the pieces, as the server clamps them");
            Assert.That((int)body["multi_pots"], Is.EqualTo(2), "a multi-pot takes two pieces, so five pieces hold two");
            Assert.That((bool)body["clean_sweep"], Is.False, "only a won game is a clean sweep");
            Assert.That((int)body["queens"], Is.EqualTo(1), "one queen a game");
            Assert.That(new[] { wild.CreditedCushionPots, wild.CreditedMultiPots, wild.CreditedQueens }, Is.EqualTo(new[] { 5, 2, 1 }),
                "the projection credits what is sent");
        }

        [Test]
        public void PassAndPlayIsReportedButShowsNothingTheServerDoesNotCredit()
        {
            var server = new FakeServer { Online = false };
            var p = Service(server);
            var before = p.View;
            var missions = p.Missions.Select(m => m.Progress).ToList();
            p.ReportGame(new GameReport { Kind = "pass_and_play", Won = true, PiecesPocketed = 9, QueensCovered = 1, ShotsTaken = 30 });
            Assert.That(p.Pending.Count, Is.EqualTo(1), "the game is still reported, so the server can record it");
            foreach (var n in new[] { "games", "wins", "pieces", "queens" })
                Assert.That(p.View.Counter(n), Is.EqualTo(before.Counter(n)), $"pass and play adds nothing to {n}: the server counts none of it");
            Assert.That(p.Missions.Select(m => m.Progress), Is.EqualTo(missions), "pass and play moves no mission");
            Assert.That(p.View.XpTotal, Is.EqualTo(before.XpTotal), "and earns no XP");

            server.Online = true;
            p.Refresh();
            Assert.That((string)server.Requests[0].Body["kind"], Is.EqualTo("pass_and_play"), "it reaches the server as pass and play");
        }

        [Test]
        public void FlushedReportsRaiseTheServersGrants()
        {
            var server = new FakeServer();
            server.GrantsFor["/games/report"] = new List<JObject> { FakeServer.Grant("match", "Win", xp: 75), FakeServer.Grant("level_up", "Level 8!", coins: 130) };
            var p = Service(server);
            var got = new List<Grant>();
            p.Granted += got.Add;
            p.ReportGame(ComputerWin());
            Assert.That(got.Select(g => g.Source), Is.EqualTo(new[] { "match", "level_up" }), "Granted raises the server's grants, in its order");
            Assert.That(got[1].Title, Is.EqualTo("Level 8!"), "the server's title is shown");
            Assert.That(got[1].Reward.Coins, Is.EqualTo(130), "the server's amounts are shown");
            Assert.That(Economy.LastWallet.Coins, Is.EqualTo(500), "the answer's wallet is published");
        }

        [Test]
        public void ARefusedReportIsDroppedAndItsProjectionWithIt()
        {
            var server = new FakeServer { Online = false, Progress = FakeServer.Snapshot() };
            var p = Service(server);
            p.ReportCareerWin("street-1");
            Assert.That(p.View.CareerWon, Does.Contain("street-1"), "the win shows at once");
            server.Online = true;
            server.Refuse["/career/result"] = new ApiException(409, "locked", "needs street-0");
            p.Refresh();
            Assert.That(p.Pending, Is.Empty, "a report the server refuses is never sent again");
            Assert.That(p.View.CareerWon, Does.Not.Contain("street-1"), "what the server refused is no longer shown");
            Assert.That(server.Paths.Last(), Is.EqualTo("/progress"), "the snapshot is fetched after the queue");
        }

        [Test]
        public void ClaimsFailWithAFriendlyLineOffline()
        {
            var p = Service(new FakeServer { Online = false });
            var claims = new (string Name, Action<Action<Grant>, Action<string>> Claim)[]
            {
                ("daily", (d, f) => p.ClaimDaily(d, f)),
                ("chest", (d, f) => p.OpenFreeChest(d, f)),
                ("mission", (d, f) => p.ClaimMission("win_1", d, f)),
                ("checkpoint", (d, f) => p.ClaimCheckpoint("1-4", d, f)),
            };
            foreach (var (name, claim) in claims)
            {
                string failed = null;
                bool done = false;
                claim(_ => done = true, e => failed = e);
                Assert.That(done, Is.False, $"{name}: nothing is claimed without the server");
                Assert.That(failed, Does.Contain("offline"), $"{name}: the player is told why, in words");
            }
        }

        [Test]
        public void AClaimSendsQueuedReportsFirstAndHandsBackTheServersGrant()
        {
            var server = new FakeServer { Online = false };
            var p = Service(server);
            p.ReportGame(ComputerWin());
            server.Online = true;
            server.GrantsFor["/missions/claim"] = new List<JObject> { FakeServer.Grant("mission", "Win a game", coins: 50, xp: 40) };
            Grant done = null;
            string failed = null;
            var raised = new List<Grant>();
            p.Granted += raised.Add;
            p.ClaimMission("win_1", g => done = g, e => failed = e);
            Assert.That(failed, Is.Null, "the claim succeeds online");
            Assert.That(server.Paths.Take(2), Is.EqualTo(new[] { "/games/report", "/missions/claim" }),
                "the game that completed the mission reaches the server before the claim");
            Assert.That((string)server.Requests[1].Body["id"], Is.EqualTo("win_1"), "the claim names the mission");
            Assert.That(done?.Source, Is.EqualTo("mission"), "done gets the server's grant");
            Assert.That(done.Reward.Coins, Is.EqualTo(50), "with the server's amount");
            Assert.That(raised.Select(g => g.Source), Is.EqualTo(new[] { "mission" }), "Granted raises it too");
        }

        [Test]
        public void ARefusedClaimSaysWhy()
        {
            var server = new FakeServer();
            server.Refuse["/chest/free/open"] = new ApiException(409, "nothing_banked", "nothing banked");
            var p = Service(server);
            string failed = null;
            p.OpenFreeChest(_ => { }, e => failed = e);
            Assert.That(failed, Is.EqualTo("No chest is ready yet."), "a refused claim is explained in words");
        }

        [Test]
        public void GameOverGrantsRaiseGrantedAndTheRatingShowsAtOnce()
        {
            var server = new FakeServer();
            var p = Service(server);
            p.Refresh();
            server.Online = false;
            var got = new List<Grant>();
            p.Granted += got.Add;
            p.OnGameOver(new ServerMsg.GameOver
            {
                Winners = new List<int> { 0 },
                Rating = new RatingChange { Before = 1000, After = 1316, Division = "gold" },
                Grants = new List<WireGrant> { new WireGrant { Source = "match", Title = "Victory", Xp = 100 } },
            });
            Assert.That(got.Select(g => g.Source), Is.EqualTo(new[] { "match" }), "game_over's grants are raised");
            Assert.That(got[0].Reward.Xp, Is.EqualTo(100), "with their amounts");
            Assert.That(p.View.Rating, Is.EqualTo(1316), "the new rating is in the snapshot before it is fetched again");
            Assert.That(p.View.Division, Is.EqualTo("gold"), "and its division");
            Assert.That(p.View.XpTotal, Is.EqualTo(2310 + 100), "the game's XP shows at once");
            Assert.That(server.Attempts.Last().Path, Is.EqualTo("/progress"), "then the server's snapshot is asked for");
        }

        [Test]
        public void AnOnlineGameOverReachesTheProgressionBeforeTheResult()
        {
            var socket = new MatchSocket(() => Task.FromResult("ws://127.0.0.1:9/ws"), null);
            var session = OnlineSession.FromMatchFound(socket, new ServerMsg.MatchFound
            {
                MatchId = "m1", You = 0, Players = new List<PlayerView>(), State = new GameState(new GameConfig(Mode.Freestyle, 2)), TurnSeconds = 20,
            });
            var order = new List<string>();
            ServerMsg.GameOver settled = null;
            Action<ServerMsg.GameOver> listener = g =>
            {
                settled = g;
                order.Add("settled");
            };
            OnlineSession.Settled += listener;
            try
            {
                session.Ended += _ => order.Add("ended");
                var over = new ServerMsg.GameOver
                {
                    MatchId = "m1", Winners = new List<int> { 0 }, Reason = EndReason.Finished,
                    Rating = new RatingChange { Before = 1000, After = 1012, Division = "silver" },
                    Grants = new List<WireGrant> { new WireGrant { Source = "match", Title = "Victory", Xp = 100 } },
                };
                session.Handle(over);
                Assert.That(order, Is.EqualTo(new[] { "settled", "ended" }), "the grants arrive before the result screen asks for them");
                Assert.That(settled, Is.SameAs(over), "the whole game_over is passed on, grants and rating included");
            }
            finally
            {
                OnlineSession.Settled -= listener;
                session.Dispose();
            }
        }
    }
}
