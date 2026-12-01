namespace DuckOut.Core;

internal sealed record CoordinatorOptions(
    TimeSpan Duration,
    DeviceSelection Devices,
    RepeatPressBehavior RepeatPress,
    TimeSpan ConfirmTimeout);

/// <summary>
/// The hide → (extend) → restore state machine. Not thread-safe by design: every call, including the
/// scheduled countdown callback, runs on the single UIA worker thread.
///
/// Rules:
/// - Only turn off what is certainly on. Unknown → leave it alone and say so.
/// - Only restore what DuckOut turned off, and only if it's still off.
/// - If the meeting has gone (or is a different meeting), cancel quietly.
/// </summary>
internal sealed class HideCoordinator
{
    internal const int PollIntervalMs = 20;

    private readonly IMeetingControls _controls;
    private readonly IClock _clock;
    private readonly IScheduler _scheduler;
    private readonly INotifier _notifier;
    private readonly IHideIndicator _indicator;
    private readonly ILog _log;

    private HiddenSession? _hidden;
    private IDisposable? _timer;
    private int _generation;
    private string? _lastWatchSummary;

    public HideCoordinator(IMeetingControls controls, IClock clock, IScheduler scheduler, INotifier notifier,
        IHideIndicator indicator, ILog log, CoordinatorOptions options)
    {
        _controls = controls;
        _clock = clock;
        _scheduler = scheduler;
        _notifier = notifier;
        _indicator = indicator;
        _log = log;
        Options = options;
    }

    public CoordinatorOptions Options { get; set; }

    public bool IsHidden => _hidden is not null;

    /// <summary>Devices DuckOut turned off in the current hide, if any.</summary>
    public IReadOnlyList<Device> HiddenDevices => _hidden?.Changed.Select(c => c.Device).ToList() ?? [];

    /// <param name="pressedAtMs">Clock time of the key press, for latency logging.</param>
    /// <param name="trigger">"hotkey", "tray menu", ... for the log.</param>
    public void HotkeyPressed(long pressedAtMs, string trigger = "hotkey")
    {
        if (_hidden is not null)
        {
            OnRepeatPress(trigger);
            return;
        }
        Hide(pressedAtMs, trigger);
    }

    /// <summary>Restores now if hidden (countdown end, repeat press, or DuckOut exiting).</summary>
    public void Restore(string reason)
    {
        var session = _hidden;
        if (session is null)
        {
            return;
        }

        _hidden = null;
        _timer?.Dispose();
        _timer = null;
        _generation++;
        _indicator.ShowVisible();
        _log.Info($"Restore ({reason}): DuckOut turned off {Describe(session.Changed.Select(c => c.Device))}.");

        var meeting = _controls.FindMeeting();
        if (meeting is null || meeting.Id != session.MeetingId)
        {
            _log.Info(meeting is null
                ? "The meeting window has gone (meeting ended): nothing to restore."
                : $"A different meeting is open now ({meeting.Id}, was {session.MeetingId}): nothing to restore.");
            return;
        }

        var report = new Report();
        _controls.OperationStarting();
        try
        {
            foreach (var change in session.Changed)
            {
                var device = change.Device;
                var reading = _controls.Read(device);
                switch (reading.State)
                {
                    case DeviceState.MeetingGone:
                        _log.Info("The meeting ended during restore: stopping quietly.");
                        return;

                    case DeviceState.On:
                        _log.Info($"{device}: already back {device.OnWord()} (turned on during the countdown); leaving it.");
                        break;

                    case DeviceState.Unknown:
                        _log.Warn($"{device}: state unreadable at restore ({reading.Detail}).");
                        report.Error($"Couldn't check your {device.Noun()}: it may still be {device.OffWord().ToUpperInvariant()}.");
                        break;

                    case DeviceState.Off:
                        var press = _controls.Press(device, DeviceState.Off);
                        if (press.Outcome != PressOutcome.Pressed)
                        {
                            _log.Error($"{device}: restore press failed ({press.Detail}).");
                            report.Error($"Couldn't turn your {device.Noun()} back on: it's still {device.OffWord().ToUpperInvariant()}.");
                            break;
                        }

                        var start = _clock.NowMs;
                        var (confirmed, last) = WaitFor(device, DeviceState.On);
                        if (confirmed)
                        {
                            _log.Info($"{device}: restored ({last.Detail}) in {_clock.NowMs - start} ms.");
                        }
                        else if (last.State == DeviceState.MeetingGone)
                        {
                            _log.Info("The meeting ended during restore: stopping quietly.");
                            return;
                        }
                        else
                        {
                            _log.Error($"{device}: pressed to restore but it still reads {last.State} ({last.Detail}).");
                            report.Error($"Your {device.Noun()} may still be {device.OffWord().ToUpperInvariant()}: DuckOut couldn't confirm it came back.");
                        }
                        break;
                }
            }
        }
        finally
        {
            _controls.OperationFinished();
            report.Emit(_notifier, "Check Teams: restore failed", "DuckOut");
        }
    }

    /// <summary>Periodic background check: keeps the UIA cache warm and logs meeting/state changes.</summary>
    public void Watch()
    {
        if (_hidden is not null)
        {
            return;
        }

        var meeting = _controls.FindMeeting();
        string summary = meeting is null
            ? "no meeting"
            : $"meeting {meeting.Id} \"{meeting.Title}\": " +
              string.Join(", ", Enum.GetValues<Device>().Select(d => $"{d} {_controls.Read(d).State}"));
        if (summary != _lastWatchSummary)
        {
            _log.Info($"Watch: {summary}");
            _lastWatchSummary = summary;
        }
    }

    /// <summary>Countdown callback. Stale generations (extended or already restored) are ignored.</summary>
    internal void OnCountdownElapsed(int generation)
    {
        if (_hidden is null || _hidden.Generation != generation)
        {
            return;
        }
        Restore("countdown finished");
    }

    private void Hide(long pressedAtMs, string trigger)
    {
        _log.Info($"Hide requested ({trigger}).");
        var meeting = _controls.FindMeeting();
        if (meeting is null)
        {
            _log.Info($"No Teams meeting found ({Since(pressedAtMs)} after the key press). Nothing changed.");
            _notifier.Info("No Teams meeting found", "DuckOut didn't change anything.");
            return;
        }

        var targets = Options.Devices.ToDevices();
        var report = new Report();
        var changed = new List<ChangedDevice>();
        bool meetingGone = false;

        _controls.OperationStarting();
        try
        {
            var readings = targets.ToDictionary(d => d, _controls.Read);
            _log.Info($"Read at {Since(pressedAtMs)}: " +
                      string.Join(", ", readings.Select(r => $"{r.Key} {r.Value.State} ({r.Value.Detail})")));

            meetingGone = readings.Values.Any(r => r.State == DeviceState.MeetingGone);
            if (!meetingGone)
            {
                PressAndConfirm(targets, readings, pressedAtMs, report, changed);
            }
        }
        finally
        {
            _controls.OperationFinished();
        }

        if (meetingGone)
        {
            _log.Info("The meeting window went away while reading. Nothing changed.");
            _notifier.Info("No Teams meeting found", "DuckOut didn't change anything.");
            return;
        }

        if (changed.Count > 0)
        {
            _hidden = new HiddenSession(meeting.Id, changed, 0);
            StartCountdown();
            _indicator.ShowHidden(Options.Duration);
            _log.Info($"Hidden: {Describe(changed.Select(c => c.Device))}; restoring in {Options.Duration.TotalSeconds:0.#} s.");
        }
        else if (!report.HasEntries)
        {
            _log.Info("Nothing to hide: everything selected is already off.");
            _notifier.Info("Nothing to hide", AlreadyOffMessage(targets));
        }

        report.Emit(_notifier, "DuckOut couldn't hide everything", "DuckOut");
    }

    /// <summary>Turns off every target that is certainly on, then confirms each. Fills <paramref name="changed"/>.</summary>
    private void PressAndConfirm(IReadOnlyList<Device> targets, Dictionary<Device, DeviceReading> readings,
        long pressedAtMs, Report report, List<ChangedDevice> changed)
    {
        // Press everything first, then confirm, so both land as early as possible.
        var pressed = new List<Device>();
        foreach (var device in targets)
        {
            var reading = readings[device];
            switch (reading.State)
            {
                case DeviceState.Off:
                    _log.Info($"{device}: already {device.OffWord()}; leaving it.");
                    break;

                case DeviceState.Unknown:
                    _log.Warn($"{device}: state unreadable ({reading.Detail}); not touching it.");
                    report.Warn($"Couldn't read your {device.Noun()}, so DuckOut left it alone.");
                    break;

                case DeviceState.On:
                    var press = _controls.Press(device, DeviceState.On);
                    if (press.Outcome == PressOutcome.Pressed)
                    {
                        pressed.Add(device);
                        _log.Info($"{device}: pressed {Since(pressedAtMs)} after the key press{Suffix(press.Detail)}.");
                    }
                    else
                    {
                        _log.Error($"{device}: press failed ({press.Detail}).");
                        report.Warn($"Couldn't turn your {device.Noun()} {device.OffWord()}.");
                    }
                    break;
            }
        }

        foreach (var device in pressed)
        {
            var (confirmed, last) = WaitFor(device, DeviceState.Off);
            if (confirmed)
            {
                _log.Info($"{device}: confirmed {device.OffWord()} {Since(pressedAtMs)} after the key press.");
            }
            else
            {
                _log.Warn($"{device}: pressed but reads {last.State} ({last.Detail}) after {Options.ConfirmTimeout.TotalMilliseconds:F0} ms.");
                report.Warn($"Pressed your {device.Noun()} button but couldn't confirm it's {device.OffWord()}.");
            }

            // Track it either way: restore re-reads and only acts if it's really off.
            changed.Add(new ChangedDevice(device, confirmed));
        }
    }

    private void OnRepeatPress(string trigger)
    {
        switch (Options.RepeatPress)
        {
            case RepeatPressBehavior.Extend:
                StartCountdown();
                _indicator.ShowHidden(Options.Duration);
                _log.Info($"Pressed again ({trigger}): countdown restarted at {Options.Duration.TotalSeconds:0.#} s.");
                break;
            case RepeatPressBehavior.RestoreNow:
                Restore($"pressed again ({trigger})");
                break;
            default:
                _log.Info($"Pressed again ({trigger}): ignored (RepeatPress = Ignore).");
                break;
        }
    }

    private void StartCountdown()
    {
        _timer?.Dispose();
        int generation = ++_generation;
        _hidden = _hidden! with { Generation = generation };
        _timer = _scheduler.Schedule(Options.Duration, () => OnCountdownElapsed(generation));
    }

    private (bool Confirmed, DeviceReading Last) WaitFor(Device device, DeviceState desired)
    {
        long deadline = _clock.NowMs + (long)Options.ConfirmTimeout.TotalMilliseconds;
        while (true)
        {
            var reading = _controls.Read(device);
            if (reading.State == desired)
            {
                return (true, reading);
            }
            if (reading.State == DeviceState.MeetingGone || _clock.NowMs >= deadline)
            {
                return (false, reading);
            }
            _clock.Sleep(PollIntervalMs);
        }
    }

    private string Since(long pressedAtMs) => $"{Math.Max(0, _clock.NowMs - pressedAtMs)} ms";

    private static string Suffix(string detail) => string.IsNullOrEmpty(detail) ? "" : $" ({detail})";

    private static string Describe(IEnumerable<Device> devices)
    {
        var list = devices.ToList();
        return list.Count == 0 ? "nothing" : string.Join(" and ", list.Select(d => d.Noun()));
    }

    private static string AlreadyOffMessage(IReadOnlyList<Device> targets) => targets.Count switch
    {
        1 => $"Your {targets[0].Noun()} is already {targets[0].OffWord()}.",
        _ => "Your mic is already muted and your camera is already off.",
    };

    private sealed record ChangedDevice(Device Device, bool Confirmed);

    private sealed record HiddenSession(string MeetingId, IReadOnlyList<ChangedDevice> Changed, int Generation);

    /// <summary>Collects an operation's problems into one balloon (consecutive balloons replace each other).</summary>
    private sealed class Report
    {
        private readonly List<string> _warnings = [];
        private readonly List<string> _errors = [];

        public bool HasEntries => _warnings.Count + _errors.Count > 0;

        public void Warn(string message) => _warnings.Add(message);

        public void Error(string message) => _errors.Add(message);

        public void Emit(INotifier notifier, string errorTitle, string warningTitle)
        {
            if (_errors.Count > 0)
            {
                notifier.Error(errorTitle, string.Join(" ", _errors.Concat(_warnings)));
            }
            else if (_warnings.Count > 0)
            {
                notifier.Warning(warningTitle, string.Join(" ", _warnings));
            }
        }
    }
}
