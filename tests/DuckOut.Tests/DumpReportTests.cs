using DuckOut.Discovery;
using DuckOut.Teams;
using DuckOut.Uia;
using static DuckOut.Tests.TreeBuilder;

namespace DuckOut.Tests;

public class DumpReportTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 1, 14, 5, 9, TimeSpan.FromHours(-8));

    [Theory]
    [InlineData(null, "dump-20261201-140509")]
    [InlineData("", "dump-20261201-140509")]
    [InlineData("mic-off_cam-on", "dump-20261201-140509-mic-off_cam-on")]
    [InlineData("mic off / cam on", "dump-20261201-140509-mic-off---cam-on")]
    [InlineData("..\\..\\evil", "dump-20261201-140509-evil")]
    public void FileStem(string? label, string expected) => Assert.Equal(expected, DumpReport.FileStem(At, label));

    [Fact]
    public void SanitizeLabel_IsCappedAt40() => Assert.Equal(40, DumpReport.SanitizeLabel(new string('a', 100)).Length);

    [Fact]
    public void FormatLine_IncludesStateSignals_AndOmitsEmptyFields()
    {
        var line = DumpReport.FormatLine(Button("Mute mic", "microphone-button", toggle: "On", legacy: 0x100008));
        Assert.Equal("Button \"Mute mic\" id=\"microphone-button\" patterns=Toggle toggle=On PRESSED", line);
    }

    [Fact]
    public void FormatLine_EscapesQuotesAndNewlines()
    {
        var line = DumpReport.FormatLine(new ElementNode { ControlType = "Text", Name = "say \"hi\"\nthere", IsEnabled = false });
        Assert.Equal("Text \"say \\\"hi\\\"\\nthere\" disabled", line);
    }

    [Fact]
    public void CompactAria_DropsFalseNoise_ButKeepsStateKeys()
    {
        Assert.Equal("readonly=true;pressed=false;haspopup=menu",
            DumpReport.CompactAria("readonly=true;expanded=false;pressed=false;multiline=false;haspopup=menu"));
        Assert.Equal("", DumpReport.CompactAria(""));
    }

    [Fact]
    public void FormatText_WithMeeting_ListsControlBarButtonsFirst()
    {
        var data = Data(withMeeting: true);
        string text = DumpReport.FormatText(data);

        int filtered = text.IndexOf("== Meeting control bar", StringComparison.Ordinal);
        int tree = text.IndexOf("== Full UIA tree", StringComparison.Ordinal);
        Assert.True(filtered > 0 && tree > filtered);
        Assert.Contains("<== MEETING WINDOW", text);
        Assert.Contains("[1] Button \"Mute mic\"   (looks like: Mic)", text);
        Assert.Contains("0x00100008 PRESSED|FOCUSABLE", text);
        Assert.Contains("Path in bar          : Group > Button \"Mute mic\" #microphone-button", text);
        Assert.DoesNotContain("Raise hand\"   (looks like", text); // outside the bar: not in the filtered list
    }

    [Fact]
    public void FormatText_ListsLookAlikesOutsideTheBar()
    {
        var data = Data(withMeeting: true);
        // A second mic button outside the control bar, e.g. in the participant pane.
        var (root, bar, _, _, _) = MeetingWindow();
        root.Children[0].AddChild(Button("Mute mic", "roster-mic"));
        var assessment = CallControlHeuristics.Assess(root);
        var capture = data.Windows[0] with { Root = root, Assessment = assessment };
        data = data with { Windows = [capture], Meeting = capture, ControlBar = bar, ControlBarButtons = CallControlHeuristics.ControlBarButtons(bar) };

        string text = DumpReport.FormatText(data);
        int section = text.IndexOf("== Other call-control look-alikes", StringComparison.Ordinal);
        Assert.True(section > 0);
        Assert.Contains("[Mic] Button \"Mute mic\" id=\"roster-mic\"", text[section..]);
    }

    [Fact]
    public void FormatText_WithoutMeeting_SaysSo_AndDumpsTrees()
    {
        string text = DumpReport.FormatText(Data(withMeeting: false));
        Assert.Contains("No meeting window found", text);
        Assert.Contains("== Full UIA tree", text);
    }

    [Fact]
    public void FormatJson_ContainsButtonsWithStateSignals()
    {
        string json = DumpReport.FormatJson(Data(withMeeting: true));
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        var buttons = doc.RootElement.GetProperty("buttons");
        Assert.Equal(4, buttons.GetArrayLength());
        var mic = buttons[0];
        Assert.Equal("microphone-button", mic.GetProperty("automationId").GetString());
        Assert.Equal("On", mic.GetProperty("toggleState").GetString());
        Assert.Equal("PRESSED|FOCUSABLE", mic.GetProperty("legacyState").GetString());
        Assert.Equal("Mic", mic.GetProperty("kindGuess").GetString());
        Assert.Equal("Group > Button \"Mute mic\" #microphone-button", mic.GetProperty("pathInBar").GetString());
    }

    [Fact]
    public void LegacyStates_Describe()
    {
        Assert.Equal("NORMAL", LegacyStates.Describe(0));
        Assert.Equal("PRESSED|FOCUSABLE", LegacyStates.Describe(0x100008));
        Assert.Equal("CHECKED|0x80000000", LegacyStates.Describe(0x80000010));
    }

    [Theory]
    [InlineData(0, "Off")]
    [InlineData(1, "On")]
    [InlineData(2, "Indeterminate")]
    [InlineData(7, "7")]
    public void EnumName_MapsRawToggleInts(int raw, string expected) =>
        Assert.Equal(expected, UiaSnapshotter.EnumName(raw, UiaSnapshotter.ToggleStateNames));

    [Fact]
    public void EnumName_Null_IsNull() => Assert.Null(UiaSnapshotter.EnumName(null, UiaSnapshotter.ToggleStateNames));

    private static DumpData Data(bool withMeeting)
    {
        var (root, bar, _, _, _) = MeetingWindow();
        var assessment = CallControlHeuristics.Assess(root);
        var window = new TeamsWindow(new IntPtr(0x1234), 42, "Meet now | Microsoft Teams", "TeamsWebView", true, false, false, IntPtr.Zero);
        var capture = new WindowCapture(window, root, root.SelfAndDescendants().Count(), false, TimeSpan.FromMilliseconds(12), null, assessment);
        return new DumpData(
            "test", At, "0.1.0", "26304.1207", "Windows",
            [capture],
            withMeeting ? capture : null,
            withMeeting ? bar : null,
            withMeeting ? CallControlHeuristics.ControlBarButtons(bar) : [],
            IncludeAllTrees: false);
    }
}
