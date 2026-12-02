using System.Diagnostics;
using System.Runtime.InteropServices;
using DuckOut.Cli;
using DuckOut.Config;
using DuckOut.Core;
using DuckOut.Discovery;
using DuckOut.Infrastructure;
using DuckOut.Native;
using DuckOut.Uia;

namespace DuckOut.Tray;

/// <summary>
/// The tray app: owns the NotifyIcon and its menu, the hotkey, the overlay, the UIA worker and the
/// coordinator. The coordinator calls back (as <see cref="INotifier"/> / <see cref="IHideIndicator"/>)
/// from the worker thread; everything visible is marshalled to the UI thread. Warnings are balloons
/// only: nothing DuckOut does on its own takes focus.
/// </summary>
internal sealed class TrayApplicationContext : ApplicationContext, INotifier, IHideIndicator
{
    private static readonly TimeSpan WatchInterval = TimeSpan.FromSeconds(15);
    private static readonly double[] DurationChoices = [3, 5, 10];

    private readonly FileLog _log;
    private readonly SynchronizationContext _ui;
    private readonly DuckOutSettings _settings;
    private readonly bool _settingsWritable;
    private readonly Icon _normalIcon;
    private readonly Icon _hiddenIcon;
    private readonly NotifyIcon _icon;
    private readonly CountdownOverlay _overlay;
    private readonly HotkeyWindow _hotkey;
    private readonly SerialWorker _worker;
    private readonly TeamsMeetingControls _controls;
    private readonly HideCoordinator _coordinator;
    private readonly System.Windows.Forms.Timer _watchTimer;
    private readonly StartupShortcut _startup = StartupShortcut.ForCurrentUser();

    private readonly List<(ToolStripMenuItem Item, double Seconds)> _durationItems = [];
    private readonly List<(ToolStripMenuItem Item, DeviceSelection Devices)> _deviceItems = [];
    private readonly ToolStripMenuItem _hotkeyItem;
    private readonly ToolStripMenuItem _startupItem;
    private readonly ToolStripMenuItem _dumpItem;

    private Action? _balloonClick;
    private bool _hidden;
    private bool _exiting;
    private bool _hotkeyDialogOpen;

    private readonly bool _dryRun;

    public TrayApplicationContext(SettingsLoadResult load, FileLog log, bool dryRun = false)
    {
        _log = log;
        _dryRun = dryRun;
        _settings = load.Settings;
        _settingsWritable = load.Errors.Count == 0;

        if (SynchronizationContext.Current is not WindowsFormsSynchronizationContext)
        {
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        }
        _ui = SynchronizationContext.Current!;

        _normalIcon = LoadIcon("tray-visible.ico");
        _hiddenIcon = LoadIcon("tray-hidden.ico");
        _overlay = new CountdownOverlay(log) { Corner = _settings.OverlayCorner, DryRun = dryRun };

        // ---- menu ----
        var menu = new ContextMenuStrip();
        var hideItem = new ToolStripMenuItem("Hide me now", null, (_, _) => RequestHide("tray menu"));
        hideItem.Font = new Font(hideItem.Font, FontStyle.Bold);
        menu.Items.Add(hideItem);
        menu.Items.Add(new ToolStripSeparator());

        var duration = new ToolStripMenuItem("Duration");
        foreach (double seconds in DurationChoices)
        {
            var item = new ToolStripMenuItem($"{seconds:0} seconds", null, (_, _) => SetDuration(seconds));
            _durationItems.Add((item, seconds));
            duration.DropDownItems.Add(item);
        }
        menu.Items.Add(duration);

        var devices = new ToolStripMenuItem("Devices");
        foreach (var (label, value) in new[]
                 {
                     ("Mic + Camera", DeviceSelection.MicAndCamera),
                     ("Mic only", DeviceSelection.MicOnly),
                     ("Camera only", DeviceSelection.CameraOnly),
                 })
        {
            var item = new ToolStripMenuItem(label, null, (_, _) => SetDevices(value));
            _deviceItems.Add((item, value));
            devices.DropDownItems.Add(item);
        }
        menu.Items.Add(devices);

        _hotkeyItem = new ToolStripMenuItem("Hotkey…", null, (_, _) => ChangeHotkey());
        menu.Items.Add(_hotkeyItem);
        menu.Items.Add(new ToolStripSeparator());

        _dumpItem = new ToolStripMenuItem("Run discovery dump", null, (_, _) => RunDump());
        menu.Items.Add(_dumpItem);
        menu.Items.Add("Open log", null, (_, _) => OpenPath(_log.CurrentFile));
        menu.Items.Add("Open settings", null, (_, _) => OpenPath(AppPaths.SettingsPath));
        _startupItem = new ToolStripMenuItem("Start with Windows", null, (_, _) => ToggleStartup());
        menu.Items.Add(_startupItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => Exit());
        menu.Opening += (_, _) => RefreshMenu();

        _icon = new NotifyIcon
        {
            Icon = _normalIcon,
            Text = "DuckOut",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.BalloonTipClicked += (_, _) => _balloonClick?.Invoke();
        _icon.BalloonTipClosed += (_, _) => _balloonClick = null;

        // ---- engine ----
        _worker = new SerialWorker(log);
        _controls = new TeamsMeetingControls(SettingsStore.Compile(_settings), log);
        IMeetingControls controls = dryRun ? new DryRunMeetingControls(_controls, log) : _controls;
        _coordinator = new HideCoordinator(controls, new SystemClock(), new WorkerScheduler(_worker), this, this, log,
            SettingsStore.ToOptions(_settings));

        _hotkey = new HotkeyWindow();
        _hotkey.Pressed += pressedAt => _worker.Post(() => _coordinator.HotkeyPressed(pressedAt, "hotkey"));
        bool hotkeyOk = RegisterConfiguredHotkey();
        SetIdleTooltip();

        _watchTimer = new System.Windows.Forms.Timer { Interval = (int)WatchInterval.TotalMilliseconds };
        _watchTimer.Tick += (_, _) => _worker.Post(_coordinator.Watch);
        _watchTimer.Start();
        _worker.Post(_coordinator.Watch); // warm the cache now

        _log.Info($"DuckOut {Application.ProductVersion} started from {Environment.ProcessPath}. Settings: {AppPaths.SettingsPath}" +
                  (load.CreatedFile ? " (created with defaults)" : "") + (dryRun ? " DRY RUN: nothing will be pressed." : ""));
        _log.Info($"In effect: Hotkey={_settings.Hotkey}, DurationSeconds={_settings.DurationSeconds:0.#}, Devices={_settings.Devices}, " +
                  $"RepeatPress={_settings.RepeatPress}, Overlay={(_settings.ShowOverlay ? _settings.OverlayCorner.ToString() : "off")}, " +
                  $"Teams.ProcessName={_settings.Teams.ProcessName}, Teams.ConfirmTimeoutMs={_settings.Teams.ConfirmTimeoutMs}" +
                  (load.Errors.Count > 0 ? " (built-in defaults: the settings file has errors)" : ""));
        if (load.Errors.Count > 0)
        {
            foreach (var error in load.Errors)
            {
                _log.Warn($"Settings: {error}");
            }
            Warning("Settings problem: using defaults",
                string.Join(" ", load.Errors) + " DuckOut won't overwrite the file; fix it and restart.");
        }
        else if (hotkeyOk)
        {
            Info(dryRun ? "DuckOut is running (DRY RUN)" : "DuckOut is running",
                $"Press {_hotkey.Current} to hide from your Teams meeting for {_settings.DurationSeconds:0.#} s." +
                (dryRun ? " Dry run: it only logs what it would press." : ""));
        }
    }

    // ---- INotifier (called from the worker thread) ----

    public void Info(string title, string message) => Balloon(title, message, ToolTipIcon.Info, 4000);

    public void Warning(string title, string message) => Balloon(title, message, ToolTipIcon.Warning, 8000);

    public void Error(string title, string message)
    {
        Balloon(title, message, ToolTipIcon.Error, 15000);
        OnUi(() => _icon.Text = "DuckOut: CHECK TEAMS (restore failed)");
    }

    // ---- IHideIndicator (called from the worker thread) ----

    public void ShowHidden(TimeSpan remaining) => OnUi(() =>
    {
        _hidden = true;
        _icon.Icon = _hiddenIcon;
        _icon.Text = "DuckOut: you're hidden";
        if (_settings.ShowOverlay)
        {
            _overlay.Corner = _settings.OverlayCorner;
            _overlay.ShowCountdown(remaining);
        }
    });

    public void ShowVisible() => OnUi(() =>
    {
        _hidden = false;
        _icon.Icon = _normalIcon;
        _overlay.HideCountdown();
        SetIdleTooltip();
    });

    // ---- menu actions (UI thread) ----

    private void RequestHide(string trigger)
    {
        long pressedAt = SystemClock.Timestamp();
        _worker.Post(() => _coordinator.HotkeyPressed(pressedAt, trigger));
    }

    private void SetDuration(double seconds)
    {
        _settings.DurationSeconds = seconds;
        ApplyAndSave($"Duration set to {seconds:0} s.");
    }

    private void SetDevices(DeviceSelection devices)
    {
        _settings.Devices = devices;
        ApplyAndSave($"Devices set to {devices}.");
    }

    private void ApplyAndSave(string logMessage)
    {
        var options = SettingsStore.ToOptions(_settings);
        _worker.Post(() => _coordinator.Options = options);
        _log.Info(logMessage);
        SaveSettings();
    }

    private void SaveSettings()
    {
        if (!_settingsWritable)
        {
            Warning("Change not saved", "appsettings.json has errors, so DuckOut won't overwrite it. The change lasts until DuckOut restarts.");
            return;
        }
        try
        {
            SettingsStore.Save(AppPaths.SettingsPath, _settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Error("Couldn't save settings.", ex);
            Warning("Change not saved", $"Couldn't write appsettings.json: {ex.Message}");
        }
    }

    private void ChangeHotkey()
    {
        if (_hotkeyDialogOpen)
        {
            return;
        }
        _hotkeyDialogOpen = true;
        var previous = _hotkey.Current;

        // Free the current key so pressing it in the dialog doesn't hide you.
        _hotkey.Unregister();
        try
        {
            using var dialog = new HotkeyDialog(previous, candidate =>
            {
                int result = _hotkey.Register(candidate);
                return result == 0 ? null : DescribeRegistrationFailure(candidate, result);
            });

            if (dialog.ShowDialog() == DialogResult.OK && dialog.Chosen is { } chosen)
            {
                _settings.Hotkey = chosen.ToString();
                _log.Info($"Hotkey changed from {previous?.ToString() ?? "(none)"} to {chosen}.");
                SaveSettings();
                Info("Hotkey changed", $"Press {chosen} to hide.");
            }
            else if (previous is { } old && _hotkey.Register(old) != 0)
            {
                Error("Hotkey lost", $"Couldn't re-register {old}. Use \"Hotkey…\" to pick another.");
            }
        }
        finally
        {
            _hotkeyDialogOpen = false;
            SetIdleTooltip();
        }
    }

    private void RunDump()
    {
        _dumpItem.Enabled = false;
        Info("Discovery dump", "Reading the Teams window. This takes a second or two…");
        _worker.Post(() =>
        {
            DumpResult result;
            try
            {
                result = DumpCommand.Execute(new CommandLineOptions { Mode = RunMode.Dump, Label = "tray" }, TextWriter.Null);
            }
            catch (Exception ex) when (UiaErrors.IsUiaFailure(ex) || ex is IOException)
            {
                _log.Error("Discovery dump failed.", ex);
                OnUi(() => _dumpItem.Enabled = true);
                Warning("Discovery dump failed", ex.Message);
                return;
            }

            _log.Info($"Discovery dump: exit {result.ExitCode}, {result.TextPath ?? "no file"}.");
            OnUi(() =>
            {
                _dumpItem.Enabled = true;
                if (result.TextPath is null)
                {
                    Info("No dump written", "Teams isn't running.");
                    return;
                }
                string path = result.TextPath;
                ShowBalloonNow("Discovery dump written",
                    (result.MeetingTitle is null ? "No meeting window was found; the dump has every Teams window. " : "") +
                    "Click to show the file.",
                    ToolTipIcon.Info, 8000, () => ShowInExplorer(path));
            });
        });
    }

    private void ToggleStartup()
    {
        try
        {
            if (_startup.Exists)
            {
                _startup.Delete();
                _log.Info($"Start with Windows: off (removed {_startup.ShortcutPath}).");
            }
            else
            {
                string exe = Environment.ProcessPath ?? Application.ExecutablePath;
                _startup.Create(exe);
                _log.Info($"Start with Windows: on ({_startup.ShortcutPath} -> {exe}).");
            }
        }
        catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException)
        {
            _log.Error("Couldn't change Start with Windows.", ex);
            Warning("Start with Windows", $"Couldn't change the Startup shortcut: {ex.Message}");
        }
        RefreshMenu();
    }

    private void RefreshMenu()
    {
        foreach (var (item, seconds) in _durationItems)
        {
            item.Checked = Math.Abs(seconds - _settings.DurationSeconds) < 0.01;
        }
        foreach (var (item, devices) in _deviceItems)
        {
            item.Checked = devices == _settings.Devices;
        }
        _hotkeyItem.Text = $"Hotkey… ({_hotkey.Current?.ToString() ?? "none"})";
        _startupItem.Checked = _startup.Exists;
        _startupItem.ToolTipText = _startup.Exists ? _startup.Target() : null;
    }

    private bool RegisterConfiguredHotkey()
    {
        if (!Hotkey.TryParse(_settings.Hotkey, out var hotkey, out string? error))
        {
            _log.Error($"Hotkey '{_settings.Hotkey}' is invalid: {error}");
            Error("Hotkey not set", $"'{_settings.Hotkey}' can't be used: {error} Use \"Hotkey…\" in the tray menu.");
            return false;
        }

        int result = _hotkey.Register(hotkey);
        if (result == 0)
        {
            _log.Info($"Hotkey {hotkey} registered.");
            return true;
        }

        string why = DescribeRegistrationFailure(hotkey, result);
        _log.Error($"Hotkey registration failed: {why}");
        Error("Hotkey not available", $"{why} Use \"Hotkey…\" in the tray menu to pick another. \"Hide me now\" still works.");
        return false;
    }

    private static string DescribeRegistrationFailure(Hotkey hotkey, int win32Error) =>
        win32Error == NativeMethods.ERROR_HOTKEY_ALREADY_REGISTERED
            ? $"{hotkey} is already used by another app."
            : $"Windows refused {hotkey} (error {win32Error}).";

    // ---- helpers ----

    private void SetIdleTooltip()
    {
        if (_hidden)
        {
            return;
        }
        string text = _hotkey.Current is { } hk ? $"DuckOut: press {hk} to hide" : "DuckOut: no hotkey (use the menu)";
        _icon.Text = _dryRun ? text + " (dry run)" : text;
    }

    private void Balloon(string title, string message, ToolTipIcon icon, int timeoutMs) =>
        OnUi(() => ShowBalloonNow(title, message, icon, timeoutMs, null));

    private void ShowBalloonNow(string title, string message, ToolTipIcon icon, int timeoutMs, Action? onClick)
    {
        _balloonClick = onClick;
        _icon.ShowBalloonTip(timeoutMs, title, message, icon);
    }

    private void OnUi(Action action) =>
        _ui.Post(_ =>
        {
            if (!_exiting)
            {
                action();
            }
        }, null);

    private void OpenPath(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
            }
            else
            {
                Info("Nothing there yet", path);
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            _log.Warn($"Couldn't open {path}: {ex.Message}");
        }
    }

    private void ShowInExplorer(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            _log.Warn($"Couldn't open Explorer: {ex.Message}");
        }
    }

    private static Icon LoadIcon(string name)
    {
        using var stream = typeof(TrayApplicationContext).Assembly.GetManifestResourceStream(name)
                           ?? throw new InvalidOperationException($"Embedded icon {name} is missing.");
        return new Icon(stream, SystemInformation.SmallIconSize);
    }

    private void Exit()
    {
        _watchTimer.Stop();

        // Never leave someone muted because they quit mid-hide.
        if (!_worker.Invoke(() => _coordinator.Restore("DuckOut is exiting"), TimeSpan.FromSeconds(5)))
        {
            _log.Warn("Restore on exit didn't finish within 5 s.");
        }
        _worker.Invoke(_controls.Dispose, TimeSpan.FromSeconds(2));

        _exiting = true;
        _hotkey.Dispose();
        _icon.Visible = false;
        _icon.Dispose();
        _overlay.Dispose();
        _normalIcon.Dispose();
        _hiddenIcon.Dispose();
        _worker.Dispose();
        _watchTimer.Dispose();
        _log.Info("DuckOut exited.");
        ExitThread();
    }
}
