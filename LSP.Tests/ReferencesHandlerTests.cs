using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

// "Find All References" lists the definition and the places that use the name - the same places the code lens
// counts above the declaration.
public class ReferencesHandlerTests
{
    private const string Path = @"C:\project\use.scs";

    private const string Source = """
        func triple(v: i32) -> i32 { return v * 3; }

        func use() -> i32 { return triple(triple(1)); }
        """;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task References_IncludeTheDeclarationOnlyWhenRequested(bool includeDeclaration)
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
                    Context = new ReferenceContext { IncludeDeclaration = includeDeclaration }
                },
                CancellationToken.None);

        Assert.NotNull(locations);
        Assert.Equal(includeDeclaration ? [0, 2, 2] : [2, 2], locations.Select(location => location.Range.Start.Line));
    }
}
