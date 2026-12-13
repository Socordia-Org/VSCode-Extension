using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Statements;
using Socordia.CodeAnalysis.AST.TypeNames;
using Socordia.CodeAnalysis.Parsing;

namespace Socordia.LSP.Analysis;

// SOC003: an import whose name is never used in the document.
public sealed class UnusedImportAnalyzer : IDiagnosticAnalyzer
{
    public static readonly DiagnosticDescriptor Descriptor = new("SOC003", "Unused import", MessageSeverity.Warning);

    public IReadOnlyList<DiagnosticDescriptor> SupportedDiagnostics { get; } = [Descriptor];

    public void Analyze(AnalysisContext context)
    {
        var used = UsedNames(context.Unit.Declarations);

        foreach (var import in context.Unit.Declarations.Children.OfType<ImportStatement>())
        {
            if (import.Span is not { } span)
                continue;

            var path = import.Expression.ToString() ?? string.Empty;
            if (!used.Contains(path.Split('.').Last()))
                context.Report(Descriptor, $"'{path}' is not used.", span, data: path);
        }
    }

    // Names used outside import statements. An import's own path is not a use of the name.
    private static HashSet<string> UsedNames(AstNode root)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in RuleSupport.Descendants(root).Where(n => n is not ImportStatement))
        {
            if (node is SimpleTypeName simple)
                names.Add(simple.Name);
            else if (node is Identifier identifier && identifier.Parent is not ImportStatement)
                names.Add(identifier.Name);
        }
        return names;
    }
}

public sealed class UnusedImportCodeFix : ICodeFixProvider
{
    public IReadOnlyList<string> FixableDiagnosticIds { get; } = [UnusedImportAnalyzer.Descriptor.Id];

    public IEnumerable<CodeFix> Fix(Finding finding, string documentText)
    {
        var start = RuleSupport.LineStart(documentText, finding.Span.Start);
        var end = RuleSupport.LineEndIncludingBreak(documentText, finding.Span.End);

        yield return new CodeFix("Remove unused import", [new TextChange(start, end, string.Empty)]);
    }
}