using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Xunit;

namespace Socordia.LSP.Tests;

// Renaming a top-level name changes its declaration and its uses in the other open documents.
public class RenameHandlerTests
{
    private const string DeclaringPath = @"C:\project\shapes.scs";
    private const string UsingPath = @"C:\project\use.scs";

    [Fact]
    public async Task Rename_ChangesTheDeclarationAndTheUseInAnotherDocument()
    {
        var buffers = new BufferManager();
        var parser = new DocumentParser(buffers, _ => []);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(DeclaringPath), parser.Parse(DeclaringPath, "class point { }\n"));
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(UsingPath), parser.Parse(UsingPath, "func make() -> point { return 1; }\n"));
        var workspace = new Workspace(buffers);

        var edit = await new RenameHandler(buffers, workspace).Handle(new RenameParams
        {
            TextDocument = new TextDocumentIdentifier(DocumentUri.FromFileSystemPath(DeclaringPath)),
            Position = new Position(0, 6),
            NewName = "Point"
        }, CancellationToken.None);

        Assert.NotNull(edit?.Changes);
        Assert.True(edit!.Changes!.ContainsKey(DocumentUri.FromFileSystemPath(DeclaringPath)), "declaration not renamed");
        Assert.True(edit.Changes.ContainsKey(DocumentUri.FromFileSystemPath(UsingPath)), "use not renamed");
        Assert.All(edit.Changes.Values, edits => Assert.Single(edits));
    }
}