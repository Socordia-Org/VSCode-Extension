using System.Text.Json;

namespace Socordia.LSP.Analysis;

// Settings the editor sends at startup. Rules listed in DisabledRules are not reported and get no fixes.
public sealed class AnalysisSettings
{
    public HashSet<string> DisabledRules { get; } = new(StringComparer.OrdinalIgnoreCase);

    public bool IsEnabled(string ruleId) => !DisabledRules.Contains(ruleId);

    // Reads the "disabledRules" array from the initialization options. Anything else is ignored, so a missing
    // or malformed value leaves every rule enabled.
    public static AnalysisSettings FromInitializationOptions(object? options)
    {
        var settings = new AnalysisSettings();

        if (options is null)
            return settings;

        var json = options is JsonElement element ? element : JsonSerializer.SerializeToElement(options);
        if (json.ValueKind != JsonValueKind.Object || !json.TryGetProperty("disabledRules", out var rules))
            return settings;

        if (rules.ValueKind != JsonValueKind.Array)
            return settings;

        foreach (var rule in rules.EnumerateArray())
        {
            if (rule.ValueKind == JsonValueKind.String && rule.GetString() is { Length: > 0 } id)
                settings.DisabledRules.Add(id);
        }

        return settings;
    }
}
