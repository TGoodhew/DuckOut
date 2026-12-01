using System.Text.RegularExpressions;
using DuckOut.Core;

namespace DuckOut.Config;

internal sealed record CompiledMatcher(string? AutomationId, Regex? NameRegex)
{
    public override string ToString() => AutomationId is not null ? $"AutomationId '{AutomationId}'" : $"Name /{NameRegex}/";
}

/// <summary>Turns a button's Name into a state. Anything not clearly On or Off is Unknown.</summary>
internal sealed class DeviceStateRule(Regex onName, Regex offName)
{
    public Regex OnName { get; } = onName;
    public Regex OffName { get; } = offName;

    public DeviceReading Evaluate(string name, bool isEnabled, bool canInvoke)
    {
        string quoted = $"\"{name}\"";
        if (!canInvoke)
        {
            return new DeviceReading(DeviceState.Unknown, $"{quoted} doesn't support Invoke");
        }
        if (!isEnabled)
        {
            return new DeviceReading(DeviceState.Unknown, $"{quoted} is disabled");
        }

        bool on = OnName.IsMatch(name);
        bool off = OffName.IsMatch(name);
        return (on, off) switch
        {
            (true, false) => new DeviceReading(DeviceState.On, quoted),
            (false, true) => new DeviceReading(DeviceState.Off, quoted),
            (true, true) => new DeviceReading(DeviceState.Unknown, $"{quoted} matches both the on and off patterns"),
            _ => new DeviceReading(DeviceState.Unknown, $"unrecognised button name {quoted}"),
        };
    }
}

internal sealed record DeviceRules(IReadOnlyList<CompiledMatcher> Matchers, DeviceStateRule StateRule);

internal sealed record ControlRules(string ProcessName, IReadOnlyDictionary<Device, DeviceRules> Devices)
{
    public DeviceRules For(Device device) => Devices[device];
}
