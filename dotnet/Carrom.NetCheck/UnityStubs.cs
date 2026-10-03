// The few UnityEngine types the progression code touches, so the game's own
// ProgressApi, ProgressSnapshot and ProgressionService compile and run here
// unchanged. Awaitable is a Task underneath: its continuations follow the
// SynchronizationContext, which MainThread makes single-threaded, as Unity's
// main thread is. Nothing else of Unity's is pretended.
using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

namespace UnityEngine
{
    [AsyncMethodBuilder(typeof(AwaitableBuilder))]
    public class Awaitable
    {
        internal Task Task;
        public TaskAwaiter GetAwaiter() => Task.GetAwaiter();
    }

    [AsyncMethodBuilder(typeof(AwaitableBuilder<>))]
    public class Awaitable<T>
    {
        internal Task<T> Task;
        public TaskAwaiter<T> GetAwaiter() => Task.GetAwaiter();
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

    /// <summary>The console stands in for the Unity log; warnings and exceptions are counted so a check can ask for none.</summary>
    public static class Debug
    {
        public static int Warnings, Errors;

        public static void Log(object message) => Console.WriteLine("  [log] " + message);

        public static void LogWarning(object message)
        {
            Warnings++;
            Console.WriteLine("  [log warn] " + message);
        }

        public static void LogError(object message)
        {
            Errors++;
            Console.WriteLine("  [log error] " + message);
        }

        public static void LogException(Exception e)
        {
            Errors++;
            Console.WriteLine("  [log exception] " + e);
        }
    }

    /// <summary>For GameData.FromResources, which the check never calls: it parses the files from disk.</summary>
    public class TextAsset
    {
        public string text;
    }

    public static class Resources
    {
        public static T Load<T>(string path) where T : class => null;
    }
}
