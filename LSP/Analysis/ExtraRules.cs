using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.AST.Expressions;
using Socordia.CodeAnalysis.AST.Literals;
using Socordia.CodeAnalysis.AST.Statements;
using Socordia.CodeAnalysis.Parsing;

namespace Socordia.LSP.Analysis;

// SOC009: a parameter is declared but never used in the body of its function. Fix: prefix the name with `_`, which marks
// it as intentionally unused.
public sealed class UnusedParameterAnalyzer : IDiagnosticAnalyzer
{
    public static readonly DiagnosticDescriptor Descriptor =
        new("SOC009", "Unused parameter", MessageSeverity.Warning, "Usage");

    public IReadOnlyList<DiagnosticDescriptor> SupportedDiagnostics { get; } = [Descriptor];

    public void Analyze(AnalysisContext context)
    {
        foreach (var function in RuleSupport.Descendants(context.Unit.Declarations).OfType<FunctionDefinition>())
        {
            if (function.Body is null)
                continue;

            var reads = RuleSupport.Descendants(function.Body).OfType<Identifier>()
                .Select(identifier => identifier.Name)
                .ToHashSet(StringComparer.Ordinal);

            foreach (var parameter in function.Signature.Parameters)
            {
                if (parameter.Span is not { } span || parameter.Name.StartsWith('_') || reads.Contains(parameter.Name))
                    continue;

                context.Report(Descriptor, $"Parameter '{parameter.Name}' is never used.", span, data: parameter.Name);
            }
        }
    }
}

public sealed class UnusedParameterCodeFix : ICodeFixProvider
{
    public IReadOnlyList<string> FixableDiagnosticIds { get; } = [UnusedParameterAnalyzer.Descriptor.Id];

    public IEnumerable<CodeFix> Fix(Finding finding, string documentText)
    {
        if (finding.Data is not { Length: > 0 } name)
            yield break;

        var start = finding.Span.Start;
        var nameStart = documentText.IndexOf(name, start, StringComparison.Ordinal);
        if (nameStart < 0)
            yield break;

        yield return new CodeFix("Prefix the parameter with _", [new TextChange(nameStart, nameStart, "_")]);
    }
}

// SOC010: an `if` body with no statements. Fix: remove the empty `if`, since it does nothing.
public sealed class EmptyBlockAnalyzer : IDiagnosticAnalyzer
{
    public static readonly DiagnosticDescriptor Descriptor =
        new("SOC010", "Empty block", MessageSeverity.Warning, "Style");

    public IReadOnlyList<DiagnosticDescriptor> SupportedDiagnostics { get; } = [Descriptor];

    public void Analyze(AnalysisContext context)
    {
        foreach (var statement in RuleSupport.Descendants(context.Unit.Declarations).OfType<IfStatement>())
        {
            if (statement.Span is not { } span || statement.Body.Children.Count > 0)
                continue;

            context.Report(Descriptor, "This 'if' has an empty body.", span, node: statement);
        }
    }
}

// SOC011: a local variable has the same name as a variable of an enclosing function, so the outer one is hidden.
public sealed class ShadowedLocalAnalyzer : IDiagnosticAnalyzer
{
    public static readonly DiagnosticDescriptor Descriptor =
        new("SOC011", "Shadowed local", MessageSeverity.Warning, "Style");

    public IReadOnlyList<DiagnosticDescriptor> SupportedDiagnostics { get; } = [Descriptor];

    public void Analyze(AnalysisContext context)
    {
        foreach (var function in RuleSupport.Descendants(context.Unit.Declarations).OfType<FunctionDefinition>())
        {
            if (function.Body is null)
                continue;

            var parameters = function.Signature.Parameters.Select(parameter => parameter.Name).ToHashSet(StringComparer.Ordinal);

            foreach (var variable in function.Body.Children.OfType<VariableStatement>())
            {
                if (variable.Span is not { } span || !parameters.Contains(variable.Name))
                    continue;

                context.Report(Descriptor, $"'{variable.Name}' hides the parameter of the same name.", span, data: variable.Name);
            }
        }
    }
}

// SOC012: a numeric literal other than 0 and 1 inside an expression. Such a number is clearer as a named constant.
public sealed class MagicNumberAnalyzer : IDiagnosticAnalyzer
{
    public static readonly DiagnosticDescriptor Descriptor =
        new("SOC012", "Magic number", MessageSeverity.Info, "Style");

    public IReadOnlyList<DiagnosticDescriptor> SupportedDiagnostics { get; } = [Descriptor];

    public void Analyze(AnalysisContext context)
    {
        foreach (var literal in RuleSupport.Descendants(context.Unit.Declarations).OfType<LiteralNode>())
        {
            if (literal.Span is not { } span || !IsMagic(literal.Value))
                continue;

            context.Report(Descriptor, $"The number {literal.Value} has no name.", span, data: literal.Value.ToString());
        }
    }

    private static bool IsMagic(object value) => value switch
    {
        int number => number is not (0 or 1),
        long number => number is not (0 or 1),
        double number => number is not (0 or 1),
        _ => false
    };
}

// SOC013: a module name that does not match the document's file name.
public sealed class ModuleNameAnalyzer : IDiagnosticAnalyzer
{
    public static readonly DiagnosticDescriptor Descriptor =
        new("SOC013", "Module name does not match the file", MessageSeverity.Warning, "Naming");

    public IReadOnlyList<DiagnosticDescriptor> SupportedDiagnostics { get; } = [Descriptor];

    public void Analyze(AnalysisContext context)
    {
        var module = context.Unit.Declarations.Children.OfType<ModuleDeclaration>().FirstOrDefault();
        if (module?.Span is not { } span)
            return;

        var fileName = Path.GetFileNameWithoutExtension(context.Unit.Document.Name);
        var declared = module.Canonicalize();

        if (declared.Split('.').Last() == fileName)
            return;

        context.Report(Descriptor, $"The module is '{declared}' but the file is '{fileName}'.", span, data: fileName);
    }
}

// SOC014: this rule is reported; its fix is offered through the rename of the file, so it has no text change here.