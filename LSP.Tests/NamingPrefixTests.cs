using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Analysis;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// SOC019 checks that a name starts with the prefix its kind is configured to use, and its quick fix adds the prefix.
public class NamingPrefixTests
{
    private static IReadOnlyList<Finding> Run(string text, IReadOnlyDictionary<string, string> options)
    {
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(@"C:\project\main.scs", text);
        var context = new AnalysisContext(unit, _ => [], options: options);
        new NamingPrefixAnalyzer().Analyze(context);

        return context.Findings;
    }

    private static IReadOnlyDictionary<string, string> Prefix(string kind, string prefix) =>
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [$"socordia_naming.{kind}.prefix"] = prefix
        };

    [Fact]
    public void A_NameWithoutTheConfiguredPrefix_IsReported()
    {
        var findings = Run("class Point { }\n", Prefix("class", "C"));

        var finding = Assert.Single(findings);
        Assert.Equal("SOC019", finding.Descriptor.Id);
    }

    [Fact]
    public void A_NameWithThePrefix_IsNotReported()
    {
        Assert.Empty(Run("class CPoint { }\n", Prefix("class", "C")));
    }

    // A kind with no prefix configured is not checked, so the rule is silent until a project asks for a prefix.
    [Fact]
    public void A_KindWithoutAPrefix_IsNotChecked()
    {
        Assert.Empty(Run("class Point { }\n", new Dictionary<string, string>()));
    }

    [Fact]
    public void Fix_AddsThePrefix_AndRenamesEveryUseInTheDocument()
    {
        var text = "class Point { }\nfunc make() -> Point { return 1; }\n";
        var finding = Assert.Single(Run(text, Prefix("class", "C")));

        var fix = Assert.Single(new NamingPrefixCodeFix().Fix(finding with { Data = "C" }, text));
        var result = text;
        foreach (var change in fix.Changes.OrderByDescending(c => c.Start))
        {
            result = result.Remove(change.Start, change.End - change.Start).Insert(change.Start, change.NewText);
        }

        Assert.Contains("class CPoint", result);
        Assert.Contains("-> CPoint", result);
        Assert.DoesNotContain("Point {", result.Replace("CPoint", string.Empty));
    }
}
