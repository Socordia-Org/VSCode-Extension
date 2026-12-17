using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.Validation;
using Socordia.LSP.Configuration;

namespace Socordia.LSP.Analysis;

// Runs every registered analyzer over a document and collects the findings.
public sealed class AnalysisRunner(AnalyzerRegistry registry, DiagnosticSeverityResolver severities)
{
    // Loads the analyzers the document's project lists, then runs every analyzer on the document.
    // Each finding carries the severity the file's .editorconfig gives its rule.
    public IReadOnlyList<ResolvedFinding> Run(CompilationUnit unit, string filePath,
        Func<string, IEnumerable<string>> namespacesOf, IEnumerable<string> projectAnalyzers,
        Func<string, IEnumerable<string>>? namesInModule = null,
        IReadOnlyList<CompilationUnit>? units = null,
        ITypeContractProvider? types = null,
        ISemanticModel? semantic = null)
    {
        registry.LoadAll(projectAnalyzers);

        var context = new AnalysisContext(unit, namespacesOf, namesInModule, severities.OptionsOf(filePath), units, types)
        {
            Semantic = semantic
        };

        foreach (var analyzer in registry.Analyzers)
        {
            try
            {
                analyzer.Analyze(context);
            }
            catch (Exception ex)
            {
                // One failing analyzer must not hide the findings of the others, so the error is reported and skipped.
                Console.Error.WriteLine($"Analyzer {analyzer.GetType().FullName} failed: {ex.Message}");
            }
        }

        // A finding covered by a SuppressMessage annotation is hidden here, as it is in the build.
        return context.Findings
            .Where(finding => !SuppressionFilter.IsSuppressed(unit.Declarations.Children.OfType<Declaration>(),
                finding.Descriptor.Id, finding.Span))
            .Select(finding => new ResolvedFinding(finding, severities.Resolve(finding.Descriptor, filePath)))
            .ToList();
    }
}
