using DuckOut.Discovery;
using static DuckOut.Tests.TreeBuilder;

namespace DuckOut.Tests;

public class CallControlHeuristicsTests
{
    [Theory]
    [InlineData("Mute mic", "", "Mic")]
    [InlineData("Unmute mic", "", "Mic")]
    [InlineData("Microphone", "", "Mic")]
    [InlineData("", "microphone-button", "Mic")]
    [InlineData("Turn camera off", "", "Camera")]
    [InlineData("Turn video on", "", "Camera")]
    [InlineData("", "video-button", "Camera")]
    [InlineData("Leave", "", "Leave")]
    [InlineData("Hang up", "", "Leave")]
    [InlineData("", "hangup-button", "Leave")]
    [InlineData("Share", "share-button", "None")]
    [InlineData("Chat", "", "None")]
    [InlineData("Dynamic", "", "None")] // "mic" inside a word must not match
    public void Classify_Buttons(string name, string id, string expected) =>
        Assert.Equal(Enum.Parse<CallControlKind>(expected), CallControlHeuristics.Classify(Button(name, id)));

    [Theory]
    [InlineData("Text")]
    [InlineData("Pane")]
    [InlineData("Image")]
    public void Classify_IgnoresNonButtons(string controlType) =>
        Assert.Equal(CallControlKind.None, CallControlHeuristics.Classify(new ElementNode { ControlType = controlType, Name = "Mute mic" }));

    [Theory]
    [InlineData("SplitButton")]
    [InlineData("CheckBox")]
    public void Classify_AcceptsOtherButtonLikeTypes(string controlType) =>
        Assert.Equal(CallControlKind.Mic, CallControlHeuristics.Classify(new ElementNode { ControlType = controlType, Name = "Mute mic" }));

    [Fact]
    public void Assess_MeetingWindow()
    {
        var (root, _, _, _, _) = MeetingWindow();
        var a = CallControlHeuristics.Assess(root);
        Assert.True(a.HasMic);
        Assert.True(a.HasCamera);
        Assert.True(a.HasLeave);
        Assert.Equal(3, a.Score);
        Assert.True(a.IsMeetingWindow);
        Assert.Equal("mic,camera,leave", a.Summary);
    }

    [Fact]
    public void Assess_NoLeaveButton_IsNotAMeeting()
    {
        // e.g. the pre-join screen or a chat with a "video" button in it
        var root = Node("Window");
        root.AddChild(Button("Mute mic"));
        root.AddChild(Button("Turn camera off"));
        var a = CallControlHeuristics.Assess(root);
        Assert.False(a.IsMeetingWindow);
        Assert.Equal(2, a.Score);
    }

    [Fact]
    public void Assess_EmptyWindow()
    {
        var a = CallControlHeuristics.Assess(Node("Window"));
        Assert.False(a.IsMeetingWindow);
        Assert.Equal("no call controls", a.Summary);
    }

    [Fact]
    public void FindControlBar_IsLowestCommonAncestorOfMicCameraLeave()
    {
        var (root, bar, _, _, _) = MeetingWindow();
        Assert.Same(bar, CallControlHeuristics.FindControlBar(CallControlHeuristics.Assess(root)));
    }

    [Fact]
    public void FindControlBar_PrefersOnscreenCandidates()
    {
        var (root, bar, _, _, _) = MeetingWindow();
        // An offscreen duplicate mic button elsewhere (e.g. a hidden overflow menu) must not widen the bar.
        var hidden = root.AddChild(Node("Pane", "overflow"));
        // Inserted before the bar in document order, so it would be picked first if offscreen were ignored.
        var tree = Node("Window");
        var hiddenPane = tree.AddChild(Node("Pane", "overflow"));
        hiddenPane.AddChild(Button("Mute mic", "microphone-button-overflow", offscreen: true));
        var realBar = tree.AddChild(Node("ToolBar"));
        realBar.AddChild(Button("Mute mic", "microphone-button"));
        realBar.AddChild(Button("Turn camera off", "video-button"));
        realBar.AddChild(Button("Leave", "hangup-button"));

        Assert.Same(realBar, CallControlHeuristics.FindControlBar(CallControlHeuristics.Assess(tree)));
        Assert.Same(bar, CallControlHeuristics.FindControlBar(CallControlHeuristics.Assess(root)));
    }

    [Fact]
    public void FindControlBar_SingleKind_UsesNearestToolBar()
    {
        var root = Node("Window");
        var toolbar = root.AddChild(Node("ToolBar"));
        var inner = toolbar.AddChild(Node("Pane"));
        inner.AddChild(Button("Mute mic"));
        Assert.Same(toolbar, CallControlHeuristics.FindControlBar(CallControlHeuristics.Assess(root)));
    }

    [Fact]
    public void FindControlBar_NoCandidates_IsNull() =>
        Assert.Null(CallControlHeuristics.FindControlBar(CallControlHeuristics.Assess(Node("Window"))));

    [Fact]
    public void ControlBarButtons_AreInDocumentOrder_AndExcludeOutsideButtons()
    {
        var (_, bar, _, _, _) = MeetingWindow();
        var names = CallControlHeuristics.ControlBarButtons(bar).Select(b => b.Name).ToList();
        Assert.Equal(["Mute mic", "Turn camera off", "Share", "Leave"], names);
    }

    [Fact]
    public void LowestCommonAncestor_OfOneNode_IsItself()
    {
        var (_, _, mic, _, _) = MeetingWindow();
        Assert.Same(mic, CallControlHeuristics.LowestCommonAncestor([mic]));
    }
}
