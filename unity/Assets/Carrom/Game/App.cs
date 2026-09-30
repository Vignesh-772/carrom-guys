// The whole game hangs off this one object: it builds the table, lighting,
// camera, sound and UI, and moves between home, setup and play.
// Boot creates it in whatever scene loads first, so no scene wiring is needed.
using System;
using Carrom.Core;
using Carrom.Game.Play;
using Carrom.Game.Services;
using Carrom.Game.UI;
using UnityEngine;
using UnityEngine.Rendering;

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

        /// <summary>Hook for the online layer to add its screens without App knowing about networking.</summary>
        public static Action<App> OpenOnline;
        public static Action<App> OpenShop;
        public static Action<App> OpenAccount;

        bool _onHome;
        Action _rematch;

        void Awake()
        {
            // Not DontDestroyOnLoad: the board, camera and lights App builds are
            // scene objects, and an App that outlived them would hold destroyed
            // references. A scene load replaces the whole table, App included
            // (Boot creates a new one).
            Instance = this;
            Application.targetFrameRate = 60;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;

            var cam = Camera.main;
            if (cam == null)
            {
                cam = new GameObject("Main Camera").AddComponent<Camera>();
                cam.tag = "MainCamera";
            }
            SetUpLighting();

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
        }

        void Start() => GoHome();

        static int TextureSize()
        {
            var q = Settings.Quality;
            if (q == Quality.Auto) q = SystemInfo.systemMemorySize >= 4000 ? Quality.High : Quality.Medium;
            // A phone shows the board roughly 1000 pixels across, so 1024 is about
            // one texel per pixel; 2048 cost seconds of painting for no visible gain.
            return q == Quality.Low ? 512 : 1024;
        }

        static void SetUpLighting()
        {
            Light sun = null;
            foreach (var l in FindObjectsByType<Light>(FindObjectsSortMode.None))
                if (l.type == LightType.Directional) sun = l;
            if (sun == null) sun = new GameObject("Sun").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.transform.rotation = Quaternion.Euler(58f, -32f, 0f);
            sun.intensity = 1.15f;
            sun.color = new Color(1f, 0.95f, 0.86f);
            sun.shadows = Settings.Quality == Quality.Low ? LightShadows.None : LightShadows.Soft;
            sun.shadowStrength = 0.7f;

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.62f, 0.56f, 0.5f);
            RenderSettings.ambientEquatorColor = new Color(0.4f, 0.32f, 0.25f);
            RenderSettings.ambientGroundColor = new Color(0.14f, 0.1f, 0.07f);

            // A warm lamp over the table for the highlights on lacquer and acrylic.
            var lamp = new GameObject("Lamp").AddComponent<Light>();
            lamp.type = LightType.Point;
            lamp.transform.position = new Vector3(0.1f, 0.85f, -0.25f);
            lamp.range = 2.2f;
            lamp.intensity = 0.45f;
            lamp.color = new Color(1f, 0.86f, 0.66f);
            lamp.shadows = LightShadows.None;
        }

        public void GoHome()
        {
            Match.End();
            _onHome = true;
            Rig.TopDown = false;
            Rig.FaceSeat(0);
            Board.ShowState(new GameState(new GameConfig(Mode.Freestyle, 2)));
            Ui.Show(Screens.Home(
                () => ShowSetup(vsComputer: true),
                () => ShowSetup(vsComputer: false),
                () => { if (OpenOnline != null) OpenOnline(this); else Ui.Toast("Online play is coming soon"); },
                () => { if (OpenShop != null) OpenShop(this); else Ui.Toast("The shop is coming soon"); },
                () => Ui.Show(Screens.SettingsScreen(GoHome, null, OpenAccount == null ? null : (Action)(() => OpenAccount(this))))));
        }

        void ShowSetup(bool vsComputer)
        {
            Ui.Show(Screens.Setup(vsComputer, choice =>
            {
                var config = new GameConfig(choice.Mode, choice.Players);
                void Play() => StartSession(new LocalSession(config, Screens.Seats(choice, vsComputer)));
                _rematch = Play;
                Play();
            }, GoHome));
        }

        /// <summary>Start any match: local, against the computer, or online.</summary>
        public void StartSession(IMatchSession session, Action rematch = null)
        {
            Debug.Log($"[carrom] session started: {session.GetType().Name}, {session.Seats.Length} seats, viewer {session.Viewer}");
            _onHome = false;
            Ui.Hud.OnRematch = rematch ?? _rematch;
            Match.Begin(session);
            Ui.Show(Ui.Hud.Screen);
        }
    }
}
