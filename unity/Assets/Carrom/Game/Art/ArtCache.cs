// Paints the game's textures once per process, on one dedicated thread.
//
// Two lessons from the first run in Unity: painting six 2048² textures as
// parallel thread-pool tasks occupied every worker, so the computer's shot
// planning (also a pool task) queued behind the paint and nobody moved; and
// every new App repainted from scratch. Painting now happens sequentially on
// its own thread — leaving the pool to the AI — and the finished textures
// are kept for the rest of the process.
using System;
using System.Diagnostics;
using System.Threading;
using UnityEngine;

namespace Carrom.Game.Art
{
    public static class ArtCache
    {
        public sealed class Set
        {
            public Texture2D Surface, Frame, White, Black, Queen, Striker;
        }

        sealed class Pending
        {
            public Pixels Surface, Frame, White, Black, Queen, Striker;
            public long Milliseconds;
            public Exception Error;
            public volatile bool Done;
        }

        static Pending _pending;
        static int _pendingSize;
        static Set _ready;
        static int _readySize;

        /// <summary>Start painting at <paramref name="size"/> if nothing is painted or painting at that size.</summary>
        public static void Request(int size)
        {
            if ((_ready != null && _readySize == size) || (_pending != null && _pendingSize == size)) return;
            var job = new Pending();
            _pending = job;
            _pendingSize = size;
            var thread = new Thread(() =>
            {
                var clock = Stopwatch.StartNew();
                try
                {
                    job.Surface = ProceduralTextures.BoardSurface(size, ProceduralTextures.Birch);
                    job.Frame = ProceduralTextures.Wood(Math.Max(256, size / 2), ProceduralTextures.Rosewood);
                    job.White = ProceduralTextures.CoinTop(128, new Color32(236, 228, 206, 255), new Color32(196, 176, 140, 255), 3);
                    job.Black = ProceduralTextures.CoinTop(128, new Color32(34, 30, 28, 255), new Color32(92, 78, 64, 255), 5);
                    job.Queen = ProceduralTextures.CoinTop(128, new Color32(196, 26, 36, 255), new Color32(120, 12, 20, 255), 9);
                    job.Striker = ProceduralTextures.StrikerTop(256, new Color32(244, 242, 236, 255), new Color32(30, 90, 170, 255), new Color32(214, 160, 40, 255));
                }
                catch (Exception e)
                {
                    job.Error = e;
                }
                job.Milliseconds = clock.ElapsedMilliseconds;
                job.Done = true;
            })
            {
                IsBackground = true,
                Name = "Carrom texture painter",
                Priority = System.Threading.ThreadPriority.BelowNormal,
            };
            thread.Start();
        }

        /// <summary>The painted textures, once ready. Main thread only (it creates GPU textures).</summary>
        public static bool TryGet(int size, out Set set)
        {
            if (_ready != null && _readySize == size)
            {
                set = _ready;
                return true;
            }
            set = null;
            var job = _pending;
            if (job == null || _pendingSize != size || !job.Done) return false;
            _pending = null;
            if (job.Error != null)
            {
                UnityEngine.Debug.LogWarning($"[carrom] texture painting failed; keeping flat colours: {job.Error.Message}");
                return false;
            }
            _ready = new Set
            {
                Surface = Keep(job.Surface.ToTexture("BoardSurface")),
                Frame = Keep(job.Frame.ToTexture("Rosewood")),
                White = Keep(job.White.ToTexture("WhiteCoin")),
                Black = Keep(job.Black.ToTexture("BlackCoin")),
                Queen = Keep(job.Queen.ToTexture("Queen")),
                Striker = Keep(job.Striker.ToTexture("Striker")),
            };
            _ready.Frame.wrapMode = TextureWrapMode.Repeat;
            _readySize = size;
            UnityEngine.Debug.Log($"[carrom] textures painted at {size}px in {job.Milliseconds} ms");
            set = _ready;
            return true;
        }

        /// <summary>Scene loads unload unused assets; these are ours for the whole run.</summary>
        static Texture2D Keep(Texture2D t)
        {
            t.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return t;
        }
    }
}
