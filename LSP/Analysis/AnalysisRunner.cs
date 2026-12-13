using Socordia.CodeAnalysis.AST;

namespace Socordia.LSP.Analysis;

// Runs every registered analyzer over a document and collects the findings.
public sealed class AnalysisRunner(AnalyzerRegistry registry, AnalysisSettings settings)
{
    // Loads the analyzers of the libraries the document's project reaches, then runs every analyzer on the document.
    public IReadOnlyList<Finding> Run(CompilationUnit unit, Func<string, IEnumerable<string>> namespacesOf,
        IEnumerable<string> projectAssemblies, Func<string, IEnumerable<string>>? namesInModule = null)
    {
        registry.LoadAll(projectAssemblies);

        var context = new AnalysisContext(unit, namespacesOf, namesInModule);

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

        // Findings of rules the user switched off are dropped, so neither diagnostics nor fixes show them.
        return context.Findings.Where(finding => settings.IsEnabled(finding.Descriptor.Id)).ToList();
    }
}
