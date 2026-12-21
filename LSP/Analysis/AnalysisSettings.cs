using System.Text.Json;

namespace Socordia.LSP.Analysis;

// Settings the editor sends at startup. Which rules run and how severe they are is set only in an .editorconfig.
public sealed class AnalysisSettings
{
    // Whether the editor wants the reference count above every declaration. On unless the editor turns it off.
    public bool ReferencesCodeLens { get; set; } = true;

    // Whether the editor shows a "Run test" lens above MSTest classes and methods.
    public bool TestsCodeLens { get; set; } = true;

    // Whether the editor shows a "Show generated code" lens above types that include mixins.
    public bool GeneratedCodeLens { get; set; } = true;

    // Reads the settings from the initialization options. A missing or malformed value keeps the default.
    public static AnalysisSettings FromInitializationOptions(object? options)
    {
        var settings = new AnalysisSettings();

        if (options is null)
            return settings;

        var json = options is JsonElement element ? element : JsonSerializer.SerializeToElement(options);
        if (json.ValueKind != JsonValueKind.Object)
            return settings;

        if (json.TryGetProperty("referencesCodeLens", out var lens)
            && lens.ValueKind is JsonValueKind.True or JsonValueKind.False)
            settings.ReferencesCodeLens = lens.GetBoolean();

        if (json.TryGetProperty("testsCodeLens", out var tests)
            && tests.ValueKind is JsonValueKind.True or JsonValueKind.False)
            settings.TestsCodeLens = tests.GetBoolean();

        if (json.TryGetProperty("generatedCodeLens", out var generated)
            && generated.ValueKind is JsonValueKind.True or JsonValueKind.False)
            settings.GeneratedCodeLens = generated.GetBoolean();

        return settings;
    }
}
