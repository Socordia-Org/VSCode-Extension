using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.LSP.CompletionScopes;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// A `when` filter follows the catch signature and sees the catch variable.
public class CatchFilterCompletionTests
{
    private static (string Text, int Offset, CompilationUnit Unit, List<AstNode> Matchings) Parse(string textWithCaret)
    {
        var normalized = textWithCaret.Replace("\r\n", "\n");
        var offset = normalized.IndexOf('^');
        var text = normalized.Remove(offset, 1);

        var unit = new DocumentParser(new BufferManager(), _ => []).Parse(@"C:\project\catch.scs", text);

        var matchings = new List<AstNode>();
        Collect(unit.Declarations, offset, matchings);
        return (text, offset, unit, matchings);
    }

    private static void Collect(AstNode node, int offset, List<AstNode> matchings)
    {
        if (node.Span is { } span && offset >= span.Start && offset <= span.End)
            matchings.Add(node);

        foreach (var child in node.Children)
            Collect(child, offset, matchings);
    }

    [Fact]
    public void AfterCatchSignature_OnlyWhenIsOffered()
    {
        var (text, offset, _, matchings) = Parse("""
            func f() -> none {
                try { }
                catch (e: Exception) ^
            }
            """);

        var labels = KeywordCompletion.ItemsFor(matchings, text, offset).Select(item => item.Label).ToList();

        Assert.Equal(["when"], labels);
    }

    [Fact]
    public void AfterCatchSignature_PartialWhenIsCompleted()
    {
        var (text, offset, _, matchings) = Parse("""
            func f() -> none {
                try { }
                catch (e: Exception) wh^
            }
            """);

        var labels = KeywordCompletion.ItemsFor(matchings, text, offset).Select(item => item.Label).ToList();

        Assert.Equal(["when"], labels);
    }

    [Fact]
    public void InsideFilter_OffersCatchVariableWithItsType()
    {
        var (text, offset, unit, matchings) = Parse("""
            func f() -> none {
                try { }
                catch (e: Exception) when (e.^) { }
            }
            """);

        var before = text[..offset];
        var position = new Position(before.Count(c => c == '\n'), offset - before.LastIndexOf('\n') - 1);
        var caret = CaretContextResolver.Resolve(text, offset, position, matchings, unit);
        var context = new CompletionScopeContext(caret, unit, matchings, text, [], 1);

        var item = new DeclaredNamesScope(() => [unit]).GetItems(context)
            .Single(candidate => candidate.Label == "e");

        Assert.Equal(CompletionItemKind.Variable, item.Kind);
        Assert.Equal("Exception", item.Detail);
        Assert.Equal(CompletionSortText.Local, item.SortText);
    }
}
