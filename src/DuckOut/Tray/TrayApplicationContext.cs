using System.Diagnostics;
using DuckOut.Config;
using DuckOut.Core;
using DuckOut.Infrastructure;
using DuckOut.Native;
using DuckOut.Uia;

namespace DuckOut.Tray;

/// <summary>
/// The tray app: owns the NotifyIcon, the hotkey, the UIA worker and the coordinator. The coordinator
/// calls back (as <see cref="INotifier"/> / <see cref="IHideIndicator"/>) from the worker thread;
/// everything visible is marshalled to the UI thread. Balloons only: nothing here steals focus.
/// </summary>
internal sealed class TrayApplicationContext : ApplicationContext, INotifier, IHideIndicator
{
    private static readonly TimeSpan WatchInterval = TimeSpan.FromSeconds(15);

    private readonly FileLog _log;
    private readonly SynchronizationContext _ui;
    private readonly NotifyIcon _icon;
    private readonly HotkeyWindow _hotkey;
    private readonly SerialWorker _worker;
    private readonly TeamsMeetingControls _controls;
    private readonly HideCoordinator _coordinator;
    private readonly System.Windows.Forms.Timer _watchTimer;
    private bool _exiting;

    public TrayApplicationContext(SettingsLoadResult load, FileLog log)
    {
        _log = log;
        var settings = load.Settings;

        if (SynchronizationContext.Current is not WindowsFormsSynchronizationContext)
        {
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        }
        _ui = SynchronizationContext.Current!;

        var menu = new ContextMenuStrip();
        menu.Items.Add("Hide me now", null, (_, _) => RequestHide("tray menu"));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Open log", null, (_, _) => OpenFile(_log.CurrentFile));
        menu.Items.Add("Open settings", null, (_, _) => OpenFile(AppPaths.SettingsPath));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => Exit());

        _icon = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "DuckOut",
            ContextMenuStrip = menu,
            Visible = true,
        };

        _worker = new SerialWorker(log);
        _controls = new TeamsMeetingControls(SettingsStore.Compile(settings), log);
        _coordinator = new HideCoordinator(_controls, new SystemClock(), new WorkerScheduler(_worker), this, this, log,
            SettingsStore.ToOptions(settings));

        _hotkey = new HotkeyWindow();
        _hotkey.Pressed += pressedAt => _worker.Post(() => _coordinator.HotkeyPressed(pressedAt, "hotkey"));
        bool hotkeyOk = RegisterHotkey(settings.Hotkey);

        _watchTimer = new System.Windows.Forms.Timer { Interval = (int)WatchInterval.TotalMilliseconds };
        _watchTimer.Tick += (_, _) => _worker.Post(_coordinator.Watch);
        _watchTimer.Start();
        _worker.Post(_coordinator.Watch); // warm the cache now

        _log.Info($"DuckOut {Application.ProductVersion} started. Settings: {AppPaths.SettingsPath}" +
                  (load.CreatedFile ? " (created with defaults)" : ""));
        if (load.Errors.Count > 0)
        {
            foreach (var error in load.Errors)
            {
                _log.Warn($"Settings: {error}");
            }
            Warning("Settings problem: using defaults", string.Join(" ", load.Errors));
        }
        else if (hotkeyOk)
        {
            Info("DuckOut is running", $"Press {settings.Hotkey} to hide from your Teams meeting for {settings.DurationSeconds:0.#} s.");
        }
    }

    // ---- INotifier (called from the worker thread) ----

    public void Info(string title, string message) => Balloon(title, message, ToolTipIcon.Info, 4000);

    public void Warning(string title, string message) => Balloon(title, message, ToolTipIcon.Warning, 8000);

    public void Error(string title, string message)
    {
        Balloon(title, message, ToolTipIcon.Error, 15000);
        SetTooltip("DuckOut: CHECK TEAMS (restore failed)");
    }

    // ---- IHideIndicator (called from the worker thread) ----

    public void ShowHidden(TimeSpan remaining) => SetTooltip($"DuckOut: hidden ({remaining.TotalSeconds:0.#} s)");

    public void ShowVisible() => SetTooltip("DuckOut");

    private void RequestHide(string trigger)
    {
        long pressedAt = SystemClock.Timestamp();
        _worker.Post(() => _coordinator.HotkeyPressed(pressedAt, trigger));
    }

    private bool RegisterHotkey(string text)
    {
        if (!Hotkey.TryParse(text, out var hotkey, out string? error))
        {
            _log.Error($"Hotkey '{text}' is invalid: {error}");
            Error("Hotkey not set", $"'{text}' isn't a valid hotkey: {error} Fix \"Hotkey\" in settings and restart DuckOut.");
            return false;
        }

        int result = _hotkey.Register(hotkey);
        if (result == 0)
        {
            _log.Info($"Hotkey {hotkey} registered.");
            return true;
        }

        string why = result == NativeMethods.ERROR_HOTKEY_ALREADY_REGISTERED
            ? $"{hotkey} is already used by another app."
            : $"Windows refused {hotkey} (error {result}).";
        _log.Error($"Hotkey registration failed: {why}");
        Error("Hotkey not available", $"{why} Choose another \"Hotkey\" in settings and restart DuckOut. \"Hide me now\" in this menu still works.");
        return false;
    }

    private void Balloon(string title, string message, ToolTipIcon icon, int timeoutMs) =>
        _ui.Post(_ =>
        {
            if (!_exiting)
            {
                _icon.ShowBalloonTip(timeoutMs, title, message, icon);
            }
        }, null);

    private void SetTooltip(string text) =>
        _ui.Post(_ =>
        {
            if (!_exiting)
            {
                _icon.Text = text.Length > 127 ? text[..127] : text;
            }
        }, null);

    private void OpenFile(string path)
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
        _worker.Dispose();
        _watchTimer.Dispose();
        _log.Info("DuckOut exited.");
        ExitThread();
    }
}
