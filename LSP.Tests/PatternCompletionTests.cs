using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

// Enum members are offered where a pattern names them with `Enum::`.
public class PatternCompletionTests
{
    private const string Path = @"C:\project\main.scs";

    private static async Task<List<string>> LabelsAfterAsync(string textWithCaret)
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

        return list?.Select(item => item.Label ?? string.Empty).ToList() ?? [];
    }

    [Fact]
    public async Task EnumMember_InAMatchArmPattern_IsOffered()
    {
        var labels = await LabelsAfterAsync("""
            public enum Color { Red, Green, Blue }

            public func paint(c: Color) -> i32
            {
                let r = match c {
                    Color::^Red => 1,
                };
                return r;
            }
            """);

        Assert.Contains("Red", labels);
        Assert.Contains("Green", labels);
        Assert.Contains("Blue", labels);
    }

    [Fact]
    public async Task EnumMember_InAnIsPattern_IsOffered()
    {
        var labels = await LabelsAfterAsync("""
            public enum Color { Red, Green, Blue }

            public func isRed(c: Color) -> bool
            {
                return c is Color::^Red;
            }
            """);

        Assert.Contains("Red", labels);
        Assert.Contains("Green", labels);
        Assert.Contains("Blue", labels);
    }
}
