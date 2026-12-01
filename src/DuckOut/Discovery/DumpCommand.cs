using System.Diagnostics;
using System.Reflection;
using DuckOut.Cli;
using DuckOut.Teams;
using DuckOut.Uia;

namespace DuckOut.Discovery;

internal sealed record DumpResult(int ExitCode, string? TextPath, string? MeetingTitle);

internal static class ExitCodes
{
    public const int Ok = 0;
    public const int Error = 1;
    public const int NoMeeting = 2;
    public const int TeamsNotRunning = 3;
    public const int AlreadyRunning = 4;
    public const int Usage = 64;
}

/// <summary><c>DuckOut.exe --dump</c>: read-only snapshot of Teams' UIA tree for selector discovery.</summary>
internal static class DumpCommand
{
    private static readonly TimeSpan WarmUpSettle = TimeSpan.FromMilliseconds(750);

    public static int Run(CommandLineOptions options, TextWriter output) => Execute(options, output).ExitCode;

    public static DumpResult Execute(CommandLineOptions options, TextWriter output)
    {
        var capturedAt = DateTimeOffset.Now;
        var total = Stopwatch.StartNew();

        string processName = options.ProcessName ?? TeamsWindowFinder.ProcessName;
        var teams = TeamsWindowFinder.Find(processName);
        if (teams.ProcessIds.Count == 0)
        {
            output.WriteLine($"{processName}.exe isn't running. Nothing to dump.");
            return new DumpResult(ExitCodes.TeamsNotRunning, null, null);
        }

        var visible = teams.Windows.Where(w => w.IsVisible).ToList();
        output.WriteLine($"{processName} {teams.Version} (pid {string.Join(", ", teams.ProcessIds)}): " +
                         $"{teams.Windows.Count} top-level windows, {visible.Count} visible.");
        if (visible.Count == 0)
        {
            output.WriteLine("No visible windows (Teams is probably closed to the tray). Open Teams and join the meeting first.");
        }

        var captures = new List<WindowCapture>();
        using (var snapshotter = new UiaSnapshotter())
        {
            foreach (var w in visible)
            {
                try
                {
                    snapshotter.WarmUp(w.Handle);
                }
                catch (Exception ex) when (UiaErrors.IsUiaFailure(ex))
                {
                    // The real capture below records the error.
                }
            }
            Thread.Sleep(WarmUpSettle);

            foreach (var w in teams.Windows)
            {
                if (!w.IsVisible)
                {
                    captures.Add(new WindowCapture(w, null, 0, false, TimeSpan.Zero, null, null));
                    continue;
                }

                output.Write($"  scanning \"{w.Title}\" ... ");
                var result = snapshotter.Capture(w.Handle, options.MaxNodes);
                var assessment = result.Root is null ? null : CallControlHeuristics.Assess(result.Root);
                output.WriteLine(result.Error is null
                    ? $"{result.NodeCount} nodes in {result.Elapsed.TotalMilliseconds:F0} ms, call controls: {assessment!.Summary}"
                    : $"failed: {result.Error}");
                captures.Add(new WindowCapture(w, result.Root, result.NodeCount, result.Truncated, result.Elapsed, result.Error, assessment));
            }
        }

        var meeting = captures
            .Where(c => c.Assessment is { IsMeetingWindow: true })
            .OrderByDescending(c => c.Assessment!.Score)
            .FirstOrDefault();
        var controlBar = meeting?.Assessment is { } a ? CallControlHeuristics.FindControlBar(a) : null;
        var buttons = controlBar is null ? [] : CallControlHeuristics.ControlBarButtons(controlBar);

        var data = new DumpData(
            options.Label,
            capturedAt,
            Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?",
            teams.Version,
            Environment.OSVersion.VersionString,
            captures,
            meeting,
            controlBar,
            buttons,
            options.AllWindows);

        string directory = Path.GetFullPath(options.OutputDirectory ?? Infrastructure.AppPaths.DumpDirectory);
        Directory.CreateDirectory(directory);
        string stem = DumpReport.FileStem(capturedAt, options.Label);
        string textPath = Path.Combine(directory, stem + ".txt");
        string jsonPath = Path.Combine(directory, stem + ".controls.json");
        File.WriteAllText(textPath, DumpReport.FormatText(data));
        File.WriteAllText(jsonPath, DumpReport.FormatJson(data));

        output.WriteLine();
        if (meeting is null)
        {
            output.WriteLine("No meeting window found (no Teams window has a Leave button plus a mic or camera button).");
            output.WriteLine(visible.Count > 0
                ? "Join a meeting and run --dump again. The full trees of the visible windows were written anyway."
                : "Join a meeting and run --dump again.");
        }
        else
        {
            output.WriteLine($"Meeting window: \"{meeting.Window.Title}\"");
            output.WriteLine($"Control bar buttons ({buttons.Count}):");
            foreach (var b in buttons)
            {
                string toggle = b.ToggleState is null ? "-" : b.ToggleState;
                string pressed = b.LegacyState is { } s && (s & 0x8u) != 0 ? "PRESSED" : "";
                output.WriteLine($"  {Clip(b.Name, 34),-34} id={Clip(b.AutomationId, 26),-26} toggle={toggle,-5} {pressed}");
            }
        }
        output.WriteLine();
        output.WriteLine($"Wrote {textPath}");
        output.WriteLine($"      {jsonPath}");
        output.WriteLine($"Done in {total.Elapsed.TotalSeconds:F1} s.");

        return new DumpResult(meeting is null ? ExitCodes.NoMeeting : ExitCodes.Ok, textPath, meeting?.Window.Title);
    }

    private static string Clip(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";
}
