using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.LSP.CompletionScopes;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

public class CompletionRankingTests
{
    private const char Caret = '^';

    private static (string Text, int Offset, CompilationUnit Unit, List<AstNode> Matchings) Parse(string textWithCaret)
    {
        var normalized = textWithCaret.Replace("\r\n", "\n");
        var offset = normalized.IndexOf(Caret);
        var text = normalized.Remove(offset, 1);

        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(@"C:\project\ranking.scs", text);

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

    private static CompletionScopeContext ContextFor(string text, int offset, CompilationUnit unit,
        List<AstNode> matchings, long version)
    {
        var before = text[..offset];
        var position = new Position(before.Count(c => c == '\n'), offset - before.LastIndexOf('\n') - 1);
        var caret = CaretContextResolver.Resolve(text, offset, position, matchings, unit);

        return new CompletionScopeContext(caret, unit, matchings, text, [], version);
    }

    [Fact]
    public void LocalNamesSortBeforeTopLevelDeclarations()
    {
        var (text, offset, unit, matchings) = Parse("""
            class Top { static func Make() -> i32 { return 0; } }
            func f(param: i32) -> none { let local: i32 = 0; ^ }
            """);

        var scope = new DeclaredNamesScope(() => [unit]);
        var items = scope.GetItems(ContextFor(text, offset, unit, matchings, 1)).ToList();

        var local = items.Single(item => item.Label == "local");
        var top = items.Single(item => item.Label == "Top");

        Assert.Equal(CompletionSortText.Local, local.SortText);
        Assert.Equal(CompletionSortText.Document, top.SortText);
        Assert.True(string.CompareOrdinal(local.SortText, top.SortText) < 0);
    }

    [Fact]
    public void SourceTypesSortBeforeLibraryTypes()
    {
        var (text, offset, unit, matchings) = Parse("""
            class Marked { }
            func use() -> none { let value: ^ }
            """);

        var scope = new DeclaredNamesScope(() => [unit]);
        var items = scope.GetItems(ContextFor(text, offset, unit, matchings, 1)).ToList();

        var source = items.Single(item => item.Label == "Marked");
        var library = items.Single(item => item.Label == "String");

        Assert.Equal(CompletionSortText.Document, source.SortText);
        Assert.Equal(CompletionSortText.Library, library.SortText);
        Assert.True(string.CompareOrdinal(source.SortText, library.SortText) < 0);
    }

    [Fact]
    public void CachedTypeItemsRefreshWhenVersionChanges()
    {
        var first = Parse("""
            class First { }
            func use() -> none { let value: ^ }
            """);

        var units = new List<CompilationUnit> { first.Unit };
        var scope = new DeclaredNamesScope(() => units);
        var context = ContextFor(first.Text, first.Offset, first.Unit, first.Matchings, 1);

        var firstLabels = scope.GetItems(context).Select(item => item.Label).ToList();
        Assert.Contains("First", firstLabels);
        Assert.DoesNotContain("Second", firstLabels);

        units.Add(CompilationUnit.FromText(@"C:\project\other.scs", "class Second { }"));

        var refreshed = scope.GetItems(context with { Version = 2 }).Select(item => item.Label).ToList();
        Assert.Contains("Second", refreshed);
    }
    [Fact]
    public void FunctionDeclaredAfterTheCallerIsOfferedInsideBody()
    {
        var (text, offset, _, _) = Parse("""
            func main() {
                tes^
            }

            func testAndBoth() -> i32
            {
                return 0;
            }
            """);

        var blanked = CaretContextResolver.WithoutTypedWord(text, offset);
        var unit = new DocumentParser(new BufferManager(), _ => []).Parse(@"C:\project\ranking.scs", blanked);
        var matchings = new List<AstNode>();
        Collect(unit.Declarations, offset, matchings);

        var scope = new DeclaredNamesScope(() => [unit]);
        var labels = scope.GetItems(ContextFor(text, offset, unit, matchings, 1)).Select(item => item.Label).ToList();

        Assert.Contains("testAndBoth", labels);
    }

    [Fact]
    public void TypesWithoutStaticFunctionsAreNotOfferedInStatements()
    {
        var (text, offset, unit, matchings) = Parse("""
            class Plain { }
            class WithStatic { static func Make() -> i32 { return 0; } }
            func main() {
                ^
            }
            """);

        var scope = new DeclaredNamesScope(() => [unit]);
        var labels = scope.GetItems(ContextFor(text, offset, unit, matchings, 1)).Select(item => item.Label).ToList();

        Assert.Contains("WithStatic", labels);
        Assert.DoesNotContain("Plain", labels);
        Assert.Contains("main", labels);
    }
}