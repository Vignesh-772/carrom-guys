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
            // A 3000 px render shows the board far larger than any phone does: ask for the big
            // board outright (play paints it at the size the screen shows it).
            app.Board.PaintBoardAt(4096);
            float waited = 0;
            while (!app.Board.TexturesReady && waited < 600f)
            {
                waited += Time.unscaledDeltaTime;
                yield return null;
            }
            Assert.That(app.Board.TexturesReady, Is.True, "painted textures arrive");

            // The real opening formation at the centre of the board, the striker straight
            // below it: a symmetric picture, so the icon's four arrows show alike.
            var state = new GameState(new GameConfig(Mode.Freestyle, 2));
            app.Board.ShowState(state);
            app.Board.ShowStriker(new V2(0, (long)(-118 * Fixed.UnitsPerMm)), true);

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
