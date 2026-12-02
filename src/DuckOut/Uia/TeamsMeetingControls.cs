using DuckOut.Config;
using DuckOut.Core;
using DuckOut.Native;
using DuckOut.Teams;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.UIA3;

namespace DuckOut.Uia;

/// <summary>
/// <see cref="IMeetingControls"/> over Windows UI Automation (FlaUI UIA3) against the Teams meeting window.
///
/// - Must be used from one thread only (the UIA worker); the UIA3Automation object is created there.
/// - The meeting window and both buttons are cached after the first lookup. A stale element (COM error,
///   or a name that suddenly reads as Unknown) is re-resolved once.
/// - Buttons are pressed with InvokePattern, which doesn't move the mouse or need keyboard focus.
///   If Teams grabs the foreground anyway, the previous window is put back afterwards.
/// </summary>
internal sealed class TeamsMeetingControls : IMeetingControls, IDisposable
{
    private const int WarmUpRetryMs = 300;
    private const int RetryAfterErrorWaitMs = 300;
    private const string MeetingWindowClass = "TeamsWebView";

    private readonly ILog _log;
    private readonly HashSet<IntPtr> _warmedWindows = [];
    private readonly Dictionary<Device, CachedButton?> _buttons = [];

    private ControlRules _rules;
    private UIA3Automation? _automation;
    private IntPtr _hwnd;
    private AutomationElement? _root;
    private string _title = "";
    private IntPtr _foregroundAtStart;

    public TeamsMeetingControls(ControlRules rules, ILog log)
    {
        _rules = rules;
        _log = log;
    }

    private UIA3Automation Automation => _automation ??= new UIA3Automation
    {
        // Don't let a hung Teams freeze the worker for UIA's default 20 s.
        TransactionTimeout = TimeSpan.FromSeconds(3),
        ConnectionTimeout = TimeSpan.FromSeconds(2),
    };

    public void UpdateRules(ControlRules rules)
    {
        _rules = rules;
        Invalidate();
    }

    public MeetingInfo? FindMeeting()
    {
        if (_root is not null && NativeMethods.IsWindow(_hwnd) && NativeMethods.IsWindowVisible(_hwnd))
        {
            return new MeetingInfo(IdOf(_hwnd), _title);
        }
        if (_root is not null)
        {
            _log.Info($"Meeting window {IdOf(_hwnd)} has gone.");
        }
        Invalidate();

        for (int pass = 0; pass < 2; pass++)
        {
            var teams = TeamsWindowFinder.Find(_rules.ProcessName);
            var windows = teams.Windows
                .Where(w => w.IsVisible)
                .OrderBy(w => w.ClassName == MeetingWindowClass ? 0 : 1)
                .ToList();
            if (windows.Count == 0)
            {
                return null;
            }

            foreach (var window in windows)
            {
                try
                {
                    var root = Automation.FromHandle(window.Handle);
                    foreach (var device in Enum.GetValues<Device>())
                    {
                        var button = Resolve(root, device);
                        if (button is null)
                        {
                            continue;
                        }

                        _hwnd = window.Handle;
                        _root = root;
                        _title = window.Title;
                        _buttons[device] = button;
                        _log.Info($"Meeting window {IdOf(_hwnd)} \"{_title}\" found by its {device} button ({button.FoundBy}); " +
                                  $"Teams {(teams.Version.Length > 0 ? teams.Version : "version unknown")}.");
                        return new MeetingInfo(IdOf(_hwnd), _title);
                    }
                }
                catch (Exception ex) when (UiaErrors.IsUiaFailure(ex))
                {
                    _log.Warn($"Couldn't search Teams window {window.HandleText}: {ex.GetType().Name}: {ex.Message}");
                }
            }

            // Chromium builds its accessibility tree lazily the first time a UIA client looks, so a window
            // we've never searched before gets one more look after a short pause.
            bool anyNew = windows.Any(w => _warmedWindows.Add(w.Handle));
            if (!anyNew)
            {
                break;
            }
            Thread.Sleep(WarmUpRetryMs);
        }
        return null;
    }

    public DeviceReading Read(Device device)
    {
        DeviceReading last = new(DeviceState.Unknown, "not read");
        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (_root is null || !NativeMethods.IsWindow(_hwnd))
            {
                Invalidate();
                return new DeviceReading(DeviceState.MeetingGone, "meeting window has gone");
            }

            CachedButton? button;
            try
            {
                button = _buttons.GetValueOrDefault(device) ?? (_buttons[device] = Resolve(_root, device));
            }
            catch (Exception ex) when (UiaErrors.IsUiaFailure(ex))
            {
                last = new DeviceReading(DeviceState.Unknown, $"couldn't search for the button: {ex.Message}");
                continue;
            }
            if (button is null)
            {
                last = new DeviceReading(DeviceState.Unknown, "button not found in the meeting window");
                continue;
            }

            try
            {
                string name = button.Element.Name ?? "";
                bool enabled = button.Element.IsEnabled;
                last = _rules.For(device).StateRule.Evaluate(name, enabled, button.CanInvoke);
            }
            catch (Exception ex) when (UiaErrors.IsUiaFailure(ex))
            {
                _buttons[device] = null;
                last = new DeviceReading(DeviceState.Unknown, $"button unreadable: {ex.GetType().Name}");
                continue;
            }

            if (last.State != DeviceState.Unknown)
            {
                return last;
            }

            // Unknown from a cached element may just mean it's stale: re-resolve once before giving up.
            _buttons[device] = null;
        }

        if (_root is not null && !NativeMethods.IsWindow(_hwnd))
        {
            Invalidate();
            return new DeviceReading(DeviceState.MeetingGone, "meeting window has gone");
        }
        return last;
    }

    public PressResult Press(Device device, DeviceState expectedBefore)
    {
        var button = _buttons.GetValueOrDefault(device);
        if (button is null)
        {
            return PressResult.Fail("button not found");
        }
        if (!button.CanInvoke)
        {
            return PressResult.Fail("button doesn't support Invoke");
        }

        try
        {
            button.Element.Patterns.Invoke.Pattern.Invoke();
            ReclaimForeground(device);
            return PressResult.Ok();
        }
        catch (Exception ex) when (UiaErrors.IsUiaFailure(ex))
        {
            _log.Warn($"{device}: Invoke failed ({ex.GetType().Name}: {ex.Message}). Re-checking before any retry.");
        }

        // Never toggle blind: the failed call may still have reached Teams. Give it a moment to show.
        var target = expectedBefore.Opposite();
        var deadline = Environment.TickCount64 + RetryAfterErrorWaitMs;
        DeviceReading now;
        do
        {
            _buttons[device] = null;
            now = Read(device);
            if (now.State == target)
            {
                return PressResult.Ok("took effect despite the error");
            }
            Thread.Sleep(30);
        }
        while (Environment.TickCount64 < deadline && now.State == expectedBefore);

        if (now.State != expectedBefore)
        {
            return PressResult.Fail($"state after the error is {now.State} ({now.Detail}); not retrying");
        }

        var fresh = _buttons.GetValueOrDefault(device);
        if (fresh is null || !fresh.CanInvoke)
        {
            return PressResult.Fail("button not available for a retry");
        }
        try
        {
            fresh.Element.Patterns.Invoke.Pattern.Invoke();
            ReclaimForeground(device);
            return PressResult.Ok("on retry");
        }
        catch (Exception ex) when (UiaErrors.IsUiaFailure(ex))
        {
            return PressResult.Fail($"Invoke failed twice: {ex.Message}");
        }
    }

    public void OperationStarting() => _foregroundAtStart = NativeMethods.GetForegroundWindow();

    public void OperationFinished()
    {
        // Chromium can activate its window a moment after Invoke returns: check once more at the end.
        ReclaimForeground(null);
        _foregroundAtStart = IntPtr.Zero;
    }

    /// <summary>
    /// Pressing a Teams button through UIA brings the meeting window to the front (seen in the live test).
    /// Put the window the user was in straight back, so keystrokes keep going where they were going.
    /// </summary>
    private void ReclaimForeground(Device? device)
    {
        var before = _foregroundAtStart;
        if (before == IntPtr.Zero || !NativeMethods.IsWindow(before))
        {
            return;
        }

        var now = NativeMethods.GetForegroundWindow();
        if (now == before)
        {
            return;
        }

        var sw = System.Diagnostics.Stopwatch.StartNew();
        bool restored = NativeMethods.SetForegroundWindow(before);
        string when = device is null ? "at the end of the operation" : $"after pressing {device}";
        if (restored)
        {
            _log.Info($"Teams took the foreground {when}; gave it back to {IdOf(before)} in {sw.Elapsed.TotalMilliseconds:F1} ms.");
        }
        else
        {
            _log.Warn($"Teams took the foreground {when}; couldn't give it back to {IdOf(before)}.");
        }
    }

    public void Dispose()
    {
        Invalidate();
        _automation?.Dispose();
        _automation = null;
    }

    private CachedButton? Resolve(AutomationElement root, Device device)
    {
        foreach (var matcher in _rules.For(device).Matchers)
        {
            AutomationElement? element;
            if (matcher.AutomationId is { } id)
            {
                element = root.FindFirstDescendant(cf => cf.ByAutomationId(id).And(cf.ByControlType(ControlType.Button)));
            }
            else
            {
                var regex = matcher.NameRegex!;
                element = root.FindAllDescendants(cf => cf.ByControlType(ControlType.Button))
                    .FirstOrDefault(b => regex.IsMatch(SafeName(b)));
            }

            if (element is not null)
            {
                return new CachedButton(element, element.Patterns.Invoke.IsSupported, matcher.ToString());
            }
        }
        return null;
    }

    private static string SafeName(AutomationElement element)
    {
        try
        {
            return element.Name ?? "";
        }
        catch (Exception ex) when (UiaErrors.IsUiaFailure(ex))
        {
            return "";
        }
    }

    private void Invalidate()
    {
        _root = null;
        _hwnd = IntPtr.Zero;
        _title = "";
        _buttons.Clear();
    }

    private static string IdOf(IntPtr hwnd) => $"0x{hwnd.ToInt64():X}";

    private sealed record CachedButton(AutomationElement Element, bool CanInvoke, string FoundBy);
}
