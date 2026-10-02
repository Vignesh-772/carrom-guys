// Renders the interface to PNGs in build/screens (ui-*.png): the lobby, the
// setup sheet, the game HUD against a career opponent, the match result, the
// Journey stage-complete result and a reward popup. This is how the look of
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

            // 5. A Journey stage cleared with three stars.
            app.GoHome();
            yield return Wait(0.3f);
            var grants = new List<Grant>
            {
                new Grant { Source = "stage", Title = "Stage 2-8 cleared", Reward = new Reward { Coins = 30, Xp = 120 } },
            };
            ResultScreen.Show(app.Ui, new GameOverInfo { StageId = "2-8", Stars = 3, Winners = new[] { 0 }, ContinueLabel = "Next stage" },
                session, grants, () => { }, () => { });
            yield return Wait(2.0f);
            yield return Save("ui-05-stage-complete.png");

            // 6. The daily reward claimed from the lobby.
            app.GoHome();
            yield return Wait(0.6f);
            var progress = Progress.Service;
            if (progress != null && progress.Daily.ClaimableNow)
            {
                progress.ClaimDaily(g => RewardPopup.Show(app.Ui, g), _ => { });
                yield return Wait(1.6f);
                yield return Save("ui-06-reward.png");
            }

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
            for (int i = 0; i < a.Length; i++)
            {
                float alpha = b[i].a / 255f;
                a[i] = new Color32(
                    (byte)(a[i].r + (b[i].r - a[i].r) * alpha),
                    (byte)(a[i].g + (b[i].g - a[i].g) * alpha),
                    (byte)(a[i].b + (b[i].b - a[i].b) * alpha),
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
