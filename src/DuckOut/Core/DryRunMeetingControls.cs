namespace DuckOut.Core;

/// <summary>
/// <c>--dry-run</c>: wraps the real controls, reads real states, but never presses a button. A press is
/// logged and then simulated: later reads report the state the press would have produced, so the whole
/// hide → countdown → restore flow runs as it would for real.
///
/// If the real state changes while a device is being simulated (you toggled it in Teams yourself), the
/// simulation for that device is dropped and the real state is reported, as a real run would see it.
/// </summary>
internal sealed class DryRunMeetingControls(IMeetingControls inner, ILog log) : IMeetingControls
{
    private readonly Dictionary<Device, Simulation> _simulated = [];

    public MeetingInfo? FindMeeting()
    {
        var meeting = inner.FindMeeting();
        if (meeting is null && _simulated.Count > 0)
        {
            _simulated.Clear();
        }
        return meeting;
    }

    public DeviceReading Read(Device device)
    {
        var real = inner.Read(device);
        if (!_simulated.TryGetValue(device, out var sim))
        {
            return real;
        }

        if (real.State == sim.RealState)
        {
            return new DeviceReading(sim.Pretend, $"{real.Detail} [dry run: pretending {sim.Pretend}]");
        }

        _simulated.Remove(device);
        log.Info($"DRY RUN: {device} really changed to {real.State} ({real.Detail}); dropping the simulated {sim.Pretend}.");
        return real;
    }

    public PressResult Press(Device device, DeviceState expectedBefore)
    {
        var after = expectedBefore.Opposite();
        log.Info($"DRY RUN: would press the {device} button ({expectedBefore} → {after}). Not pressed.");

        if (_simulated.TryGetValue(device, out var sim))
        {
            // A second press (the restore) undoes the simulation once it matches reality again.
            if (after == sim.RealState)
            {
                _simulated.Remove(device);
            }
            else
            {
                _simulated[device] = sim with { Pretend = after };
            }
        }
        else
        {
            _simulated[device] = new Simulation(after, expectedBefore);
        }
        return PressResult.Ok("dry run: not pressed");
    }

    public void OperationStarting() => inner.OperationStarting();

    public void OperationFinished() => inner.OperationFinished();

    /// <param name="Pretend">The state reads report.</param>
    /// <param name="RealState">The real state when the simulation began; if reality moves, drop it.</param>
    private sealed record Simulation(DeviceState Pretend, DeviceState RealState);
}
