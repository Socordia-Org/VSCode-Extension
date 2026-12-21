using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.LSP.CompletionScopes;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

public class SpreadCompletionTests
{
    private const char Caret = '^';

    private static (string Text, int Offset, CompilationUnit Unit, List<AstNode> Matchings) Parse(string textWithCaret)
    {
        var normalized = textWithCaret.Replace("\r\n", "\n");
        var offset = normalized.IndexOf(Caret);
        var text = normalized.Remove(offset, 1);

        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(@"C:\project\spread.scs", text);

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

    private static CaretContext Resolve(string textWithCaret)
    {
        var (text, offset, unit, matchings) = Parse(textWithCaret);
        var before = text[..offset];
        var position = new Position(before.Count(c => c == '\n'), offset - before.LastIndexOf('\n') - 1);

        return CaretContextResolver.Resolve(text, offset, position, matchings, unit);
    }

    private static List<string> Labels(string textWithCaret)
    {
        var (text, offset, unit, matchings) = Parse(textWithCaret);
        var before = text[..offset];
        var position = new Position(before.Count(c => c == '\n'), offset - before.LastIndexOf('\n') - 1);
        var caret = CaretContextResolver.Resolve(text, offset, position, matchings, unit);

        var scope = new DeclaredNamesScope(() => [unit]);
        var context = new CompletionScopeContext(caret, unit, matchings, text, []);

        return [.. scope.GetItems(context).Select(item => item.Label ?? string.Empty)];
    }

    [Fact]
    public void AfterSpread_InTypedArrayTarget_FiltersToMatchingSequences()
    {
        const string source = """
            func f(xs: i32[], seq: IEnumerable<i32>, words: IEnumerable<string>, count: i32) -> none {
                let target: i32[] = [..^];
            }
            """;

        var context = Resolve(source);

        Assert.Equal(CaretContextKind.SpreadSource, context.Kind);
        Assert.Equal("i32", context.ExpectedSequenceElementType);

        var labels = Labels(source);
        Assert.Contains("xs", labels);
        Assert.Contains("seq", labels);
        Assert.DoesNotContain("words", labels);
        Assert.DoesNotContain("count", labels);
        Assert.DoesNotContain("f", labels);
    }

    [Fact]
    public void AfterSpread_AfterComma_IsSpreadSource()
    {
        const string source = """
            func f(xs: i32[], ys: string[]) -> none {
                let target: i32[] = [0, ..^];
            }
            """;

        var context = Resolve(source);
        Assert.Equal(CaretContextKind.SpreadSource, context.Kind);
        Assert.Equal("i32", context.ExpectedSequenceElementType);

        var labels = Labels(source);
        Assert.Contains("xs", labels);
        Assert.DoesNotContain("ys", labels);
    }

    [Fact]
    public void AfterSpread_WithoutExpectedType_OffersOnlySequences()
    {
        const string source = """
            func f(xs: i32[], words: IEnumerable<string>, count: i32) -> none {
                let target = [..^];
            }
            """;

        var context = Resolve(source);
        Assert.Equal(CaretContextKind.SpreadSource, context.Kind);
        Assert.Null(context.ExpectedSequenceElementType);

        var labels = Labels(source);
        Assert.Contains("xs", labels);
        Assert.Contains("words", labels);
        Assert.DoesNotContain("count", labels);
    }

    [Fact]
    public void AfterSpread_InReturnWithExpectedArrayType_FiltersByReturnType()
    {
        const string source = """
            func f(xs: i32[], ys: string[]) -> i32[] {
                return [..^];
            }
            """;

        var context = Resolve(source);
        Assert.Equal(CaretContextKind.SpreadSource, context.Kind);
        Assert.Equal("i32", context.ExpectedSequenceElementType);

        var labels = Labels(source);
        Assert.Contains("xs", labels);
        Assert.DoesNotContain("ys", labels);
    }

    [Fact]
    public void AfterSpread_InCallArgument_FiltersByParameterType()
    {
        const string source = """
            func needs(values: i32[]) -> none { }
            func f(xs: i32[], ys: string[]) -> none {
                needs([..^]);
            }
            """;

        var context = Resolve(source);
        Assert.Equal(CaretContextKind.SpreadSource, context.Kind);
        Assert.Equal("i32", context.ExpectedSequenceElementType);

        var labels = Labels(source);
        Assert.Contains("xs", labels);
        Assert.DoesNotContain("ys", labels);
    }

    [Fact]
    public void AfterSpread_InUntypedLiteral_InfersElementTypeFromSibling()
    {
        const string source = """
            func f(xs: i32[], ys: string[]) -> none {
                let target = [0, ..^];
            }
            """;

        var context = Resolve(source);
        Assert.Equal(CaretContextKind.SpreadSource, context.Kind);
        Assert.Equal("i32", context.ExpectedSequenceElementType);

        var labels = Labels(source);
        Assert.Contains("xs", labels);
        Assert.DoesNotContain("ys", labels);
    }

    [Fact]
    public void AfterRangeDots_IsNotSpreadSource()
    {
        var context = Resolve("func f() -> none { let target: i32[] = [1..^]; }");

        Assert.NotEqual(CaretContextKind.SpreadSource, context.Kind);
    }

    [Fact]
    public void InsideParenthesizedRangeAfterSpread_IsNotSpreadSource()
    {
        var context = Resolve("func f() -> none { let target: i32[] = [..(1..^)]; }");

        Assert.NotEqual(CaretContextKind.SpreadSource, context.Kind);
    }

    [Fact]
    public void AfterCommaInsideNestedCall_IsNotSpreadSource()
    {
        const string text = "func f() -> none { let target: i32[] = [foo(1, ..)]; }";
        var offset = text.IndexOf("..", StringComparison.Ordinal) + 2;

        Assert.False(SpreadCompletion.IsSpreadSourcePosition(text, offset));
    }
}
