using System.Drawing;
using DuckOut.Config;
using DuckOut.Tray;

namespace DuckOut.Tests;

public class TrayTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "DuckOutTests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    // ---- overlay ----

    [Theory]
    [InlineData(5000, "Hidden — 5")]
    [InlineData(4999, "Hidden — 5")]
    [InlineData(4001, "Hidden — 5")]
    [InlineData(4000, "Hidden — 4")]
    [InlineData(1, "Hidden — 1")]
    [InlineData(10000, "Hidden — 10")]
    [InlineData(0, "Restoring…")]
    [InlineData(-300, "Restoring…")]
    public void Overlay_Text(int remainingMs, string expected) =>
        Assert.Equal(expected, CountdownOverlay.FormatText(TimeSpan.FromMilliseconds(remainingMs)));

    [Theory]
    [InlineData("TopLeft", 124, 74)]
    [InlineData("TopRight", 1776, 74)]
    [InlineData("BottomLeft", 124, 966)]
    [InlineData("BottomRight", 1776, 966)]
    public void Overlay_Placement(string corner, int x, int y)
    {
        // Working area 100,50 → 2000,1050; overlay 200x60; margin 24.
        var area = new Rectangle(100, 50, 1900, 1000);
        var point = CountdownOverlay.Place(area, new Size(200, 60), Enum.Parse<OverlayCorner>(corner), 24);
        Assert.Equal(new Point(x, y), point);
    }

    // ---- start with Windows ----

    [Fact]
    public void StartupShortcut_CreateReadDelete()
    {
        var shortcut = new StartupShortcut(_dir);
        Assert.False(shortcut.Exists);
        Assert.Null(shortcut.Target());

        string target = Path.Combine(Environment.SystemDirectory, "notepad.exe");
        shortcut.Create(target);

        Assert.True(shortcut.Exists);
        Assert.Equal(Path.Combine(_dir, "DuckOut.lnk"), shortcut.ShortcutPath);
        Assert.Equal(target, shortcut.Target(), ignoreCase: true);

        shortcut.Delete();
        Assert.False(shortcut.Exists);
        shortcut.Delete(); // deleting twice is fine
    }

    [Fact]
    public void StartupShortcut_ForCurrentUser_IsInTheStartupFolder() =>
        Assert.Equal(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "DuckOut.lnk"),
            StartupShortcut.ForCurrentUser().ShortcutPath);

    // ---- hotkeys that would be dangerous in Teams ----

    [Theory]
    [InlineData("Ctrl+Space", "hold to unmute")]
    [InlineData("Ctrl+Shift+M", "mute/unmute")]
    [InlineData("Shift+Ctrl+O", "camera on/off")]
    [InlineData("Ctrl+Shift+H", "leave the meeting")]
    [InlineData("Ctrl+Shift+K", "raise hand")]
    [InlineData("Ctrl+Shift+E", "share screen")]
    public void Hotkey_RejectsTeamsShortcuts(string text, string action)
    {
        Assert.False(Hotkey.TryParse(text, out _, out var error));
        Assert.Contains(action, error);
    }

    [Theory]
    [InlineData("Ctrl+Alt+Shift+H")]
    [InlineData("Ctrl+Shift+Space")]
    [InlineData("Pause")]
    public void Hotkey_AllowsNearbyButDifferentCombos(string text) =>
        Assert.True(Hotkey.TryParse(text, out _, out _));

    [Fact]
    public void Settings_RejectTeamsShortcutHotkey()
    {
        var errors = SettingsStore.Validate(new DuckOutSettings { Hotkey = "Ctrl+Shift+H" });
        Assert.Contains(errors, e => e.Contains("leave the meeting", StringComparison.Ordinal));
    }

    // ---- new settings ----

    [Fact]
    public void Settings_OverlayDefaults()
    {
        var s = new DuckOutSettings();
        Assert.True(s.ShowOverlay);
        Assert.Equal(OverlayCorner.BottomRight, s.OverlayCorner);
    }

    [Fact]
    public void Settings_OverlayRoundTrip()
    {
        string path = Path.Combine(_dir, "appsettings.json");
        SettingsStore.Save(path, new DuckOutSettings { ShowOverlay = false, OverlayCorner = OverlayCorner.TopLeft });
        var loaded = SettingsStore.Load(path);
        Assert.Empty(loaded.Errors);
        Assert.False(loaded.Settings.ShowOverlay);
        Assert.Equal(OverlayCorner.TopLeft, loaded.Settings.OverlayCorner);
    }

    // ---- icons ----

    [Theory]
    [InlineData("tray-visible.ico")]
    [InlineData("tray-hidden.ico")]
    public void Icons_AreEmbedded_AndLoadAtTraySizes(string name)
    {
        using var stream = typeof(CountdownOverlay).Assembly.GetManifestResourceStream(name);
        Assert.NotNull(stream);
        using var icon = new Icon(stream, 16, 16);
        Assert.Equal(16, icon.Width);
    }
}
