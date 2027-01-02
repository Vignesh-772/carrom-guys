// Renders the interface to PNGs in build/screens (ui-*.png): the lobby, the
// setup sheet, the game HUD against a career opponent, the match result, a
// Journey stage under way and cleared, a reward popup, a four-player HUD and
// a defeat; then the menus: the career ladder, a tier, Street, a bracket, an
// opponent's card, a story beat, the Journey map and a stage intro, rewards,
// the profile, the level-up and badge popups, the shop, settings and online.
// This is how the look of the interface is reviewed without a person at the
// editor. With CARROM_CAPTURE_IPHONE=1 (tool/unity.sh capture-ios) the same
// screens render at the size App Store Connect's iPhone slot takes ("iPhone
// with Dynamic Island, medium display": 1206×2622) under the iPhone's rules
// (PlatformRules.Ios), into build/screens-ios: store screenshots that show
// exactly what the iPhone app shows. Scenes are staged
// with the dev career and progression services (UI/Dev), which install
// themselves when no real service is registered.
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Carrom.Core;
using Carrom.Game;
using Carrom.Game.Play;
using Carrom.Game.Net;
using Carrom.Game.Progression;
using Carrom.Game.Services;
using Carrom.Game.UI;
using Carrom.Game.UI.Dev;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Carrom.Play.Tests
{
    public class CaptureInterface
    {
        static readonly bool Iphone = System.Environment.GetEnvironmentVariable("CARROM_CAPTURE_IPHONE") == "1";

        // A 20:9 Android phone, or the iPhone size App Store Connect takes (and scales down
        // for smaller iPhones).
        static int Width => Iphone ? 1206 : 1080;
        static int Height => Iphone ? 2622 : 2400;

        static string OutDir => Path.GetFullPath(Path.Combine(Application.dataPath, Iphone ? "../../build/screens-ios" : "../../build/screens"));

        RenderTexture _world, _ui;
        bool _wasIos;

        [SetUp]
        public void AsTheStoreBeingShot()
        {
            _wasIos = PlatformRules.Ios;
            PlatformRules.Ios = Iphone;
        }

        [TearDown]
        public void BackToThisEditor() => PlatformRules.Ios = _wasIos;

        [UnityTest, Category("Capture")]
        public IEnumerator CaptureTheInterface()
        {
            Directory.CreateDirectory(OutDir);
            string savedName = Settings.PlayerName;
            Settings.PlayerName = "Arjun";
            yield return TestBoot.Main();
            var app = Object.FindAnyObjectByType<App>();
            Assert.That(app, Is.Not.Null, "the game boots");

            _world = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            _ui = new RenderTexture(Width, Height, 0, RenderTextureFormat.ARGB32);
            app.Rig.Camera.targetTexture = _world;
            app.Ui.Panel.targetTexture = _ui;
            app.Ui.Panel.clearColor = true;
            app.Ui.Panel.colorClearValue = new Color(0, 0, 0, 0);

            float waited = 0;
            while (!app.Board.TexturesReady && waited < 120f)
            {
                waited += Time.unscaledDeltaTime;
                yield return null;
            }

            // 1. The lobby, rebuilt now that the name is set.
            app.GoHome();
            yield return Wait(1.4f);
            Assert.That(Kit.Sprite("btn_primary"), Is.Not.Null, "the sprite kit is in Resources (tools/make_ui_kit.py)");
            Assert.That(Icons.Get("home"), Is.Not.Empty, "the icon font maps names to glyphs (tools/make_icon_font.py)");
            yield return Save("ui-01-home.png");

            // 2. Setup against the computer.
            app.ShowSetup(vsComputer: true);
            yield return Wait(0.9f);
            yield return Save("ui-02-setup.png");

            // 3. The HUD in a career semi-final, a few coins down.
            DevServices.Ensure();
            var session = CareerSemiFinal();
            app.StartSession(session, () => { });
            app.Match.TopDown = true;
            yield return WaitFor(() => session.State.ShotNumber == 0 && app.Ui.Hud.Screen != null, 5f);
            yield return Wait(1.6f);
            Pocket(session.State, 1, 2, 3, 10, 11);
            app.Board.ShowState(session.State);
            app.Ui.Hud.ShowScores(session.State);
            yield return Wait(0.8f);
            yield return Save("ui-03-hud-career.png");
            // A toast during play drops into the HUD's band, clear of the board.
            app.Ui.Toast("Queen covered!");
            yield return Wait(0.6f);
            yield return Save("ui-03b-hud-toast.png");
            yield return Wait(1.6f);

            // 4. The result: won the semi-final, rewards counting up.
            Pocket(session.State, 4, 5, 6, 7, 8, 9);
            Progress.Service?.ReportGame(new GameReport { Kind = "computer", Won = true, PiecesPocketed = 9, QueensCovered = 1, ShotsTaken = 14 });
            app.Ui.Hud.ShowResult(new GameOverInfo
            {
                Winners = new[] { 0 },
                Reason = "finished",
                Headline = "Through to the final",
                ContinueLabel = "Next round",
            }, session);
            yield return Wait(2.2f);
            yield return Save("ui-04-result.png");

            // 5. A Journey stage under way: the objective card, strikes and star tiers.
            app.GoHome();
            yield return Wait(0.3f);
            var stage = JourneyStage();
            app.StartSession(stage, () => { });
            app.Match.TopDown = true;
            yield return WaitFor(() => app.Ui.Hud.Screen != null, 5f);
            yield return Wait(1.4f);
            for (int id = 1; id < stage.State.Pieces.Length; id++)
                if (id != 3 && id != 12 && id != 14) stage.State.Pieces[id].OnBoard = false;
            stage.ShotsUsed = 2;
            app.Board.ShowState(stage.State);
            app.Ui.Hud.ShowScores(stage.State);
            yield return Wait(0.6f);
            yield return Save("ui-05-hud-journey.png");

            // 6. The same stage cleared with three stars, over the board, with Map, Retry and Next
            // (a stand-in StartStage, since the progression layer registers the real one).
            var savedStart = App.StartStage;
            App.StartStage = (a, id) => { };
            var grants = new List<Grant>
            {
                new Grant { Source = "stage", Title = "Stage 2-8 cleared", Reward = new Reward { Coins = 30, Xp = 120 } },
            };
            ResultScreen.Show(app.Ui, new GameOverInfo { StageId = "2-8", Stars = 3, Winners = new[] { 0 }, ContinueLabel = "Next stage" },
                stage, grants, () => { }, () => { });
            yield return Wait(2.0f);
            yield return Save("ui-06-stage-complete.png");
            App.StartStage = savedStart;

            // 7. The daily reward claimed from the lobby.
            app.GoHome();
            yield return Wait(0.6f);
            var progress = Progress.Service;
            if (progress != null && progress.Daily.ClaimableNow)
            {
                progress.ClaimDaily(g => Popups.Celebrate(g), _ => { });
                yield return Wait(1.6f);
                yield return Save("ui-07-reward.png");
            }

            // 8. Four at one phone (compact panels, the mode tag), then a casual defeat.
            var table = new Screens.SetupChoice { Mode = Mode.Classic, Players = 4 };
            var four = new LocalSession(new GameConfig(Mode.Classic, 4), Screens.Seats(table, vsComputer: false));
            app.StartSession(four, () => { });
            app.Match.TopDown = true;
            yield return WaitFor(() => app.Ui.Hud.Screen != null, 5f);
            yield return Wait(1.4f);
            Pocket(four.State, 1, 2, 10);
            app.Ui.Hud.ShowScores(four.State);
            yield return Wait(0.6f);
            yield return Save("ui-08-hud-four.png");

            var duel = new LocalSession(new GameConfig(Mode.Freestyle, 2), new[]
            {
                new SeatInfo { Name = Settings.PlayerName, Kind = SeatKind.Local },
                new SeatInfo { Name = "Munna", Kind = SeatKind.Computer, Level = 7, Style = "aggressive" },
            });
            app.StartSession(duel, () => { });
            yield return WaitFor(() => app.Ui.Hud.Screen != null, 5f);
            yield return Wait(1.0f);
            duel.State.Scores[0] = 90;
            duel.State.Scores[1] = 170;
            app.Ui.Hud.ShowResult(new GameOverInfo { Winners = new[] { 1 }, Reason = "finished" }, duel);
            yield return Wait(2.0f);
            yield return Save("ui-09-defeat.png");

            app.Rig.Camera.targetTexture = null;
            app.Ui.Panel.targetTexture = null;
            Settings.PlayerName = savedName;
            app.GoHome();
        }

        /// <summary>
        /// Part two: the career (ladder, a tier, Street, a bracket, an opponent, a story beat),
        /// training (the Journey map and a stage intro), rewards, the profile, the level-up and
        /// badge popups, and the restyled shop, settings and online screens.
        /// </summary>
        [UnityTest, Category("Capture")]
        public IEnumerator CaptureTheMenus()
        {
            Directory.CreateDirectory(OutDir);
            string savedName = Settings.PlayerName;
            Settings.PlayerName = "Arjun";
            var savedProgress = Progress.Service;
            var savedCareer = CareerMode.Service;
            yield return TestBoot.Main();
            var app = Object.FindAnyObjectByType<App>();
            Assert.That(app, Is.Not.Null, "the game boots");
            _world = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            _ui = new RenderTexture(Width, Height, 0, RenderTextureFormat.ARGB32);
            app.Rig.Camera.targetTexture = _world;
            app.Ui.Panel.targetTexture = _ui;
            app.Ui.Panel.clearColor = true;
            app.Ui.Panel.colorClearValue = new Color(0, 0, 0, 0);
            float waited = 0;
            while (!app.Board.TexturesReady && waited < 120f)
            {
                waited += Time.unscaledDeltaTime;
                yield return null;
            }
            // Fresh stand-ins, so the daily reward is still waiting and the career sits mid-District.
            var progress = new FakeProgression();
            var career = new FakeCareer();
            Progress.Service = progress;
            CareerMode.Service = career;
            try
            {
                app.GoHome();
                yield return Wait(0.6f);
                // Home again, with this test's wallet and a career mid-District: the lobby as a
                // player who has been playing sees it (the store's first screenshot).
                yield return Save("ui-09c-home-playing.png");

                // 10. The ladder, District lit.
                CareerMap.ShowLadder(app);
                yield return Wait(1.4f);
                yield return Save("ui-10-career-ladder.png");

                // 11. District: three titles, the Tondiarpet run at its semi-final.
                var district = career.Tiers[1];
                CareerMap.ShowTier(app, district);
                yield return Wait(1.4f);
                yield return Save("ui-11-district-tier.png");

                // 12. Street: the six matches up to the Harbour King.
                CareerMap.ShowTier(app, career.Tiers[0]);
                yield return Wait(1.4f);
                yield return Save("ui-12-street.png");

                // 13. The Tondiarpet Trophy bracket.
                var run = district.Events.Find(e => e.NextRound > 0);
                Bracket.Show(app, district, run);
                yield return Wait(1.4f);
                yield return Save("ui-13-bracket.png");

                // The bottom of the bracket: the last round clear of the docked Play.
                var bracketScroll = app.Ui.Overlay.Q<DragScroll>();
                bracketScroll.ScrollToEnd();
                yield return Wait(0.5f);
                yield return Save("ui-13b-bracket-bottom.png");

                // 14. The semi-final opponent's card over it.
                OpponentIntro.Show(career, run, run.Rounds[run.NextRound], () => { });
                yield return Wait(1.2f);
                yield return Save("ui-14-opponent-intro.png");

                // 15. The intro beat: the narrator, then the mentor, then the player.
                CareerMap.ShowLadder(app);
                yield return Wait(0.4f);
                Story.Show("intro");
                yield return Wait(0.6f);
                Story.FinishLine();
                yield return Wait(0.3f);
                yield return Save("ui-15-story-narrator.png");
                Story.Tap();
                yield return Wait(2.2f);
                yield return Save("ui-16-story-mentor.png");
                Story.Tap();
                Story.Tap();
                yield return Wait(1.6f);
                yield return Save("ui-17-story-you.png");
                for (int i = 0; i < 4; i++)
                {
                    Story.Tap();
                    yield return null;
                }
                yield return WaitFor(() => !Story.Showing, 3f);
                Assert.That(Story.Showing, Is.False, "tapping through every card ends the beat");

                // 18. Training: the Journey map, scrolled to the current stage.
                JourneyScreen.Show(app);
                yield return Wait(1.6f);
                yield return Save("ui-18-journey-map.png");

                // 19. The stage intro for that stage.
                StageInfo open = null;
                foreach (var c in progress.Chapters)
                foreach (var st in c.Stages)
                    if (open == null && st.Status == StageStatus.Open) open = st;
                StageIntro.Show(app, open);
                yield return Wait(1.0f);
                yield return Save("ui-19-stage-intro.png");

                // 20. The rewards hub with day 3 waiting.
                RewardsScreen.Show(app);
                yield return Wait(1.4f);
                yield return Save("ui-20-rewards.png");

                // 21–22. The profile, then its trophy cabinet and badges.
                ProfileScreen.Show(app);
                yield return Wait(1.4f);
                yield return Save("ui-21-profile.png");
                var scroll = app.Ui.Overlay.Q<DragScroll>();
                var cabinet = app.Ui.Overlay.Q("profile-cabinet");
                Assert.That(scroll, Is.Not.Null, "the profile scrolls");
                Assert.That(cabinet, Is.Not.Null, "the profile has a trophy cabinet");
                scroll.ScrollTo(cabinet, 0.22f);
                yield return Wait(0.5f);
                yield return Save("ui-22-profile-trophies.png");
                scroll.ScrollTo(app.Ui.Overlay.Q("profile-badges"), 0.2f);
                yield return Wait(0.5f);
                yield return Save("ui-22b-profile-badges.png");

                // 23–24. Celebrations: a level-up with an unlock, then a badge.
                app.GoHome();
                yield return Wait(0.6f);
                // Level 15 as progression.json has it: 200 coins, a room card (every fifth level) and the Teak Board.
                var unlock = new Reward { Coins = 200, RoomCards = 1 };
                unlock.Items.Add("board.teak");
                Popups.Celebrate(new Grant { Source = "level_up", Title = "Level 15!", Reward = unlock });
                yield return Wait(1.6f);
                yield return Save("ui-23-level-up.png");
                app.GoHome();
                yield return Wait(0.4f);
                var badge = new Reward { Coins = 100 };
                badge.Items.Add("badge.queen_hunter");
                Popups.Celebrate(new Grant { Source = "badge", Title = "Queen Hunter", Reward = badge });
                yield return Wait(1.6f);
                yield return Save("ui-24-badge.png");
                app.GoHome();
                yield return Wait(0.4f);

                // 25. The shop, from a made-up wallet and catalog.
                app.Ui.Show(ShopScreen.Build(FakeMe(), FakeCatalog(), new ShopScreen.Actions { Back = app.GoHome }, FakePrices()));
                yield return Wait(1.4f);
                yield return Save("ui-25-shop.png");
                var shopScroll = app.Ui.Overlay.Q<DragScroll>();
                var shelves = app.Ui.Overlay.Query<HScroll>().ToList();
                Assert.That(shelves.Count, Is.EqualTo(3), "strikers, boards and coin sets each have a shelf");
                shopScroll.ScrollTo(shelves[0], 0.3f);
                yield return Wait(0.4f);
                yield return Save("ui-25b-shop-items.png");
                shopScroll.ScrollTo(shelves[2], 0.55f);
                yield return Wait(0.4f);
                yield return Save("ui-25c-shop-shelves.png");

                // 26. Settings.
                app.OpenSettings();
                yield return Wait(1.0f);
                yield return Save("ui-26-settings.png");

                // 26b. A badge still to win, from the profile.
                ProfileScreen.Show(app);
                yield return Wait(0.6f);
                ProfileScreen.BadgeDetail(career.Badges.First(b => b.Id == "division_platinum"));
                yield return Wait(1.0f);
                yield return Save("ui-26b-badge-goal.png");

                // 27–29. The online lobby with the ranked division, a search, and a room.
                app.Ui.Show(OnlineScreens.Lobby(new OnlineScreens.LobbyView
                {
                    PlayerName = "Arjun",
                    Ranked = career.Ranked,
                    Mode = Mode.Classic,
                    Players = 2,
                    Back = app.GoHome,
                }));
                yield return Wait(1.4f);
                yield return Save("ui-27-online-lobby.png");
                app.Ui.Show(OnlineScreens.Searching(Mode.Classic, 2, app.GoHome));
                yield return Wait(1.0f);
                yield return Save("ui-28-online-search.png");
                app.Ui.Show(OnlineScreens.Room("K7Q2", new List<(string, bool)> { ("Arjun", true), ("Divya", false), (null, false), (null, false) }, true, () => { }, app.GoHome));
                yield return Wait(1.2f);
                yield return Save("ui-29-online-room.png");
            }
            finally
            {
                app.Rig.Camera.targetTexture = null;
                app.Ui.Panel.targetTexture = null;
                Settings.PlayerName = savedName;
                Progress.Service = savedProgress;
                CareerMode.Service = savedCareer;
                app.GoHome();
            }
        }

        /// <summary>
        /// A 16:9 phone (1080×1920): the screens most likely to run out of height, so the
        /// shorter layout is looked at, not only measured. Also the views the tall captures
        /// scroll past: the championship card, the top of the Journey and a rival's line.
        /// </summary>
        [UnityTest, Category("Capture")]
        public IEnumerator CaptureAShortPhone()
        {
            Directory.CreateDirectory(OutDir);
            string savedName = Settings.PlayerName;
            Settings.PlayerName = "Arjun";
            var savedProgress = Progress.Service;
            var savedCareer = CareerMode.Service;
            yield return TestBoot.Main();
            var app = Object.FindAnyObjectByType<App>();
            _world = new RenderTexture(Width, 1920, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            _ui = new RenderTexture(Width, 1920, 0, RenderTextureFormat.ARGB32);
            app.Rig.Camera.targetTexture = _world;
            app.Ui.Panel.targetTexture = _ui;
            app.Ui.Panel.clearColor = true;
            app.Ui.Panel.colorClearValue = new Color(0, 0, 0, 0);
            float waited = 0;
            while (!app.Board.TexturesReady && waited < 120f)
            {
                waited += Time.unscaledDeltaTime;
                yield return null;
            }
            var progress = new FakeProgression();
            var career = new FakeCareer();
            Progress.Service = progress;
            CareerMode.Service = career;
            try
            {
                app.GoHome();
                yield return Wait(1.0f);
                yield return Save("ui-s01-home.png");

                CareerMap.ShowLadder(app);
                yield return Wait(1.4f);
                yield return Save("ui-s02-career-ladder.png");

                var district = career.Tiers[1];
                CareerMap.ShowTier(app, district);
                yield return Wait(1.2f);
                var scroll = app.Ui.Overlay.Q<DragScroll>();
                scroll.ScrollTo(scroll.Content[scroll.Content.childCount - 1], 0.6f);
                yield return Wait(0.5f);
                yield return Save("ui-s03-championship.png");

                var run = district.Events.Find(e => e.NextRound > 0);
                Bracket.Show(app, district, run);
                yield return Wait(0.6f);
                OpponentIntro.Show(career, run, run.Rounds[run.NextRound], () => { });
                yield return Wait(1.2f);
                yield return Save("ui-s04-opponent-intro.png");

                CareerMap.ShowLadder(app);
                yield return Wait(0.3f);
                Story.Show("rival.street");
                yield return Wait(2.4f);
                yield return Save("ui-s05-story-rival.png");
                // The mentor answers: the rival steps back, greyed.
                Story.FinishLine();
                Story.Tap();
                Story.Tap();
                Story.Tap();
                yield return Wait(2.6f);
                yield return Save("ui-s05b-story-mentor.png");
                for (int i = 0; i < 8 && Story.Showing; i++)
                {
                    Story.Tap();
                    yield return null;
                }
                yield return WaitFor(() => !Story.Showing, 3f);

                JourneyScreen.Show(app);
                yield return Wait(1.2f);
                scroll = app.Ui.Overlay.Q<DragScroll>();
                scroll.ScrollTo(scroll.Content[0], 0f);
                yield return Wait(0.4f);
                yield return Save("ui-s06-journey-top.png");

                StageInfo open = null;
                foreach (var c in progress.Chapters)
                foreach (var st in c.Stages)
                    if (open == null && st.Status == StageStatus.Open) open = st;
                StageIntro.Show(app, open);
                yield return Wait(1.0f);
                yield return Save("ui-s07-stage-intro.png");

                RewardsScreen.Show(app);
                yield return Wait(1.4f);
                yield return Save("ui-s08-rewards.png");

                ProfileScreen.Show(app);
                yield return Wait(1.0f);
                ProfileScreen.BadgeDetail(career.Badges.First(b => !b.Earned && b.Target > 1));
                yield return Wait(1.0f);
                yield return Save("ui-s09-badge-detail.png");

                app.GoHome();
                yield return Wait(0.5f);
                // The dev player's next level, 13: 180 coins and nothing to unlock (progression.json).
                var unlock = new Reward { Coins = 180 };
                Popups.Celebrate(new Grant { Source = "level_up", Title = "Level 13!", Reward = unlock });
                yield return Wait(1.6f);
                yield return Save("ui-s10-level-up.png");
                app.GoHome();
                yield return Wait(0.3f);

                // Street half-way: three matches won, the fourth (the rival) up next, the rest locked.
                var street = career.Tiers[0];
                street.Completed = false;
                for (int i = 0; i < street.Events.Count; i++)
                {
                    street.Events[i].Won = i < 3;
                    street.Events[i].Unlocked = i <= 3;
                }
                CareerMap.ShowTier(app, street);
                yield return Wait(1.4f);
                yield return Save("ui-s11-street-progress.png");
            }
            finally
            {
                app.Rig.Camera.targetTexture = null;
                app.Ui.Panel.targetTexture = null;
                Settings.PlayerName = savedName;
                Progress.Service = savedProgress;
                CareerMode.Service = savedCareer;
                app.GoHome();
            }
        }

        static MeInfo FakeMe()
        {
            return new MeInfo
            {
                Wallet = new Wallet { Coins = 12450, RoomCards = 3 },
                // What a level-12 player owns: the level 4, 8 and 10 unlocks, and the board Journey
                // chapter 1 gave them (progression.json, journey.json).
                Inventory = new List<string> { "striker.copper", "coins.sandalwood", "striker.ruby", "board.chennai" },
                Equipped = new Equipped { Striker = "striker.ruby", Board = "board.chennai" },
            };
        }

        /// <summary>Placeholder store prices, as Play Billing would localise them for India.</summary>
        static Dictionary<string, string> FakePrices() => new Dictionary<string, string>
        {
            ["coins_1000"] = "₹79",
            ["coins_5000"] = "₹329",
            ["coins_12000"] = "₹699",
            ["coins_25000"] = "₹1,299",
        };

        static Catalog FakeCatalog()
        {
            var c = new Catalog { RoomCardPriceCoins = 100 };
            // Only skins no level or title gives: the level and career cosmetics are earned, never sold
            // (progression.json), and show on the shelves with how to win them.
            void Item(string id, string kind, string name, long price) => c.Items.Add(new CatalogItem { Id = id, Kind = kind, Name = name, PriceCoins = price });
            Item("striker.ember", "striker", "Ember Striker", 600);
            Item("striker.wave", "striker", "Wave Striker", 750);
            Item("striker.frost", "striker", "Frost Striker", 900);
            Item("striker.royal", "striker", "Royal Striker", 1500);
            Item("board.midnight", "board", "Midnight Board", 1200);
            Item("coins.neon", "coin_set", "Neon Coins", 800);
            Item("coins.gilded", "coin_set", "Gilded Coins", 1500);
            c.IapProducts.Add(new IapProduct { ProductId = "coins_1000", Coins = 1000, Items = new List<string>() });
            c.IapProducts.Add(new IapProduct { ProductId = "coins_5000", Coins = 5000, RoomCards = 1, Items = new List<string>() });
            c.IapProducts.Add(new IapProduct { ProductId = "coins_12000", Coins = 12000, RoomCards = 3, Items = new List<string>() });
            // Nothing earned-only comes in a pack either: coins and room cards.
            c.IapProducts.Add(new IapProduct { ProductId = "coins_25000", Coins = 25000, RoomCards = 5, Items = new List<string>() });
            return c;
        }

        static ICareerSession CareerSemiFinal()
        {
            if (CareerMode.Service is FakeCareer fake)
            {
                foreach (var tier in fake.Tiers)
                foreach (var e in tier.Events)
                    if (e.Id == "d3") return fake.BuildSession(e, 1);
            }
            var seats = new[]
            {
                new SeatInfo { Name = Settings.PlayerName, Kind = SeatKind.Local },
                new SeatInfo { Name = "Kashvi", Kind = SeatKind.Computer, Level = 4, Style = "steady", CharacterId = "nisha" },
            };
            return new DevCareerSession(new LocalSession(new GameConfig(Mode.Classic, 2), seats), "d3", "Tondiarpet Trophy · Semi-final", "");
        }

        static DevChallenge JourneyStage()
        {
            string brief = "Cut the black into a corner";
            var progress = Progress.Service;
            if (progress != null)
                foreach (var c in progress.Chapters)
                foreach (var st in c.Stages)
                    if (st.Id == "2-8" && !string.IsNullOrEmpty(st.Goal)) brief = st.Goal;
            var seats = new[]
            {
                new SeatInfo { Name = Settings.PlayerName, Kind = SeatKind.Local },
                new SeatInfo { Name = "-", Kind = SeatKind.Local },
            };
            // The same thresholds the stage intro shows (StageStars), never a separate guess.
            var stars = StageStars.Thresholds("2-8") ?? new[] { 3, 0, 5 };
            return new DevChallenge(new LocalSession(new GameConfig(Mode.Freestyle, 2), seats), "2-8", brief, stars[2], stars, "0 / 1 black");
        }

        /// <summary>A stand-in Journey stage: a local board wearing the challenge contract, one seat.</summary>
        sealed class DevChallenge : IChallengeSession
        {
            readonly LocalSession _inner;
            readonly SeatInfo[] _seats;

            public DevChallenge(LocalSession inner, string stageId, string brief, int shots, int[] stars, string progress)
            {
                _inner = inner;
                _seats = new[] { inner.Seats[0] };
                StageId = stageId;
                Brief = brief;
                ShotsAllowed = shots;
                StarThresholds = stars;
                ProgressText = progress;
            }

            public string StageId { get; }
            public string Brief { get; }
            public int ShotsUsed { get; set; }
            public int ShotsAllowed { get; }
            public int[] StarThresholds { get; }
            public string ProgressText { get; }

            public GameState State => _inner.State;
            public SeatInfo[] Seats => _seats;
            public int Viewer => 0;
            public bool SubmitShot(ShotInput shot) => _inner.SubmitShot(shot);
            public void ReportAim(ShotInput aim) => _inner.ReportAim(aim);
            public void Resign() => _inner.Resign();
            public void Tick(float deltaSeconds) => _inner.Tick(deltaSeconds);
            public void Dispose() => _inner.Dispose();

            public event System.Action<ResolvedShot> ShotResolved { add => _inner.ShotResolved += value; remove => _inner.ShotResolved -= value; }
            public event System.Action<int, long> TurnStarted { add => _inner.TurnStarted += value; remove => _inner.TurnStarted -= value; }
            public event System.Action<int, ShotInput> AimChanged { add => _inner.AimChanged += value; remove => _inner.AimChanged -= value; }
            public event System.Action<int, GameState> TurnSkipped { add => _inner.TurnSkipped += value; remove => _inner.TurnSkipped -= value; }
            public event System.Action<GameState> StateReplaced { add => _inner.StateReplaced += value; remove => _inner.StateReplaced -= value; }
            public event System.Action<string> Notice { add => _inner.Notice += value; remove => _inner.Notice -= value; }
            public event System.Action<GameOverInfo> Ended { add => _inner.Ended += value; remove => _inner.Ended -= value; }
        }

        static void Pocket(GameState s, params int[] ids)
        {
            foreach (var id in ids) s.Pieces[id].OnBoard = false;
        }

        static IEnumerator Wait(float seconds)
        {
            float t = 0;
            while (t < seconds)
            {
                t += Time.unscaledDeltaTime;
                yield return null;
            }
        }

        static IEnumerator WaitFor(System.Func<bool> condition, float timeout)
        {
            float t = 0;
            while (!condition() && t < timeout)
            {
                t += Time.unscaledDeltaTime;
                yield return null;
            }
        }

        IEnumerator Save(string name)
        {
            // One ordinary frame, not WaitForEndOfFrame: in a batchmode editor
            // there is no game view to repaint and that yield never resumes.
            yield return null;
            var world = Read(_world);
            var ui = Read(_ui);
            var a = world.GetPixels32();
            var b = ui.GetPixels32();
            // Both targets hold sRGB-encoded bytes. The panel blended onto transparent
            // black, so its colour is already multiplied by its alpha: lay it over the
            // world the way the phone's framebuffer does, in linear space.
            var toLinear = new float[256];
            for (int i = 0; i < 256; i++) toLinear[i] = Mathf.GammaToLinearSpace(i / 255f);
            byte Encode(float linear) => (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.LinearToGammaSpace(linear) * 255f), 0, 255);
            for (int i = 0; i < a.Length; i++)
            {
                float keep = 1f - b[i].a / 255f;
                if (keep <= 0f)
                {
                    a[i] = new Color32(b[i].r, b[i].g, b[i].b, 255);
                    continue;
                }
                a[i] = new Color32(
                    Encode(toLinear[b[i].r] + toLinear[a[i].r] * keep),
                    Encode(toLinear[b[i].g] + toLinear[a[i].g] * keep),
                    Encode(toLinear[b[i].b] + toLinear[a[i].b] * keep),
                    255);
            }
            world.SetPixels32(a);
            File.WriteAllBytes(Path.Combine(OutDir, name), world.EncodeToPNG());
            Object.Destroy(world);
            Object.Destroy(ui);
        }

        static Texture2D Read(RenderTexture rt)
        {
            var previous = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = previous;
            return tex;
        }
    }
}
