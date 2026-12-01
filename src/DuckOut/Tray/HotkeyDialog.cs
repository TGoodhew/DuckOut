using DuckOut.Config;

namespace DuckOut.Tray;

/// <summary>
/// "Hotkey…": press the new combination; DuckOut checks it parses, isn't a Teams shortcut, and that
/// Windows will register it before accepting. Opened only by the user, so taking focus is expected.
/// </summary>
internal sealed class HotkeyDialog : Form
{
    private readonly TextBox _capture;
    private readonly Label _message;
    private readonly Button _ok;
    private readonly Func<Hotkey, string?> _tryApply;
    private Hotkey? _candidate;

    /// <param name="current">The hotkey in use now.</param>
    /// <param name="tryApply">Registers the hotkey; returns null on success or an error to show.</param>
    public HotkeyDialog(Hotkey? current, Func<Hotkey, string?> tryApply)
    {
        _tryApply = tryApply;

        Text = "DuckOut hotkey";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = true;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);
        Font = new Font("Segoe UI", 9.5f);
        KeyPreview = false;

        var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill };
        layout.Controls.Add(new Label
        {
            AutoSize = true,
            MaximumSize = new Size(380, 0),
            Text = $"Click in the box and press the new key or key combination.\nCurrent hotkey: {current?.ToString() ?? "(none)"}",
            Margin = new Padding(0, 0, 0, 8),
        });

        _capture = new TextBox
        {
            ReadOnly = true,
            Width = 380,
            Font = new Font("Segoe UI", 12f, FontStyle.Bold),
            TextAlign = HorizontalAlignment.Center,
            Text = current?.ToString() ?? "",
            ShortcutsEnabled = false,
        };
        _capture.KeyDown += OnCaptureKeyDown;
        _capture.PreviewKeyDown += (_, e) => e.IsInputKey = true; // let Tab, arrows etc. be captured too
        layout.Controls.Add(_capture);

        _message = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(380, 0),
            ForeColor = Color.Firebrick,
            Margin = new Padding(0, 8, 0, 8),
            Text = "Tip: Pause, Scroll Lock or F13–F24 are good choices.",
        };
        layout.Controls.Add(_message);

        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        _ok = new Button { Text = "OK", AutoSize = true, Enabled = false };
        _ok.Click += (_, _) => Accept();
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(_ok);
        layout.Controls.Add(buttons);

        Controls.Add(layout);
        CancelButton = cancel;
    }

    public Hotkey? Chosen { get; private set; }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Activate();
        _capture.Focus();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _capture.Font.Dispose();
        }
        base.Dispose(disposing);
    }

    private void OnCaptureKeyDown(object? sender, KeyEventArgs e)
    {
        e.SuppressKeyPress = true;
        e.Handled = true;

        var key = e.KeyCode;
        if (key is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin)
        {
            return; // wait for the actual key
        }

        var modifiers = HotkeyModifiers.None;
        if (e.Control) { modifiers |= HotkeyModifiers.Control; }
        if (e.Alt) { modifiers |= HotkeyModifiers.Alt; }
        if (e.Shift) { modifiers |= HotkeyModifiers.Shift; }
        if (IsWinDown()) { modifiers |= HotkeyModifiers.Win; } // KeyEventArgs doesn't report the Win key

        string text = new Hotkey(modifiers, key).ToString();
        _capture.Text = text;
        if (Hotkey.TryParse(text, out var parsed, out string? error))
        {
            _candidate = parsed;
            _ok.Enabled = true;
            _message.ForeColor = SystemColors.ControlText;
            _message.Text = $"Press OK to use {parsed}.";
        }
        else
        {
            _candidate = null;
            _ok.Enabled = false;
            _message.ForeColor = Color.Firebrick;
            _message.Text = error;
        }
    }

    private void Accept()
    {
        if (_candidate is not { } candidate)
        {
            return;
        }

        string? error = _tryApply(candidate);
        if (error is not null)
        {
            _message.ForeColor = Color.Firebrick;
            _message.Text = error;
            return;
        }

        Chosen = candidate;
        DialogResult = DialogResult.OK;
        Close();
    }

    private static bool IsWinDown() =>
        (Native.KeyState.GetKeyState(0x5B) & 0x8000) != 0 || (Native.KeyState.GetKeyState(0x5C) & 0x8000) != 0;
}
