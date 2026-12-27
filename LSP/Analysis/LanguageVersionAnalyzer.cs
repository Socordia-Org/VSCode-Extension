using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.AST.Statements;
using Socordia.CodeAnalysis.Parsing;
using SocordiaC.Compilation;

namespace Socordia.LSP.Analysis;

// SOC046: a feature that needs a newer language version than the project's SocordiaLangVersion allows. The compiler
// reports the same error at build time; this rule lets the editor offer to raise the version in the project file.
public sealed class LanguageVersionAnalyzer : IDiagnosticAnalyzer
{
    // The analysis option that carries the project's SocordiaLangVersion, set by the caller of the analysis.
    public const string OptionKey = "socordia_lang_version";

    public static readonly DiagnosticDescriptor Descriptor =
        new("SOC046", "Feature needs a newer language version", MessageSeverity.Error, "Usage");

    public IReadOnlyList<DiagnosticDescriptor> SupportedDiagnostics { get; } = [Descriptor];

    public void Analyze(AnalysisContext context)
    {
        // Without a project version the language uses the latest one, which allows every stable feature.
        if (!context.Options.TryGetValue(OptionKey, out var raw) || !LanguageVersion.TryParse(raw, out var version))
            return;

        foreach (var function in AstTraversal.DescendantsAndSelfDistinct(context.Unit.Declarations).OfType<FunctionDefinition>())
        {
            if (function.Span is not { } span || !function.HasModifier(Modifier.Async))
                continue;

            Require(context, version, LanguageFeatures.AsyncAwait, span, function);
        }

        foreach (var yield in AstTraversal.DescendantsAndSelfDistinct(context.Unit.Declarations).OfType<YieldStatement>())
        {
            if (yield.Span is not { } span)
                continue;

            Require(context, version, LanguageFeatures.Yield, span, yield);
        }
    }

    private static void Require(AnalysisContext context, LanguageVersion version, LanguageFeature feature,
        (int Start, int End) span, AstNode node)
    {
        if (version.Allows(feature))
            return;

        // The minimum version is the data the fix needs to write into the project file.
        context.Report(Descriptor, feature.UnavailableInVersionMessage(version), span, data: feature.MinimumVersion.ToString(),
            node: node);
    }
}
