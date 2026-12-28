using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

// A name inside the hole of an interpolated string is a use like any other, so references and the code lens count it.
public class InterpolatedStringReferencesTests
{
    private const string Path = @"C:\project\use.scs";

    private const string Source = """
        func triple(v: i32) -> i32 { return v * 3; }

        func use() -> string { return "value ${triple(2)}"; }
        """;

    [Fact]
    public async Task ReferencesInsideAHole_AreListed()
    {
        var buffers = new BufferManager();
        var parser = new DocumentParser(buffers, _ => []);
        var unit = parser.Parse(Path, Source);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(Path), unit);

        var workspace = new Workspace(buffers);
        var locations = await new ReferencesHandler(buffers, workspace)
            .Handle(
                new ReferenceParams
                {
                    TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.FromFileSystemPath(Path) },
                    Position = new Position(0, 6),
                    Context = new ReferenceContext { IncludeDeclaration = true }
                },
                CancellationToken.None);

        Assert.NotNull(locations);
        Assert.Equal([0, 2], locations!.Select(location => location.Range.Start.Line));
    }

    [Fact]
    public void WordInPlainText_OfAString_IsNotAUse()
    {
        const string text = "func a() { let s = \"triple\"; }";

        Assert.Empty(TextSearch.FindWords(text, "triple"));
    }

    [Fact]
    public void WordInAHole_IsAUseEvenInsideAString()
    {
        const string text = "func a() { let s = \"x ${triple(1)} y\"; }";

        Assert.Single(TextSearch.FindWords(text, "triple"));
    }
}
