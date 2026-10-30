// The few pieces of UnityEngine (and of the game around it) the account code
// touches, so Session, PlayGamesAccount, AppleAccount and AccountLink run their
// EditMode tests here unchanged. Nothing else of Unity's is pretended.
//  - Awaitable is a Task underneath. With no SynchronizationContext, an awaited
//    source that completes runs its continuation inline, as Unity's Awaitable
//    does on the main thread, which is what the tests' Done() relies on.
//    NextFrameAsync and WaitForSecondsAsync never complete: no frames pass here.
//  - PlayerPrefs is a dictionary for the process.
//  - Debug records every line; VerifyLogs fails a test whose LogAssert.Expect
//    never came true, or that logged an error nobody expected, as Unity's
//    runner does.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

[assembly: VerifyLogs]

namespace UnityEngine
{
    [AsyncMethodBuilder(typeof(AwaitableBuilder))]
    public class Awaitable
    {
        internal Task Task;
        public TaskAwaiter GetAwaiter() => Task.GetAwaiter();

        static readonly TaskCompletionSource<bool> Never = new TaskCompletionSource<bool>();

        public static Awaitable NextFrameAsync(CancellationToken token = default) => new Awaitable { Task = Never.Task };

        public static Awaitable WaitForSecondsAsync(float seconds, CancellationToken token = default)
        {
            var wait = new TaskCompletionSource<bool>();
            token.Register(() => wait.TrySetCanceled());
            return new Awaitable { Task = wait.Task };
        }
    }

    [AsyncMethodBuilder(typeof(AwaitableBuilder<>))]
    public class Awaitable<T>
    {
        internal Task<T> Task;
        public TaskAwaiter<T> GetAwaiter() => Task.GetAwaiter();
    }

    public class AwaitableCompletionSource
    {
        readonly TaskCompletionSource<bool> _source = new TaskCompletionSource<bool>();
        public Awaitable Awaitable => new Awaitable { Task = _source.Task };
        public void SetResult() => _source.SetResult(true);
        public bool TrySetResult() => _source.TrySetResult(true);
        public void SetCanceled() => _source.SetCanceled();
        public bool TrySetCanceled() => _source.TrySetCanceled();
    }

    public class AwaitableCompletionSource<T>
    {
        readonly TaskCompletionSource<T> _source = new TaskCompletionSource<T>();
        public Awaitable<T> Awaitable => new Awaitable<T> { Task = _source.Task };
        public void SetResult(T value) => _source.SetResult(value);
        public bool TrySetResult(T value) => _source.TrySetResult(value);
        public void SetCanceled() => _source.SetCanceled();
        public bool TrySetCanceled() => _source.TrySetCanceled();
    }

    public struct AwaitableBuilder
    {
        AsyncTaskMethodBuilder _inner;

        public static AwaitableBuilder Create() => new AwaitableBuilder { _inner = AsyncTaskMethodBuilder.Create() };
        public Awaitable Task => new Awaitable { Task = _inner.Task };
        public void Start<TMachine>(ref TMachine machine) where TMachine : IAsyncStateMachine => _inner.Start(ref machine);
        public void SetStateMachine(IAsyncStateMachine machine) => _inner.SetStateMachine(machine);
        public void SetResult() => _inner.SetResult();
        public void SetException(Exception e) => _inner.SetException(e);

        public void AwaitOnCompleted<TAwaiter, TMachine>(ref TAwaiter awaiter, ref TMachine machine)
            where TAwaiter : INotifyCompletion where TMachine : IAsyncStateMachine => _inner.AwaitOnCompleted(ref awaiter, ref machine);

        public void AwaitUnsafeOnCompleted<TAwaiter, TMachine>(ref TAwaiter awaiter, ref TMachine machine)
            where TAwaiter : ICriticalNotifyCompletion where TMachine : IAsyncStateMachine => _inner.AwaitUnsafeOnCompleted(ref awaiter, ref machine);
    }

    public struct AwaitableBuilder<T>
    {
        AsyncTaskMethodBuilder<T> _inner;

        public static AwaitableBuilder<T> Create() => new AwaitableBuilder<T> { _inner = AsyncTaskMethodBuilder<T>.Create() };
        public Awaitable<T> Task => new Awaitable<T> { Task = _inner.Task };
        public void Start<TMachine>(ref TMachine machine) where TMachine : IAsyncStateMachine => _inner.Start(ref machine);
        public void SetStateMachine(IAsyncStateMachine machine) => _inner.SetStateMachine(machine);
        public void SetResult(T result) => _inner.SetResult(result);
        public void SetException(Exception e) => _inner.SetException(e);

        public void AwaitOnCompleted<TAwaiter, TMachine>(ref TAwaiter awaiter, ref TMachine machine)
            where TAwaiter : INotifyCompletion where TMachine : IAsyncStateMachine => _inner.AwaitOnCompleted(ref awaiter, ref machine);

        public void AwaitUnsafeOnCompleted<TAwaiter, TMachine>(ref TAwaiter awaiter, ref TMachine machine)
            where TAwaiter : ICriticalNotifyCompletion where TMachine : IAsyncStateMachine => _inner.AwaitUnsafeOnCompleted(ref awaiter, ref machine);
    }

    public enum LogType
    {
        Error,
        Assert,
        Warning,
        Log,
        Exception,
    }

    public static class Debug
    {
        public static readonly List<(LogType Type, string Text)> Logged = new List<(LogType, string)>();
        public static void Log(object message) => Logged.Add((LogType.Log, message?.ToString()));
        public static void LogWarning(object message) => Logged.Add((LogType.Warning, message?.ToString()));
        public static void LogError(object message) => Logged.Add((LogType.Error, message?.ToString()));
        public static void LogException(Exception e) => Logged.Add((LogType.Exception, e?.ToString()));
    }

    public static class PlayerPrefs
    {
        static readonly Dictionary<string, object> Values = new Dictionary<string, object>();
        public static string GetString(string key, string fallback = "") => Values.TryGetValue(key, out var v) && v is string s ? s : fallback;
        public static int GetInt(string key, int fallback = 0) => Values.TryGetValue(key, out var v) && v is int i ? i : fallback;
        public static void SetString(string key, string value) => Values[key] = value;
        public static void SetInt(string key, int value) => Values[key] = value;
        public static void DeleteKey(string key) => Values.Remove(key);
        public static bool HasKey(string key) => Values.ContainsKey(key);
        public static void Save() { }
    }

    public static class Time
    {
        public static float realtimeSinceStartup => Environment.TickCount64 / 1000f;
    }

    public static class SystemInfo
    {
        public const string unsupportedIdentifier = "n/a";
        public static string deviceUniqueIdentifier => "account-tests-device";
    }

    public enum RuntimeInitializeLoadType
    {
        AfterSceneLoad,
        BeforeSceneLoad,
    }

    [AttributeUsage(AttributeTargets.Method)]
    public sealed class RuntimeInitializeOnLoadMethodAttribute : Attribute
    {
        public RuntimeInitializeOnLoadMethodAttribute(RuntimeInitializeLoadType loadType) { }
    }
}

namespace UnityEngine.TestTools
{
    public static class LogAssert
    {
        public static readonly List<(LogType Type, Regex Pattern)> Expected = new List<(LogType, Regex)>();
        public static void Expect(LogType type, Regex message) => Expected.Add((type, message));
        public static void Expect(LogType type, string message) => Expected.Add((type, new Regex("^" + Regex.Escape(message) + "$")));
    }
}

namespace Carrom.Game.Net
{
    /// <summary>The game's transport; every test hands Session its own.</summary>
    public static class Api
    {
        public static UnityEngine.Awaitable<JToken> Send(string method, string path, JObject body, string bearer) =>
            throw new InvalidOperationException("the tests hand Session their own transport");
    }

    /// <summary>The top bar's counts: only Session.Shared publishes, and the tests never use it.</summary>
    public sealed class Economy
    {
        public static void Publish(Wallet wallet) { }
    }
}

namespace Carrom.Game.Services
{
    /// <summary>The equipped look: only Session.Shared adopts it, and the tests never use it.</summary>
    public static class Cosmetics
    {
        public static void Adopt(Carrom.Game.Net.Equipped equipped) { }
        public static void Reset() { }
    }

    /// <summary>Start-up work after the first frame: only PlayGamesAccount.Shared's launch queues any, and the tests never run it.</summary>
    public static class AfterFirstFrame
    {
        public static void Run(string what, Action run) { }
    }
}

namespace Carrom.Game
{
    /// <summary>The game's own analytics need the engine; the account code only reports a sign-in's outcome through them.</summary>
    public static class GameEvents
    {
        public static void SignIn(string method, string flow, string status, string code = null) { }
    }
}

/// <summary>As Unity's test runner: an expected log that never came, or an error nobody expected, fails the test.</summary>
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class VerifyLogsAttribute : Attribute, NUnit.Framework.ITestAction
{
    public NUnit.Framework.ActionTargets Targets => NUnit.Framework.ActionTargets.Test;

    public void BeforeTest(NUnit.Framework.Interfaces.ITest test)
    {
        UnityEngine.Debug.Logged.Clear();
        UnityEngine.TestTools.LogAssert.Expected.Clear();
    }

    public void AfterTest(NUnit.Framework.Interfaces.ITest test)
    {
        var logged = new List<(UnityEngine.LogType Type, string Text)>(UnityEngine.Debug.Logged);
        foreach (var (type, pattern) in UnityEngine.TestTools.LogAssert.Expected)
        {
            int at = logged.FindIndex(l => l.Type == type && pattern.IsMatch(l.Text ?? ""));
            if (at < 0) NUnit.Framework.Assert.Fail($"an expected {type} matching /{pattern}/ was never logged:\n" + string.Join("\n", logged));
            logged.RemoveAt(at);
        }
        foreach (var (type, text) in logged)
            if (type == UnityEngine.LogType.Error) NUnit.Framework.Assert.Fail("an error nobody expected was logged: " + text);
    }
}
