// Store art rendered from the real game (owner: "give more importance to store listing
// and app icon"): a close-up of the board for the app icon, and a wide board shot for
// the feature graphic. tools/make_store_art.py composes the final PNGs from these.
using System.Collections;
using System.IO;
using Carrom.Core;
using Carrom.Game;
using Carrom.Game.Play;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Carrom.Play.Tests
{
    public class CaptureMarketing
    {
        static string OutDir => Path.GetFullPath(Path.Combine(Application.dataPath, "../../build/store"));

        [UnityTest, Category("Capture"), Timeout(1800000)]
        public IEnumerator CaptureStoreArt()
        {
            Directory.CreateDirectory(OutDir);
            SceneManager.LoadScene("Main");
            for (int i = 0; i < 5; i++) yield return null;
            var app = Object.FindAnyObjectByType<App>();
            float waited = 0;
            while (!app.Board.TexturesReady && waited < 600f)
            {
                waited += Time.unscaledDeltaTime;
                yield return null;
            }
            Assert.That(app.Board.TexturesReady, Is.True, "painted textures arrive");

            // A hero arrangement: the queen near the centre, coins around it, the striker coming in.
            var state = new GameState(new GameConfig(Mode.Freestyle, 2));
            for (int id = 1; id < Layout.BodyCount; id++) state.Pieces[id].OnBoard = false;
            void Put(int id, double xMm, double yMm)
            {
                state.Pieces[id].X = (long)(xMm * Fixed.UnitsPerMm);
                state.Pieces[id].Y = (long)(yMm * Fixed.UnitsPerMm);
                state.Pieces[id].OnBoard = true;
            }
            Put(Layout.Queen, 0, 0);
            Put(1, -33, 4); Put(2, 18, 29); Put(3, 22, -27);
            Put(10, 34, 2); Put(11, -16, 30); Put(12, -19, -28);
            app.Board.ShowState(state);
            app.Board.ShowStriker(new V2((long)(46 * Fixed.UnitsPerMm), (long)(-58 * Fixed.UnitsPerMm)), true);

            // The rig keeps framing and lighting as the game has them; a big square render is
            // cropped into the icon and the feature graphic by tools/make_store_art.py.
            int mobile = System.Array.IndexOf(QualitySettings.names, "Mobile");
            if (mobile >= 0) QualitySettings.SetQualityLevel(mobile, true);
            yield return Shoot(app, app.Rig.Camera, "board-raw.png", 3000, 3000);
        }

        static IEnumerator Shoot(App app, Camera cam, string name, int w, int h)
        {
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.DefaultHDR) { antiAliasing = 4 };
            cam.targetTexture = rt;
            app.Ui.Panel.targetTexture = new RenderTexture(16, 16, 0);
            for (int i = 0; i < 10; i++) yield return null;
            var prev = RenderTexture.active;
            // An anti-aliased HDR target is resolved into an sRGB one first, as the screen shows it.
            var ldr = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(rt, ldr);
            RenderTexture.active = ldr;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(ldr);
            var px = tex.GetPixels32();
            for (int i = 0; i < px.Length; i++) px[i].a = 255;
            tex.SetPixels32(px);
            File.WriteAllBytes(Path.Combine(OutDir, name), tex.EncodeToPNG());
            Object.Destroy(tex);
            cam.targetTexture = null;
            rt.Release();
        }
    }
}
