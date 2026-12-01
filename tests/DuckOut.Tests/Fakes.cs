using DuckOut.Core;

namespace DuckOut.Tests;

internal sealed class FakeClock : IClock
{
    public long NowMs { get; set; } = 1_000;

    public void Sleep(int milliseconds) => NowMs += milliseconds;
}

internal sealed class FakeScheduler(FakeClock clock) : IScheduler
{
    private readonly List<Entry> _entries = [];

    public int Pending => _entries.Count(e => !e.Cancelled);

    public long? NextDueMs => _entries.Where(e => !e.Cancelled).Select(e => (long?)e.DueMs).Min();

    public IDisposable Schedule(TimeSpan delay, Action action)
    {
        var entry = new Entry(clock.NowMs + (long)delay.TotalMilliseconds, action);
        _entries.Add(entry);
        return entry;
    }

    /// <summary>Advances the clock to the next live timer and runs it. False if nothing is pending.</summary>
    public bool RunNext()
    {
        var next = _entries.Where(e => !e.Cancelled).OrderBy(e => e.DueMs).FirstOrDefault();
        if (next is null)
        {
            return false;
        }
        _entries.Remove(next);
        clock.NowMs = Math.Max(clock.NowMs, next.DueMs);
        next.Action();
        return true;
    }

    /// <summary>Runs a timer even though it was cancelled: models a callback already queued on the worker.</summary>
    public void RunIncludingCancelled()
    {
        foreach (var e in _entries.ToList())
        {
            _entries.Remove(e);
            e.Action();
        }
    }

    private sealed class Entry(long dueMs, Action action) : IDisposable
    {
        public long DueMs { get; } = dueMs;
        public Action Action { get; } = action;
        public bool Cancelled { get; private set; }
        public void Dispose() => Cancelled = true;
    }
}

/// <summary>A pretend Teams meeting. Pressing a button flips its state, optionally after a delay.</summary>
internal sealed class FakeMeetingControls(FakeClock clock) : IMeetingControls
{
    private readonly List<(Device Device, DeviceState State, long AtMs)> _pending = [];

    public string? MeetingId { get; set; } = "meeting-1";
    public Dictionary<Device, DeviceState> State { get; } = new() { [Device.Mic] = DeviceState.On, [Device.Camera] = DeviceState.On };
    public HashSet<Device> Unreadable { get; } = [];
    public HashSet<Device> PressFails { get; } = [];
    public HashSet<Device> PressHasNoEffect { get; } = [];
    public int EffectDelayMs { get; set; }
    public List<(Device Device, DeviceState ExpectedBefore)> Presses { get; } = [];
    public int OperationsStarted { get; private set; }
    public int OperationsFinished { get; private set; }

    /// <summary>Runs after each Read, to simulate something happening mid-operation.</summary>
    public Action<Device>? AfterRead { get; set; }

    public MeetingInfo? FindMeeting() => MeetingId is null ? null : new MeetingInfo(MeetingId, "Meet now");

    public DeviceReading Read(Device device)
    {
        ApplyPending();
        DeviceReading reading = MeetingId is null
            ? new DeviceReading(DeviceState.MeetingGone, "gone")
            : Unreadable.Contains(device)
                ? new DeviceReading(DeviceState.Unknown, "unrecognised")
                : new DeviceReading(State[device], "fake");
        AfterRead?.Invoke(device);
        return reading;
    }

    public PressResult Press(Device device, DeviceState expectedBefore)
    {
        Presses.Add((device, expectedBefore));
        if (PressFails.Contains(device))
        {
            return PressResult.Fail("fake failure");
        }
        if (!PressHasNoEffect.Contains(device))
        {
            var next = State[device].Opposite();
            if (EffectDelayMs == 0)
            {
                State[device] = next;
            }
            else
            {
                _pending.Add((device, next, clock.NowMs + EffectDelayMs));
            }
        }
        return PressResult.Ok();
    }

    public void OperationStarting() => OperationsStarted++;

    public void OperationFinished() => OperationsFinished++;

    public int PressCount(Device device) => Presses.Count(p => p.Device == device);

    private void ApplyPending()
    {
        foreach (var p in _pending.Where(p => p.AtMs <= clock.NowMs).ToList())
        {
            State[p.Device] = p.State;
            _pending.Remove(p);
        }
    }
}

internal sealed class RecordingNotifier : INotifier
{
    public List<(string Level, string Title, string Message)> Messages { get; } = [];

    public void Info(string title, string message) => Messages.Add(("info", title, message));

    public void Warning(string title, string message) => Messages.Add(("warning", title, message));

    public void Error(string title, string message) => Messages.Add(("error", title, message));

    public IEnumerable<(string Level, string Title, string Message)> Of(string level) => Messages.Where(m => m.Level == level);
}

internal sealed class RecordingIndicator : IHideIndicator
{
    public List<string> Events { get; } = [];

    public bool IsShowingHidden => Events.Count > 0 && Events[^1].StartsWith("hidden", StringComparison.Ordinal);

    public void ShowHidden(TimeSpan remaining) => Events.Add($"hidden {remaining.TotalSeconds:0.#}");

    public void ShowVisible() => Events.Add("visible");
}

internal sealed class ListLog : ILog
{
    public List<string> Lines { get; } = [];

    public void Info(string message) => Lines.Add("INFO " + message);

    public void Warn(string message) => Lines.Add("WARN " + message);

    public void Error(string message, Exception? exception = null) => Lines.Add("ERROR " + message);
}
