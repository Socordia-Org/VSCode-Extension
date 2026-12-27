using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Analysis;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

/// <summary>
/// SOC047: a use of an <c>@Experimental</c> declaration is reported as a warning, and a use inside another experimental
/// declaration is not.
/// </summary>
public class ExperimentalUseTests
{
    private const string Document = @"C:\project\main.scs";

    private static IReadOnlyList<Finding> Run(string text)
    {
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(Document, text);
        var context = new AnalysisContext(unit, _ => []) { Semantic = new NameSemantic(text) };
        new ExperimentalUseAnalyzer().Analyze(context);

        return context.Findings;
    }

    /// <summary>
    /// Finds the uses of a name in the text, skipping its declaration, which follows <c>func</c>.
    /// </summary>
    private sealed class NameSemantic(string text) : ISemanticModel
    {
        public IEnumerable<(string Document, (int Start, int End) Span)> FindDeclarations(string name) =>
            [];

        public IEnumerable<(string Document, (int Start, int End) Span)> FindUsages(string name)
        {
            foreach (System.Text.RegularExpressions.Match match in
                     System.Text.RegularExpressions.Regex.Matches(text, $@"\b{System.Text.RegularExpressions.Regex.Escape(name)}\b"))
            {
                if (match.Index >= 5 && text.Substring(match.Index - 5, 5) == "func ")
                    continue;

                yield return (Document, (match.Index, match.Index + match.Length));
            }
        }
    }

    [Fact]
    public void UseOfAnExperimentalDeclaration_IsReported()
    {
        var text = "@Experimental(\"The signature may change\")\nfunc parse() -> i32 { return 1; }\nfunc main() { let x = parse(); }\n";

        var finding = Assert.Single(Run(text));
        Assert.Equal("SOC047", finding.Descriptor.Id);
        Assert.Contains("The signature may change", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void DeclarationWithoutTheAttribute_IsNotReported()
    {
        var text = "func parse() -> i32 { return 1; }\nfunc main() { let x = parse(); }\n";

        Assert.Empty(Run(text));
    }
}
