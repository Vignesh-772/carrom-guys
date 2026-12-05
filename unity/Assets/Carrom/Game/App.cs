// The whole game hangs off this one object: it builds the table, lighting,
// camera, sound and UI, and moves between home, setup and play.
// Boot creates it in whatever scene loads first, so no scene wiring is needed.
//
// The launch is staged. Awake builds only the interface and the loading
// view (LoadingScreen), so the first frame comes as soon as the engine is up
// and shows the brand, never a blank or white screen. Start then builds the
// rest behind it a step at a time, several in a frame on a fast phone, one a
// frame on a slow one, and reveals the home screen once it has been drawn
// under the loading view and the table's launch paint is in, or after a
// timeout whatever is missing (LaunchGate). Each step is timed
// (StartupTimings). A step that throws is logged and the launch goes on:
// whatever it broke, the loading view must never stay up for ever.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using Carrom.Core;
using Carrom.Game.Play;
using Carrom.Game.Services;
using Carrom.Game.UI;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Carrom.Game
{
    public sealed class App : MonoBehaviour
    {
        public static App Instance { get; private set; }

        public BoardView Board { get; private set; }
        public CameraRig Rig { get; private set; }
        public SoundBank Sound { get; private set; }
        public UiRoot Ui { get; private set; }
        public MatchController Match { get; private set; }

        // Screens owned by other layers register here, so App (and the home
        // screen) can open them without depending on networking or progression.
        public static Action<App> OpenOnline;
        public static Action<App> OpenShop;
        public static Action<App> OpenAccount;
        public static Action<App> OpenJourney;
        public static Action<App> OpenRewards;
        public static Action<App> OpenProfile;
        /// <summary>The career map (registered by the interface; the career service is CareerMode.Service).</summary>
        public static Action<App> OpenCareer;
        /// <summary>Start a Journey stage by id (registered by the progression layer).</summary>
        public static Action<App, string> StartStage;

        /// <summary>Open a registered screen, or say it is coming soon.</summary>
        public void Open(Action<App> hook, string name)
        {
            if (hook != null) hook(this);
            else Ui.Toast($"{name} is coming soon");
        }

        public bool OnHome => _onHome;

        /// <summary>The launch is over: the home screen is revealed and the loading view gone.</summary>
        public bool Ready { get; private set; }

        /// <summary>Raised once, when <see cref="Ready"/> turns true.</summary>
        public event Action Readied;

        /// <summary>The loading view while the launch is under way; null once it has gone.</summary>
        public LoadingScreen Loading { get; private set; }

        /// <summary>The home screen was revealed by the timeout, not because everything was ready.</summary>
        public bool RevealTimedOut { get; private set; }

        /// <summary>The first frame drawn showed the loading view, and nothing of the table had been built.</summary>
        public bool LoadingOnFirstFrame { get; private set; }

        /// <summary>The longest the loading view waits, once every step is done, for the home screen and the table's launch paint (seconds).</summary>
        public static float RevealTimeoutSeconds = 6f;

        /// <summary>A launch takes this long a frame (ms) before the loading view gets a frame of its own.</summary>
        public const int StepBudgetMs = 50;

        /// <summary>The loading view's fade (seconds).</summary>
        public const float RevealSeconds = 0.25f;

        /// <summary>Holds the reveal while it says true (tests prove the timeout lets a stuck launch through).</summary>
        public static Func<bool> HoldReveal;

        bool _onHome;
        Action _rematch;
        Camera _camera;
        TierLook _look;

        void Awake()
        {
            // Not DontDestroyOnLoad: the board, camera and lights App builds are
            // scene objects, and an App that outlived them would hold destroyed
            // references. A scene load replaces the whole table, App included
            // (Boot creates a new one).
            StartupTimings.Mark("app_awake", checkpoint: true);
            Instance = this;
            Application.targetFrameRate = ClientConfig.Current.TargetFrameRate;
            ClientConfig.Changed += OnClientConfig;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            // The tier, with the render size it sets, before the first frame: a size changed
            // after it would flash the screen.
            _look = QualityTier.Look;

            _camera = Camera.main;
            if (_camera == null)
            {
                _camera = new GameObject("Main Camera").AddComponent<Camera>();
                _camera.tag = "MainCamera";
            }
            // The launch colour until the table draws: never the scene's sky, never white.
            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = LoadingScreen.Colour;

            Ui = gameObject.AddComponent<UiRoot>();
            Ui.Build();
            Loading = LoadingScreen.Show(Ui);
        }

        /// <summary>The launch after the first frame: the steps, the wait for the home screen, the reveal.</summary>
        IEnumerator Start()
        {
            // The first frame draws the loading view alone.
            yield return null;
            LoadingOnFirstFrame = Loading != null && Loading.Shown && Board == null;
            StartupTimings.Mark("first_frame", checkpoint: true);

            var steps = new List<(string mark, Func<IEnumerator> run)>
            {
                ("lighting", Step(() => Art.Lighting.SetUp(_look))),
                ("camera", Step(AttachCamera)),
                // The player's own board, coins and striker are painted first (the painter takes
                // one job at a time): they are what the first match shows.
                ("board", BuildBoard),
                ("table_drawn", DrawTable),
                ("sound", Step(() => Sound = gameObject.AddComponent<SoundBank>())),
                ("match", Step(SetUpMatch)),
                ("home", Step(GoHome)),
            };
            var budget = Stopwatch.StartNew();
            for (int i = 0; i < steps.Count; i++)
            {
                var (mark, run) = steps[i];
                IEnumerator step = null;
                try
                {
                    step = run();
                }
                catch (Exception e)
                {
                    Failed(mark, e);
                }
                while (step != null)
                {
                    bool more;
                    try
                    {
                        more = step.MoveNext();
                    }
                    catch (Exception e)
                    {
                        Failed(mark, e);
                        break;
                    }
                    if (!more) break;
                    // The step asked for a frame (to wait for the painter, or to be drawn).
                    FramePace.Poke();
                    yield return null;
                    budget.Restart();
                }
                // A launch that hangs in a step is reported, next launch, as stopping after the last one.
                StartupTimings.Mark(mark, checkpoint: true);
                if (Loading != null) Loading.Progress = LaunchGate.Progress(i + 1, steps.Count);
                if (budget.ElapsedMilliseconds < StepBudgetMs) continue;
                FramePace.Poke();
                yield return null;
                budget.Restart();
            }

            // The home screen is drawn under the loading view first; the reveal waits for that
            // and for the arena (most of the screen around the board), at most the timeout.
            float waited = 0f;
            int drawn = 0;
            while (true)
            {
                bool painted = Board != null && Board.ArenaPainted && !(HoldReveal?.Invoke() ?? false);
                if (LaunchGate.Reveal(_onHome, drawn, painted, waited, RevealTimeoutSeconds))
                {
                    RevealTimedOut = !(_onHome && drawn >= LaunchGate.FramesUnderCover && painted);
                    break;
                }
                FramePace.Poke();
                yield return null;
                waited += Time.unscaledDeltaTime;
                drawn++;
            }

            StartupTimings.Mark("reveal", checkpoint: true);
            if (Loading != null)
            {
                Loading.Progress = 1f;
                Loading.Release();
                for (float t = 0f; t < RevealSeconds; t += Time.unscaledDeltaTime)
                {
                    Loading.Fade(1f - t / RevealSeconds);
                    FramePace.Poke();
                    yield return null;
                }
                Loading.Remove();
                Loading = null;
            }
            Ready = true;
            StartupTimings.Mark("ready");
            StartupTimings.Finish(RevealTimedOut ? $"revealed by the {RevealTimeoutSeconds:0.#} s timeout" : null);
            Readied?.Invoke();
        }

        static Func<IEnumerator> Step(Action action) => () =>
        {
            action();
            return null;
        };

        static void Failed(string step, Exception e) =>
            Debug.LogError($"[carrom] launch step {step} failed; carrying on without it: {e}");

        void AttachCamera()
        {
            Rig = _camera.gameObject.AddComponent<CameraRig>();
            Rig.Attach(_camera);
            // Under an opaque page the camera draws nothing; idle frames are drawn at half rate.
            Ui.TableCoveredChanged += covered => Rig.Covered = covered;
        }

        IEnumerator BuildBoard()
        {
            Board = new GameObject("Board").AddComponent<BoardView>();
            return Board.BuildSteps(Cosmetics.Board, Cosmetics.Coins, Cosmetics.Striker);
        }

        /// <summary>
        /// The opening on the board, drawn behind the loading view for a couple of frames: the
        /// driver builds the table's pipelines (lit pieces, their shadows, the painted frame)
        /// now, not in the first match's first frame. Nothing recorded or shipped is needed.
        /// </summary>
        IEnumerator DrawTable()
        {
            Board.ShowState(new GameState(new GameConfig(Mode.Freestyle, 2)));
            yield return null;
            yield return null;
        }

        void SetUpMatch()
        {
            gameObject.AddComponent<FramePace>();
            Match = gameObject.AddComponent<MatchController>();
            Match.Init(Board, Rig, Sound, Ui.Hud);
            Ui.Hud.Controller = Match;
            Ui.Aim = Match.Aim;
            Ui.Hud.OnQuit = GoHome;
            Ui.BackPressed += () => { if (!_onHome && Ready) GoHome(); };
            Match.MatchEnded += ReportToProgression;
            Match.MatchEnded += GameEvents.MatchEnded;
        }

        /// <summary>
        /// Whether a finished game is reported from this phone: offline games only. A Journey
        /// stage is claimed on its own, and the server settles every online game itself (a
        /// friendly room's earns and counts nothing at all), so reporting one would only let a
        /// stand-in progression, the dev fake, credit what the server never will.
        /// </summary>
        public static bool ReportedFromThePhone(IMatchSession session) =>
            session != null && !(session is IChallengeSession) && !Array.Exists(session.Seats, s => s.Kind == SeatKind.Remote);

        /// <summary>Every finished offline, non-Journey game feeds XP, missions and stats.</summary>
        static void ReportToProgression(GameOverInfo info, IMatchSession session)
        {
            var progress = Progression.Progress.Service;
            if (progress == null || !ReportedFromThePhone(session)) return;
            int me = session.Viewer >= 0 ? session.Viewer : -1;
            bool computer = Array.Exists(session.Seats, s => s.Kind == SeatKind.Computer);
            var tally = Instance != null ? Instance.Match.Tally : new MatchTally();
            int level = 0;
            foreach (var s in session.Seats) if (s.Kind == SeatKind.Computer) level = Math.Max(level, s.Level);
            var state = session.State;
            int pocketed = 0;
            if (me >= 0 && state.Config.Mode == Carrom.Core.Mode.Freestyle)
            {
                for (int id = 1; id < Carrom.Core.Layout.BodyCount; id++)
                    if (state.CreditedTo[id] == me) pocketed++;
            }
            else if (me >= 0)
            {
                // Colour games credit nobody: count the player's own colour off the board.
                pocketed = state.OwnPocketed(state.TeamOf(me));
            }
            bool won = me >= 0 && info.Winners != null && Array.IndexOf(info.Winners, me) >= 0;
            progress.ReportGame(new Progression.GameReport
            {
                Kind = computer ? "computer" : "pass_and_play",
                Won = won,
                PiecesPocketed = pocketed,
                QueensCovered = me >= 0 && state.Queen.State == Carrom.Core.QueenState.Covered && state.OwnerOf(me) == state.Queen.By ? 1 : 0,
                ShotsTaken = (int)state.ShotNumber,
                Fouled = tally.Fouled,
                ComputerLevel = level,
                CushionPots = tally.CushionPots,
                MultiPots = tally.MultiPots,
                CleanSweep = won && !tally.OpponentScored,
            });
        }

        // The frame rate follows a fetch at once; the tier cut-offs are read as the table is
        // built (QualityTier), so new ones show from the next launch.
        static void OnClientConfig(ClientConfig c) => Application.targetFrameRate = c.TargetFrameRate;

        void OnDestroy()
        {
            ClientConfig.Changed -= OnClientConfig;
            if (Instance == this) Instance = null;
        }

        public void GoHome()
        {
            // Voice is for the room's screens; at home nobody should be heard, or hear this phone.
            RoomVoice.Shared.Leave();
            GameEvents.MatchLeft(Match.Session, "home");
            Match.End();
            _onHome = true;
            Rig.TopDown = false;
            Rig.FaceSeat(0);
            Board.ShowState(new GameState(new GameConfig(Mode.Freestyle, 2)));
            // The menus sit over the player's own board and coins (a Journey stage may have
            // left its chapter's). Painted only when it differs: a theme takes a moment.
            if (Board.ThemeId != Cosmetics.Board) Board.ApplyTheme(Cosmetics.Board, Cosmetics.Coins);
            if (Cosmetics.Coins != Art.Skins.DefaultCoins && Board.CoinSetId != Cosmetics.Coins) Board.SetCoinSet(Cosmetics.Coins);
            Ui.Show(Screens.Home(
                () => ShowSetup(vsComputer: true),
                () => ShowSetup(vsComputer: false),
                () => Open(OpenOnline, "Online play"),
                () => Open(OpenShop, "The shop"),
                OpenSettings), "home");
        }

        /// <summary>Settings slides up over the current screen; nothing behind it is rebuilt.</summary>
        public void OpenSettings()
        {
            Action close = null;
            close = Ui.Push(Screens.SettingsSheet(() => close?.Invoke(), null,
                OpenAccount == null ? null : (Action)(() => { close?.Invoke(); OpenAccount(this); })), "settings");
        }

        public void ShowSetup(bool vsComputer)
        {
            Ui.Show(Screens.Setup(vsComputer, choice =>
            {
                var config = new GameConfig(choice.Mode, choice.Players);
                // Drawn once: a rematch is against the same opponents, not a new set of names.
                var computerNames = vsComputer ? Screens.ComputerNames(choice) : null;
                void Play() => StartSession(new LocalSession(config, Screens.Seats(choice, vsComputer, computerNames)));
                _rematch = Play;
                Play();
            }, GoHome), vsComputer ? "setup_computer" : "setup_pass");
        }

        /// <summary>Start any match: local, against the computer, or online.</summary>
        public void StartSession(IMatchSession session, Action rematch = null)
        {
            Debug.Log($"[carrom] session started: {session.GetType().Name}, {session.Seats.Length} seats, viewer {session.Viewer}");
            _onHome = false;
            Ui.Hud.OnRematch = rematch ?? _rematch;
            GameEvents.MatchStarted(session);
            Match.Begin(session);
            Ui.Show(Ui.Hud.Screen, "match");
        }
    }
}
