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

    // Adds the result of the last run to a test lens: "passed", "failed", or nothing when the test has not run.
    public string WithOutcome(string title, bool? passed) => passed switch
    {
        true => $"{title} ✓ {(IsGerman ? "bestanden" : "passed")}",
        false => $"{title} ✗ {(IsGerman ? "fehlgeschlagen" : "failed")}",
        null => title
    };

    public string Implementations(int count) => IsGerman
        ? count == 1 ? "1 Implementierung" : $"{count} Implementierungen"
        : count == 1 ? "1 implementation" : $"{count} implementations";

    // A test method gets "Run test", a test class "Run tests"; the German wording follows the editor's locale.
    public string RunTest(bool wholeClass) => IsGerman
        ? wholeClass ? "Tests ausführen" : "Test ausführen"
        : wholeClass ? "Run tests" : "Run test";
}
