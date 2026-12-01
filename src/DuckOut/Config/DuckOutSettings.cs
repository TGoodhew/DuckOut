using DuckOut.Core;

namespace DuckOut.Config;

/// <summary>Everything in appsettings.json. Property names are the JSON names.</summary>
internal sealed class DuckOutSettings
{
    public string Hotkey { get; set; } = "Pause";
    public double DurationSeconds { get; set; } = 5;
    public DeviceSelection Devices { get; set; } = DeviceSelection.MicAndCamera;
    public RepeatPressBehavior RepeatPress { get; set; } = RepeatPressBehavior.Extend;
    public bool ShowOverlay { get; set; } = true;
    public OverlayCorner OverlayCorner { get; set; } = OverlayCorner.BottomRight;
    public TeamsSettings Teams { get; set; } = new();
    public Dictionary<Device, DeviceSelectorSettings> Selectors { get; set; } = DefaultSelectors();

    /// <summary>The selectors found by the Phase 1 discovery dumps (Teams 26304.1207.5384.858).</summary>
    public static Dictionary<Device, DeviceSelectorSettings> DefaultSelectors() => new()
    {
        [Device.Mic] = new DeviceSelectorSettings
        {
            Matchers =
            [
                new MatcherSettings { AutomationId = "microphone-button" },
                new MatcherSettings { NameRegex = @"^(Mute|Unmute) mic\b" },
            ],
            OnNameRegex = @"^Mute mic\b",
            OffNameRegex = @"^Unmute mic\b",
        },
        [Device.Camera] = new DeviceSelectorSettings
        {
            Matchers =
            [
                new MatcherSettings { AutomationId = "video-button" },
                new MatcherSettings { NameRegex = @"^Turn camera (on|off)\b" },
            ],
            OnNameRegex = @"^Turn camera off\b",
            OffNameRegex = @"^Turn camera on\b",
        },
    };
}

internal enum OverlayCorner
{
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight,
}

internal sealed class TeamsSettings
{
    /// <summary>New Teams' process name, without .exe.</summary>
    public string ProcessName { get; set; } = "ms-teams";

    /// <summary>How long to wait for a button's name to flip after pressing it.</summary>
    public int ConfirmTimeoutMs { get; set; } = 1500;
}

internal sealed class DeviceSelectorSettings
{
    /// <summary>Ways to find the button, tried in order. Each has an AutomationId or a NameRegex.</summary>
    public List<MatcherSettings> Matchers { get; set; } = [];

    /// <summary>Button name when the device is ON (the button offers to turn it off).</summary>
    public string OnNameRegex { get; set; } = "";

    /// <summary>Button name when the device is OFF (the button offers to turn it on).</summary>
    public string OffNameRegex { get; set; } = "";
}

internal sealed class MatcherSettings
{
    public string? AutomationId { get; set; }
    public string? NameRegex { get; set; }
}
