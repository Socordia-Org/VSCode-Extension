using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.Parsing;

namespace Socordia.LSP.Analysis;

// SOC007: a function has no documentation comment.
public sealed class MissingDocCommentAnalyzer : IDiagnosticAnalyzer
{
    public static readonly DiagnosticDescriptor Descriptor = new("SOC007", "Missing doc comment", MessageSeverity.Warning);

    public IReadOnlyList<DiagnosticDescriptor> SupportedDiagnostics { get; } = [Descriptor];

    public void Analyze(AnalysisContext context)
    {
        foreach (var function in RuleSupport.Descendants(context.Unit.Declarations).OfType<FunctionDefinition>())
        {
            if (function.Span is not { } span || function.DocComment is not null)
                continue;

            // The entry point is exempt: a main function does not need a doc comment.
            if (string.Equals(function.Signature.Name.Name, "main", StringComparison.Ordinal))
                continue;

            context.Report(Descriptor,
                $"Function '{function.Signature.Name.Name}' has no documentation comment.",
                function.Signature.Name.Span ?? span,
                data: function.Signature.Name.Name);
        }
    }
}

public sealed class AddDocCommentCodeFix : ICodeFixProvider
{
    public IReadOnlyList<string> FixableDiagnosticIds { get; } = [MissingDocCommentAnalyzer.Descriptor.Id];

    public IEnumerable<CodeFix> Fix(Finding finding, string documentText)
    {
        var start = RuleSupport.LineStart(documentText, finding.Span.Start);
        var indent = new string(documentText.Skip(start).TakeWhile(c => c == ' ' || c == '\t').ToArray());
        var nl = Environment.NewLine;

        // Escape the name so the inserted text stays valid XML for the DocComment parser. Note that the parser
        // consumes one leading space per line, so a space is kept in front of the text after "TODO:".
        var name = finding.Data?.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;") ?? "this function";
        var comment = $"{indent}/// <summary>{nl}{indent}/// TODO: describe {name}.{nl}{indent}/// </summary>{nl}";

        yield return new CodeFix("Add documentation comment", [new TextChange(start, start, comment)]);
    }
}