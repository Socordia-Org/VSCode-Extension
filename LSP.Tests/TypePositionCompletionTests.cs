using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.LSP.CompletionScopes;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

public class TypePositionCompletionTests
{
    private const char Caret = '^';

    private static (string Text, int Offset, CompilationUnit Unit, List<AstNode> Matchings) Parse(string textWithCaret)
    {
        var normalized = textWithCaret.Replace("\r\n", "\n");
        var offset = normalized.IndexOf(Caret);
        var text = normalized.Remove(offset, 1);

        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(@"C:\project\types.scs", text);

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

    private static List<string> Labels(string textWithCaret, params string[] assemblies)
    {
        var (text, offset, unit, matchings) = Parse(textWithCaret);
        var before = text[..offset];
        var position = new Position(before.Count(c => c == '\n'), offset - before.LastIndexOf('\n') - 1);
        var caret = CaretContextResolver.Resolve(text, offset, position, matchings, unit);

        var scope = new DeclaredNamesScope(() => [unit]);
        var context = new CompletionScopeContext(caret, unit, matchings, text, assemblies);

        return [.. scope.GetItems(context).Select(item => item.Label ?? string.Empty)];
    }

    [Fact]
    public void AfterVariableColon_IsTypePosition()
    {
        var context = Resolve("func f() -> none { let x: ^ }");

        Assert.Equal(CaretContextKind.TypePosition, context.Kind);
    }

    [Fact]
    public void AfterArrow_IsTypePosition()
    {
        Assert.Equal(CaretContextKind.TypePosition, Resolve("func f() -> ^ { }").Kind);
    }

    [Fact]
    public void AfterCast_IsTypePosition()
    {
        Assert.Equal(CaretContextKind.TypePosition, Resolve("func f(x: i32) -> none { let y = x as ^; }").Kind);
    }

    [Fact]
    public void AfterUnitOf_IsTypePosition()
    {
        Assert.Equal(CaretContextKind.TypePosition, Resolve("unit m of ^").Kind);
    }

    [Fact]
    public void AfterUnionPipe_IsTypePosition()
    {
        Assert.Equal(CaretContextKind.TypePosition, Resolve("func f() -> A |^ { }").Kind);
    }

    [Fact]
    public void AfterClassColon_IsTypePosition()
    {
        Assert.Equal(CaretContextKind.TypePosition, Resolve("class X : ^ { }").Kind);
    }

    [Fact]
    public void AfterCommaInInheritanceList_IsTypePosition()
    {
        Assert.Equal(CaretContextKind.TypePosition, Resolve("class X : A, ^ { }").Kind);
    }

    [Fact]
    public void AfterWhereColon_IsTypePosition()
    {
        Assert.Equal(CaretContextKind.TypePosition, Resolve("class C<T> where T : ^ { }").Kind);
    }

    [Fact]
    public void AfterMixinImplements_IsTypePosition()
    {
        Assert.Equal(CaretContextKind.TypePosition, Resolve("mixin M for class { implements ^ }").Kind);
    }

    [Fact]
    public void AfterCommaInUnionCases_IsTypePosition()
    {
        Assert.Equal(CaretContextKind.TypePosition, Resolve("union Shape(A, ^);").Kind);
    }

    [Fact]
    public void AfterImplementWith_IsTypePosition()
    {
        Assert.Equal(CaretContextKind.TypePosition, Resolve("implement BigInteger with ^ { }").Kind);
    }

    [Fact]
    public void AfterCommaInWithClause_IsTypePosition()
    {
        Assert.Equal(CaretContextKind.TypePosition, Resolve("implement BigInteger with i8..i16, ^ { }").Kind);
    }

    [Fact]
    public void AfterRangeInWithClause_IsTypePosition()
    {
        Assert.Equal(CaretContextKind.TypePosition, Resolve("implement BigInteger with i8.. ^ { }").Kind);
    }

    // After `..` in a with clause only the integer types fit, so the range end is recognized on its own.
    [Theory]
    [InlineData("implement BigInteger with i8.. ", true)]
    [InlineData("implement BigInteger with i8..i16, string..", true)]
    [InlineData("implement BigInteger with i8, ", false)]
    [InlineData("func f() -> none { let r = 1.. ", false)]
    public void IsWithRangeEnd_OnlyAfterRangeInWithClause(string text, bool expected)
    {
        Assert.Equal(expected, TypePositionDetector.IsWithRangeEnd(text, text.Length));
    }

    [Fact]
    public void AfterCommaInArgumentList_IsNotTypePositionForWith()
    {
        var context = Resolve("func f() -> none { g(1, ^); }");

        Assert.NotEqual(CaretContextKind.TypePosition, context.Kind);
    }

    [Fact]
    public void AfterValueAssignment_IsNotTypePosition()
    {
        var context = Resolve("func f() -> none { let x: i32 = ^ }");

        Assert.NotEqual(CaretContextKind.TypePosition, context.Kind);
    }

    [Fact]
    public void AfterCaseColon_IsNotTypePosition()
    {
        var context = Resolve("func f() -> none { switch x { case 1: ^ } }");

        Assert.NotEqual(CaretContextKind.TypePosition, context.Kind);
    }

    [Fact]
    public void AfterLabelColon_IsNotTypePosition()
    {
        var context = Resolve("func f() -> none { loop: ^while true { } }");

        Assert.NotEqual(CaretContextKind.TypePosition, context.Kind);
    }

    [Fact]
    public void AfterParameterComma_IsNotTypePosition()
    {
        var context = Resolve("func f(a: i32, ^) -> none { }");

        Assert.NotEqual(CaretContextKind.TypePosition, context.Kind);
    }

    [Fact]
    public void AfterBitwiseOr_IsNotTypePosition()
    {
        var context = Resolve("func f(a: i32, b: i32) -> none { let x = a | ^ }");

        Assert.NotEqual(CaretContextKind.TypePosition, context.Kind);
    }

    [Fact]
    public void InTypePosition_OffersTypesOnly()
    {
        var labels = Labels("""
            class Marked { }
            interface IMark { }
            struct Point { }
            enum Color { Red }
            func use() -> none { let value: ^ }
            """);

        Assert.Contains("Marked", labels);
        Assert.Contains("IMark", labels);
        Assert.Contains("Point", labels);
        Assert.Contains("Color", labels);
        Assert.Contains("i32", labels);
        Assert.Contains("string", labels);

        Assert.DoesNotContain("use", labels);
        Assert.DoesNotContain("value", labels);
        Assert.DoesNotContain("let", labels);
        Assert.DoesNotContain("return", labels);
    }

    [Fact]
    public void InTypePosition_OffersLibraryTypesOfImportedNamespaces()
    {
        var labels = Labels("func use() -> none { let value: ^ }");

        Assert.Contains("String", labels);
    }

    // The server keeps the last tree that parsed, so a broken document still resolves its types while editing.
    [Fact]
    public void TypePosition_KeepsTypesFromThePreviousTree()
    {
        var buffers = new BufferManager();
        var previous = new DocumentParser(buffers, _ => []).Parse(@"C:\project\types.scs", "class Marked { }");

        const string text = "class Marked { } func f() -> none { let x: ";
        var offset = text.Length;
        var position = new Position(0, offset);
        var context = CaretContextResolver.Resolve(text, offset, position, [], previous);

        Assert.Equal(CaretContextKind.TypePosition, context.Kind);

        var scope = new DeclaredNamesScope(() => [previous]);
        var items = scope.GetItems(new CompletionScopeContext(context, previous, [], text, [])).ToList();

        Assert.Contains(items, item => item.Label == "Marked");
    }
}
