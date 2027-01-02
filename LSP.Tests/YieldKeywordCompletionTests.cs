using Socordia.CodeAnalysis.AST;
using Socordia.LSP.CompletionScopes;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// `yield` is offered in a function body next to `return`, not at the root.
public class YieldKeywordCompletionTests
{
    private static (string Text, int Offset, List<AstNode> Matchings) Parse(string textWithCaret)
    {
        var normalized = textWithCaret.Replace("\r\n", "\n");
        var offset = normalized.IndexOf('^');
        var text = normalized.Remove(offset, 1);

        var unit = new DocumentParser(new BufferManager(), _ => []).Parse(@"C:\project\main.scs", text);

        var matchings = new List<AstNode>();
        Collect(unit.Declarations, offset, matchings);
        return (text, offset, matchings);
    }

    private static void Collect(AstNode node, int offset, List<AstNode> matchings)
    {
        if (node.Span is { } span && offset >= span.Start && offset <= span.End)
            matchings.Add(node);

        foreach (var child in node.Children)
            Collect(child, offset, matchings);
    }

    private static List<string> LabelsAt(string textWithCaret)
    {
        var (text, offset, matchings) = Parse(textWithCaret);
        return KeywordCompletion.ItemsFor(matchings, text, offset).Select(item => item.Label).ToList();
    }

    [Fact]
    public void FunctionBody_OffersYield()
    {
        var labels = LabelsAt("""
            func values() -> none {
                ^
            }
            """);

        Assert.Contains("yield", labels);
        Assert.Contains("return", labels);
    }

    [Fact]
    public void Root_DoesNotOfferYield()
    {
        var labels = LabelsAt("^");

        Assert.DoesNotContain("yield", labels);
    }

    // `self` and `super` are keywords of a body, so they are offered there, and not at the root.
    [Fact]
    public void FunctionBody_OffersSelfAndSuper()
    {
        var labels = LabelsAt("""
            func values() -> none {
                ^
            }
            """);

        Assert.Contains("self", labels);
        Assert.Contains("super", labels);
    }

    [Fact]
    public void Root_DoesNotOfferSelfOrSuper()
    {
        var labels = LabelsAt("^");

        Assert.DoesNotContain("self", labels);
        Assert.DoesNotContain("super", labels);
    }

    [Fact]
    public void FunctionBody_OffersUsingDeclaration()
    {
        var labels = LabelsAt("""
            func read() -> none {
                ^
            }
            """);

        Assert.Contains("using", labels);
    }

}
