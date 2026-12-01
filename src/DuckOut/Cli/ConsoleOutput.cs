using System.Text;
using DuckOut.Native;

namespace DuckOut.Cli;

/// <summary>
/// DuckOut is a WinExe (no console window when it runs from the tray or the Startup folder).
/// For command-line modes it writes to whatever the caller gave it: a redirected stdout
/// (e.g. <c>DuckOut.exe --dump | Out-Host</c>) or else the parent process's console.
/// </summary>
internal static class ConsoleOutput
{
    public static void Attach()
    {
        IntPtr stdout = NativeMethods.GetStdHandle(NativeMethods.STD_OUTPUT_HANDLE);
        if (stdout != IntPtr.Zero && stdout != new IntPtr(-1) &&
            NativeMethods.GetFileType(stdout) != NativeMethods.FILE_TYPE_UNKNOWN)
        {
            // stdout is a pipe or file: .NET's Console already writes to it.
            return;
        }

        if (!NativeMethods.AttachConsole(NativeMethods.ATTACH_PARENT_PROCESS))
        {
            return; // Launched from Explorer or similar: nowhere to write, which is fine.
        }

        var handle = NativeMethods.CreateFile("CONOUT$", NativeMethods.GENERIC_WRITE, NativeMethods.FILE_SHARE_WRITE,
            IntPtr.Zero, NativeMethods.OPEN_EXISTING, 0, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            handle.Dispose();
            return;
        }

        var writer = new StreamWriter(new FileStream(handle, FileAccess.Write), new UTF8Encoding(false)) { AutoFlush = true };
        Console.SetOut(writer);
        Console.SetError(writer);

        // The shell has already printed its prompt, so start on a fresh line.
        Console.WriteLine();
    }
}
