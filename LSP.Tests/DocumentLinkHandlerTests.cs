using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

// An import links to the document declaring its module. A module declared by two open documents has no single target,
// so it gets no link, and the request does not fail on it.
public class DocumentLinkHandlerTests
{
    [Fact]
    public async Task ModuleDeclaredByTwoDocuments_GetsNoLink_AndTheRequestSucceeds()
    {
        const string main = @"C:\project\main.scs";

        var links = await LinksOf(main,
            (main, "module Main;\nimport App;\nfunc run() -> none { return; }\n"),
            (@"C:\project\first.scs", "module App;\nfunc a() -> none { return; }\n"),
            (@"C:\project\second.scs", "module App;\nfunc b() -> none { return; }\n"));

        Assert.NotNull(links);
        Assert.Empty(links!);
    }

    [Fact]
    public async Task ModuleDeclaredByOneDocument_GetsALinkToIt()
    {
        const string main = @"C:\project\main.scs";
        const string core = @"C:\project\core.scs";

        var links = await LinksOf(main,
            (main, "module Main;\nimport Core;\nfunc run() -> none { return; }\n"),
            (core, "module Core;\nfunc c() -> none { return; }\n"));

        var link = Assert.Single(links!);
        Assert.Equal(DocumentUri.FromFileSystemPath(core), link.Target);
    }

    [Fact]
    public async Task DocumentWithoutExplicitModule_GetsNoLinkByFilename()
    {
        const string main = @"C:\project\main.scs";
        const string math = @"C:\project\math.scs";

        var links = await LinksOf(main,
            (main, "module Main;\nimport math;\nfunc run() -> none { return; }\n"),
            (math, "func add() -> none { return; }\n"));

        Assert.NotNull(links);
        Assert.Empty(links!);
    }

    [Fact]
    public async Task SimilarModuleName_DoesNotLinkToUnrelatedDocument()
    {
        const string main = @"C:\project\main.scs";
        const string mathematics = @"C:\project\mathematics.scs";

        var links = await LinksOf(main,
            (main, "module Main;\nimport math;\nfunc run() -> none { return; }\n"),
            (mathematics, "module mathematics;\nfunc m() -> none { return; }\n"));

        Assert.NotNull(links);
        Assert.Empty(links!);
    }

    [Fact]
    public async Task WildcardImport_GetsNoSingleDocumentLink()
    {
        const string main = @"C:\project\main.scs";
        const string sub = @"C:\project\sub.scs";

        var links = await LinksOf(main,
            (main, "module Main;\nimport Math.*;\nfunc run() -> none { return; }\n"),
            (sub, "module Math.Vec;\nfunc v() -> none { return; }\n"));

        Assert.NotNull(links);
        Assert.Empty(links!);
    }

    [Fact]
    public async Task StaleOverlay_ReturnsNoLinks()
    {
        const string main = @"C:\project\main.scs";
        const string core = @"C:\project\core.scs";

        var buffers = new BufferManager();
        var parser = new DocumentParser(buffers, _ => []);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(main),
            parser.Parse(main, "module Main;\nimport Core;\nfunc run() -> none { return; }\n"));
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(core),
            parser.Parse(core, "module Core;\nfunc c() -> none { return; }\n"));
        buffers.SetText(DocumentUri.FromFileSystemPath(main), "module Main;\nimport Core;\nimport ");

        var handler = new DocumentLinkHandler(buffers, new Workspace(buffers), new FeatureSettings());
        var links = await handler.Handle(new DocumentLinkParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.FromFileSystemPath(main) }
        }, CancellationToken.None);

        Assert.Null(links);
    }

    private static async Task<DocumentLinkContainer?> LinksOf(string requested,
        params (string Path, string Text)[] documents)
    {
        var buffers = new BufferManager();
        var parser = new DocumentParser(buffers, _ => []);
        foreach (var (path, text) in documents)
        {
            buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(path), parser.Parse(path, text));
        }

        var handler = new DocumentLinkHandler(buffers, new Workspace(buffers), new FeatureSettings());

        return await handler.Handle(new DocumentLinkParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.FromFileSystemPath(requested) }
        }, CancellationToken.None);
    }
}
