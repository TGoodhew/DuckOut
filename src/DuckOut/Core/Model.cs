namespace DuckOut.Core;

internal enum Device
{
    Mic,
    Camera,
}

internal enum DeviceState
{
    /// <summary>Certainly on (mic live / camera sending).</summary>
    On,
    /// <summary>Certainly off (mic muted / camera off).</summary>
    Off,
    /// <summary>The state couldn't be read with confidence: never act on this.</summary>
    Unknown,
    /// <summary>The meeting window has gone (meeting ended or window closed).</summary>
    MeetingGone,
}

internal enum DeviceSelection
{
    MicAndCamera,
    MicOnly,
    CameraOnly,
}

internal enum RepeatPressBehavior
{
    /// <summary>Restart the countdown: stay hidden longer.</summary>
    Extend,
    /// <summary>Restore immediately.</summary>
    RestoreNow,
    /// <summary>Do nothing.</summary>
    Ignore,
}

internal sealed record DeviceReading(DeviceState State, string Detail);

internal sealed record MeetingInfo(string Id, string Title);

internal enum PressOutcome
{
    Pressed,
    Failed,
}

internal sealed record PressResult(PressOutcome Outcome, string Detail)
{
    public static PressResult Ok(string detail = "") => new(PressOutcome.Pressed, detail);
    public static PressResult Fail(string detail) => new(PressOutcome.Failed, detail);
}

internal static class DeviceExtensions
{
    public static IReadOnlyList<Device> ToDevices(this DeviceSelection selection) => selection switch
    {
        DeviceSelection.MicOnly => [Device.Mic],
        DeviceSelection.CameraOnly => [Device.Camera],
        _ => [Device.Mic, Device.Camera],
    };

    /// <summary>"mic" / "camera".</summary>
    public static string Noun(this Device device) => device == Device.Mic ? "mic" : "camera";

    /// <summary>"muted" / "off": the word for the hidden state.</summary>
    public static string OffWord(this Device device) => device == Device.Mic ? "muted" : "off";

    /// <summary>"live" / "on": the word for the visible state.</summary>
    public static string OnWord(this Device device) => device == Device.Mic ? "live" : "on";

    public static DeviceState Opposite(this DeviceState state) => state switch
    {
        DeviceState.On => DeviceState.Off,
        DeviceState.Off => DeviceState.On,
        _ => state,
    };
}
