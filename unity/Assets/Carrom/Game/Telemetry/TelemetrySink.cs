// Where telemetry goes. Anywhere but an Android or iPhone player (the editor,
// the compile harness, the tests) nothing is installed and every call stops at
// Telemetry.Active; on Android the sink is AndroidTelemetrySink and on the
// iPhone IosTelemetrySink, each handing the Firebase SDKs one JSON batch per
// frame (TelemetryBatch).
//
// Pure managed code with no Unity API: the net check compiles it with the
// online layer that reports through it.
using System.Collections.Generic;

namespace Carrom.Game
{
    /// <summary>One frame of a managed stack, as Crashlytics shows it.</summary>
    public readonly struct ManagedFrame
    {
        public readonly string Type;
        public readonly string Method;
        /// <summary>Null when the runtime did not say (IL2CPP release builds rarely do).</summary>
        public readonly string File;
        public readonly int Line;

        public ManagedFrame(string type, string method, string file = null, int line = 0)
        {
            Type = type;
            Method = method;
            File = file;
            Line = line;
        }

        public override string ToString() => File == null ? $"{Type}.{Method}" : $"{Type}.{Method} ({File}:{Line})";
    }

    /// <summary>A non-fatal for Crashlytics: an exception, or a failure the game noticed on its own.</summary>
    public sealed class NonFatalReport
    {
        /// <summary>The exception's type ("System.NullReferenceException"), or the failure's name ("Desync").</summary>
        public string Type;
        /// <summary>Scrubbed of tokens and cut short.</summary>
        public string Message;
        public IReadOnlyList<ManagedFrame> Frames;
        /// <summary>This report's own custom keys (where, screen…), on top of the session's.</summary>
        public IReadOnlyDictionary<string, string> Keys;
        /// <summary>What makes two reports the same: the type, where, and the first app frames.</summary>
        public string Signature;
    }

    public interface ITelemetrySink
    {
        /// <summary>What may be sent, and as whom; null <paramref name="userId"/> clears it.</summary>
        void Configure(bool analytics, bool crashes, string userId);
        /// <summary>Values are string, long or double (Analytics converts everything else).</summary>
        void Event(string name, IReadOnlyList<KeyValuePair<string, object>> parameters);
        void UserProperty(string name, string value);
        /// <summary>A Crashlytics custom key, kept for every later report of the session.</summary>
        void Key(string key, string value);
        /// <summary>A Crashlytics breadcrumb.</summary>
        void Log(string line);
        void NonFatal(NonFatalReport report);
        /// <summary>The end of one drain; a sink that batches sends here.</summary>
        void Flush();
    }

    /// <summary>
    /// A sink that can send one report at once from any thread: the watchdog's, whose main
    /// thread is stuck, and a dying thread's. Everything else waits for the main thread.
    /// </summary>
    public interface IDirectTelemetrySink
    {
        void SendNow(NonFatalReport report);
    }

    public sealed class NullTelemetrySink : ITelemetrySink
    {
        public static readonly NullTelemetrySink Instance = new NullTelemetrySink();

        public void Configure(bool analytics, bool crashes, string userId) { }
        public void Event(string name, IReadOnlyList<KeyValuePair<string, object>> parameters) { }
        public void UserProperty(string name, string value) { }
        public void Key(string key, string value) { }
        public void Log(string line) { }
        public void NonFatal(NonFatalReport report) { }
        public void Flush() { }
    }
}
