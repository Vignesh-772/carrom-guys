using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// One thread that runs every continuation, as Unity's main thread does. The
/// progression service is main-thread only: its job queue and flags are not
/// locked, so its awaits must all come back to the thread that started them.
/// </summary>
sealed class MainThread : SynchronizationContext
{
    readonly BlockingCollection<(SendOrPostCallback, object)> _queue = new BlockingCollection<(SendOrPostCallback, object)>();

    public override void Post(SendOrPostCallback d, object state)
    {
        try
        {
            _queue.Add((d, state));
        }
        catch (InvalidOperationException)
        {
            // Posted after the run ended: nothing is left to run it.
        }
    }

    public override void Send(SendOrPostCallback d, object state) => throw new NotSupportedException();

    /// <summary>Runs body on this thread, with every continuation it causes, until body finishes.</summary>
    public static void Run(Func<Task> body)
    {
        var previous = Current;
        var context = new MainThread();
        SetSynchronizationContext(context);
        try
        {
            var task = body();
            task.ContinueWith(_ => context._queue.CompleteAdding(), TaskScheduler.Default);
            foreach (var (d, state) in context._queue.GetConsumingEnumerable()) d(state);
            task.GetAwaiter().GetResult();
        }
        finally
        {
            SetSynchronizationContext(previous);
        }
    }

    /// <summary>Waits on this thread (continuations keep running) until cond holds or the time is up.</summary>
    public static async Task<bool> Until(Func<bool> cond, double seconds)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < until)
        {
            if (cond()) return true;
            await Task.Delay(10);
        }
        return cond();
    }
}
