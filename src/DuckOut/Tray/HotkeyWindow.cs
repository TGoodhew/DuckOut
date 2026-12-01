using System.Runtime.InteropServices;
using DuckOut.Config;
using DuckOut.Infrastructure;
using DuckOut.Native;

namespace DuckOut.Tray;

/// <summary>A message-only window that owns the global hotkey (RegisterHotKey).</summary>
internal sealed class HotkeyWindow : NativeWindow, IDisposable
{
    private const int HotkeyId = 0xD0C;
    private static readonly IntPtr HwndMessage = new(-3);

    private bool _registered;

    public HotkeyWindow() => CreateHandle(new CreateParams { Caption = "DuckOut hotkey", Parent = HwndMessage });

    /// <summary>Raised on the UI thread with the clock time (ms) the WM_HOTKEY arrived.</summary>
    public event Action<long>? Pressed;

    public Hotkey? Current { get; private set; }

    /// <returns>0 on success, otherwise the Win32 error (1409 = another app owns it).</returns>
    public int Register(Hotkey hotkey)
    {
        Unregister();
        if (NativeMethods.RegisterHotKey(Handle, HotkeyId, (uint)hotkey.Modifiers | NativeMethods.MOD_NOREPEAT, hotkey.VirtualKey))
        {
            _registered = true;
            Current = hotkey;
            return 0;
        }
        return Marshal.GetLastWin32Error();
    }

    public void Unregister()
    {
        if (_registered)
        {
            NativeMethods.UnregisterHotKey(Handle, HotkeyId);
            _registered = false;
            Current = null;
        }
    }

    public void Dispose()
    {
        Unregister();
        DestroyHandle();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == NativeMethods.WM_HOTKEY && m.WParam.ToInt32() == HotkeyId)
        {
            Pressed?.Invoke(SystemClock.Timestamp());
            return;
        }
        base.WndProc(ref m);
    }
}
