using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using DuckOut.Core;

namespace DuckOut.Config;

internal sealed record SettingsLoadResult(DuckOutSettings Settings, IReadOnlyList<string> Errors, bool CreatedFile);

/// <summary>Loads, validates, saves and compiles appsettings.json.</summary>
internal static class SettingsStore
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(100);

    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>
    /// Reads the settings file. A missing file is created with defaults (when <paramref name="createIfMissing"/>).
    /// An unreadable or invalid file is left untouched and the built-in defaults are used, with the errors returned.
    /// </summary>
    public static SettingsLoadResult Load(string path, bool createIfMissing = true)
    {
        if (!File.Exists(path))
        {
            var defaults = new DuckOutSettings();
            if (createIfMissing)
            {
                Save(path, defaults);
            }
            return new SettingsLoadResult(defaults, [], createIfMissing);
        }

        DuckOutSettings? settings;
        try
        {
            settings = JsonSerializer.Deserialize<DuckOutSettings>(File.ReadAllText(path), JsonOptions);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return new SettingsLoadResult(new DuckOutSettings(), [$"{Path.GetFileName(path)} can't be read: {ex.Message}"], false);
        }

        if (settings is null)
        {
            return new SettingsLoadResult(new DuckOutSettings(), [$"{Path.GetFileName(path)} is empty."], false);
        }

        // A file written before a device existed still gets that device's default selectors.
        settings.Selectors ??= [];
        settings.Teams ??= new TeamsSettings();
        foreach (var (device, selector) in DuckOutSettings.DefaultSelectors())
        {
            settings.Selectors.TryAdd(device, selector);
        }

        var errors = Validate(settings);
        return errors.Count == 0
            ? new SettingsLoadResult(settings, [], false)
            : new SettingsLoadResult(new DuckOutSettings(), errors, false);
    }

    public static void Save(string path, DuckOutSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, JsonOptions));
        File.Move(temp, path, overwrite: true);
    }

    public static IReadOnlyList<string> Validate(DuckOutSettings s)
    {
        var errors = new List<string>();

        if (!Config.Hotkey.TryParse(s.Hotkey, out _, out string? hotkeyError))
        {
            errors.Add($"Hotkey: {hotkeyError}");
        }
        if (double.IsNaN(s.DurationSeconds) || s.DurationSeconds < 1 || s.DurationSeconds > 60)
        {
            errors.Add("DurationSeconds must be between 1 and 60.");
        }
        if (!Enum.IsDefined(s.Devices))
        {
            errors.Add("Devices must be MicAndCamera, MicOnly or CameraOnly.");
        }
        if (!Enum.IsDefined(s.RepeatPress))
        {
            errors.Add("RepeatPress must be Extend, RestoreNow or Ignore.");
        }
        if (!Enum.IsDefined(s.OverlayCorner))
        {
            errors.Add("OverlayCorner must be TopLeft, TopRight, BottomLeft or BottomRight.");
        }
        if (string.IsNullOrWhiteSpace(s.Teams.ProcessName))
        {
            errors.Add("Teams.ProcessName is required.");
        }
        if (s.Teams.ConfirmTimeoutMs < 200 || s.Teams.ConfirmTimeoutMs > 10_000)
        {
            errors.Add("Teams.ConfirmTimeoutMs must be between 200 and 10000.");
        }

        foreach (var (device, selector) in s.Selectors)
        {
            string where = $"Selectors.{device}";
            if (selector.Matchers is null || selector.Matchers.Count == 0)
            {
                errors.Add($"{where}.Matchers needs at least one matcher.");
            }
            else
            {
                for (int i = 0; i < selector.Matchers.Count; i++)
                {
                    var m = selector.Matchers[i];
                    bool hasId = !string.IsNullOrWhiteSpace(m.AutomationId);
                    bool hasName = !string.IsNullOrWhiteSpace(m.NameRegex);
                    if (hasId == hasName)
                    {
                        errors.Add($"{where}.Matchers[{i}] needs exactly one of AutomationId or NameRegex.");
                    }
                    else if (hasName)
                    {
                        CheckRegex(errors, $"{where}.Matchers[{i}].NameRegex", m.NameRegex!);
                    }
                }
            }
            CheckRegex(errors, $"{where}.OnNameRegex", selector.OnNameRegex);
            CheckRegex(errors, $"{where}.OffNameRegex", selector.OffNameRegex);
        }

        return errors;
    }

    /// <summary>Compiles validated settings into the rules the UIA layer uses.</summary>
    public static ControlRules Compile(DuckOutSettings s)
    {
        var devices = s.Selectors.ToDictionary(
            kv => kv.Key,
            kv => new DeviceRules(
                kv.Value.Matchers.Select(m => string.IsNullOrWhiteSpace(m.AutomationId)
                        ? new CompiledMatcher(null, NewRegex(m.NameRegex!))
                        : new CompiledMatcher(m.AutomationId.Trim(), null))
                    .ToList(),
                new DeviceStateRule(NewRegex(kv.Value.OnNameRegex), NewRegex(kv.Value.OffNameRegex))));
        return new ControlRules(s.Teams.ProcessName.Trim(), devices);
    }

    public static CoordinatorOptions ToOptions(DuckOutSettings s) => new(
        TimeSpan.FromSeconds(s.DurationSeconds),
        s.Devices,
        s.RepeatPress,
        TimeSpan.FromMilliseconds(s.Teams.ConfirmTimeoutMs));

    private static Regex NewRegex(string pattern) =>
        new(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout);

    private static void CheckRegex(List<string> errors, string where, string? pattern)
    {
        if (string.IsNullOrWhiteSpace(pattern))
        {
            errors.Add($"{where} is required.");
            return;
        }
        try
        {
            _ = NewRegex(pattern);
        }
        catch (ArgumentException ex)
        {
            errors.Add($"{where} isn't a valid regex: {ex.Message}");
        }
    }
}
