using System.Text.Json;

namespace Socordia.LSP.Core;

// Switches the editor sends at startup that are not about the analysis rules.
public sealed class EditorSettings
{
    // Whether a variable without a written type shows its type as a hint. On unless the editor turns it off.
    public bool VariableTypeHints { get; set; } = true;

    // Reads "variableTypeHints" from the initialization options. A missing or malformed value keeps the default.
    public static EditorSettings FromInitializationOptions(object? options)
    {
        var settings = new EditorSettings();

        if (options is null)
            return settings;

        var json = options is JsonElement element ? element : JsonSerializer.SerializeToElement(options);

        if (json.ValueKind == JsonValueKind.Object
            && json.TryGetProperty("variableTypeHints", out var hints)
            && hints.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            settings.VariableTypeHints = hints.GetBoolean();
        }

        return settings;
    }
}
