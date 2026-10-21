// Paints the game's textures on one dedicated thread and keeps them for the
// rest of the process.
//
// Two lessons from the first run in Unity: painting large textures as
// parallel thread-pool tasks occupied every worker, so the computer's shot
// planning (also a pool task) queued behind the paint and nobody moved; and
// every new App repainted from scratch. So jobs run one after another on
// their own thread — leaving the pool to the AI — keyed by what they paint
// (a board theme at a size, a coin set, a striker skin), and finished
// textures are cached by that key.
//
// Unity APIs stay on the main thread: anything the painter needs from an
// imported texture (the maple veneer) is copied to plain pixels first, and
// finished pixels — mip chain included — are uploaded in TryGet. The upload
// drops the CPU copy (the GPU texture is all that is kept); on Low the
// veneer's pixels are let go too, once the board they were for is painted.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Carrom.Game.Art
{
    public static class ArtCache
    {
        public sealed class Maps
        {
            public Texture2D Albedo, Normal, Gloss;
        }

        sealed class Job
        {
            public string Key;
            public Func<PaintedMaps> Paint;
            public PaintedMaps Result;
            public Exception Error;
            public long Milliseconds;
            public volatile bool Done;
        }

        static readonly Dictionary<string, Job> Pending = new Dictionary<string, Job>();
        static readonly Dictionary<string, Maps> Ready = new Dictionary<string, Maps>();
        /// <summary>When each ready result was last asked for (a counter, not a clock), for <see cref="Trim"/>.</summary>
        static readonly Dictionary<string, long> LastUse = new Dictionary<string, long>();
        static long _uses;
        static readonly Queue<Job> Queue = new Queue<Job>();
        static readonly object Lock = new object();
        static readonly AutoResetEvent Wake = new AutoResetEvent(false);
        static Thread _thread;
        static Pixels _maple;

        public const string MapleResource = "Carrom/Art/Wood/white_maple_veneer_diff_2k";

        /// <summary>Queue a paint job unless <paramref name="key"/> is painted or painting. Main thread.</summary>
        public static void Request(string key, Func<PaintedMaps> paint)
        {
            if (Ready.ContainsKey(key) || Pending.ContainsKey(key)) return;
            var job = new Job { Key = key, Paint = paint };
            Pending[key] = job;
            lock (Lock) Queue.Enqueue(job);
            if (_thread == null)
            {
                _thread = new Thread(Run)
                {
                    IsBackground = true,
                    Name = "Carrom texture painter",
                    Priority = System.Threading.ThreadPriority.BelowNormal,
                };
                _thread.Start();
            }
            Wake.Set();
        }

        static void Run()
        {
            while (true)
            {
                Job job = null;
                lock (Lock)
                    if (Queue.Count > 0) job = Queue.Dequeue();
                if (job == null)
                {
                    Wake.WaitOne();
                    continue;
                }
                var clock = Stopwatch.StartNew();
                try
                {
                    var maps = job.Paint();
                    maps.Albedo?.BuildMips();
                    maps.Normal?.BuildMips();
                    maps.Gloss?.BuildMips();
                    job.Result = maps;
                }
                catch (Exception e)
                {
                    job.Error = e;
                }
                job.Milliseconds = clock.ElapsedMilliseconds;
                job.Done = true;
            }
        }

        /// <summary>
        /// True once the job for <paramref name="key"/> has finished. A job
        /// that failed is finished too, with null maps: the caller keeps its
        /// flat colours rather than waiting for ever. Main thread only (it
        /// creates GPU textures).
        /// </summary>
        public static bool TryGet(string key, out Maps maps)
        {
            if (Ready.TryGetValue(key, out maps))
            {
                LastUse[key] = ++_uses;
                return true;
            }
            if (!Pending.TryGetValue(key, out var job) || !job.Done) return false;
            Pending.Remove(key);
            if (job.Error != null)
            {
                UnityEngine.Debug.LogWarning($"[carrom] painting {key} failed; keeping flat colours: {job.Error.Message}");
                Ready[key] = maps = null;
                return true;
            }
            maps = new Maps
            {
                Albedo = Upload(job.Result.Albedo, key + "/albedo"),
                Normal = Upload(job.Result.Normal, key + "/normal"),
                Gloss = Upload(job.Result.Gloss, key + "/gloss"),
            };
            Ready[key] = maps;
            LastUse[key] = ++_uses;
            UnityEngine.Debug.Log($"[carrom] painted {key} in {job.Milliseconds} ms");
            return true;
        }

        /// <summary>Forget a cached result and free its textures (the board of a theme no longer shown).</summary>
        public static void Release(string key)
        {
            if (!Ready.TryGetValue(key, out var maps)) return;
            Ready.Remove(key);
            LastUse.Remove(key);
            if (maps == null) return;
            if (maps.Albedo != null) Object.Destroy(maps.Albedo);
            if (maps.Normal != null) Object.Destroy(maps.Normal);
            if (maps.Gloss != null) Object.Destroy(maps.Gloss);
        }

        /// <summary>Release every cached result whose key starts with <paramref name="prefix"/>, except those in <paramref name="keep"/>.</summary>
        public static void ReleaseAll(string prefix, params string[] keep)
        {
            var drop = new List<string>();
            foreach (var k in Ready.Keys)
                if (k.StartsWith(prefix, StringComparison.Ordinal) && Array.IndexOf(keep, k) < 0) drop.Add(k);
            foreach (var k in drop) Release(k);
        }

        /// <summary>
        /// Keep only the <paramref name="keep"/> results whose key starts with
        /// <paramref name="prefix"/> that were asked for most recently; release the rest
        /// (an opponent's striker from three matches ago).
        /// </summary>
        public static void Trim(string prefix, int keep)
        {
            var keys = new List<string>();
            foreach (var k in Ready.Keys)
                if (k.StartsWith(prefix, StringComparison.Ordinal)) keys.Add(k);
            if (keys.Count <= keep) return;
            keys.Sort((a, b) => (LastUse.TryGetValue(b, out var ub) ? ub : 0).CompareTo(LastUse.TryGetValue(a, out var ua) ? ua : 0));
            for (int i = keep; i < keys.Count; i++) Release(keys[i]);
        }

        /// <summary>Let go of the veneer's pixels; the next board asks for them again.</summary>
        public static void ForgetMaple() => _maple = null;

        static Texture2D Upload(Pixels px, string name)
        {
            if (px == null) return null;
            var tex = px.ToTexture(name);
            // Scene loads unload unused assets; these are ours for the whole run.
            tex.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return tex;
        }

        /// <summary>
        /// The maple veneer's colour as plain pixels for the painter, read
        /// once. Main thread. Null if the texture is missing (the painter then
        /// falls back to procedural wood).
        /// </summary>
        public static Pixels Maple()
        {
            if (_maple != null) return _maple;
            var tex = Resources.Load<Texture2D>(MapleResource);
            if (tex == null) return null;
            int w = tex.width, h = tex.height;
            Color32[] data = null;
            try
            {
                if (tex.isReadable) data = tex.GetPixels32();
            }
            catch (Exception)
            {
                data = null;
            }
            if (data == null || data.Length != w * h) data = ReadThroughGpu(tex);
            // Only the pixels are needed from here on; the texture itself is never drawn.
            Resources.UnloadAsset(tex);
            if (data == null || w != h) return null;
            return _maple = new Pixels(w, data);
        }

        /// <summary>For formats the CPU cannot decode: draw it into a render texture and read that back.</summary>
        static Color32[] ReadThroughGpu(Texture2D src)
        {
            var rt = RenderTexture.GetTemporary(src.width, src.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var previous = RenderTexture.active;
            try
            {
                Graphics.Blit(src, rt);
                RenderTexture.active = rt;
                var tmp = new Texture2D(src.width, src.height, TextureFormat.RGBA32, false, false);
                tmp.ReadPixels(new Rect(0, 0, src.width, src.height), 0, 0);
                tmp.Apply(false);
                var data = tmp.GetPixels32();
                Object.Destroy(tmp);
                return data;
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning($"[carrom] could not read the maple veneer: {e.Message}");
                return null;
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(rt);
            }
        }
    }
}
