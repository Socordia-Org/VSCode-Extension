using System.Text.Json;

namespace Socordia.LSP.Analysis;

// Settings the editor sends at startup. Rules listed in DisabledRules are not reported and get no fixes.
public sealed class AnalysisSettings
{
    // Rules that are off until the editor switches them on. Only used when the editor sends no list at all, so a
    // client that does send "disabledRules" decides on its own which rules run.
    private static readonly string[] DefaultDisabledRules = [MissingDocCommentAnalyzer.Descriptor.Id];

    public HashSet<string> DisabledRules { get; } = new(StringComparer.OrdinalIgnoreCase);

    // Whether the editor wants the reference count above every declaration. On unless the editor turns it off.
    public bool ReferencesCodeLens { get; set; } = true;

    public bool IsEnabled(string ruleId) => !DisabledRules.Contains(ruleId);

    // Reads the "disabledRules" array from the initialization options. A missing or malformed value falls back to
    // the rules that are off by default.
    public static AnalysisSettings FromInitializationOptions(object? options)
    {
        var settings = new AnalysisSettings();

        if (options is null)
            return WithDefaults(settings);

        var json = options is JsonElement element ? element : JsonSerializer.SerializeToElement(options);
        if (json.ValueKind != JsonValueKind.Object)
            return WithDefaults(settings);

        if (json.TryGetProperty("referencesCodeLens", out var lens)
            && lens.ValueKind is JsonValueKind.True or JsonValueKind.False)
            settings.ReferencesCodeLens = lens.GetBoolean();

        if (!json.TryGetProperty("disabledRules", out var rules) || rules.ValueKind != JsonValueKind.Array)
            return WithDefaults(settings);

        foreach (var rule in rules.EnumerateArray())
        {
            if (rule.ValueKind == JsonValueKind.String && rule.GetString() is { Length: > 0 } id)
                settings.DisabledRules.Add(id);
        }

        return settings;
    }

    private static AnalysisSettings WithDefaults(AnalysisSettings settings)
    {
        foreach (var rule in DefaultDisabledRules)
            settings.DisabledRules.Add(rule);

        return settings;
    }
}
