using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

// The colors of the editor for the names of the language: a type reads like a class and a function like a method,
// the way the C# extension paints them - at the declaration as well as where the name is used.
public class SemanticTokensTests : IDisposable
{
    private const string Path = @"C:\project\use.scs";

    private readonly string _root =
        System.IO.Path.Combine(System.IO.Path.GetTempPath(), "lsp_colors_" + Guid.NewGuid().ToString("N"));

    public SemanticTokensTests()
    {
        // The wildcard import tests resolve library namespaces, which needs the module rules connected.
        ModuleNamesLink.Connect();
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // A leftover temp folder must not fail a test run.
        }
    }

    // Writes the document into a project that references the given assemblies. A document only reaches a library
    // through its project, so the library colors need one.
    private string InProject(string source, params string[] assemblies)
    {
        Directory.CreateDirectory(_root);

        var references = string.Concat(assemblies.Select(path =>
            $"""<Reference Include="Library"><HintPath>{path}</HintPath></Reference>"""));

        File.WriteAllText(System.IO.Path.Combine(_root, "app.scsproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>{references}</ItemGroup>
            </Project>
            """);

        var document = System.IO.Path.Combine(_root, "use.scs");
        File.WriteAllText(document, source);

        return document;
    }

    private static List<(string Text, string Type)> Tokens(string source) => Tokens(Path, source);

    private static List<(string Text, string Type)> Tokens(string path, string source) =>
        Tokens(path, source, []);

    private static List<(string Text, string Type)> Tokens(string path, string source,
        params (string Path, string Source)[] others)
    {
        source = source.Replace("\r\n", "\n");

        var buffers = new BufferManager();
        var parser = new DocumentParser(buffers, _ => []);

        foreach (var (otherPath, otherSource) in others)
            buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(otherPath),
                parser.Parse(otherPath, otherSource.Replace("\r\n", "\n")));

        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(path), parser.Parse(path, source));

        var workspace = new Workspace(buffers);

        var data = new SemanticTokensHandler(buffers, workspace)
            .Handle(
                new SemanticTokensParams
                {
                    TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.FromFileSystemPath(path) }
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

    private static List<(string Text, string Type)> Named(string path, string source, string name) =>
        [.. Tokens(path, source).Where(token => token.Text == name)];

    [Fact]
    public void InlineIl_HighlightsDottedOpcodesAndNamedOperandsAsWholeTokens()
    {
        var tokens = Tokens("""
            func f(a: i32) -> i32 {
                il { start: ldarg.s a; conv.i4; br.s end; end: ret }
            }
            """);

        Assert.Contains(("ldarg.s", "keyword"), tokens);
        Assert.Contains(("a", "variable"), tokens);
        Assert.Contains(("conv.i4", "keyword"), tokens);
        Assert.Equal(2, tokens.Count(token => token == ("end", "label")));
    }

    [Fact]
    public void PatternBinding_IsPaintedAtDeclarationAndUse()
    {
        const string source = """
            public class Circle { let radius: i32; }
            public class Square { let side: i32; }
            public union Shape(Circle, Square);

            public func radiusOf(s: Shape) -> i32
            {
                if (s is Circle c)
                {
                    return c.radius;
                }

                return -1;
            }
            """;

        var tokens = Named(source, "c");

        Assert.Equal(2, tokens.Count);
        Assert.All(tokens, token => Assert.Equal("variable", token.Type));
    }

    private static List<(string Text, string Type)> Named(string path, string source, string name,
        params (string Path, string Source)[] others) =>
        [.. Tokens(path, source, others).Where(token => token.Text == name)];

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

    // The compiler aliases `print` and `println` to `System.Console`, so their calls read like function calls.
    [Fact]
    public void PrintAliases_ArePaintedAsFunctions()
    {
        const string source = """
            func use() {
                print("hi");
                println("hi");
            }
            """;

        var print = Assert.Single(Named(source, "print"));
        Assert.Equal("function", print.Type);
        var println = Assert.Single(Named(source, "println"));
        Assert.Equal("function", println.Type);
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

    // `yield` is a keyword of the iterator syntax, in both of its forms.
    [Fact]
    public void YieldKeyword_IsPaintedAsKeyword()
    {
        const string source = """
            func values() -> none
            {
                yield return 1;
                yield break;
            }
            """;

        var tokens = Named(source, "yield");
        Assert.Equal(2, tokens.Count);
        Assert.All(tokens, token => Assert.Equal("keyword", token.Type));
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

    // A type of a referenced library is a class like one of the document, although no open file declares it.
    [Fact]
    public void LibraryType_IsPaintedAsClass()
    {
        const string source = """
            func main()
            {
                println(JsonConvert::SerializeObject("x"));
            }
            """;

        var document = InProject(source, typeof(Newtonsoft.Json.JsonConvert).Assembly.Location);

        var tokens = Named(document, source, "JsonConvert");

        Assert.NotEmpty(tokens);
        Assert.All(tokens, token => Assert.Equal("class", token.Type));
    }

    // The member of that type is a function where it is called.
    [Fact]
    public void LibraryMember_IsPaintedAtTheCall()
    {
        const string source = """
            func main()
            {
                println(JsonConvert::SerializeObject("x"));
            }
            """;

        var document = InProject(source, typeof(Newtonsoft.Json.JsonConvert).Assembly.Location);

        var tokens = Named(document, source, "SerializeObject");

        Assert.NotEmpty(tokens);
        Assert.All(tokens, token => Assert.Equal("function", token.Type));
    }

    // A method of a primitive comes from the runtime type of the value: `string` is `System.String`.
    [Fact]
    public void RuntimeMethod_IsPaintedAtTheCall()
    {
        const string source = """
            func main()
            {
                let text = "abc";

                text.ToUpper();
            }
            """;

        var tokens = Named(source, "ToUpper");

        Assert.NotEmpty(tokens);
        Assert.All(tokens, token => Assert.Equal("function", token.Type));
    }

    // A name the library does not declare keeps the color of the grammar.
    [Fact]
    public void UnknownMember_IsNotPainted()
    {
        const string source = """
            func main()
            {
                let text = "abc";

                text.NotAMemberOfString();
            }
            """;

        Assert.Empty(Named(source, "NotAMemberOfString"));
    }

    // A property of a library type is a value, not a call: `text.Length` is `System.String.Length`.
    [Fact]
    public void LibraryValue_IsPaintedAsProperty()
    {
        const string source = """
            func main()
            {
                let text = "abc";

                println(text.Length);
            }
            """;

        var tokens = Named(source, "Length");

        Assert.NotEmpty(tokens);
        Assert.All(tokens, token => Assert.Equal("property", token.Type));
    }

    // A type named by a qualified path is a class: `System.IO.BinaryReader::new(stream)` reads the way it does in C#.
    [Fact]
    public void QualifiedRuntimeType_IsPainted()
    {
        const string source = """
            func read(stream: obj)
            {
                let reader = System.IO.BinaryReader::new(stream);
            }
            """;

        var tokens = Named(source, "BinaryReader");

        Assert.NotEmpty(tokens);
        Assert.All(tokens, token => Assert.Equal("class", token.Type));
    }

    // A mixin is a type: its name reads as `class`, both where it is declared and where an `includes` clause names it.
    [Fact]
    public void MixinName_IsPaintedInIncludes()
    {
        const string source = """
            public mixin Shout
            {
                implement SELF
                {
                    func Shout() -> string
                    {
                        return "hi";
                    }
                }
            }

            public struct Point includes Shout
            {
                let X: i32;
            }
            """;

        var tokens = Named(source, "Shout");

        Assert.NotEmpty(tokens);
        Assert.All(tokens, token => Assert.Equal("class", token.Type));
    }

    // A mixin may contribute a member of its own name, as `mixin Shout` with a `func Shout()` does. The name in the
    // `includes` clause is the mixin and reads as a type; the call of the member stays a function.
    [Fact]
    public void MixinNamedLikeItsMember_KeepsTheClauseAType()
    {
        const string mixin = """
            mixin Shout for class
            {
                implement SELF
                {
                    func Shout() -> string
                    {
                        return "hi";
                    }
                }
            }
            """;

        const string source = """
            public class Pipe includes Shout
            {
                let X: i32;
            }

            func main() -> string
            {
                let pipe = Pipe::new(1);
                return pipe.Shout();
            }
            """;

        var tokens = Named(Path, source, "Shout", (@"C:\project\mixins.scs", mixin));

        Assert.Equal(["class", "function"], tokens.Select(token => token.Type));
    }

    // A mixin of a library is a type of that library, so the name in an `includes` clause is painted like one.
    [Fact]
    public void MixinOfALibrary_IsPaintedAtTheIncludesClause()
    {
        const string source = """
            class Pipe includes Print
            {
                let X: i32;
            }
            """;

        var document = InProject(source, typeof(Library.Print).Assembly.Location);

        var tokens = Named(document, source, "Print");

        Assert.NotEmpty(tokens);
        Assert.All(tokens, token => Assert.Equal("class", token.Type));
    }

    // The free functions of a module stand in its `Globals` type in the library, so the call of one is a function.
    [Fact]
    public void LibraryFreeFunction_IsPaintedAtTheCall()
    {
        const string source = """
            import Socordia.LSP.Tests.Library;

            func main()
            {
                Answer();
            }
            """;

        var document = InProject(source, typeof(Library.Globals).Assembly.Location);

        var tokens = Named(document, source, "Answer");

        Assert.NotEmpty(tokens);
        Assert.All(tokens, token => Assert.Equal("function", token.Type));
    }

    // A wildcard import reaches the namespaces below its path, so a function of a sub-module is a function too.
    [Fact]
    public void WildcardImport_ReachesTheSubModules()
    {
        const string source = """
            import Socordia.LSP.Tests.Library.*;

            func main()
            {
                DeepAnswer();
            }
            """;

        var document = InProject(source, typeof(Library.Deep.Globals).Assembly.Location);

        var tokens = Named(document, source, "DeepAnswer");

        Assert.NotEmpty(tokens);
        Assert.All(tokens, token => Assert.Equal("function", token.Type));
    }

    // Without the star the sub-module stays out of reach, so the name keeps the color of the grammar.
    [Fact]
    public void PlainImport_DoesNotReachTheSubModules()
    {
        const string source = """
            import Socordia.LSP.Tests.Library;

            func main()
            {
                DeepAnswer();
            }
            """;

        var document = InProject(source, typeof(Library.Deep.Globals).Assembly.Location);

        Assert.Empty(Named(document, source, "DeepAnswer"));
    }
}
