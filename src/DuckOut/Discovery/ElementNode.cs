namespace DuckOut.Discovery;

/// <summary>
/// A plain, UIA-free copy of one automation element's properties, captured in a single cached
/// round-trip. Discovery logic works on these so it can be unit-tested without Teams.
/// </summary>
internal sealed class ElementNode
{
    private readonly List<ElementNode> _children = [];

    public string ControlType { get; init; } = "";
    public string LocalizedControlType { get; init; } = "";
    public string Name { get; init; } = "";
    public string AutomationId { get; init; } = "";
    public string ClassName { get; init; } = "";
    public string FrameworkId { get; init; } = "";
    public string HelpText { get; init; } = "";
    public string FullDescription { get; init; } = "";
    public string ItemStatus { get; init; } = "";
    public string AriaRole { get; init; } = "";
    public string AriaProperties { get; init; } = "";
    public string AccessKey { get; init; } = "";
    public string AcceleratorKey { get; init; } = "";
    public string BoundingRectangle { get; init; } = "";
    public bool IsEnabled { get; init; } = true;
    public bool IsOffscreen { get; init; }
    public bool HasKeyboardFocus { get; init; }
    public IReadOnlyList<string> Patterns { get; init; } = [];

    /// <summary>TogglePattern.ToggleState ("On"/"Off"/"Indeterminate"), or null if Toggle isn't supported.</summary>
    public string? ToggleState { get; init; }
    public string? ExpandCollapseState { get; init; }
    public string? Value { get; init; }

    public string LegacyName { get; init; } = "";
    public string LegacyDescription { get; init; } = "";
    public string LegacyDefaultAction { get; init; } = "";
    /// <summary>MSAA STATE_SYSTEM_* flags from LegacyIAccessiblePattern, or null if unavailable.</summary>
    public uint? LegacyState { get; init; }

    /// <summary>Set when reading this element or its children failed (stale element, timeout, ...).</summary>
    public string? Error { get; set; }

    public ElementNode? Parent { get; private set; }
    public int Depth { get; private set; }
    public IReadOnlyList<ElementNode> Children => _children;

    public ElementNode AddChild(ElementNode child)
    {
        child.Parent = this;
        child.Depth = Depth + 1;
        _children.Add(child);
        return child;
    }

    /// <summary>This node and every descendant, in document (pre-)order.</summary>
    public IEnumerable<ElementNode> SelfAndDescendants()
    {
        var stack = new Stack<ElementNode>();
        stack.Push(this);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            yield return node;
            for (int i = node._children.Count - 1; i >= 0; i--)
            {
                stack.Push(node._children[i]);
            }
        }
    }

    /// <summary>Parent, grandparent, ... up to the root.</summary>
    public IEnumerable<ElementNode> Ancestors()
    {
        for (var p = Parent; p is not null; p = p.Parent)
        {
            yield return p;
        }
    }

    public bool IsSelfOrDescendantOf(ElementNode ancestor) =>
        ReferenceEquals(this, ancestor) || Ancestors().Any(a => ReferenceEquals(a, ancestor));

    /// <summary>Short one-line label: <c>Button "Mute mic" #microphone-button</c>.</summary>
    public string ShortLabel()
    {
        string label = ControlType;
        if (Name.Length > 0)
        {
            label += $" \"{Truncate(Name, 60)}\"";
        }
        if (AutomationId.Length > 0)
        {
            label += $" #{AutomationId}";
        }
        return label;
    }

    /// <summary>Root-to-this path of short labels.</summary>
    public string PathFromRoot() =>
        string.Join(" > ", Ancestors().Reverse().Append(this).Select(n => n.ShortLabel()));

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";
}
