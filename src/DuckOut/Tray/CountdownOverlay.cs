using System.Runtime.InteropServices;
using DuckOut.Config;
using DuckOut.Core;
using DuckOut.Native;

namespace DuckOut.Tray;

/// <summary>
/// Small "🙈 Hidden — 4" badge in a screen corner while DuckOut has you hidden. It is topmost, never
/// takes focus or clicks (WS_EX_NOACTIVATE | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW), and is excluded
/// from screen capture so it never appears in a screen share.
///
/// Painted by hand: GDI can't fall back from Segoe UI to an emoji font inside one string, so the 🙈 is
/// drawn separately with Segoe UI Emoji (monochrome under GDI) and the text with Segoe UI.
/// </summary>
internal sealed class CountdownOverlay : Form
{
    public const string Emoji = "🙈";
    private const int MarginPx = 24;
    private const TextFormatFlags Flags =
        TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter;

    private readonly Font _emojiFont = new("Segoe UI Emoji", 15f, FontStyle.Regular, GraphicsUnit.Point);
    private readonly Font _textFont = new("Segoe UI", 15f, FontStyle.Bold, GraphicsUnit.Point);
    private readonly System.Windows.Forms.Timer _tick;
    private readonly ILog _log;
    private long _deadlineMs;
    private string _text = FormatText(TimeSpan.FromSeconds(5));
    private Rectangle _emojiRect;
    private Rectangle _textRect;

    public CountdownOverlay(ILog log)
    {
        _log = log;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.FromArgb(32, 32, 32);
        ForeColor = Color.White;
        Opacity = 0.92;
        DoubleBuffered = true;

        _tick = new System.Windows.Forms.Timer { Interval = 100 };
        _tick.Tick += (_, _) => UpdateText(Environment.TickCount64);
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public OverlayCorner Corner { get; set; } = OverlayCorner.BottomRight;

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TRANSPARENT |
                          NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_TOPMOST;
            return cp;
        }
    }

    /// <summary>Shows (or restarts) the countdown. Never activates the window.</summary>
    public void ShowCountdown(TimeSpan remaining)
    {
        _deadlineMs = Environment.TickCount64 + (long)remaining.TotalMilliseconds;
        _text = FormatText(remaining);
        var screen = Screen.FromPoint(Cursor.Position);
        ComputeLayout();
        Location = Place(screen.WorkingArea, Size, Corner, Scale(MarginPx));
        Invalidate();
        if (!Visible)
        {
            Show(); // ShowWithoutActivation => SW_SHOWNOACTIVATE
        }
        _tick.Start();
    }

    public void HideCountdown()
    {
        _tick.Stop();
        if (Visible)
        {
            Hide();
        }
    }

    /// <summary>The text after the emoji for <paramref name="remaining"/>: whole seconds, rounded up.</summary>
    internal static string FormatText(TimeSpan remaining) =>
        remaining <= TimeSpan.Zero
            ? "Restoring…"
            : $"Hidden — {((long)Math.Ceiling(remaining.TotalMilliseconds) + 999) / 1000}";

    /// <summary>Top-left position for a window of <paramref name="size"/> in a corner of <paramref name="area"/>.</summary>
    internal static Point Place(Rectangle area, Size size, OverlayCorner corner, int margin) => corner switch
    {
        OverlayCorner.TopLeft => new Point(area.Left + margin, area.Top + margin),
        OverlayCorner.TopRight => new Point(area.Right - margin - size.Width, area.Top + margin),
        OverlayCorner.BottomLeft => new Point(area.Left + margin, area.Bottom - margin - size.Height),
        _ => new Point(area.Right - margin - size.Width, area.Bottom - margin - size.Height),
    };

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);

        // Invisible to screen capture: never shows up in a screen share or recording.
        if (!NativeMethods.SetWindowDisplayAffinity(Handle, NativeMethods.WDA_EXCLUDEFROMCAPTURE))
        {
            _log.Warn($"SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE) failed (error {Marshal.GetLastWin32Error()}): the overlay could appear in screen shares.");
        }

        int round = NativeMethods.DWMWCP_ROUND;
        _ = NativeMethods.DwmSetWindowAttribute(Handle, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        TextRenderer.DrawText(e.Graphics, Emoji, _emojiFont, _emojiRect, ForeColor, Flags);
        TextRenderer.DrawText(e.Graphics, _text, _textFont, _textRect, ForeColor, Flags);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tick.Dispose();
            _emojiFont.Dispose();
            _textFont.Dispose();
        }
        base.Dispose(disposing);
    }

    /// <summary>Fixed size for the widest text, so the badge doesn't change width as it counts down.</summary>
    private void ComputeLayout()
    {
        int padX = Scale(14), padY = Scale(8), gap = Scale(8);
        var emoji = TextRenderer.MeasureText(Emoji, _emojiFont, Size.Empty, Flags);
        var widest = new[] { "Hidden — 10", "Restoring…" }
            .Select(t => TextRenderer.MeasureText(t, _textFont, Size.Empty, Flags))
            .Aggregate((a, b) => new Size(Math.Max(a.Width, b.Width), Math.Max(a.Height, b.Height)));
        int height = Math.Max(emoji.Height, widest.Height);

        _emojiRect = new Rectangle(padX, padY, emoji.Width, height);
        _textRect = new Rectangle(padX + emoji.Width + gap, padY, widest.Width, height);
        ClientSize = new Size(_textRect.Right + padX, height + 2 * padY);
    }

    private int Scale(int px) => LogicalToDeviceUnits(px);

    private void UpdateText(long nowMs)
    {
        string text = FormatText(TimeSpan.FromMilliseconds(_deadlineMs - nowMs));
        if (_text != text)
        {
            _text = text;
            Invalidate();
        }
    }
}
