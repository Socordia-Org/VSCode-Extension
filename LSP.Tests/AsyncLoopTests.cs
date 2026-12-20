using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

// Async loops: the loop variable has the sequence's element type, and the async loop keywords are offered only inside
// an async function body.
public class AsyncLoopTests
{
    private static (string Text, int Offset, List<AstNode> Matchings) Parse(string textWithCaret)
    {
        var normalized = textWithCaret.Replace("\r\n", "\n");
        var offset = normalized.IndexOf('^');
        var text = normalized.Remove(offset, 1);

        var unit = new DocumentParser(new BufferManager(), _ => []).Parse(@"C:\project\main.scs", text);

        var matchings = new List<AstNode>();
        Collect(unit.Declarations, offset, matchings);
        return (text, offset, matchings);
    }

    private static void Collect(AstNode node, int offset, List<AstNode> matchings)
    {
        if (node.Span is { } span && offset >= span.Start && offset <= span.End)
            matchings.Add(node);

        foreach (var child in node.Children)
            Collect(child, offset, matchings);
    }

    private static List<string> LabelsAt(string textWithCaret)
    {
        var (text, offset, matchings) = Parse(textWithCaret);
        return KeywordCompletion.ItemsFor(matchings, text, offset).Select(item => item.Label).ToList();
    }

    private static string HoverAt(string text, string needle)
    {
        const string path = @"C:\project\main.scs";
        var buffers = new BufferManager();
        var document = new DocumentParser(buffers, _ => []).Parse(path, text);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(path), document);

        var workspace = new Workspace(buffers);
        var resolver = new SymbolResolver(buffers, workspace);
        var index = text.IndexOf(needle, StringComparison.Ordinal);
        Assert.True(index >= 0, $"The text does not contain '{needle}'.");

        var before = text[..(index + 1)];
        var position = new Position(before.Count(c => c == '\n'), index - before.LastIndexOf('\n') - 1);

        var hover = new HoverHandler(buffers, workspace, resolver)
            .Handle(new HoverParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.FromFileSystemPath(path) },
                Position = position,
            }, CancellationToken.None)
            .Result;

        return hover?.Contents?.MarkupContent?.Value ?? string.Empty;
    }

    private const string AsyncLoopBody = """
        import System.Collections.Generic;
        import System.Threading.Tasks;
        async func values(stream: IAsyncEnumerable<string>) -> Task {
            await for line in stream {
                let length = line.Length;
            }
        }
        """;

    [Fact]
    public void AwaitForLoopVariable_HasSequenceElementType()
    {
        var hover = HoverAt(AsyncLoopBody, "line in");

        Assert.Contains("(loop variable) line: string", hover);
    }

    [Fact]
    public void ForAwaitLoopVariable_HasSequenceElementType()
    {
        var hover = HoverAt(AsyncLoopBody.Replace("await for", "for await"), "line in");

        Assert.Contains("(loop variable) line: string", hover);
    }

    [Fact]
    public void AwaitForLoopVariable_WithCancellation_KeepsElementType()
    {
        var hover = HoverAt("""
            import System.Collections.Generic;
            import System.Threading;
            import System.Threading.Tasks;
            async func values(stream: IAsyncEnumerable<string>, token: CancellationToken) -> Task {
                await for line in stream.WithCancellation(token) {
                    let length = line.Length;
                }
            }
            """, "line in");

        Assert.Contains("(loop variable) line: string", hover);
    }

    [Fact]
    public void AsyncBody_AfterFor_OffersAwait()
    {
        var labels = LabelsAt("""
            async func values() -> Task {
                for ^x in items { }
            }
            """);

        Assert.Contains("await", labels);
    }

    [Fact]
    public void AsyncBody_AfterAwait_OffersFor()
    {
        var labels = LabelsAt("""
            async func values() -> Task {
                await ^for x in items { }
            }
            """);

        Assert.Contains("for", labels);
    }

    [Fact]
    public void SyncBody_AfterFor_DoesNotOfferAwait()
    {
        var labels = LabelsAt("""
            func values() {
                for ^x in items { }
            }
            """);

        Assert.DoesNotContain("await", labels);
    }

    [Fact]
    public void SyncBody_AfterAwait_DoesNotOfferFor()
    {
        var labels = LabelsAt("""
            func values() {
                await ^for x in items { }
            }
            """);

        Assert.DoesNotContain("for", labels);
    }

}
