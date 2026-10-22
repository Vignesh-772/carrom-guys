// The whole game hangs off this one object: it builds the table, lighting,
// camera, sound and UI, and moves between home, setup and play.
// Boot creates it in whatever scene loads first, so no scene wiring is needed.
using System;
using Carrom.Core;
using Carrom.Game.Play;
using Carrom.Game.Services;
using Carrom.Game.UI;
using UnityEngine;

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

        bool _onHome;
        Action _rematch;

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

            var cam = Camera.main;
            if (cam == null)
            {
                cam = new GameObject("Main Camera").AddComponent<Camera>();
                cam.tag = "MainCamera";
            }
            Art.Lighting.SetUp(Settings.Quality);

            Board = new GameObject("Board").AddComponent<BoardView>();
            Board.Build(TextureSize());
            Rig = cam.gameObject.AddComponent<CameraRig>();
            Rig.Attach(cam);
            Sound = gameObject.AddComponent<SoundBank>();
            Ui = gameObject.AddComponent<UiRoot>();
            Ui.Build();
            Match = gameObject.AddComponent<MatchController>();
            Match.Init(Board, Rig, Sound, Ui.Hud);
            Ui.Hud.Controller = Match;
            Ui.Aim = Match.Aim;
            Ui.Hud.OnQuit = GoHome;
            Ui.BackPressed += () => { if (!_onHome) GoHome(); };
            Match.MatchEnded += ReportToProgression;
            Match.MatchEnded += GameEvents.MatchEnded;
            StartupTimings.Mark("app_built", checkpoint: true);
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

        void Start() => GoHome();

        // The frame rate follows a fetch at once; the quality cut-off is read as the table is
        // built, so a new one shows from the next launch.
        static void OnClientConfig(ClientConfig c) => Application.targetFrameRate = c.TargetFrameRate;

        void OnDestroy() => ClientConfig.Changed -= OnClientConfig;

        static int TextureSize()
        {
            var q = Settings.Quality;
            if (q == Quality.Auto) q = SystemInfo.systemMemorySize >= ClientConfig.Current.HighQualityMinRamMb ? Quality.High : Quality.Medium;
            // A phone shows the board roughly 1000 pixels across, so 1024 is about
            // one texel per pixel; 2048 cost seconds of painting for no visible gain.
            return q == Quality.Low ? 512 : 1024;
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
            if (Board.ThemeId != Cosmetics.Board) Board.ApplyTheme(Cosmetics.Board);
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
                void Play() => StartSession(new LocalSession(config, Screens.Seats(choice, vsComputer)));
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
