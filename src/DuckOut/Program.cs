using DuckOut.Cli;
using DuckOut.Discovery;

namespace DuckOut;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var options = CommandLine.Parse(args);

        switch (options.Mode)
        {
            case RunMode.Dump:
                ConsoleOutput.Attach();
                try
                {
                    // UIA client calls run on an MTA thread-pool thread, never on the STA/UI thread.
                    return Task.Run(() => DumpCommand.Run(options, Console.Out)).GetAwaiter().GetResult();
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"Dump failed: {ex}");
                    return ExitCodes.Error;
                }

            case RunMode.Help:
                ConsoleOutput.Attach();
                if (options.Error is not null)
                {
                    Console.Error.WriteLine(options.Error);
                    Console.Error.WriteLine();
                }
                Console.WriteLine(CommandLine.Usage);
                return options.Error is null ? ExitCodes.Ok : ExitCodes.Usage;

            default:
                ConsoleOutput.Attach();
                Console.WriteLine("The tray app arrives in Phase 2. For now, run: DuckOut.exe --dump");
                return ExitCodes.Ok;
        }
    }
}
