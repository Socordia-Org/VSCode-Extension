using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

// After `from x in` the completion offers only the sequences in scope: a parameter of an array type is one, and a
// parameter of a type without Where and Select is not.
public class QuerySourceCompletionTests
{
    [Fact]
    public async Task AfterFromIn_OffersASequenceInScope_AndNotANonSequence()
    {
        const string source = "class Box { let Value: i32; }\n" +
                              "func run(values: i32[], box: Box) {\n" +
                              "    let r = from x in ";

        var labels = await CompletionLabels(source, source.Length);

        Assert.Contains("values", labels);
        Assert.DoesNotContain("box", labels);
    }

    private static async Task<List<string>> CompletionLabels(string source, int offset)
    {
        var path = @"C:\project\queries.scs";
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(path, source);
        var uri = DocumentUri.FromFileSystemPath(path);
        buffers.AddOrUpdateBuffer(uri, unit);
        var workspace = new Workspace(buffers);

        var list = await new CompletionHandler(buffers, workspace).Handle(new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = uri },
            Position = PositionOf(source, offset)
        }, CancellationToken.None);

        return list.Items.Select(item => item.Label).ToList();
    }

    // The line and character of an offset in the source.
    private static Position PositionOf(string source, int offset)
    {
        var before = source[..offset];
        var line = before.Count(c => c == '\n');
        var character = offset - (before.LastIndexOf('\n') + 1);
        return new Position(line, character);
    }
}
