using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

// Hovering `point.x` on a named tuple shows the type of that element.
public class NamedTupleHoverTests
{
    private const string Path = @"C:\project\tuple-hover.scs";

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

        return hover?.Contents?.MarkupContent?.Value ?? string.Empty;
    }

    [Fact]
    public void NamedTupleElement_IsDocumentedWithItsType()
    {
        const string text = """
            func read(point: (x: i32, y: bool)) -> bool
            {
                return point.y;
            }
            """;

        Assert.Contains("y: bool", HoverAt(text, "y;"));
    }
}
