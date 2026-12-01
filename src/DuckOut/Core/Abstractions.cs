namespace DuckOut.Core;

/// <summary>
/// The Teams meeting's Mic and Camera buttons. All calls are blocking and are made from a single
/// worker thread. Implementations must never guess: if a state isn't certain, report Unknown.
/// </summary>
internal interface IMeetingControls
{
    /// <summary>Locates the meeting window (cached when possible). Null if there's no meeting.</summary>
    MeetingInfo? FindMeeting();

    /// <summary>Reads one device's current state from its button.</summary>
    DeviceReading Read(Device device);

    /// <summary>
    /// Presses the device's button once. <paramref name="expectedBefore"/> is the state the caller just
    /// read; an implementation that has to retry must re-check it first so it never toggles blind.
    /// </summary>
    PressResult Press(Device device, DeviceState expectedBefore);

    /// <summary>Called before a hide/restore so the implementation can note the focused window.</summary>
    void OperationStarting();

    /// <summary>Called afterwards so the implementation can put focus back if Teams took it.</summary>
    void OperationFinished();
}

internal interface IClock
{
    /// <summary>Monotonic milliseconds.</summary>
    long NowMs { get; }

    void Sleep(int milliseconds);
}

internal interface IScheduler
{
    /// <summary>Runs <paramref name="action"/> on the worker after <paramref name="delay"/>. Dispose to cancel.</summary>
    IDisposable Schedule(TimeSpan delay, Action action);
}

internal interface INotifier
{
    void Info(string title, string message);
    void Warning(string title, string message);
    /// <summary>Something the user must know about, e.g. a failed restore.</summary>
    void Error(string title, string message);
}

internal interface IHideIndicator
{
    void ShowHidden(TimeSpan remaining);
    void ShowVisible();
}

internal interface ILog
{
    void Info(string message);
    void Warn(string message);
    void Error(string message, Exception? exception = null);
}
