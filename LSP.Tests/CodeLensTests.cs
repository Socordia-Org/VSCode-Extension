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
    private const string Path = @"C:\project\use.scs";

    private static (CodeLens[] Lenses, CodeLensHandler Handler) Lenses(string source, string locale = "en",
        bool enabled = true, params (string Path, string Text)[] others)
    {
        var buffers = new BufferManager();
        var parser = new DocumentParser(buffers, _ => []);

        foreach (var (path, text) in others)
            buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(path), parser.Parse(path, text));

        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(Path), parser.Parse(Path, source));

        var workspace = new Workspace(buffers);
        var handler = new CodeLensHandler(buffers, workspace, new UiCulture { Locale = locale },
            new AnalysisSettings { ReferencesCodeLens = enabled });

        var container = handler.Handle(
            new CodeLensParams { TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.FromFileSystemPath(Path) } },
            CancellationToken.None).Result;

        return (container?.ToArray() ?? [], handler);
    }

    // The resolved lens of the declaration on the line that holds the needle.
    private static CodeLens Resolve(CodeLensHandler handler, CodeLens[] lenses, string source, string needle)
    {
        var line = LineOf(source, needle);
        var lens = Assert.Single(lenses, candidate => candidate.Range.Start.Line == line);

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
        Assert.Equal(@"file:///c:/project/use.scs", arguments[0].Value<string>()!.ToLowerInvariant());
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

        Assert.Equal(@"file:///c:/project/use.scs", location["uri"]!.Value<string>()!.ToLowerInvariant());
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

        var (lenses, handler) = Lenses(source, "en", true, (@"C:\project\other.scs", other));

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

        Assert.Equal(2, lenses.Length);
    }

    // The editor can turn the count off, as it can in the C# extension.
    [Fact]
    public void Lens_IsOffWhenTheSettingIsOff()
    {
        var (lenses, _) = Lenses("func triple(v: i32) -> i32 { return v * 3; }", "en", false);

        Assert.Empty(lenses);
    }
}
