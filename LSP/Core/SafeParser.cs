using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.Parsing;

namespace Socordia.LSP.Core;

// The one way the server parses: with a time budget, a watchdog and no exception that escapes.
public static class SafeParser
{
    public static TimeSpan TimeBudget { get; } = TimeSpan.FromSeconds(2);

    public static CompilationUnit Parse(string documentName, string text) =>
        Run(documentName, text, () => CompilationUnit.FromText(documentName, text));

    public static CompilationUnit Parse(string text) => Parse("inline.sc", text);

    public static CompilationUnit ParseFile(string path) => Parse(path, File.ReadAllText(path));

    // Runs a parse, or a parse with its expansion, under the limits. The expanders parse generated code, so the
    // options apply to everything `parse` does.
    public static CompilationUnit Run(string documentName, string text, Func<CompilationUnit> parse)
    {
        if (HungFiles.Default.Contains(text))
        {
            return Failed(documentName,
                "This file is not analyzed, because parsing it stopped the language server before");
        }

        using var cancellation = new CancellationTokenSource(TimeBudget);
        using var options = ParseOptions.Use(new ParseOptions { CancellationToken = cancellation.Token });
        using var watchdog = ParseWatchdog.Start(documentName, text);

        try
        {
            return parse();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"Socordia: parsing '{documentName}' failed: {e}");
            return Failed(documentName, $"The file could not be analyzed: {e.Message}");
        }
    }

    private static CompilationUnit Failed(string documentName, string message)
    {
        var unit = CompilationUnit.FromText(documentName, string.Empty);
        unit.Messages.Add(Message.Error(message));
        return unit;
    }
}
