using System.Text.Json;

namespace Socordia.LSP.Analysis;

// Settings the editor sends at startup. Which rules run and how severe they are is set only in an .editorconfig.
public sealed class AnalysisSettings
{
    // Whether the editor wants the reference count above every declaration. On unless the editor turns it off.
    public bool ReferencesCodeLens { get; set; } = true;

    // Reads the settings from the initialization options. A missing or malformed value keeps the default.
    public static AnalysisSettings FromInitializationOptions(object? options)
    {
        var settings = new AnalysisSettings();

        if (options is null)
            return settings;

        var json = options is JsonElement element ? element : JsonSerializer.SerializeToElement(options);
        if (json.ValueKind == JsonValueKind.Object
            && json.TryGetProperty("referencesCodeLens", out var lens)
            && lens.ValueKind is JsonValueKind.True or JsonValueKind.False)
            settings.ReferencesCodeLens = lens.GetBoolean();

        return settings;
    }
}
