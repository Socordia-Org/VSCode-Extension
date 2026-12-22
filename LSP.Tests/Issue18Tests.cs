using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

public class Issue18Tests
{
    private static Socordia.CodeAnalysis.AST.CompilationUnit Parse(string text)
    {
        var buffers = new BufferManager();
        var document = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"issue18_{Guid.NewGuid():N}.scs");
        var unit = new DocumentParser(buffers, _ => []).Parse(document, text);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(document), unit);
        return unit;
    }

    [Fact]
    public void Item1_StaticCallReturnsStringMembers()
    {
        const string text = """
            func main() -> i32
            {
                let cmd = System.Console::ReadLine();
                return 0;
            }
            """;

        var unit = Parse(text);
        var main = unit.Declarations.Children.OfType<FunctionDefinition>().Single();
        var items = MemberCompletion.GetItems("cmd", [main], [unit], unit, text.Length)
            .ToList();

        var length = Assert.Single(items, item => item.Label == "Length");
        Assert.Equal(CompletionItemKind.Property, length.Kind);
        Assert.Equal("string", length.LabelDetails?.Description);
        Assert.Contains(items, item => item.Label == "Substring");
        Assert.All(items, item => Assert.Equal("string", item.LabelDetails?.Description));
    }

    [Fact]
    public void Item1_DeclaredStringHasMembers()
    {
        const string text = """
            func main() -> i32
            {
                let cmd: string = "hi";
                return 0;
            }
            """;

        var unit = Parse(text);
        var main = unit.Declarations.Children.OfType<FunctionDefinition>().Single();
        var items = MemberCompletion.GetItems("cmd", [main], [unit], unit, text.Length)
            .ToList();

        Assert.Contains(items, item => item.Label == "Length");
    }

    [Fact]
    public void Item2_ConstructorReceiverHasMembers()
    {
        const string text = """
            class Point
            {
                public let X: i32;
                public let Y: i32;
                public func GetX() -> i32 { return self.X; }
            }

            func main() -> i32
            {
                let value = Point::new(1, 2).GetX();
                return 0;
            }
            """;

        var unit = Parse(text);
        var main = unit.Declarations.Children.OfType<FunctionDefinition>().Single();
        var items = MemberCompletion.GetItems("Point::new(1, 2)", [main], [unit], unit, text.Length)
            .ToList();

        Assert.Contains(items, item => item.Label == "X");
        Assert.Contains(items, item => item.Label == "GetX");
        Assert.DoesNotContain(items, item => item.Label == "main");
    }

    [Fact]
    public void Item3_UnknownMixinPosition()
    {
        const string text = "module Demo;\n\npublic struct Point includes Missing {\n}\n";
        var unit = Parse(text);
        var message = Assert.Single(unit.Messages, m => m.Text.Contains("Missing"));
        Assert.Equal(3, message.Range!.StartLineNumber);
        Assert.Equal(30, message.Range.StartColumnNumber);
    }

    [Theory]
    [InlineData("let x = Point::new(1, 2).", "Point::new(1, 2)")]
    [InlineData("let x = System.Console::ReadLine().", "System.Console::ReadLine()")]
    [InlineData("let x = p.", "p")]
    [InlineData("let x = items[0].", "items[0]")]
    public void Item2_TryGetReceiver(string line, string expected)
    {
        Assert.True(MemberCompletion.TryGetReceiver(line, line.Length, out var receiver));
        Assert.Equal(expected, receiver);
    }
    private static (string Text, int Offset, Socordia.CodeAnalysis.AST.CompilationUnit Unit,
        List<Socordia.CodeAnalysis.AST.AstNode> Matchings, CaretContext Caret) ResolveAt(string textWithCaret)
    {
        var normalized = textWithCaret.Replace("\r\n", "\n");
        var offset = normalized.IndexOf('^');
        Assert.True(offset >= 0);
        var text = normalized.Remove(offset, 1);
        var buffers = new BufferManager();
        var document = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"issue18_{Guid.NewGuid():N}.scs");
        var unit = new DocumentParser(buffers, _ => []).Parse(document, text);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(document), unit);

        var matchings = new List<Socordia.CodeAnalysis.AST.AstNode>();
        Collect(unit.Declarations, offset, matchings);

        var before = text[..offset];
        var position = new Position(before.Count(c => c == '\n'), offset - before.LastIndexOf('\n') - 1);
        var caret = CaretContextResolver.Resolve(text, offset, position, matchings, unit);

        return (text, offset, unit, matchings, caret);
    }

    private static void Collect(Socordia.CodeAnalysis.AST.AstNode node, int offset,
        List<Socordia.CodeAnalysis.AST.AstNode> matchings)
    {
        if (node.Span is { } span && offset >= span.Start && offset <= span.End)
            matchings.Add(node);

        foreach (var child in node.Children)
            Collect(child, offset, matchings);
    }

    [Fact]
    public void Item5_AfterLetOnlyMutIsOffered()
    {
        var (text, offset, unit, matchings, caret) = ResolveAt("""
            func main() -> none
            {
                let alpha: i32 = 0;
                let ^
            }
            """);

        Assert.Equal(CaretContextKind.VariableName, caret.Kind);
        var items = KeywordCompletion.ItemsFor(matchings, text, offset).Select(item => item.Label).ToList();
        Assert.Equal(["mut"], items);
        Assert.DoesNotContain("alpha", items);
        Assert.NotNull(unit);
    }

    [Fact]
    public void Item5_TypeAfterLetStillOffersTypes()
    {
        var (_, _, _, _, caret) = ResolveAt("""
            class Marker { }
            func main() -> none
            {
                let value: ^
            }
            """);

        Assert.Equal(CaretContextKind.TypePosition, caret.Kind);
    }

    [Fact]
    public void Item6_AfterDollarInStringOffersValues()
    {
        var (_, _, _, _, caret) = ResolveAt("""
            func main() -> none
            {
                let name: string = "x";
                let s = "$^";
            }
            """);

        Assert.NotEqual(CaretContextKind.None, caret.Kind);
    }

    [Fact]
    public void Item6_PlainStringTextStillNone()
    {
        var (_, _, _, _, caret) = ResolveAt("""
            func main() -> none
            {
                let name: string = "x";
                let s = "hello ^";
            }
            """);

        Assert.Equal(CaretContextKind.None, caret.Kind);
    }

    [Fact]
    public void Item6_EscapedDollarStillNone()
    {
        var (_, _, _, _, caret) = ResolveAt("""
            func main() -> none
            {
                let s = "\$^";
            }
            """);

        Assert.Equal(CaretContextKind.None, caret.Kind);
    }

    [Fact]
    public void Item6_MemberAfterSimpleHole()
    {
        var (_, _, _, _, caret) = ResolveAt("""
            class Point { public let X: i32; }
            func main() -> none
            {
                let p: Point = Point::new();
                let s = "$p.^";
            }
            """);

        Assert.Equal(CaretContextKind.MemberAccess, caret.Kind);
    }

    [Fact]
    public void Item6_BraceHoleOffersValues()
    {
        var (_, _, _, _, caret) = ResolveAt("""
            func main() -> none
            {
                let name: i32 = 1;
                let s = "${^}";
            }
            """);

        Assert.NotEqual(CaretContextKind.None, caret.Kind);
        Assert.True(InterpolatedStringCompletion.IsInHole("let s = \"${}\";", 11));
    }

    [Fact]
    public void Item7_AfterTripleSlashOffersSummary()
    {
        var items = DocCommentCompletion.GetItems("///", 3, null).ToList();

        var summary = Assert.Single(items);
        Assert.Equal("summary", summary.Label);
        Assert.Equal(InsertTextFormat.Snippet, summary.InsertTextFormat);
    }

    [Fact]
    public void Item7_AfterTripleSlashAndSpaceOffersSummary()
    {
        var items = DocCommentCompletion.GetItems("/// ", 4, null).Select(item => item.Label).ToList();

        Assert.Contains("summary", items);
    }

}
