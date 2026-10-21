// Starting an Awaitable without waiting for it. "_ = Foo()" loses whatever Foo
// throws: Unity's Awaitable keeps the exception until somebody awaits it, and
// nobody does, so it never reaches the log, the log hook or Crashlytics, and a
// button that failed just looks dead. Foo().Forget("where") awaits it once,
// logs the exception, and reports it as a non-fatal (once: the log hook is
// told to skip the line). Awaiting it also hands the Awaitable back to Unity's
// pool, which the discard never did.
using System;
using UnityEngine;

namespace Carrom.Game
{
    public static class AwaitableExtensions
    {
        /// <summary>Runs on without waiting; a failure is logged and reported as <paramref name="where"/>.</summary>
        public static async void Forget(this Awaitable awaitable, string where)
        {
            if (awaitable == null) return;
            try
            {
                await awaitable;
            }
            catch (OperationCanceledException)
            {
                // Cancelled on purpose: nothing went wrong.
            }
            catch (Exception e)
            {
                Failed(e, where);
            }
        }

        /// <summary>The same for an Awaitable with a result nobody needs.</summary>
        public static async void Forget<T>(this Awaitable<T> awaitable, string where)
        {
            if (awaitable == null) return;
            try
            {
                await awaitable;
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception e)
            {
                Failed(e, where);
            }
        }

        static void Failed(Exception e, string where)
        {
            try
            {
                Crash.Report(e, where);
                Crash.Quietly(() => Debug.LogException(e));
            }
            catch (Exception)
            {
                // The log itself failed; there is nobody left to tell.
            }
        }
    }
}
