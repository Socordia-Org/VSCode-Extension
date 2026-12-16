using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Analysis;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// SOC019 checks that a name follows the prefix and casing configured for its kind, and its quick fix renames it to the
// corrected name.
public class NamingPrefixTests
{
    private static IReadOnlyList<Finding> Run(string text, IReadOnlyDictionary<string, string> options)
    {
        var unit = new DocumentParser(new BufferManager(), _ => []).Parse(@"C:\project\main.scs", text);
        var context = new AnalysisContext(unit, _ => [], options: options);
        new NamingPrefixAnalyzer().Analyze(context);

        return context.Findings;
    }

    private static IReadOnlyDictionary<string, string> Rule(string kind, string prefix, string casing = "", string suffix = "") =>
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [$"socordia_naming.{kind}.prefix"] = prefix,
            [$"socordia_naming.{kind}.casing"] = casing,
            [$"socordia_naming.{kind}.suffix"] = suffix
        };

    [Fact]
    public void A_NameWithoutTheConfiguredPrefix_IsReported()
    {
        var finding = Assert.Single(Run("class Point { }\n", Rule("class", "C")));

        Assert.Equal("SOC019", finding.Descriptor.Id);
        Assert.Equal("CPoint", finding.Data);
    }

    [Fact]
    public void A_NameWithThePrefix_IsNotReported()
    {
        Assert.Empty(Run("class CPoint { }\n", Rule("class", "C")));
    }

    // A kind with no rule is not checked, so the rule is silent until a project asks for one.
    [Fact]
    public void A_KindWithoutARule_IsNotChecked()
    {
        Assert.Empty(Run("class point { }\n", new Dictionary<string, string>()));
    }

    [Fact]
    public void Pascal_CorrectsALowercaseName()
    {
        var finding = Assert.Single(Run("class point { }\n", Rule("class", "", "pascal")));

        Assert.Equal("Point", finding.Data);
    }

    // The rest after the prefix follows the casing: `point` with prefix C in pascal becomes `CPoint`.
    [Fact]
    public void PrefixAndCasing_CombineInOneCorrection()
    {
        var finding = Assert.Single(Run("class point { }\n", Rule("class", "C", "pascal")));

        Assert.Equal("CPoint", finding.Data);
    }

    [Fact]
    public void Camel_CorrectsAPascalName()
    {
        var finding = Assert.Single(Run("func Compute() -> i32 { return 1; }\n", Rule("function", "", "camel")));

        Assert.Equal("compute", finding.Data);
    }

    [Fact]
    public void Snake_SplitsCamelWords()
    {
        var finding = Assert.Single(Run("class myName { }\n", Rule("class", "", "snake")));

        Assert.Equal("my_name", finding.Data);
    }

    [Fact]
    public void UpperSnake_SplitsCamelWords()
    {
        var finding = Assert.Single(Run("class maxSize { }\n", Rule("class", "", "upper_snake")));

        Assert.Equal("MAX_SIZE", finding.Data);
    }

    // An acronym stays one word: `HTTPServer` is `HttpServer` in pascal, not `HTTPServer`.
    [Fact]
    public void Pascal_SplitsAnAcronymBeforeItsLastLetter()
    {
        var finding = Assert.Single(Run("class HTTPServer { }\n", Rule("class", "", "pascal")));

        Assert.Equal("HttpServer", finding.Data);
    }

    // Leading underscores are kept, so a field `_value` is not renamed to a name without them.
    [Fact]
    public void LeadingUnderscores_AreKept()
    {
        Assert.Empty(Run("class _value { }\n", Rule("class", "", "camel")));
    }

    // A casing value that is not known is ignored, so the name is not checked against it.
    [Fact]
    public void AnUnknownCasing_IsIgnored()
    {
        Assert.Empty(Run("class point { }\n", Rule("class", "", "kebab")));
    }

    [Fact]
    public void Fix_RenamesTheDeclarationAndEveryUseInTheDocument()
    {
        var text = "class point { }\nfunc make() -> point { return 1; }\n";
        var finding = Assert.Single(Run(text, Rule("class", "", "pascal")));

        var fix = Assert.Single(new NamingPrefixCodeFix().Fix(finding, text));
        var result = text;
        foreach (var change in fix.Changes.OrderByDescending(c => c.Start))
        {
            result = result.Remove(change.Start, change.End - change.Start).Insert(change.Start, change.NewText);
        }

        Assert.Equal("class Point { }\nfunc make() -> Point { return 1; }\n", result);
    }

    [Fact]
    public void Suffix_IsAddedWhenMissing()
    {
        var finding = Assert.Single(Run("class Point { }\n", Rule("class", "", "", "Node")));

        Assert.Equal("PointNode", finding.Data);
    }

    [Fact]
    public void Suffix_IsNotAddedTwice()
    {
        Assert.Empty(Run("class PointNode { }\n", Rule("class", "", "", "Node")));
    }

    // The suffix stays as written, and the casing applies to the part between the prefix and the suffix.
    [Fact]
    public void PrefixSuffixAndCasing_EachKeepTheirPlace()
    {
        var finding = Assert.Single(Run("class point { }\n", Rule("class", "C", "pascal", "Node")));

        Assert.Equal("CPointNode", finding.Data);
    }

    // The suffix is not part of the casing: `myNode` already ends in its suffix, so only `my` is cased and nothing
    // is reported. The suffix does not turn into `node_Node`.
    [Fact]
    public void Suffix_IsNotPartOfTheCasing()
    {
        Assert.Empty(Run("class myNode { }\n", Rule("class", "", "snake", "Node")));
    }
}