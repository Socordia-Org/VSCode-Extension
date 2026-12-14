using System.Text.RegularExpressions;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.AST.Statements;
using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Configuration;

namespace Socordia.LSP.Analysis;

// SOC019: a declared name does not start with the prefix its kind is configured to use. The prefix of a kind is set by
// `socordia_naming.<kind>.prefix` in the .editorconfig; a kind without a prefix is not checked.
public sealed class NamingPrefixAnalyzer : IDiagnosticAnalyzer
{
    public static readonly DiagnosticDescriptor Descriptor =
        new("SOC019", "Name does not have the configured prefix", MessageSeverity.Info, "Naming", ConfiguredSeverity.Suggestion);

    public IReadOnlyList<DiagnosticDescriptor> SupportedDiagnostics { get; } = [Descriptor];

    public void Analyze(AnalysisContext context)
    {
        foreach (var declaration in RuleSupport.Descendants(context.Unit.Declarations))
        {
            if (NameAndKind(declaration) is not { } named || named.Span is null)
                continue;

            var prefix = context.Options.TryGetValue($"socordia_naming.{named.Kind}.prefix", out var value) ? value.Trim() : string.Empty;
            if (prefix.Length == 0 || named.Name.StartsWith(prefix, StringComparison.Ordinal))
                continue;

            context.Report(Descriptor,
                $"The {named.Kind} '{named.Name}' should start with '{prefix}'.",
                NameSpan(context.Unit.Document.Text, named.Span.Value, named.Name), data: prefix, node: declaration);
        }
    }

    // The declared name and its kind, as the editorconfig names the kind.
    private static NamedDeclaration? NameAndKind(AstNode node) => node switch
    {
        InterfaceDeclaration i => new("interface", i.Name, i.Span),
        StructDeclaration s => new("struct", s.Name, s.Span),
        ClassDeclaration c => new("class", c.Name, c.Span),
        UnionDeclaration u => new("union", u.Name, u.Span),
        EnumDeclaration e => new("enum", e.Name, e.Span),
        FunctionDefinition f => new("function", f.Signature.Name.Name, f.Span),
        PropertyDeclaration p => new("property", p.Name, p.Span),
        VariableStatement v => new(IsField(v) ? "field" : "variable", v.Name, v.Span),
        _ => null
    };

    // A variable statement inside a type is a field; one inside a function body is a local variable.
    private static bool IsField(VariableStatement variable) =>
        variable.Parent is not Block && variable.Parent?.Parent is not FunctionDefinition;

    // The span of the name itself. A declaration's span covers the whole declaration, so the name is searched for inside
    // it; the first whole-word match is the declared name, since it comes before the body.
    private static (int Start, int End) NameSpan(string text, (int Start, int End) declaration, string name)
    {
        var match = Regex.Match(text[declaration.Start..declaration.End], $@"\b{Regex.Escape(name)}\b");
        return match.Success
            ? (declaration.Start + match.Index, declaration.Start + match.Index + match.Length)
            : declaration;
    }
    private sealed record NamedDeclaration(string Kind, string Name, (int Start, int End)? Span);
}
