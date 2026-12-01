using DuckOut.Discovery;

namespace DuckOut.Tests;

/// <summary>Builds a fake Teams-like meeting window tree for discovery tests.</summary>
internal static class TreeBuilder
{
    public static ElementNode Button(string name, string id = "", string? toggle = null, uint? legacy = null, bool offscreen = false) =>
        new()
        {
            ControlType = "Button",
            Name = name,
            AutomationId = id,
            ToggleState = toggle,
            LegacyState = legacy,
            IsOffscreen = offscreen,
            Patterns = toggle is null ? ["Invoke", "LegacyIAccessible"] : ["Toggle", "LegacyIAccessible"],
        };

    public static ElementNode Node(string controlType, string name = "") => new() { ControlType = controlType, Name = name };

    /// <summary>
    /// Window
    ///   Pane "stage"
    ///     Button "Raise hand"         (outside the bar)
    ///   ToolBar "Meeting controls"
    ///     Group
    ///       Button "Mute mic" #microphone-button
    ///       Button "Turn camera off" #video-button
    ///     Button "Share" #share-button
    ///     Button "Leave" #hangup-button
    /// </summary>
    public static (ElementNode Root, ElementNode Bar, ElementNode Mic, ElementNode Camera, ElementNode Leave) MeetingWindow()
    {
        var root = Node("Window", "Meet now | Microsoft Teams");
        var stage = root.AddChild(Node("Pane", "stage"));
        stage.AddChild(Button("Raise hand", "raisehands-button"));
        var bar = root.AddChild(Node("ToolBar", "Meeting controls"));
        var group = bar.AddChild(Node("Group"));
        var mic = group.AddChild(Button("Mute mic", "microphone-button", toggle: "On", legacy: 0x100008));
        var camera = group.AddChild(Button("Turn camera off", "video-button", toggle: "On"));
        bar.AddChild(Button("Share", "share-button"));
        var leave = bar.AddChild(Button("Leave", "hangup-button"));
        return (root, bar, mic, camera, leave);
    }
}
