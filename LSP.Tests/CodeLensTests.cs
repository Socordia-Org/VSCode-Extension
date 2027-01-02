using Newtonsoft.Json.Linq;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Analysis;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

// The reference count above a declaration is the code lens of the C# extension: how often the name is used in the
// open documents - not counting the declaration itself, comments or literals.
public class CodeLensTests
{
    private static readonly string Document = System.IO.Path.GetFullPath(System.IO.Path.Combine("project", "use.scs"));

    private static (CodeLens[] Lenses, CodeLensHandler Handler) Lenses(string source, string locale = "en",
        bool enabled = true, params (string Path, string Text)[] others) =>
        Lenses(source, locale, enabled, true, others);

    private static (CodeLens[] Lenses, CodeLensHandler Handler) Lenses(string source, string locale,
        bool referencesEnabled, bool testsEnabled, params (string Path, string Text)[] others)
    {
        var buffers = new BufferManager();
        var parser = new DocumentParser(buffers, _ => []);

        foreach (var (path, text) in others)
            buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(path), parser.Parse(path, text));

        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(Document), parser.Parse(Document, source));

        var workspace = new Workspace(buffers);
        var handler = new CodeLensHandler(buffers, workspace, new UiCulture { Locale = locale },
            new AnalysisSettings { ReferencesCodeLens = referencesEnabled, TestsCodeLens = testsEnabled });

        var container = handler.Handle(
            new CodeLensParams { TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.FromFileSystemPath(Document) } },
            CancellationToken.None).Result;

        return (container?.ToArray() ?? [], handler);
    }

    // The resolved lens of the declaration on the line that holds the needle.
    private static CodeLens Resolve(CodeLensHandler handler, CodeLens[] lenses, string source, string needle)
    {
        var line = LineOf(source, needle);

        // A declaration can also carry a decompile lens on the same line; the reference lens is the one with data.
        var lens = Assert.Single(lenses, candidate => candidate.Range.Start.Line == line && candidate.Data is not null);

        return handler.Handle(lens, CancellationToken.None).Result;
    }

    private static int LineOf(string source, string needle)
    {
        var index = source.IndexOf(needle, StringComparison.Ordinal);
        Assert.True(index >= 0, $"The text does not contain '{needle}'.");

        return source[..index].Count(c => c == '\n');
    }

    // `triple` is called twice, so its lens counts two references. The declaration itself is not one of them.
    [Fact]
    public void Lens_CountsTheUsesOfTheDeclaration()
    {
        const string source = """
            func triple(v: i32) -> i32 { return v * 3; }

            func use() -> i32 { return triple(triple(1)); }
            """;

        var (lenses, handler) = Lenses(source);

        Assert.Equal("2 references", Resolve(handler, lenses, source, "func triple").Command!.Title);
    }

    // The count is what the editor lists when the lens is clicked, so the command carries the same uses.
    [Fact]
    public void Lens_CommandListsTheUses()
    {
        const string source = """
            func triple(v: i32) -> i32 { return v * 3; }

            func use() -> i32 { return triple(triple(1)); }
            """;

        var (lenses, handler) = Lenses(source);
        var command = Resolve(handler, lenses, source, "func triple").Command!;
        var arguments = (JArray)command.Arguments!;

        Assert.Equal("socordia.showReferences", command.Name);

        // The arguments are plain values, because `editor.action.showReferences` only takes the editor's own types and
        // the extension converts them: the document, the position, then one entry per place.
        Assert.Equal(DocumentUri.FromFileSystemPath(Document).ToString().ToLowerInvariant(), arguments[0].Value<string>()!.ToLowerInvariant());
        Assert.Equal(0, arguments[1].Value<int>());
        Assert.Equal(0, arguments[2].Value<int>());
        Assert.Equal(2, arguments[3].Count());

        // The editor reads the field as `command`, while OmniSharp names the property `Name`.
        Assert.Equal("socordia.showReferences", JObject.FromObject(command)["command"]?.Value<string>());
    }

    // A place is a document and the line and column of its start and end, not a nested range object.
    [Fact]
    public void Lens_CommandLocationsArePlainValues()
    {
        const string source = """
            func triple(v: i32) -> i32 { return v * 3; }

            func use() -> i32 { return triple(1); }
            """;

        var (lenses, handler) = Lenses(source);
        var locations = (JArray)Resolve(handler, lenses, source, "func triple").Command!.Arguments![3];

        var location = Assert.IsType<JObject>(Assert.Single(locations));

        Assert.Equal(DocumentUri.FromFileSystemPath(Document).ToString().ToLowerInvariant(), location["uri"]!.Value<string>()!.ToLowerInvariant());
        Assert.NotNull(location["startLine"]);
        Assert.NotNull(location["startCharacter"]);
        Assert.NotNull(location["endLine"]);
        Assert.NotNull(location["endCharacter"]);
    }

    // A name in a comment or a string is text, not a use.
    [Fact]
    public void Lens_IgnoresCommentsAndLiterals()
    {
        const string source = """
            func triple(v: i32) -> i32 { return v * 3; }

            // triple is called once below
            func use() -> i32 {
                let text = "triple";
                return triple(1);
            }
            """;

        var (lenses, handler) = Lenses(source);

        Assert.Equal("1 reference", Resolve(handler, lenses, source, "func triple").Command!.Title);
    }

    // Uses in another open document count as well, because the editor holds one workspace.
    [Fact]
    public void Lens_CountsUsesInOtherDocuments()
    {
        const string source = """
            func triple(v: i32) -> i32 { return v * 3; }
            """;

        const string other = """
            func use() -> i32 { return triple(2); }
            """;

        var (lenses, handler) = Lenses(source, "en", true, (System.IO.Path.GetFullPath(System.IO.Path.Combine("project", "other.scs")), other));

        Assert.Equal("1 reference", Resolve(handler, lenses, source, "func triple").Command!.Title);
    }

    // The wording follows the language the editor runs in, as the C# extension does.
    [Fact]
    public void Lens_IsLocalized()
    {
        const string source = """
            func unused() -> i32 { return 1; }

            func used() -> i32 { return used(); }
            """;

        var (lenses, handler) = Lenses(source, "de");

        Assert.Equal("0 Verweise", Resolve(handler, lenses, source, "func unused").Command!.Title);
        Assert.Equal("1 Verweis", Resolve(handler, lenses, source, "func used").Command!.Title);
    }

    // A type and its members each get a lens, so the count sits above the member it belongs to.
    [Fact]
    public void Lens_IsShownForMembers()
    {
        const string source = """
            class Box {
                func Get() -> i32 { return 1; }
            }
            """;

        var (lenses, _) = Lenses(source);

        // The reference lenses carry their data; the decompile lenses carry a command and no data. The implementations
        // lens of the class carries data too, so it is left out of this count.
        Assert.Equal(2, lenses.Count(lens => lens.Data is not null && lens.Data["kind"] is null));
    }

    // A class or mixin gets a lens that counts the types which include or implement it, and resolves that count.
    [Fact]
    public void ImplementationsLens_CountsTheTypesThatImplementTheClass()
    {
        const string source = """
            class Shape {
                func Area() -> i32 { return 0; }
            }
            class Square : Shape {
                func Area() -> i32 { return 4; }
            }
            """;

        var (lenses, handler) = Lenses(source);
        var lens = Assert.Single(lenses, candidate => candidate.Data?["kind"]?.ToString() == "implementations"
            && candidate.Data["name"]?.ToString() == "Shape");

        var resolved = handler.Handle(lens, CancellationToken.None).Result;

        Assert.Equal("1 implementation", resolved.Command!.Title);
    }

    // A class gets a decompile lens for the type and one for each of its methods, and each names what it decompiles.
    [Fact]
    public void DecompileLens_IsShownForTheTypeAndEachMethod()
    {
        const string source = """
            class Box {
                func Get() -> i32 { return 1; }
                func Put(value: i32) -> none { }
            }
            """;

        var (lenses, _) = Lenses(source);
        var decompile = lenses.Where(lens => lens.Command?.Name == "socordia.decompileMember").ToList();

        // Order is not part of the contract, so each lens is identified by the member it decompiles.
        Assert.Equal(3, decompile.Count);
        // The type lens passes an empty method name, which the server reads as the whole type.
        var methods = decompile.Select(lens => lens.Command!.Arguments![2]!.ToString()).ToList();
        Assert.Contains("", methods);
        Assert.Contains("Get", methods);
        Assert.Contains("Put", methods);
        Assert.All(decompile, lens => Assert.Equal("Box", lens.Command!.Arguments![1].ToString()));
    }

    // An enum and a free function get decompile lenses too. A free function is decompiled from the Globals type.
    [Fact]
    public void DecompileLens_IsShownForEnumsAndFreeFunctions()
    {
        const string source = """
            enum Color { Red, Green }
            func Double(value: i32) -> i32 { return value * 2; }
            """;

        var (lenses, _) = Lenses(source);
        var decompile = lenses.Where(lens => lens.Command?.Name == "socordia.decompileMember").ToList();

        Assert.Contains(decompile, lens => lens.Command!.Arguments![1]!.ToString() == "Color");
        var free = Assert.Single(decompile, lens => lens.Command!.Arguments![1]!.ToString() == "Globals");
        Assert.Equal("Double", free.Command!.Arguments![2]!.ToString());
    }

    // A struct and an interface are class declarations in the AST, so they get a type lens too.
    [Fact]
    public void DecompileLens_IsShownForStructsAndInterfaces()
    {
        const string source = """
            struct Pair { }
            interface Shape { }
            """;

        var (lenses, _) = Lenses(source);
        var names = lenses.Where(lens => lens.Command?.Name == "socordia.decompileMember")
            .Select(lens => lens.Command!.Arguments![1]!.ToString()).ToList();

        Assert.Contains("Pair", names);
        Assert.Contains("Shape", names);
    }

    // A property and a mixin are declarations of their own in the AST, so they get a decompile lens as well.
    [Fact]
    public void DecompileLens_IsShownForPropertiesAndMixins()
    {
        const string source = """
            class Box {
                prop Size: i32 { get; set; }
            }
            mixin Counted {
            }
            """;

        var (lenses, _) = Lenses(source);
        var names = lenses.Where(lens => lens.Command?.Name == "socordia.decompileMember")
            .Select(lens => lens.Command!.Arguments![1]!.ToString() + "." + lens.Command!.Arguments![2]).ToList();

        // The property is decompiled through its getter, which the compiler names get_<Name>.
        Assert.Contains("Box.get_Size", names);
        Assert.Contains("Counted.", names);
    }

    // A mixin gets a lens for its own type, but its members are expanded into the including types, so they get none.
    [Fact]
    public void DecompileLens_IsNotShownForMembersOfAMixin()
    {
        const string source = """
            mixin Counted for class {
                implement SELF {
                    func Count() -> i32 { return 1; }
                }
            }
            """;

        var (lenses, _) = Lenses(source);
        var decompile = lenses.Where(lens => lens.Command?.Name == "socordia.decompileMember").ToList();

        Assert.Single(decompile);
        Assert.Equal("Counted", decompile[0].Command!.Arguments![1]!.ToString());
        // The type lens passes no method name; the command carries it as an empty string.
        Assert.Equal("", decompile[0].Command!.Arguments![2]!.ToString());
    }

    // A tag is emitted as a type named Tag plus its name in PascalCase, and its condition is the Evaluate method of it.
    [Fact]
    public void DecompileLens_IsShownForTagsWithTheirEmittedName()
    {
        const string source = "tag non_zero(value: i32) where value != 0;";

        var (lenses, _) = Lenses(source);
        var tag = Assert.Single(lenses, lens => lens.Command?.Name == "socordia.decompileMember");

        Assert.Equal("TagNonZero", tag.Command!.Arguments![1]!.ToString());
        Assert.Equal("Evaluate", tag.Command!.Arguments![2]!.ToString());
    }

    // The editor can turn the count off, as it can in the C# extension.
    [Fact]
    public void Lens_IsOffWhenTheSettingIsOff()
    {
        var (lenses, _) = Lenses("func triple(v: i32) -> i32 { return v * 3; }", "en", false);

        // Switching the reference lens off leaves the decompile lens; only the lens with data is the reference lens.
        Assert.Empty(lenses.Where(lens => lens.Data is not null));
    }

    // MSTest marks the test class with @TestClass and the test methods with @TestMethod; the method lens runs exactly
    // that test, and its filter carries the class name so a method name shared by two classes does not collide.
    [Fact]
    public void TestLens_RunsTheTestMethodThroughMSTest()
    {
        const string source = """
            @TestClass
            class MathTests
            {
            }

            implement MathTests
            {
                @TestMethod
                func Adds() { }
            }
            """;

        var (lenses, handler) = Lenses(source);
        var testLens = Assert.Single(lenses, lens => lens.Data?["kind"]?.Value<string>() == "test-method");
        var resolved = handler.Handle(testLens, CancellationToken.None).Result;

        Assert.Equal("Run test", resolved.Command!.Title);
        Assert.Equal("socordia.runTest", resolved.Command.Name);

        var arguments = (JArray)resolved.Command.Arguments!;
        Assert.Equal("MathTests.Adds", arguments[1].Value<string>());
    }

    // The class lens runs every test of the class, so its filter is the class name.
    [Fact]
    public void TestLens_RunsAllTestsOfTheClass()
    {
        const string source = """
            @TestClass
            class MathTests
            {
            }

            implement MathTests
            {
                @TestMethod
                func Adds() { }
            }
            """;

        var (lenses, handler) = Lenses(source);
        var classLens = Assert.Single(lenses, lens => lens.Data?["kind"]?.Value<string>() == "test-class");
        var resolved = handler.Handle(classLens, CancellationToken.None).Result;

        Assert.Equal("Run tests", resolved.Command!.Title);
        Assert.Equal("socordia.runTest", resolved.Command.Name);
        Assert.Equal("MathTests", ((JArray)resolved.Command.Arguments!)[1].Value<string>());
    }

    [Fact]
    public void TestLens_IsLocalized()
    {
        const string source = """
            @TestClass
            class MathTests
            {
            }

            implement MathTests
            {
                @TestMethod
                func Adds() { }
            }
            """;

        var (lenses, handler) = Lenses(source, "de");
        var testLens = Assert.Single(lenses, lens => lens.Data?["kind"]?.Value<string>() == "test-method");

        Assert.Equal("Test ausführen", handler.Handle(testLens, CancellationToken.None).Result.Command!.Title);
    }

    [Fact]
    public void TestLens_IsOffWhenTheSettingIsOff()
    {
        const string source = """
            @TestClass
            class MathTests
            {
            }

            implement MathTests
            {
                @TestMethod
                func Adds() { }
            }
            """;

        var (lenses, _) = Lenses(source, "en", true, false);

        Assert.DoesNotContain(lenses, lens => lens.Data?["kind"]?.Value<string>()?.StartsWith("test") == true);
    }

    // A type that includes a mixin gets a lens that opens the preview of the code the mixin generated for it.
    [Fact]
    public void GeneratedCodeLens_OpensThePreviewForATypeWithMixin()
    {
        const string source = """
            mixin Shout
            {
                implement SELF
                {
                    func Shout() -> string
                    {
                        return "hi";
                    }
                }
            }

            class Point includes Shout
            {
                let X: i32;
            }
            """;

        var (lenses, _) = Lenses(source);
        var lens = Assert.Single(lenses, lens => lens.Command?.Name == "socordia.showGeneratedCode");

        Assert.Equal("Show generated code", lens.Command!.Title);
        Assert.Equal(LineOf(source, "class Point"), lens.Range.Start.Line);

        var arguments = (JArray)lens.Command.Arguments!;
        Assert.Equal(DocumentUri.FromFileSystemPath(Document).ToString().ToLowerInvariant(), arguments[0].Value<string>()!.ToLowerInvariant());
        Assert.Equal("Point", arguments[1].Value<string>());
    }

    [Fact]
    public void ExpandedTypeLens_IsAvailableWithoutAnIncludesClause()
    {
        const string source = "class Point { let X: i32; }";
        var (lenses, _) = Lenses(source);
        var lens = Assert.Single(lenses, lens => lens.Command?.Name == "socordia.showExpandedType");
        Assert.Equal("Point", ((JArray)lens.Command!.Arguments!)[1].Value<string>());
    }

    [Fact]
    public void GeneratedCodeLens_IsOffWhenTheSettingIsOff()
    {
        const string source = """
            mixin Shout
            {
                implement SELF
                {
                    func Shout() -> string
                    {
                        return "hi";
                    }
                }
            }

            class Point includes Shout
            {
                let X: i32;
            }
            """;

        var buffers = new BufferManager();
        var parser = new DocumentParser(buffers, _ => []);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(Document), parser.Parse(Document, source));

        var handler = new CodeLensHandler(buffers, new Workspace(buffers), new UiCulture { Locale = "en" },
            new AnalysisSettings { GeneratedCodeLens = false });
        var container = handler.Handle(
            new CodeLensParams { TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.FromFileSystemPath(Document) } },
            CancellationToken.None).Result;

        Assert.DoesNotContain(container!, lens => lens.Command?.Name is "socordia.showGeneratedCode" or "socordia.showExpandedType");
    }
}
