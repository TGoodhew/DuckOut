using System.Diagnostics;
using DuckOut.Native;

namespace DuckOut.Teams;

internal sealed record TeamsWindow(
    IntPtr Handle,
    int ProcessId,
    string Title,
    string ClassName,
    bool IsVisible,
    bool IsMinimized,
    bool IsCloaked,
    IntPtr Owner)
{
    public string HandleText => $"0x{Handle.ToInt64():X}";

    public string StateText =>
        string.Join(" ", new[]
        {
            IsVisible ? "visible" : "hidden",
            IsMinimized ? "minimized" : null,
            IsCloaked ? "cloaked" : null,
            Owner != IntPtr.Zero ? $"owner=0x{Owner.ToInt64():X}" : null,
        }.Where(s => s is not null));
}

internal sealed record TeamsSnapshot(IReadOnlyList<int> ProcessIds, string Version, IReadOnlyList<TeamsWindow> Windows);

/// <summary>Finds the top-level windows that belong to new Teams (ms-teams.exe).</summary>
internal static class TeamsWindowFinder
{
    public const string ProcessName = "ms-teams";

    public static TeamsSnapshot Find(string processName = ProcessName)
    {
        var processes = Process.GetProcessesByName(processName);
        try
        {
            var pids = processes.Select(p => p.Id).ToHashSet();
            string version = processes.Select(TryGetVersion).FirstOrDefault(v => v.Length > 0) ?? "";

            var windows = new List<TeamsWindow>();
            if (pids.Count > 0)
            {
                NativeMethods.EnumWindows((hwnd, _) =>
                {
                    NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
                    if (pids.Contains((int)pid))
                    {
                        windows.Add(new TeamsWindow(
                            hwnd,
                            (int)pid,
                            NativeMethods.GetWindowTitle(hwnd),
                            NativeMethods.GetWindowClassName(hwnd),
                            NativeMethods.IsWindowVisible(hwnd),
                            NativeMethods.IsIconic(hwnd),
                            NativeMethods.IsCloaked(hwnd),
                            NativeMethods.GetWindow(hwnd, NativeMethods.GW_OWNER)));
                    }
                    return true;
                }, IntPtr.Zero);
            }

            return new TeamsSnapshot([.. pids.Order()], version, windows);
        }
        finally
        {
            foreach (var p in processes)
            {
                p.Dispose();
            }
        }
    }

    private static string TryGetVersion(Process process)
    {
        try
        {
            return process.MainModule?.FileVersionInfo.ProductVersion ?? "";
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or UnauthorizedAccessException)
        {
            return "";
        }
    }
}
