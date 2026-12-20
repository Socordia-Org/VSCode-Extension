using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

// Hovering `yield` explains both forms of the keyword, and a comment that mentions it is not the keyword.
public class YieldHoverTests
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

        var before = text[..(index + 1)];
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
    public void YieldKeyword_ShowsIteratorDocumentation()
    {
        var hover = HoverAt("""
            func values() -> none
            {
                yield return 1;
                yield break;
            }
            """, "yield return");

        Assert.Contains("yield return", hover);
        Assert.Contains("yield break", hover);
        Assert.Contains("iterator", hover);
    }

    [Fact]
    public void YieldKeyword_InComment_IsNotDocumented()
    {
        var hover = HoverAt("""
            func values() -> none
            {
                // yield
            }
            """, "// yield");

        Assert.Equal(string.Empty, hover);
    }
}
