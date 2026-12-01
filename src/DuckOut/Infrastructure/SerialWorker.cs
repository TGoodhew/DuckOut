using System.Collections.Concurrent;
using System.Diagnostics;
using DuckOut.Core;

namespace DuckOut.Infrastructure;

/// <summary>
/// One dedicated MTA thread that runs every UI Automation call in order. UIA calls can block, so they
/// never run on the UI thread, and serialising them makes the coordinator and the element cache
/// thread-safe without locks.
/// </summary>
internal sealed class SerialWorker : IDisposable
{
    private readonly BlockingCollection<Action> _queue = [];
    private readonly Thread _thread;
    private readonly ILog _log;

    public SerialWorker(ILog log, string name = "DuckOut UIA")
    {
        _log = log;
        _thread = new Thread(Run) { IsBackground = true, Name = name };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    public void Post(Action action)
    {
        try
        {
            _queue.Add(action);
        }
        catch (InvalidOperationException)
        {
            // Shutting down: drop it.
        }
    }

    /// <summary>Runs <paramref name="action"/> on the worker and waits for it. False on timeout.</summary>
    public bool Invoke(Action action, TimeSpan timeout)
    {
        var done = new ManualResetEventSlim();
        Post(() =>
        {
            try
            {
                action();
            }
            finally
            {
                done.Set();
            }
        });
        return done.Wait(timeout);
    }

    public void Dispose()
    {
        _queue.CompleteAdding();
        if (!_thread.Join(TimeSpan.FromSeconds(3)))
        {
            _log.Warn("UIA worker didn't stop within 3 s.");
        }
        _queue.Dispose();
    }

    private void Run()
    {
        foreach (var action in _queue.GetConsumingEnumerable())
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                _log.Error("Unhandled error on the UIA worker.", ex);
            }
        }
    }
}

internal sealed class SystemClock : IClock
{
    public static long Timestamp() => (long)(Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency);

    public long NowMs => Timestamp();

    public void Sleep(int milliseconds) => Thread.Sleep(milliseconds);
}

/// <summary>Timers whose callbacks run on the worker thread.</summary>
internal sealed class WorkerScheduler(SerialWorker worker) : IScheduler
{
    public IDisposable Schedule(TimeSpan delay, Action action) =>
        new System.Threading.Timer(_ => worker.Post(action), null, delay, Timeout.InfiniteTimeSpan);
}
