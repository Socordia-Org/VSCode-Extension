using System.Text.Json;

namespace Socordia.LSP.Core;

// Switches for the features the server offers. The editor sends them in the initialization options, and a feature that is
// switched off is not registered at all, so the editor does not ask for it. The defaults are on for the navigation
// features and off for those that change the text on their own.
public sealed class FeatureSettings
{
    public bool DocumentHighlight { get; set; } = true;
    public bool SelectionRange { get; set; } = true;
    public bool RangeFormatting { get; set; } = true;
    public bool FormatOnSave { get; set; }
    public bool TypeDefinition { get; set; } = true;
    public bool OnTypeFormatting { get; set; }
    public bool DocumentLinks { get; set; } = true;
    public bool ExecuteCommands { get; set; } = true;

    // Reads the "features" object from the initialization options into this instance. A missing or malformed value keeps
    // the current value.
    public void ReadFrom(object? options)
    {
        if (options is null)
            return;

        var json = options is JsonElement element ? element : JsonSerializer.SerializeToElement(options);
        if (json.ValueKind != JsonValueKind.Object || !json.TryGetProperty("features", out var features)
            || features.ValueKind != JsonValueKind.Object)
            return;

        DocumentHighlight = Flag(features, "documentHighlight", DocumentHighlight);
        SelectionRange = Flag(features, "selectionRange", SelectionRange);
        RangeFormatting = Flag(features, "rangeFormatting", RangeFormatting);
        FormatOnSave = Flag(features, "formatOnSave", FormatOnSave);
        TypeDefinition = Flag(features, "typeDefinition", TypeDefinition);
        OnTypeFormatting = Flag(features, "onTypeFormatting", OnTypeFormatting);
        DocumentLinks = Flag(features, "documentLinks", DocumentLinks);
        ExecuteCommands = Flag(features, "executeCommands", ExecuteCommands);
    }

    private static bool Flag(JsonElement features, string name, bool fallback) =>
        features.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : fallback;
}