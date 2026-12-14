namespace Socordia.LSP.Core;

// The few words the server shows in the editor. The editor sends its locale at startup, so a German editor reads
// "Verweise" where an English one reads "references" - the same wording the C# extension uses.
public sealed class UiCulture
{
    public string Locale { get; set; } = "en";

    private bool IsGerman => Locale.StartsWith("de", StringComparison.OrdinalIgnoreCase);

    public string References(int count) => IsGerman
        ? count == 1 ? "1 Verweis" : $"{count} Verweise"
        : count == 1 ? "1 reference" : $"{count} references";
}
