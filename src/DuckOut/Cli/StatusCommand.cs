using System.Diagnostics;
using DuckOut.Config;
using DuckOut.Core;
using DuckOut.Discovery;
using DuckOut.Infrastructure;
using DuckOut.Uia;

namespace DuckOut.Cli;

/// <summary><c>DuckOut.exe --status</c>: read-only check of the meeting window and both device states.</summary>
internal static class StatusCommand
{
    public static int Run(TextWriter output)
    {
        var load = SettingsStore.Load(AppPaths.SettingsPath, createIfMissing: false);
        output.WriteLine($"Settings: {AppPaths.SettingsPath}{(File.Exists(AppPaths.SettingsPath) ? "" : " (not created yet: using defaults)")}");
        foreach (var error in load.Errors)
        {
            output.WriteLine($"  settings error: {error} (using defaults)");
        }

        using var controls = new TeamsMeetingControls(SettingsStore.Compile(load.Settings), new TextWriterLog(output));
        var sw = Stopwatch.StartNew();
        var meeting = controls.FindMeeting();
        long findMs = sw.ElapsedMilliseconds;
        if (meeting is null)
        {
            output.WriteLine($"No Teams meeting found ({findMs} ms).");
            return ExitCodes.NoMeeting;
        }

        output.WriteLine($"Meeting window {meeting.Id} \"{meeting.Title}\" found in {findMs} ms.");
        for (int pass = 1; pass <= 2; pass++)
        {
            foreach (var device in Enum.GetValues<Device>())
            {
                sw.Restart();
                var reading = controls.Read(device);
                output.WriteLine($"  {(pass == 1 ? "cold" : "warm")}  {device,-7} {reading.State,-8} {reading.Detail,-24} {sw.Elapsed.TotalMilliseconds,6:F1} ms");
            }
        }
        return ExitCodes.Ok;
    }
}
