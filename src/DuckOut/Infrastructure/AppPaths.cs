namespace DuckOut.Infrastructure;

internal static class AppPaths
{
    public static string DataDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DuckOut");

    public static string SettingsPath { get; } = Path.Combine(DataDirectory, "appsettings.json");

    public static string LogDirectory { get; } = Path.Combine(DataDirectory, "logs");

    public static string DumpDirectory { get; } = Path.Combine(DataDirectory, "dumps");
}
