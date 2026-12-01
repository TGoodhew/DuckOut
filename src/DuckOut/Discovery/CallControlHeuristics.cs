using System.Text.RegularExpressions;

namespace DuckOut.Discovery;

internal enum CallControlKind
{
    None,
    Mic,
    Camera,
    Leave,
}

internal sealed record WindowAssessment(
    bool HasMic,
    bool HasCamera,
    bool HasLeave,
    IReadOnlyList<(ElementNode Node, CallControlKind Kind)> Candidates)
{
    public int Score => (HasMic ? 1 : 0) + (HasCamera ? 1 : 0) + (HasLeave ? 1 : 0);

    /// <summary>A window is a meeting window if it has a Leave button and at least one device button.</summary>
    public bool IsMeetingWindow => HasLeave && (HasMic || HasCamera);

    public string Summary =>
        Score == 0 ? "no call controls"
        : string.Join(",", new[] { HasMic ? "mic" : null, HasCamera ? "camera" : null, HasLeave ? "leave" : null }
            .Where(s => s is not null));
}

/// <summary>
/// Deliberately loose discovery heuristics: they only pick which window and which part of the tree
/// to report. The real selectors (Phase 2) come from comparing the dumps, not from these guesses.
/// </summary>
internal static partial class CallControlHeuristics
{
    // UIA has no "ToggleButton" control type: Chromium exposes aria-pressed buttons as Button + TogglePattern,
    // and role=switch / checkbox as CheckBox. SplitButton covers "mic + device options" style controls.
    private static readonly HashSet<string> ButtonLikeTypes = new(StringComparer.Ordinal)
    {
        "Button", "SplitButton", "CheckBox",
    };

    [GeneratedRegex(@"hang-?up|leave|end-?call", RegexOptions.IgnoreCase)]
    private static partial Regex LeaveId();
    [GeneratedRegex(@"\b(leave|hang\s?up|end\s+call)\b", RegexOptions.IgnoreCase)]
    private static partial Regex LeaveName();

    [GeneratedRegex(@"microphone|(^|[-_])mic([-_]|$)|mute", RegexOptions.IgnoreCase)]
    private static partial Regex MicId();
    [GeneratedRegex(@"\b(mic|microphone|mute|unmute)\b", RegexOptions.IgnoreCase)]
    private static partial Regex MicName();

    [GeneratedRegex(@"video|camera", RegexOptions.IgnoreCase)]
    private static partial Regex CameraId();
    [GeneratedRegex(@"\b(camera|video)\b", RegexOptions.IgnoreCase)]
    private static partial Regex CameraName();

    public static bool IsButtonLike(ElementNode node) => ButtonLikeTypes.Contains(node.ControlType);

    public static CallControlKind Classify(ElementNode node)
    {
        if (!IsButtonLike(node))
        {
            return CallControlKind.None;
        }

        if (LeaveId().IsMatch(node.AutomationId) || LeaveName().IsMatch(node.Name))
        {
            return CallControlKind.Leave;
        }
        if (MicId().IsMatch(node.AutomationId) || MicName().IsMatch(node.Name))
        {
            return CallControlKind.Mic;
        }
        if (CameraId().IsMatch(node.AutomationId) || CameraName().IsMatch(node.Name))
        {
            return CallControlKind.Camera;
        }
        return CallControlKind.None;
    }

    public static WindowAssessment Assess(ElementNode root)
    {
        var candidates = root.SelfAndDescendants()
            .Select(n => (Node: n, Kind: Classify(n)))
            .Where(c => c.Kind != CallControlKind.None)
            .ToList();

        return new WindowAssessment(
            candidates.Any(c => c.Kind == CallControlKind.Mic),
            candidates.Any(c => c.Kind == CallControlKind.Camera),
            candidates.Any(c => c.Kind == CallControlKind.Leave),
            candidates);
    }

    /// <summary>
    /// The control bar is the lowest common ancestor of the first on-screen Mic, Camera and Leave
    /// candidates. With only one kind found, fall back to its nearest ToolBar/Group ancestor.
    /// </summary>
    public static ElementNode? FindControlBar(WindowAssessment assessment)
    {
        var representatives = new[] { CallControlKind.Mic, CallControlKind.Camera, CallControlKind.Leave }
            .Select(kind => PickRepresentative(assessment, kind))
            .OfType<ElementNode>()
            .ToList();

        if (representatives.Count == 0)
        {
            return null;
        }
        if (representatives.Count == 1)
        {
            var only = representatives[0];
            return only.Ancestors().FirstOrDefault(a => a.ControlType is "ToolBar" or "Group") ?? only.Parent ?? only;
        }

        return LowestCommonAncestor(representatives);
    }

    /// <summary>All button-like elements inside the control bar, in document order.</summary>
    public static IReadOnlyList<ElementNode> ControlBarButtons(ElementNode controlBar) =>
        controlBar.SelfAndDescendants().Where(IsButtonLike).ToList();

    public static ElementNode? LowestCommonAncestor(IReadOnlyList<ElementNode> nodes)
    {
        if (nodes.Count == 0)
        {
            return null;
        }

        var candidate = nodes[0];
        while (candidate is not null && !nodes.All(n => n.IsSelfOrDescendantOf(candidate)))
        {
            candidate = candidate.Parent;
        }
        return candidate;
    }

    private static ElementNode? PickRepresentative(WindowAssessment assessment, CallControlKind kind)
    {
        var ofKind = assessment.Candidates.Where(c => c.Kind == kind).Select(c => c.Node).ToList();
        return ofKind.FirstOrDefault(n => !n.IsOffscreen) ?? ofKind.FirstOrDefault();
    }
}
