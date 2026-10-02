// Renders the interface to PNGs in build/screens (ui-*.png): the lobby, the
// setup sheet, the game HUD against a career opponent, the match result, a
// Journey stage under way and cleared, a reward popup, a four-player HUD and
// a defeat. This is how the look of
// the interface is reviewed without a person at the editor. Scenes are staged
// with the dev career and progression services (UI/Dev), which install
// themselves when no real service is registered.
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Carrom.Core;
using Carrom.Game;
using Carrom.Game.Play;
using Carrom.Game.Progression;
using Carrom.Game.Services;
using Carrom.Game.UI;
using Carrom.Game.UI.Dev;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Carrom.Play.Tests
{
    public class CaptureInterface
    {
        const int Width = 1080, Height = 2400; // a 20:9 phone

        static string OutDir => Path.GetFullPath(Path.Combine(Application.dataPath, "../../build/screens"));

        RenderTexture _world, _ui;

        [UnityTest, Category("Capture")]
        public IEnumerator CaptureTheInterface()
        {
            Directory.CreateDirectory(OutDir);
            string savedName = Settings.PlayerName;
            Settings.PlayerName = "Arjun";
            SceneManager.LoadScene("Main");
            for (int i = 0; i < 5; i++) yield return null;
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

            // 6. The same stage cleared with three stars, over the board.
            var grants = new List<Grant>
            {
                new Grant { Source = "stage", Title = "Stage 2-8 cleared", Reward = new Reward { Coins = 30, Xp = 120 } },
            };
            ResultScreen.Show(app.Ui, new GameOverInfo { StageId = "2-8", Stars = 3, Winners = new[] { 0 }, ContinueLabel = "Next stage" },
                stage, grants, () => { }, () => { });
            yield return Wait(2.0f);
            yield return Save("ui-06-stage-complete.png");

            // 7. The daily reward claimed from the lobby.
            app.GoHome();
            yield return Wait(0.6f);
            var progress = Progress.Service;
            if (progress != null && progress.Daily.ClaimableNow)
            {
                progress.ClaimDaily(g => RewardPopup.Show(app.Ui, g), _ => { });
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
                new SeatInfo { Name = "Nisha", Kind = SeatKind.Computer, Level = 4, Style = "steady", CharacterId = "nisha" },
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
            return new DevChallenge(new LocalSession(new GameConfig(Mode.Freestyle, 2), seats), "2-8", brief, 5, new[] { 2, 3, 5 }, "0 / 1 black");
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
            public void SubmitShot(ShotInput shot) => _inner.SubmitShot(shot);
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
