using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

// Hovering an experimental declaration shows its warning, with the message of the attribute when it has one.
public class ExperimentalHoverTests
{
    private const string Path = @"C:\project\main.scs";

    private static string HoverAt(string text, string needle)
    {
        var buffers = new BufferManager();
        var document = new DocumentParser(buffers, _ => []).Parse(Path, text);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(Path), document);

        var workspace = new Workspace(buffers);
        var resolver = new SymbolResolver(buffers, workspace);
        var index = text.IndexOf(needle, StringComparison.Ordinal);
        Assert.True(index >= 0, $"The text does not contain '{needle}'.");

        var before = text[..index];
        var position = new Position(before.Count(c => c == '\n'), index - before.LastIndexOf('\n') - 1);

        var hover = new HoverHandler(buffers, workspace, resolver)
            .Handle(new HoverParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.FromFileSystemPath(Path) },
                Position = position,
            }, CancellationToken.None)
            .Result;

        return hover?.Contents.ToString() ?? string.Empty;
    }

    [Fact]
    public void Hover_OnAnExperimentalFunction_ShowsItsMessage()
    {
        var text = """
            @Experimental("The signature may change")
            func parse(text: string) -> string
            {
                return text;
            }

            func main() { let d = parse("x"); }
            """;

        var hover = HoverAt(text, "parse(\"x\")");

        Assert.Contains("Experimental", hover);
        Assert.Contains("The signature may change", hover);
    }

    [Fact]
    public void Hover_OnAnExperimentalFunctionWithoutMessage_ShowsOnlyTheMarker()
    {
        var text = """
            @Experimental
            func parse(text: string) -> string
            {
                return text;
            }

            func main() { let d = parse("x"); }
            """;

        var hover = HoverAt(text, "parse(\"x\")");

        Assert.Contains("Experimental", hover);
    }
}
