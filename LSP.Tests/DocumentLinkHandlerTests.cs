using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

// Two open documents that declare the same module must not fail the links request, which maps each module to a document.
public class DocumentLinkHandlerTests
{
    [Fact]
    public async Task TwoDocumentsDeclaringTheSameModule_DoNotFailTheRequest()
    {
        const string first = @"C:\project\first.scs";
        const string second = @"C:\project\second.scs";
        const string sameModule = "module App;\nfunc main() -> none { return; }\n";

        var buffers = new BufferManager();
        var parser = new DocumentParser(buffers, _ => []);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(first), parser.Parse(first, sameModule));
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(second), parser.Parse(second, sameModule));

        var workspace = new Workspace(buffers);
        var handler = new DocumentLinkHandler(buffers, workspace, new FeatureSettings());

        var links = await handler.Handle(new DocumentLinkParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.FromFileSystemPath(first) }
        }, CancellationToken.None);

        Assert.NotNull(links);
    }
}
