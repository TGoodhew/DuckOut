using System.Diagnostics;
using System.Globalization;
using DuckOut.Discovery;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Identifiers;
using FlaUI.UIA3;

namespace DuckOut.Uia;

internal sealed record CaptureResult(ElementNode? Root, int NodeCount, bool Truncated, TimeSpan Elapsed, string? Error);

/// <summary>
/// Copies a window's UIA tree into <see cref="ElementNode"/>s. Every property is fetched through a
/// CacheRequest, so each element costs one cross-process call instead of ~25. Read-only: it never
/// invokes anything or moves focus.
/// </summary>
internal sealed class UiaSnapshotter : IDisposable
{
    private const int MaxDepth = 120;

    private readonly UIA3Automation _automation = new();
    private readonly CacheRequest _cache;
    private readonly (string Name, PropertyId Availability)[] _patterns;

    private readonly PropertyId _controlType, _localizedControlType, _name, _automationId, _className, _frameworkId,
        _helpText, _fullDescription, _itemStatus, _ariaRole, _ariaProperties, _accessKey, _acceleratorKey,
        _boundingRectangle, _isEnabled, _isOffscreen, _hasKeyboardFocus,
        _toggleState, _expandCollapseState, _value,
        _legacyName, _legacyDescription, _legacyDefaultAction, _legacyState;

    public UiaSnapshotter()
    {
        _automation.TransactionTimeout = TimeSpan.FromSeconds(10);

        var e = _automation.PropertyLibrary.Element;
        var legacy = _automation.PropertyLibrary.LegacyIAccessible;
        _controlType = e.ControlType;
        _localizedControlType = e.LocalizedControlType;
        _name = e.Name;
        _automationId = e.AutomationId;
        _className = e.ClassName;
        _frameworkId = e.FrameworkId;
        _helpText = e.HelpText;
        _fullDescription = e.FullDescription;
        _itemStatus = e.ItemStatus;
        _ariaRole = e.AriaRole;
        _ariaProperties = e.AriaProperties;
        _accessKey = e.AccessKey;
        _acceleratorKey = e.AcceleratorKey;
        _boundingRectangle = e.BoundingRectangle;
        _isEnabled = e.IsEnabled;
        _isOffscreen = e.IsOffscreen;
        _hasKeyboardFocus = e.HasKeyboardFocus;
        _toggleState = _automation.PropertyLibrary.Toggle.ToggleState;
        _expandCollapseState = _automation.PropertyLibrary.ExpandCollapse.ExpandCollapseState;
        _value = _automation.PropertyLibrary.Value.Value;
        _legacyName = legacy.Name;
        _legacyDescription = legacy.Description;
        _legacyDefaultAction = legacy.DefaultAction;
        _legacyState = legacy.State;

        var pl = _automation.PatternLibrary;
        _patterns = new (string Name, PatternId Pattern)[]
            {
                ("Invoke", pl.InvokePattern),
                ("Toggle", pl.TogglePattern),
                ("ExpandCollapse", pl.ExpandCollapsePattern),
                ("SelectionItem", pl.SelectionItemPattern),
                ("Selection", pl.SelectionPattern),
                ("Value", pl.ValuePattern),
                ("Text", pl.TextPattern),
                ("Scroll", pl.ScrollPattern),
                ("Window", pl.WindowPattern),
                ("LegacyIAccessible", pl.LegacyIAccessiblePattern),
            }
            .Where(p => p.Pattern.AvailabilityProperty is not null)
            .Select(p => (p.Name, p.Pattern.AvailabilityProperty!))
            .ToArray();

        _cache = new CacheRequest
        {
            TreeScope = TreeScope.Element,
            AutomationElementMode = AutomationElementMode.Full,
        };
        foreach (var id in new[]
                 {
                     _controlType, _localizedControlType, _name, _automationId, _className, _frameworkId,
                     _helpText, _fullDescription, _itemStatus, _ariaRole, _ariaProperties, _accessKey, _acceleratorKey,
                     _boundingRectangle, _isEnabled, _isOffscreen, _hasKeyboardFocus,
                     _toggleState, _expandCollapseState, _value,
                     _legacyName, _legacyDescription, _legacyDefaultAction, _legacyState,
                 })
        {
            _cache.Add(id);
        }
        foreach (var (_, availability) in _patterns)
        {
            _cache.Add(availability);
        }
    }

    /// <summary>
    /// Chromium/WebView2 builds its accessibility tree lazily once it notices a UIA client, so the very
    /// first walk can come back sparse. Touch the tree once and let it settle before the real capture.
    /// </summary>
    public int WarmUp(IntPtr hwnd)
    {
        var root = _automation.FromHandle(hwnd);
        return root.FindAllDescendants(cf => cf.ByControlType(ControlType.Button)).Length;
    }

    public CaptureResult Capture(IntPtr hwnd, int maxNodes)
    {
        var stopwatch = Stopwatch.StartNew();
        try
        {
            using (_cache.Activate())
            {
                var rootElement = _automation.FromHandle(hwnd);
                var root = Read(rootElement);
                int count = 1;
                bool truncated = false;

                var stack = new Stack<(AutomationElement Element, ElementNode Node)>();
                stack.Push((rootElement, root));
                while (stack.Count > 0 && !truncated)
                {
                    var (element, node) = stack.Pop();
                    if (node.Depth >= MaxDepth)
                    {
                        node.Error = $"not walked: depth limit {MaxDepth}";
                        continue;
                    }

                    AutomationElement[] children;
                    try
                    {
                        children = element.FindAllChildren();
                    }
                    catch (Exception ex) when (IsUiaFailure(ex))
                    {
                        node.Error = $"children unreadable: {ex.GetType().Name}: {ex.Message}";
                        continue;
                    }

                    var added = new List<(AutomationElement, ElementNode)>(children.Length);
                    foreach (var child in children)
                    {
                        if (count >= maxNodes)
                        {
                            truncated = true;
                            break;
                        }
                        added.Add((child, node.AddChild(Read(child))));
                        count++;
                    }
                    for (int i = added.Count - 1; i >= 0; i--)
                    {
                        stack.Push(added[i]);
                    }
                }

                return new CaptureResult(root, count, truncated, stopwatch.Elapsed, null);
            }
        }
        catch (Exception ex) when (IsUiaFailure(ex))
        {
            return new CaptureResult(null, 0, false, stopwatch.Elapsed, $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    public void Dispose() => _automation.Dispose();

    private ElementNode Read(AutomationElement element)
    {
        var f = element.FrameworkAutomationElement;

        object? Raw(PropertyId id)
        {
            try
            {
                return f.TryGetPropertyValue(id, out object? value) ? value : null;
            }
            catch (Exception ex) when (IsUiaFailure(ex))
            {
                return null;
            }
        }

        string Str(PropertyId id) => Format(Raw(id));
        bool Bool(PropertyId id, bool fallback) => Raw(id) is bool b ? b : fallback;

        uint? legacyState = null;
        if (Raw(_legacyState) is { } ls)
        {
            try
            {
                legacyState = Convert.ToUInt32(ls, CultureInfo.InvariantCulture);
            }
            catch (Exception ex) when (ex is InvalidCastException or OverflowException or FormatException)
            {
                legacyState = null;
            }
        }

        return new ElementNode
        {
            ControlType = Str(_controlType),
            LocalizedControlType = Str(_localizedControlType),
            Name = Str(_name),
            AutomationId = Str(_automationId),
            ClassName = Str(_className),
            FrameworkId = Str(_frameworkId),
            HelpText = Str(_helpText),
            FullDescription = Str(_fullDescription),
            ItemStatus = Str(_itemStatus),
            AriaRole = Str(_ariaRole),
            AriaProperties = Str(_ariaProperties),
            AccessKey = Str(_accessKey),
            AcceleratorKey = Str(_acceleratorKey),
            BoundingRectangle = Str(_boundingRectangle),
            IsEnabled = Bool(_isEnabled, true),
            IsOffscreen = Bool(_isOffscreen, false),
            HasKeyboardFocus = Bool(_hasKeyboardFocus, false),
            Patterns = [.. _patterns.Where(p => Raw(p.Availability) is true).Select(p => p.Name)],
            ToggleState = EnumName(Raw(_toggleState), ToggleStateNames),
            ExpandCollapseState = EnumName(Raw(_expandCollapseState), ExpandCollapseStateNames),
            Value = NullIfEmpty(Str(_value)),
            LegacyName = Str(_legacyName),
            LegacyDescription = Str(_legacyDescription),
            LegacyDefaultAction = Str(_legacyDefaultAction),
            LegacyState = legacyState,
        };
    }

    private static string Format(object? value) => value switch
    {
        null => "",
        System.Drawing.Rectangle r => r.IsEmpty ? "" : $"{r.X},{r.Y},{r.Width}x{r.Height}",
        IFormattable fmt => fmt.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    };

    private static string? NullIfEmpty(string s) => s.Length == 0 ? null : s;

    // Cached pattern properties can come back as the raw UIA integer rather than a FlaUI enum.
    internal static readonly string[] ToggleStateNames = ["Off", "On", "Indeterminate"];
    internal static readonly string[] ExpandCollapseStateNames = ["Collapsed", "Expanded", "PartiallyExpanded", "LeafNode"];

    internal static string? EnumName(object? value, string[] names) => value switch
    {
        null => null,
        int i when i >= 0 && i < names.Length => names[i],
        Enum e => e.ToString(),
        _ => NullIfEmpty(Format(value)),
    };

    internal static bool IsUiaFailure(Exception ex) =>
        ex is System.Runtime.InteropServices.COMException
            or TimeoutException
            or UnauthorizedAccessException
            or InvalidOperationException
            or ArgumentException
            or NotSupportedException
            or FlaUI.Core.Exceptions.FlaUIException;
}
