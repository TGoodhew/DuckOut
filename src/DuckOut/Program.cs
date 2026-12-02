using DuckOut.Cli;
using DuckOut.Config;
using DuckOut.Discovery;
using DuckOut.Infrastructure;
using DuckOut.Tray;

namespace DuckOut;

internal static class Program
{
    // Per-session ("Local\"): one DuckOut per signed-in user.
    private const string SingleInstanceMutex = @"Local\DuckOut.SingleInstance.7f3c2a1e";

    [STAThread]
    private static int Main(string[] args)
    {
        var options = CommandLine.Parse(args);

        switch (options.Mode)
        {
            case RunMode.Dump:
                ConsoleOutput.Attach();
                return RunOnWorker(() => DumpCommand.Run(options, Console.Out), "Dump");

            case RunMode.Status:
                ConsoleOutput.Attach();
                return RunOnWorker(() => StatusCommand.Run(Console.Out), "Status");

            case RunMode.OverlayDemo:
                return RunOverlayDemo();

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
                return RunTray(options.DryRun);
        }
    }

    private static int RunTray(bool dryRun)
    {
        using var mutex = new Mutex(initiallyOwned: true, SingleInstanceMutex, out bool createdNew);
        if (!createdNew)
        {
            ConsoleOutput.Attach();
            Console.WriteLine("DuckOut is already running (look for it in the tray).");
            return ExitCodes.AlreadyRunning;
        }

        using var log = new FileLog(AppPaths.LogDirectory);
        Application.ThreadException += (_, e) => log.Error("Unhandled UI exception.", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => log.Error("Unhandled exception.", e.ExceptionObject as Exception);

        ApplicationConfiguration.Initialize();
        var settings = SettingsStore.Load(AppPaths.SettingsPath);
        using var context = new TrayApplicationContext(settings, log, dryRun);
        Application.Run(context);
        return ExitCodes.Ok;
    }

    /// <summary>Shows the countdown overlay for 5 s in the configured corner, then exits.</summary>
    private static int RunOverlayDemo()
    {
        ApplicationConfiguration.Initialize();
        var settings = SettingsStore.Load(AppPaths.SettingsPath, createIfMissing: false).Settings;
        using var overlay = new CountdownOverlay(new TextWriterLog(TextWriter.Null)) { Corner = settings.OverlayCorner };
        using var close = new System.Windows.Forms.Timer { Interval = 5300 };
        close.Tick += (_, _) => Application.ExitThread();
        overlay.ShowCountdown(TimeSpan.FromSeconds(5));
        close.Start();
        Application.Run();
        return ExitCodes.Ok;
    }

    /// <summary>UIA client calls run on an MTA thread-pool thread, never on the STA/UI thread.</summary>
    private static int RunOnWorker(Func<int> command, string name)
    {
        try
        {
            return Task.Run(command).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"{name} failed: {ex}");
            return ExitCodes.Error;
        }
    }
}
