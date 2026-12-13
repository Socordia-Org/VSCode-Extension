using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Core;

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
            // A member of a type or of an implement block only carries a documentation comment when the parser read
            // one, so the getter that throws for other declarations is not used here.
            if (function.Span is not { } span || function.DocCommentOrDefault is not null)
                continue;

            // The entry point is exempt: a main function does not need a doc comment.
            if (string.Equals(function.Signature.Name.Name, "main", StringComparison.Ordinal))
                continue;

            context.Report(Descriptor,
                $"Function '{function.Signature.Name.Name}' has no documentation comment.",
                function.Signature.Name.Span ?? span,
                data: function.Signature.Name.Name,
                node: function);
        }
    }
}

public sealed class AddDocCommentCodeFix : ICodeFixProvider
{
    public IReadOnlyList<string> FixableDiagnosticIds { get; } = [MissingDocCommentAnalyzer.Descriptor.Id];

    public IEnumerable<CodeFix> Fix(Finding finding, string documentText)
    {
        var start = AboveAnnotations(documentText, RuleSupport.LineStart(documentText, finding.Span.Start));
        var indent = new string(documentText.Skip(start).TakeWhile(c => c == ' ' || c == '\t').ToArray());
        var nl = Environment.NewLine;

        // Escape the text so the inserted comment stays valid XML for the DocComment parser. Note that the parser
        // consumes one leading space per line, so a space is kept in front of the text after "TODO:".
        var name = Escape(finding.Data ?? "this function");
        var lines = new List<string>
        {
            $"{indent}/// <summary>",
            $"{indent}/// TODO: describe {name}.",
            $"{indent}/// </summary>"
        };

        // The documentation of a function also names its parameters and, unless it returns no value, its result.
        if (finding.Node is FunctionDefinition function)
        {
            foreach (var parameter in function.Signature.Parameters)
            {
                var parameterName = Escape(parameter.Name);
                lines.Add($"{indent}/// <param name=\"{parameterName}\">TODO: describe {parameterName}.</param>");
            }

            if (ReturnTypeOf(function) is { } returnType)
                lines.Add($"{indent}/// <returns>TODO: describe the returned {Escape(returnType)}.</returns>");
        }

        yield return new CodeFix("Add documentation comment",
            [new TextChange(start, start, string.Join(nl, lines) + nl)]);
    }

    // The return type as it is written in source, or null when the function returns no value.
    private static string? ReturnTypeOf(FunctionDefinition function)
    {
        var returnType = SymbolFormat.TypeName(function.Signature.ReturnType);
        return string.Equals(returnType, "none", StringComparison.OrdinalIgnoreCase) ? null : returnType;
    }

    // The parser reads the doc comment before the annotations and modifiers, so the comment has to go above them;
    // otherwise it would attach to no declaration and the diagnostic would stay.
    private static int AboveAnnotations(string text, int lineStart)
    {
        while (lineStart > 0)
        {
            var previousStart = RuleSupport.LineStart(text, lineStart - 1);
            if (!text[previousStart..lineStart].TrimStart().StartsWith('@'))
                break;

            lineStart = previousStart;
        }

        return lineStart;
    }

    private static string Escape(string text) => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
}
