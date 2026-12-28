using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

// After `Enum::Member |` the members of that enum come first, before every other completion.
public class FlagOperandCompletionTests
{
    private const string Path = @"C:\project\main.scs";

    private static async Task<List<CompletionItem>> ItemsAfterAsync(string textWithCaret)
    {
        var normalized = textWithCaret.Replace("\r\n", "\n");
        var offset = normalized.IndexOf('^');
        var text = normalized.Remove(offset, 1);

        var buffers = new BufferManager();
        var uri = DocumentUri.FromFileSystemPath(Path);
        buffers.AddOrUpdateBuffer(uri, new DocumentParser(buffers, _ => []).Parse(Path, text));
        var workspace = new Workspace(buffers);
        var before = text[..offset];
        var position = new Position(before.Count(c => c == '\n'), offset - before.LastIndexOf('\n') - 1);

        var list = await new CompletionHandler(buffers, workspace).Handle(new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = uri },
            Position = position,
        }, CancellationToken.None);

        return list?.ToList() ?? [];
    }

    [Fact]
    public async Task AfterAFlagMemberAndBar_EnumMembersComeFirst()
    {
        var items = await ItemsAfterAsync("""
            @Flags
            public enum Access { Read = 1, Write = 2, Execute = 4 }

            @Permission(Access::Read | ^)
            class Guarded {}
            """);

        var members = items.Where(item => item.Kind == CompletionItemKind.EnumMember).ToList();
        Assert.Equal(new[] { "Execute", "Read", "Write" }, members.Select(item => item.Label).Order().ToArray());

        var firstNonMember = items.FindIndex(item => item.Kind != CompletionItemKind.EnumMember);
        var lastMember = items.FindLastIndex(item => item.Kind == CompletionItemKind.EnumMember);
        Assert.True(lastMember < firstNonMember || firstNonMember < 0);
    }
}
