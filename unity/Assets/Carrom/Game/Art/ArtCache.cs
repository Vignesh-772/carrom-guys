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
// imported texture (the maple veneer) is copied out first, and finished
// pixels — mip chain included — are uploaded in TryGet. The upload drops the
// CPU copy (the GPU texture is all that is kept), and the veneer's pixels are
// let go once the board they were for is painted.
//
// The veneer ships uncompressed (ArtImportRules), so reading it is one copy
// of its bytes on the main thread; turning them into pixels is the painter's
// job. Shipped as ASTC, the engine decoded all four million texels on the
// main thread at every launch, behind a blank screen on a slow phone.
//
// Two queues: small jobs that something is waiting on (the launch's sprites,
// the arena, a theme's rail and caps) go before the big ones (boards, coins),
// so a slow phone never shows a flat stand-in for a part that takes a moment
// while a board it cannot see yet takes many seconds.
using System;
using System.Collections;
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
            /// <summary>Work that is not a set of maps (the arena's half floats, the launch's sprites): handed back as it is.</summary>
            public Func<object> Work;
            public object Output;
            public Exception Error;
            public long Milliseconds;
            public volatile bool Done;
        }

        static readonly Dictionary<string, Job> Pending = new Dictionary<string, Job>();
        static readonly Dictionary<string, Maps> Ready = new Dictionary<string, Maps>();
        /// <summary>When each ready result was last asked for (a counter, not a clock), for <see cref="Trim"/>.</summary>
        static readonly Dictionary<string, long> LastUse = new Dictionary<string, long>();
        static long _uses;
        static readonly Queue<Job> Queue = new Queue<Job>(), Urgent = new Queue<Job>();
        static readonly object Lock = new object();
        static readonly AutoResetEvent Wake = new AutoResetEvent(false);
        static Thread _thread;
        static volatile Pixels _maple;
        /// <summary>The veneer as read, before the painter turns it into pixels.</summary>
        static volatile MapleBytes _mapleBytes;

        public const string MapleResource = "Carrom/Art/Wood/white_maple_veneer_diff_2k";

        /// <summary>
        /// Queue a paint job unless <paramref name="key"/> is painted or painting. An
        /// <paramref name="urgent"/> job goes before every ordinary one still waiting. Main thread.
        /// </summary>
        public static void Request(string key, Func<PaintedMaps> paint, bool urgent = false)
        {
            if (Ready.ContainsKey(key) || Pending.ContainsKey(key)) return;
            Enqueue(new Job { Key = key, Paint = paint }, urgent);
        }

        /// <summary>Painted, or being painted: a request for <paramref name="key"/> would add nothing.</summary>
        public static bool Known(string key) => Ready.ContainsKey(key) || Pending.ContainsKey(key);

        /// <summary>
        /// Queue <paramref name="work"/> (pure managed code) for the painter unless
        /// <paramref name="key"/> is already waiting; <see cref="TryTakeWork"/> hands back what
        /// it returns, once. Nothing is cached. Main thread.
        /// </summary>
        public static void RequestWork(string key, Func<object> work, bool urgent = true)
        {
            if (Pending.ContainsKey(key)) return;
            Enqueue(new Job { Key = key, Work = work }, urgent);
        }

        /// <summary>
        /// True once the work queued as <paramref name="key"/> has finished (or was never
        /// queued), with what it returned: null if it failed. Main thread.
        /// </summary>
        public static bool TryTakeWork(string key, out object output)
        {
            output = null;
            if (!Pending.TryGetValue(key, out var job)) return true;
            if (!job.Done) return false;
            Pending.Remove(key);
            if (job.Error != null) UnityEngine.Debug.LogWarning($"[carrom] painting {key} failed: {job.Error.Message}");
            else output = job.Output;
            return true;
        }

        static void Enqueue(Job job, bool urgent)
        {
            Pending[job.Key] = job;
            lock (Lock) (urgent ? Urgent : Queue).Enqueue(job);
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
                {
                    if (Urgent.Count > 0) job = Urgent.Dequeue();
                    else if (Queue.Count > 0) job = Queue.Dequeue();
                }
                if (job == null)
                {
                    Wake.WaitOne();
                    continue;
                }
                var clock = Stopwatch.StartNew();
                try
                {
                    if (job.Work != null)
                    {
                        job.Output = job.Work();
                    }
                    else
                    {
                        var maps = job.Paint();
                        maps.Albedo?.BuildMips();
                        maps.Normal?.BuildMips();
                        maps.Gloss?.BuildMips();
                        job.Result = maps;
                    }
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
            if (!Pending.TryGetValue(key, out var job) || !job.Done || job.Work != null) return false;
            Pending.Remove(key);
            if (job.Error != null)
            {
                UnityEngine.Debug.LogWarning($"[carrom] painting {key} failed; keeping flat colours: {job.Error.Message}");
                // The painter's thread had the whole stack; the warning keeps only the message.
                Crash.Report(job.Error, "art.paint", ("key", key), ("paint_ms", job.Milliseconds));
                GameEvents.ArtPainted(key, job.Milliseconds, 0, ok: false);
                Ready[key] = maps = null;
                return true;
            }
            var upload = Stopwatch.StartNew();
            maps = new Maps
            {
                Albedo = Upload(job.Result.Albedo, key + "/albedo"),
                Normal = Upload(job.Result.Normal, key + "/normal"),
                Gloss = Upload(job.Result.Gloss, key + "/gloss"),
            };
            Ready[key] = maps;
            LastUse[key] = ++_uses;
            UnityEngine.Debug.Log($"[carrom] painted {key} in {job.Milliseconds} ms");
            GameEvents.ArtPainted(key, job.Milliseconds, upload.Elapsed.TotalMilliseconds, ok: true);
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

        /// <summary>Let go of the veneer's pixels; the next board reads them again (a copy, no decode).</summary>
        public static void ForgetMaple()
        {
            _maple = null;
            _mapleBytes = null;
        }

        /// <summary>The veneer has been read and not let go since.</summary>
        public static bool MapleRead => _maple != null || _mapleBytes != null;

        static Texture2D Upload(Pixels px, string name)
        {
            if (px == null) return null;
            var tex = px.ToTexture(name);
            // Scene loads unload unused assets; these are ours for the whole run.
            tex.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return tex;
        }

        /// <summary>
        /// The maple veneer's colour for the painter: a function the painter thread calls for
        /// its pixels (null if the texture is missing: the painter then falls back to procedural
        /// wood). Reads the veneer now, on the main thread, unless <see cref="ReadMapleAsync"/>
        /// already has.
        /// </summary>
        public static Func<Pixels> Maple()
        {
            if (!MapleRead) Adopt(Resources.Load<Texture2D>(MapleResource));
            var ready = _maple;
            if (ready != null) return () => ready;
            var bytes = _mapleBytes;
            if (bytes == null) return () => null;
            // On the painter's thread: four million texels is a moment there, not a dropped frame here.
            return () =>
            {
                var px = _maple ?? bytes.ToPixels();
                // Kept for the next board unless it was let go meanwhile.
                if (_mapleBytes == bytes) _maple = px;
                return px;
            };
        }

        /// <summary>
        /// Read the veneer without stopping the main thread to load it: a coroutine for a
        /// MonoBehaviour to run before asking for <see cref="Maple"/>.
        /// </summary>
        public static IEnumerator ReadMapleAsync()
        {
            if (MapleRead) yield break;
            var request = Resources.LoadAsync<Texture2D>(MapleResource);
            yield return request;
            if (MapleRead)
            {
                // Read meanwhile (another board asked at once).
                if (request.asset != null) Resources.UnloadAsset(request.asset);
                yield break;
            }
            Adopt(request.asset as Texture2D);
        }

        /// <summary>Copy the veneer out of <paramref name="tex"/> and unload it. Main thread.</summary>
        static void Adopt(Texture2D tex)
        {
            if (tex == null) return;
            var clock = Stopwatch.StartNew();
            int w = tex.width, h = tex.height;
            var format = tex.format;
            try
            {
                if (w != h) return;
                // Uncompressed and readable, as imported: one copy of the bytes, nothing decoded.
                int stride = format == TextureFormat.RGB24 ? 3 : format == TextureFormat.RGBA32 ? 4 : 0;
                if (tex.isReadable && stride > 0)
                {
                    var raw = tex.GetPixelData<byte>(0);
                    if (raw.Length == w * h * stride)
                    {
                        _mapleBytes = new MapleBytes(w, stride, raw.ToArray());
                        return;
                    }
                }
                // Anything else (an older import) is decoded here, as it always was.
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
                if (data != null) _maple = new Pixels(w, data);
            }
            finally
            {
                // Only the pixels are needed from here on; the texture itself is never drawn.
                Resources.UnloadAsset(tex);
                UnityEngine.Debug.Log($"[carrom] maple read in {clock.ElapsedMilliseconds} ms ({format}, {w}x{h})");
            }
        }

        /// <summary>The veneer's texels as imported (RGB24 or RGBA32), bottom row first. Any thread.</summary>
        sealed class MapleBytes
        {
            readonly int _size, _stride;
            readonly byte[] _bytes;

            public MapleBytes(int size, int stride, byte[] bytes)
            {
                _size = size;
                _stride = stride;
                _bytes = bytes;
            }

            public Pixels ToPixels() => new Pixels(_size, Expand(_bytes, _size * _size, _stride));
        }

        /// <summary>Tightly packed RGB24 (<paramref name="stride"/> 3) or RGBA32 (4) bytes as opaque Color32 texels. Any thread.</summary>
        public static Color32[] Expand(byte[] bytes, int count, int stride)
        {
            var data = new Color32[count];
            for (int i = 0, b = 0; i < count; i++, b += stride)
                data[i] = new Color32(bytes[b], bytes[b + 1], bytes[b + 2], 255);
            return data;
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
                Crash.Report(e, "art.maple", ("format", src.format.ToString()), ("gfx_api", SystemInfo.graphicsDeviceType.ToString()));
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
