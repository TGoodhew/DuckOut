using DuckOut.Config;
using DuckOut.Core;

namespace DuckOut.Tests;

public class ConfigTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "DuckOutTests-" + Guid.NewGuid().ToString("N"));
    private string SettingsPath => Path.Combine(_dir, "appsettings.json");

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    // ---- state rules from the Phase 1 dumps ----

    [Theory]
    [InlineData("Mute mic", "On")]
    [InlineData("Unmute mic", "Off")]
    [InlineData("mute MIC", "On")]
    [InlineData("Mute mic (Ctrl+Shift+M)", "On")]
    [InlineData("Unmute mic (Ctrl+Shift+M)", "Off")]
    [InlineData("Microphone", "Unknown")]
    [InlineData("Mic disabled", "Unknown")]
    [InlineData("", "Unknown")]
    public void MicRule(string name, string expected) =>
        Assert.Equal(Enum.Parse<DeviceState>(expected), DefaultRules().For(Device.Mic).StateRule.Evaluate(name, true, true).State);

    [Theory]
    [InlineData("Turn camera off", "On")]
    [InlineData("Turn camera on", "Off")]
    [InlineData("Turn camera on (Ctrl+Shift+O)", "Off")]
    [InlineData("Camera", "Unknown")]
    [InlineData("Turn camera onward", "Unknown")]
    [InlineData("Open video options", "Unknown")]
    public void CameraRule(string name, string expected) =>
        Assert.Equal(Enum.Parse<DeviceState>(expected), DefaultRules().For(Device.Camera).StateRule.Evaluate(name, true, true).State);

    [Fact]
    public void Rule_DisabledOrNotInvokable_IsUnknown()
    {
        var rule = DefaultRules().For(Device.Mic).StateRule;
        Assert.Equal(DeviceState.Unknown, rule.Evaluate("Mute mic", isEnabled: false, canInvoke: true).State);
        Assert.Equal(DeviceState.Unknown, rule.Evaluate("Mute mic", isEnabled: true, canInvoke: false).State);
    }

    [Fact]
    public void Rule_MatchingBothPatterns_IsUnknown()
    {
        var s = new DuckOutSettings();
        s.Selectors[Device.Mic].OnNameRegex = "mic";
        s.Selectors[Device.Mic].OffNameRegex = "mic";
        Assert.Equal(DeviceState.Unknown, SettingsStore.Compile(s).For(Device.Mic).StateRule.Evaluate("Mute mic", true, true).State);
    }

    [Fact]
    public void DefaultMatchers_TryAutomationIdFirst()
    {
        var mic = DefaultRules().For(Device.Mic).Matchers;
        Assert.Equal("microphone-button", mic[0].AutomationId);
        Assert.NotNull(mic[1].NameRegex);
        Assert.Equal("video-button", DefaultRules().For(Device.Camera).Matchers[0].AutomationId);
    }

    // ---- load / save / validate ----

    [Fact]
    public void Load_MissingFile_CreatesDefaults()
    {
        var result = SettingsStore.Load(SettingsPath);

        Assert.True(result.CreatedFile);
        Assert.Empty(result.Errors);
        Assert.True(File.Exists(SettingsPath));
        Assert.Equal("Pause", result.Settings.Hotkey);
        Assert.Equal(5, result.Settings.DurationSeconds);
        string json = File.ReadAllText(SettingsPath);
        Assert.Contains("\"microphone-button\"", json);
        Assert.Contains("\"MicAndCamera\"", json);
        Assert.Contains("\"Extend\"", json);
    }

    [Fact]
    public void Load_MissingFile_WithoutCreate_WritesNothing()
    {
        SettingsStore.Load(SettingsPath, createIfMissing: false);
        Assert.False(File.Exists(SettingsPath));
    }

    [Fact]
    public void RoundTrip()
    {
        var s = new DuckOutSettings { Hotkey = "Ctrl+Alt+F13", DurationSeconds = 10, Devices = DeviceSelection.MicOnly, RepeatPress = RepeatPressBehavior.RestoreNow };
        SettingsStore.Save(SettingsPath, s);

        var loaded = SettingsStore.Load(SettingsPath).Settings;
        Assert.Equal("Ctrl+Alt+F13", loaded.Hotkey);
        Assert.Equal(10, loaded.DurationSeconds);
        Assert.Equal(DeviceSelection.MicOnly, loaded.Devices);
        Assert.Equal(RepeatPressBehavior.RestoreNow, loaded.RepeatPress);
    }

    [Fact]
    public void Load_PartialFile_FillsInDefaults_AndAllowsComments()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(SettingsPath, """
            {
              // only change the duration
              "DurationSeconds": 3,
            }
            """);

        var result = SettingsStore.Load(SettingsPath);
        Assert.Empty(result.Errors);
        Assert.Equal(3, result.Settings.DurationSeconds);
        Assert.Equal("Pause", result.Settings.Hotkey);
        Assert.Equal(2, result.Settings.Selectors.Count);
    }

    [Fact]
    public void Load_CustomSelectorForOneDevice_KeepsTheOtherDefault()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(SettingsPath, """
            { "Selectors": { "Mic": { "Matchers": [ { "AutomationId": "new-mic-id" } ],
                                      "OnNameRegex": "^Mute\\b", "OffNameRegex": "^Unmute\\b" } } }
            """);

        var rules = SettingsStore.Compile(SettingsStore.Load(SettingsPath).Settings);
        Assert.Equal("new-mic-id", rules.For(Device.Mic).Matchers.Single().AutomationId);
        Assert.Equal("video-button", rules.For(Device.Camera).Matchers[0].AutomationId);
    }

    [Theory]
    [InlineData("""{ "DurationSeconds": 0 }""", "DurationSeconds")]
    [InlineData("""{ "DurationSeconds": 61 }""", "DurationSeconds")]
    [InlineData("""{ "Hotkey": "Ctrl+Banana" }""", "Hotkey")]
    [InlineData("""{ "Teams": { "ConfirmTimeoutMs": 50 } }""", "ConfirmTimeoutMs")]
    [InlineData("""{ "Selectors": { "Mic": { "Matchers": [], "OnNameRegex": "a", "OffNameRegex": "b" } } }""", "at least one matcher")]
    [InlineData("""{ "Selectors": { "Mic": { "Matchers": [ { "AutomationId": "x", "NameRegex": "y" } ], "OnNameRegex": "a", "OffNameRegex": "b" } } }""", "exactly one")]
    [InlineData("""{ "Selectors": { "Mic": { "Matchers": [ { "AutomationId": "x" } ], "OnNameRegex": "(", "OffNameRegex": "b" } } }""", "valid regex")]
    [InlineData("""{ "Selectors": { "Mic": { "Matchers": [ { "AutomationId": "x" } ], "OnNameRegex": "a" } } }""", "OffNameRegex is required")]
    [InlineData("""{ "Devices": "Everything" }""", "can't be read")]
    [InlineData("""{ not json""", "can't be read")]
    public void Load_InvalidFile_UsesDefaults_ReportsError_AndLeavesTheFileAlone(string json, string expectedError)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(SettingsPath, json);

        var result = SettingsStore.Load(SettingsPath);

        Assert.Contains(result.Errors, e => e.Contains(expectedError, StringComparison.Ordinal));
        Assert.Equal(5, result.Settings.DurationSeconds);
        Assert.Equal("microphone-button", result.Settings.Selectors[Device.Mic].Matchers[0].AutomationId);
        Assert.Equal(json, File.ReadAllText(SettingsPath));
    }

    [Fact]
    public void ToOptions_MapsSettings()
    {
        var o = SettingsStore.ToOptions(new DuckOutSettings { DurationSeconds = 3, Devices = DeviceSelection.CameraOnly });
        Assert.Equal(TimeSpan.FromSeconds(3), o.Duration);
        Assert.Equal(DeviceSelection.CameraOnly, o.Devices);
        Assert.Equal(RepeatPressBehavior.Extend, o.RepeatPress);
        Assert.Equal(TimeSpan.FromMilliseconds(1500), o.ConfirmTimeout);
    }

    // ---- hotkeys ----

    [Theory]
    [InlineData("Pause", "Pause")]
    [InlineData("break", "Pause")]
    [InlineData("ScrollLock", "ScrollLock")]
    [InlineData("F13", "F13")]
    [InlineData("ctrl+alt+shift+h", "Ctrl+Alt+Shift+H")]
    [InlineData("Shift + Ctrl + Space", "Ctrl+Shift+Space")]
    [InlineData("Win+5", "Win+5")]
    [InlineData("Ctrl+F12", "Ctrl+F12")]
    public void Hotkey_Parses(string text, string normalised)
    {
        Assert.True(Hotkey.TryParse(text, out var hotkey, out var error), error);
        Assert.Equal(normalised, hotkey.ToString());
    }

    [Fact]
    public void Hotkey_PauseIsVirtualKey0x13_WithNoModifiers()
    {
        Assert.True(Hotkey.TryParse("Pause", out var hotkey, out _));
        Assert.Equal(0x13u, hotkey.VirtualKey);
        Assert.Equal(HotkeyModifiers.None, hotkey.Modifiers);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Ctrl+")]
    [InlineData("Ctrl+Alt")]
    [InlineData("Hyper+H")]
    [InlineData("Banana")]
    [InlineData("19")]
    [InlineData("F12")]
    public void Hotkey_Rejects(string text)
    {
        Assert.False(Hotkey.TryParse(text, out _, out var error));
        Assert.False(string.IsNullOrEmpty(error));
    }

    private static ControlRules DefaultRules() => SettingsStore.Compile(new DuckOutSettings());
}
