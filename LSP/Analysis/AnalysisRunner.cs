using Socordia.CodeAnalysis.AST;

namespace Socordia.LSP.Analysis;

// Runs every registered analyzer over a document and collects the findings.
public sealed class AnalysisRunner(AnalyzerRegistry registry)
{
    // Loads the analyzers of the libraries the document's project reaches, then runs every analyzer on the document.
    public IReadOnlyList<Finding> Run(CompilationUnit unit, Func<string, IEnumerable<string>> namespacesOf,
        IEnumerable<string> projectAssemblies)
    {
        registry.LoadAll(projectAssemblies);

        var context = new AnalysisContext(unit, namespacesOf);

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

        return context.Findings;
    }
}
