using Socordia.CodeAnalysis.AST.Statements;
using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Core;

namespace Socordia.LSP.Analysis;

// SOC002: the same import appears more than once.
public sealed class DuplicateImportAnalyzer : IDiagnosticAnalyzer
{
    public static readonly DiagnosticDescriptor Descriptor = new("SOC002", "Duplicate import", MessageSeverity.Warning);

    public IReadOnlyList<DiagnosticDescriptor> SupportedDiagnostics { get; } = [Descriptor];

    public void Analyze(AnalysisContext context)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var import in context.Unit.Declarations.Children.OfType<ImportStatement>())
        {
            if (import.Span is not { } span)
                continue;

            var path = ModuleNames.PathOf(import.Expression);
            if (path.Length > 0 && !seen.Add(path))
                context.Report(Descriptor, $"'{path}' is imported more than once.", span, data: path);
        }
    }
}

public sealed class DuplicateImportCodeFix : ICodeFixProvider
{
    public IReadOnlyList<string> FixableDiagnosticIds { get; } = [DuplicateImportAnalyzer.Descriptor.Id];

    public IEnumerable<CodeFix> Fix(Finding finding, string documentText)
    {
        var start = RuleSupport.LineStart(documentText, finding.Span.Start);
        var end = RuleSupport.LineEndIncludingBreak(documentText, finding.Span.End);

        yield return new CodeFix("Remove duplicate import", [new TextChange(start, end, string.Empty)]);
    }
}