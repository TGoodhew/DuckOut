using System.Globalization;

namespace DuckOut.Cli;

internal enum RunMode
{
    Tray,
    Dump,
    Status,
    OverlayDemo,
    Help,
}

internal sealed record CommandLineOptions
{
    public RunMode Mode { get; init; } = RunMode.Tray;
    public string? Label { get; init; }
    public string? OutputDirectory { get; init; }
    public bool AllWindows { get; init; }
    public int MaxNodes { get; init; } = CommandLine.DefaultMaxNodes;
    public string? ProcessName { get; init; }
    public bool DryRun { get; init; }
    public string? Error { get; init; }
}

internal static class CommandLine
{
    public const int DefaultMaxNodes = 50_000;

    public const string Usage = """
        DuckOut: hide from a Teams meeting for a few seconds.

        Usage:
          DuckOut.exe                         Run in the tray (the hotkey hides you).
          DuckOut.exe --dry-run               Run in the tray, but only log what it would press.
          DuckOut.exe --status               Show the meeting's mic and camera state (read-only).
          DuckOut.exe --overlay-demo          Show the countdown overlay for 5 s (to check its corner).
          DuckOut.exe --dump [options]        Write a UI Automation dump of the Teams meeting window.
          DuckOut.exe --help

        Dump options:
          --label <text>      Appended to the file name, e.g. mic-on_cam-off.
          --out <dir>         Folder for the dump files (default: %LOCALAPPDATA%\DuckOut\dumps).
          --all               Include the full tree of every Teams window, not just the meeting window.
          --max-nodes <n>     Stop walking a window after n elements (default 50000).
          --process <name>    Process to inspect instead of ms-teams (no .exe).

        Tip: in PowerShell, pipe to Out-Host so the shell waits and shows the summary:
          .\DuckOut.exe --dump --label mic-on_cam-on | Out-Host
        """;

    public static CommandLineOptions Parse(IReadOnlyList<string> args)
    {
        var options = new CommandLineOptions();
        for (int i = 0; i < args.Count; i++)
        {
            string arg = args[i];
            switch (arg.ToLowerInvariant())
            {
                case "--dump":
                    options = options with { Mode = RunMode.Dump };
                    break;
                case "--overlay-demo":
                    options = options with { Mode = RunMode.OverlayDemo };
                    break;
                case "--status":
                    options = options with { Mode = RunMode.Status };
                    break;
                case "--dry-run":
                    options = options with { DryRun = true };
                    break;
                case "--help" or "-h" or "/?" or "-?":
                    return options with { Mode = RunMode.Help };
                case "--all":
                    options = options with { AllWindows = true };
                    break;
                case "--label":
                    if (!TryValue(args, ref i, out string? label))
                    {
                        return Fail("--label needs a value.");
                    }
                    options = options with { Label = label };
                    break;
                case "--out":
                    if (!TryValue(args, ref i, out string? dir))
                    {
                        return Fail("--out needs a folder.");
                    }
                    options = options with { OutputDirectory = dir };
                    break;
                case "--max-nodes":
                    if (!TryValue(args, ref i, out string? n) ||
                        !int.TryParse(n, NumberStyles.None, CultureInfo.InvariantCulture, out int max) || max < 100)
                    {
                        return Fail("--max-nodes needs a whole number of at least 100.");
                    }
                    options = options with { MaxNodes = max };
                    break;
                case "--process":
                    if (!TryValue(args, ref i, out string? process) || string.IsNullOrWhiteSpace(process))
                    {
                        return Fail("--process needs a process name, e.g. ms-teams.");
                    }
                    options = options with { ProcessName = Path.GetFileNameWithoutExtension(process.Trim()) };
                    break;
                default:
                    return Fail($"Unknown argument '{arg}'.");
            }
        }

        bool usesDumpOptions = options.Label is not null || options.OutputDirectory is not null ||
                               options.AllWindows || options.MaxNodes != DefaultMaxNodes || options.ProcessName is not null;
        if (usesDumpOptions && options.Mode != RunMode.Dump)
        {
            return Fail("--label, --out, --all, --max-nodes and --process only apply with --dump.");
        }
        if (options.DryRun && options.Mode != RunMode.Tray)
        {
            return Fail("--dry-run applies to the tray app only (run DuckOut.exe --dry-run on its own).");
        }

        return options;
    }

    private static bool TryValue(IReadOnlyList<string> args, ref int i, out string? value)
    {
        if (i + 1 < args.Count && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
        {
            value = args[++i];
            return true;
        }

        value = null;
        return false;
    }

    private static CommandLineOptions Fail(string message) => new() { Mode = RunMode.Help, Error = message };
}
