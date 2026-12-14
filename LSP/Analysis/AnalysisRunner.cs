using Socordia.CodeAnalysis.AST;
using Socordia.LSP.Configuration;

namespace Socordia.LSP.Analysis;

// Runs every registered analyzer over a document and collects the findings.
public sealed class AnalysisRunner(AnalyzerRegistry registry, DiagnosticSeverityResolver severities)
{
    // Loads the analyzers of the libraries the document's project reaches, then runs every analyzer on the document.
    // Each finding carries the severity the file's .editorconfig gives its rule.
    public IReadOnlyList<ResolvedFinding> Run(CompilationUnit unit, string filePath,
        Func<string, IEnumerable<string>> namespacesOf, IEnumerable<string> projectAssemblies,
        Func<string, IEnumerable<string>>? namesInModule = null)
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

        return context.Findings
            .Select(finding => new ResolvedFinding(finding, severities.Resolve(finding.Descriptor, filePath)))
            .ToList();
    }
}
