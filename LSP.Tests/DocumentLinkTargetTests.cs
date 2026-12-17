using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using OmniSharp.Extensions.LanguageServer.Protocol;
using Xunit;

namespace Socordia.LSP.Tests;

// A module declared by two open documents has no single document to link to, so it is left out of the targets.
public class DocumentLinkTargetTests
{
    [Fact]
    public void ModuleDeclaredByTwoDocuments_IsLeftOut()
    {
        var buffers = new BufferManager();
        var parser = new DocumentParser(buffers, _ => []);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(@"C:\project\first.scs"),
            parser.Parse(@"C:\project\first.scs", "module App;\nfunc a() -> none { return; }\n"));
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(@"C:\project\second.scs"),
            parser.Parse(@"C:\project\second.scs", "module App;\nfunc b() -> none { return; }\n"));

        var targets = DocumentLinkHandler.TargetsOf(buffers.GetBuffers());

        Assert.DoesNotContain("App", targets.Keys);
    }

    [Fact]
    public void ModuleDeclaredByOneDocument_TargetsIt()
    {
        var buffers = new BufferManager();
        var parser = new DocumentParser(buffers, _ => []);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(@"C:\project\core.scs"),
            parser.Parse(@"C:\project\core.scs", "module Core;\nfunc c() -> none { return; }\n"));

        var targets = DocumentLinkHandler.TargetsOf(buffers.GetBuffers());

        Assert.Equal(@"C:\project\core.scs", targets["Core"]);
    }
}
