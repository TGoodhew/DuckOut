using System.Globalization;
using System.Text;
using System.Text.Json;
using DuckOut.Teams;

namespace DuckOut.Discovery;

internal sealed record WindowCapture(
    TeamsWindow Window,
    ElementNode? Root,
    int NodeCount,
    bool Truncated,
    TimeSpan Elapsed,
    string? Error,
    WindowAssessment? Assessment);

internal sealed record DumpData(
    string? Label,
    DateTimeOffset CapturedAt,
    string DuckOutVersion,
    string TeamsVersion,
    string OsVersion,
    IReadOnlyList<WindowCapture> Windows,
    WindowCapture? Meeting,
    ElementNode? ControlBar,
    IReadOnlyList<ElementNode> ControlBarButtons,
    bool IncludeAllTrees);

internal static class DumpReport
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static string FileStem(DateTimeOffset capturedAt, string? label)
    {
        string stem = "dump-" + capturedAt.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        string safe = SanitizeLabel(label);
        return safe.Length > 0 ? $"{stem}-{safe}" : stem;
    }

    public static string SanitizeLabel(string? label)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            return "";
        }

        var sb = new StringBuilder();
        foreach (char c in label.Trim())
        {
            sb.Append(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '-');
        }
        string s = sb.ToString().Trim('-', '.');
        return s.Length > 40 ? s[..40] : s;
    }

    public static string FormatText(DumpData d)
    {
        var sb = new StringBuilder();
        sb.AppendLine("DuckOut discovery dump");
        sb.AppendLine(CultureInfo.InvariantCulture, $"Label:    {(string.IsNullOrWhiteSpace(d.Label) ? "(none)" : d.Label)}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"Captured: {d.CapturedAt:yyyy-MM-dd HH:mm:ss zzz}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"DuckOut:  {d.DuckOutVersion}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"Teams:    {(d.TeamsVersion.Length > 0 ? d.TeamsVersion : "(version unknown)")}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"OS:       {d.OsVersion}");
        sb.AppendLine();

        sb.AppendLine("== Teams top-level windows ==");
        for (int i = 0; i < d.Windows.Count; i++)
        {
            var w = d.Windows[i];
            string marker = ReferenceEquals(w, d.Meeting) ? "   <== MEETING WINDOW" : "";
            sb.AppendLine(CultureInfo.InvariantCulture,
                $"#{i + 1} hwnd={w.Window.HandleText} pid={w.Window.ProcessId} class=\"{Escape(w.Window.ClassName)}\" title=\"{Escape(w.Window.Title)}\" [{w.Window.StateText}]{marker}");
            if (w.Root is null && w.Error is null)
            {
                sb.AppendLine("     not scanned (hidden window)");
                continue;
            }
            sb.AppendLine(CultureInfo.InvariantCulture,
                $"     nodes={w.NodeCount}{(w.Truncated ? " (TRUNCATED)" : "")} walk={w.Elapsed.TotalMilliseconds:F0} ms call-controls: {w.Assessment?.Summary ?? "n/a"}{(w.Error is null ? "" : $" ERROR: {w.Error}")}");
        }
        sb.AppendLine();

        sb.AppendLine("== Meeting control bar: buttons (filtered) ==");
        if (d.Meeting is null)
        {
            sb.AppendLine("No meeting window found: no Teams window has a Leave button plus a mic or camera button.");
            sb.AppendLine("Every visible Teams window's full tree is included below so the controls can still be found by hand.");
        }
        else
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"Meeting window: \"{Escape(d.Meeting.Window.Title)}\" ({d.Meeting.Window.HandleText})");
            sb.AppendLine(CultureInfo.InvariantCulture, $"Control bar:    {(d.ControlBar is null ? "(not found)" : d.ControlBar.PathFromRoot())}");
            sb.AppendLine(CultureInfo.InvariantCulture, $"Buttons:        {d.ControlBarButtons.Count}");
            sb.AppendLine();
            for (int i = 0; i < d.ControlBarButtons.Count; i++)
            {
                AppendDetail(sb, i + 1, d.ControlBarButtons[i], d.ControlBar);
            }

            var elsewhere = d.Meeting.Assessment?.Candidates
                .Where(c => d.ControlBar is null || !c.Node.IsSelfOrDescendantOf(d.ControlBar))
                .ToList() ?? [];
            sb.AppendLine("== Other call-control look-alikes in the meeting window (outside the control bar) ==");
            if (elsewhere.Count == 0)
            {
                sb.AppendLine("(none)");
            }
            foreach (var (node, kind) in elsewhere)
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"[{kind}] {FormatLine(node)}");
                sb.AppendLine(CultureInfo.InvariantCulture, $"       path: {node.PathFromRoot()}");
            }
        }
        sb.AppendLine();

        foreach (var w in d.Windows)
        {
            bool include = ReferenceEquals(w, d.Meeting) || d.Meeting is null || d.IncludeAllTrees;
            if (!include || w.Root is null)
            {
                continue;
            }

            sb.AppendLine(CultureInfo.InvariantCulture, $"== Full UIA tree: \"{Escape(w.Window.Title)}\" ({w.Window.HandleText}), {w.NodeCount} nodes ==");
            foreach (var node in w.Root.SelfAndDescendants())
            {
                sb.Append(' ', node.Depth * 2).AppendLine(FormatLine(node));
            }
            if (w.Truncated)
            {
                sb.AppendLine("... TRUNCATED: raise --max-nodes to see the rest.");
            }
            sb.AppendLine();
        }

        return sb.ToString();
    }

    /// <summary>One compact line per element for the full tree; empty fields are left out.</summary>
    public static string FormatLine(ElementNode n)
    {
        var sb = new StringBuilder(n.ControlType.Length > 0 ? n.ControlType : "(unknown)");
        if (n.Name.Length > 0)
        {
            sb.Append(" \"").Append(Escape(n.Name)).Append('"');
        }
        Field(sb, "id", n.AutomationId);
        Field(sb, "class", n.ClassName);
        var patterns = n.Patterns.Where(p => p != "LegacyIAccessible").ToList();
        if (patterns.Count > 0)
        {
            sb.Append(" patterns=").Append(string.Join(",", patterns));
        }
        if (n.ToggleState is not null)
        {
            sb.Append(" toggle=").Append(n.ToggleState);
        }
        if (n.ExpandCollapseState is not null && n.Patterns.Contains("ExpandCollapse"))
        {
            sb.Append(" expand=").Append(n.ExpandCollapseState);
        }
        if (n.LegacyState is { } ls && (ls & 0x8u) != 0)
        {
            sb.Append(" PRESSED");
        }
        if (!n.IsEnabled)
        {
            sb.Append(" disabled");
        }
        if (n.IsOffscreen)
        {
            sb.Append(" offscreen");
        }
        if (n.HasKeyboardFocus)
        {
            sb.Append(" focused");
        }
        Field(sb, "help", n.HelpText);
        Field(sb, "desc", n.FullDescription);
        Field(sb, "aria", CompactAria(n.AriaProperties));
        Field(sb, "status", n.ItemStatus);
        if (n.Error is not null)
        {
            sb.Append(" ERROR=\"").Append(Escape(n.Error)).Append('"');
        }
        return sb.ToString();
    }

    public static string FormatJson(DumpData d)
    {
        var payload = new
        {
            label = d.Label,
            capturedAt = d.CapturedAt,
            duckOutVersion = d.DuckOutVersion,
            teamsVersion = d.TeamsVersion,
            meetingWindow = d.Meeting is null ? null : new { title = d.Meeting.Window.Title, className = d.Meeting.Window.ClassName },
            controlBar = d.ControlBar?.PathFromRoot(),
            buttons = d.ControlBarButtons.Select((b, i) => new
            {
                index = i + 1,
                kindGuess = CallControlHeuristics.Classify(b).ToString(),
                controlType = b.ControlType,
                name = b.Name,
                automationId = b.AutomationId,
                className = b.ClassName,
                patterns = b.Patterns,
                toggleState = b.ToggleState,
                expandCollapseState = b.ExpandCollapseState,
                legacyState = b.LegacyState is { } s ? LegacyStates.Describe(s) : null,
                legacyName = b.LegacyName,
                legacyDescription = b.LegacyDescription,
                legacyDefaultAction = b.LegacyDefaultAction,
                helpText = b.HelpText,
                fullDescription = b.FullDescription,
                ariaRole = b.AriaRole,
                ariaProperties = b.AriaProperties,
                itemStatus = b.ItemStatus,
                acceleratorKey = b.AcceleratorKey,
                isEnabled = b.IsEnabled,
                isOffscreen = b.IsOffscreen,
                pathInBar = RelativePath(b, d.ControlBar),
            }),
            windows = d.Windows.Select(w => new
            {
                handle = w.Window.HandleText,
                title = w.Window.Title,
                className = w.Window.ClassName,
                state = w.Window.StateText,
                nodeCount = w.NodeCount,
                truncated = w.Truncated,
                callControls = w.Assessment?.Summary,
                isMeeting = ReferenceEquals(w, d.Meeting),
                error = w.Error,
            }),
        };
        return JsonSerializer.Serialize(payload, JsonOptions);
    }

    private static void AppendDetail(StringBuilder sb, int index, ElementNode b, ElementNode? bar)
    {
        var kind = CallControlHeuristics.Classify(b);
        sb.AppendLine(CultureInfo.InvariantCulture, $"[{index}] {b.ControlType} \"{Escape(b.Name)}\"{(kind == CallControlKind.None ? "" : $"   (looks like: {kind})")}");
        Detail(sb, "AutomationId", b.AutomationId);
        Detail(sb, "ClassName", b.ClassName);
        Detail(sb, "LocalizedControlType", b.LocalizedControlType);
        Detail(sb, "Patterns", string.Join(", ", b.Patterns));
        Detail(sb, "ToggleState", b.ToggleState ?? "(no TogglePattern)");
        if (b.ExpandCollapseState is not null && b.Patterns.Contains("ExpandCollapse"))
        {
            Detail(sb, "ExpandCollapse", b.ExpandCollapseState);
        }
        Detail(sb, "IsEnabled", b.IsEnabled ? "True" : "False");
        Detail(sb, "IsOffscreen", b.IsOffscreen ? "True" : "False");
        Detail(sb, "Legacy State", b.LegacyState is { } s ? $"0x{s:X8} {LegacyStates.Describe(s)}" : "");
        Detail(sb, "Legacy Name", b.LegacyName == b.Name ? "" : b.LegacyName);
        Detail(sb, "Legacy Desc", b.LegacyDescription);
        Detail(sb, "Legacy Action", b.LegacyDefaultAction);
        Detail(sb, "HelpText", b.HelpText);
        Detail(sb, "FullDescription", b.FullDescription);
        Detail(sb, "AriaRole", b.AriaRole);
        Detail(sb, "AriaProperties", b.AriaProperties);
        Detail(sb, "ItemStatus", b.ItemStatus);
        Detail(sb, "AcceleratorKey", b.AcceleratorKey);
        Detail(sb, "AccessKey", b.AccessKey);
        Detail(sb, "Rect", b.BoundingRectangle);
        Detail(sb, "Path in bar", RelativePath(b, bar));
        sb.AppendLine();
    }

    private static readonly HashSet<string> AlwaysKeptAriaKeys = new(StringComparer.OrdinalIgnoreCase) { "pressed", "checked", "selected" };

    /// <summary>
    /// Chromium puts "readonly=…;expanded=false;multiline=false;…" on every element. For the one-line tree
    /// view, drop the <c>key=false</c> noise but always keep the state keys (pressed, checked, selected).
    /// </summary>
    public static string CompactAria(string aria)
    {
        if (aria.Length == 0)
        {
            return aria;
        }

        var kept = aria.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(pair =>
            {
                int eq = pair.IndexOf('=', StringComparison.Ordinal);
                if (eq < 0)
                {
                    return true;
                }
                string key = pair[..eq];
                string value = pair[(eq + 1)..];
                return AlwaysKeptAriaKeys.Contains(key) || !value.Equals("false", StringComparison.OrdinalIgnoreCase);
            });
        return string.Join(";", kept);
    }

    private static string RelativePath(ElementNode node, ElementNode? bar)
    {
        if (bar is null)
        {
            return node.PathFromRoot();
        }
        var chain = node.Ancestors().TakeWhile(a => !ReferenceEquals(a, bar)).Reverse().Append(node);
        return string.Join(" > ", chain.Select(n => n.ShortLabel()));
    }

    private static void Detail(StringBuilder sb, string label, string value)
    {
        if (value.Length > 0)
        {
            // Detail values aren't quoted, so only control characters need escaping.
            sb.Append("      ").Append(label.PadRight(21)).Append(": ").AppendLine(EscapeControl(value));
        }
    }

    private static void Field(StringBuilder sb, string name, string value)
    {
        if (value.Length > 0)
        {
            sb.Append(' ').Append(name).Append("=\"").Append(Escape(value)).Append('"');
        }
    }

    internal static string Escape(string s) =>
        EscapeControl(s.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal));

    internal static string EscapeControl(string s) =>
        s.Replace("\r", "\\r", StringComparison.Ordinal)
         .Replace("\n", "\\n", StringComparison.Ordinal)
         .Replace("\t", "\\t", StringComparison.Ordinal);
}
