using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

// Renaming a named tuple element changes the accesses of that tuple variable, and not a same-named element of another.
public class NamedTupleRenameTests
{
    private const string Path = @"C:\project\tuple-rename.scs";

    [Fact]
    public async Task Rename_ChangesOnlyTheElementOfThatTupleVariable()
    {
        const string text = """
            func sum(point: (x: i32, y: i32), other: (x: i32, y: i32)) -> i32
            {
                return point.x + other.x;
            }
            """;

        var buffers = new BufferManager();
        var parser = new DocumentParser(buffers, _ => []);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(Path), parser.Parse(Path, text));
        var workspace = new Workspace(buffers);

        // The cursor is on the `x` of `point.x` (line 2, column 17). Column 12 would be inside `point`.
        var edit = await new RenameHandler(buffers, workspace).Handle(new RenameParams
        {
            TextDocument = new TextDocumentIdentifier(DocumentUri.FromFileSystemPath(Path)),
            Position = new Position(2, 17),
            NewName = "horizontal"
        }, CancellationToken.None);

        // Only `point.x` is renamed; `other.x` is an element of another tuple variable and stays as it is.
        var single = Assert.Single(edit!.Changes!.Values.SelectMany(values => values));
        Assert.Equal(2, single.Range.Start.Line);
        Assert.Equal(17, single.Range.Start.Character);
        Assert.Equal(18, single.Range.End.Character);
    }
}
