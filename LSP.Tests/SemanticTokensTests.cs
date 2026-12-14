using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

// The colors of the editor for the names of the language: a type reads like a class and a function like a method,
// the way the C# extension paints them - at the declaration as well as where the name is used.
public class SemanticTokensTests
{
    private const string Path = @"C:\project\use.scs";

    private static List<(string Text, string Type)> Tokens(string source)
    {
        source = source.Replace("\r\n", "\n");

        var buffers = new BufferManager();
        var parser = new DocumentParser(buffers, _ => []);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(Path), parser.Parse(Path, source));

        var workspace = new Workspace(buffers);

        var data = new SemanticTokensHandler(buffers, workspace)
            .Handle(
                new SemanticTokensParams
                {
                    TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.FromFileSystemPath(Path) }
                },
                CancellationToken.None)
            .Result!
            .Data;

        var lines = source.Split('\n');
        var tokens = new List<(string Text, string Type)>();

        var line = 0;
        var character = 0;

        for (var i = 0; i + 4 < data.Length; i += 5)
        {
            var deltaLine = data[i];
            var deltaStart = data[i + 1];
            var length = data[i + 2];
            var type = data[i + 3];

            line += deltaLine;
            character = deltaLine == 0 ? character + deltaStart : deltaStart;

            tokens.Add((lines[line].Substring(character, length), SemanticTokensHandler.TokenTypes[type]));
        }

        return tokens;
    }

    private static List<(string Text, string Type)> Named(string source, string name) =>
        [.. Tokens(source).Where(token => token.Text == name)];

    // The name of a type is a class, wherever it stands: in its declaration, in a return type and in the call of its
    // constructor.
    [Fact]
    public void TypeName_IsPaintedAtEveryPlaceItStands()
    {
        const string source = """
            public struct Point
            {
                let X: i32;
            }

            func make() -> Point
            {
                return Point::new(1);
            }
            """;

        Assert.Equal(3, Named(source, "Point").Count);
        Assert.All(Named(source, "Point"), token => Assert.Equal("class", token.Type));
    }

    // A function shows as a function, both where it is written and where it is called.
    [Fact]
    public void FunctionName_IsPaintedAtTheCall()
    {
        const string source = """
            func triple(v: i32) -> i32 { return v * 3; }

            func use() -> i32 { return triple(1); }
            """;

        Assert.Equal(2, Named(source, "triple").Count);
        Assert.All(Named(source, "triple"), token => Assert.Equal("function", token.Type));
    }

    // A member is a function too, so a call of it has the same color as a free function.
    [Fact]
    public void MemberName_IsPaintedAtTheCall()
    {
        const string source = """
            public class Counter
            {
                let Value: i32;

                func Bump() -> i32 { return Value + 1; }
            }

            func use() -> i32
            {
                let counter = Counter::new(1);

                return counter.Bump();
            }
            """;

        Assert.Equal(2, Named(source, "Bump").Count);
        Assert.All(Named(source, "Bump"), token => Assert.Equal("function", token.Type));
    }

    // Text is not code: the name of a type inside a string and inside a comment keeps the color of the text.
    [Fact]
    public void NameInCommentOrString_IsNotPainted()
    {
        const string source = """
            public struct Point { let X: i32; }

            func use() { println("Point"); /* Point */ }
            """;

        Assert.Single(Named(source, "Point"));
    }

    // A variable is a local, not a type, so its name does not take the color of a class.
    [Fact]
    public void VariableName_IsNoClass()
    {
        const string source = """
            func use() -> i32
            {
                let value = 1;

                return value;
            }
            """;

        Assert.DoesNotContain(Tokens(source), token => token.Type == "class");
    }

    // A program without a type shows no class; its function is the only colored name.
    [Fact]
    public void PlainProgram_PaintsOnlyItsFunction()
    {
        var tokens = Tokens("func main() { }");

        Assert.DoesNotContain(tokens, token => token.Type == "class");
        Assert.Equal(("main", "function"), Assert.Single(tokens));
    }
}
