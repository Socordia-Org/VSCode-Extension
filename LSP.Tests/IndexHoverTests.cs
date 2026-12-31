using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

// Hovering the indexed value of `text[0]` shows the element type the semantic model gives the index.
public class IndexHoverTests
{
    [Fact]
    public async Task Hover_OnAnIndexedString_ShowsTheChar()
    {
        const string text = """
            func main() {
                let text = "abc";
                let first = text[0];
            }
            """;
        var uri = DocumentUri.FromFileSystemPath(@"C:\project\index-hover.scs");
        var buffers = new BufferManager();
        buffers.AddOrUpdateBuffer(uri, new DocumentParser(buffers, _ => []).Parse(uri.GetFileSystemPath(), text));
        var workspace = new Workspace(buffers);
        var handler = new HoverHandler(buffers, workspace, new SymbolResolver(buffers, workspace));

        var line = text.Split('\n')[2];
        var hover = await handler.Handle(new HoverParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = uri },
            Position = new Position(2, line.IndexOf("[0]", StringComparison.Ordinal) + 1)
        }, CancellationToken.None);

        Assert.NotNull(hover);
        Assert.Contains("char", hover.Contents.MarkupContent!.Value);
    }
}
