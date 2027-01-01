using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

// The editor completes the required members of `StagedBuilder` and only the steps of the current stage.
public class StagedBuilderTests
{
    private const string Path = @"C:\project\main.scs";

    // A buffer set with the sources of the mixins beside the document, as the editor has it with them open.
    private static async Task<IReadOnlyList<string>> Complete(string marked)
    {
        var buffers = new BufferManager();
        foreach (var name in new[] { "Constructor.scs", "StagedBuilder.scs" })
        {
            var mixin = System.IO.Path.GetFullPath(System.IO.Path.Combine(AppContext.BaseDirectory, "..", "..", "..",
                "..", "..", "Socordia", "src", "Socordia.Base", "Mixins", name));
            buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(mixin),
                new DocumentParser(buffers, _ => []).Parse(mixin, File.ReadAllText(mixin)));
        }

        marked = marked.Replace("\r\n", "\n");
        var offset = marked.IndexOf('^');
        var text = marked.Remove(offset, 1);
        var before = text[..offset];
        var position = new Position(before.Count(c => c == '\n'), offset - before.LastIndexOf('\n') - 1);
        var uri = DocumentUri.FromFileSystemPath(Path);
        buffers.SetText(uri, text);
        buffers.AddOrUpdateBuffer(uri, new DocumentParser(buffers, _ => []).Parse(Path, text));

        var list = await new CompletionHandler(buffers, new Workspace(buffers)).Handle(new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = uri },
            Position = position
        }, CancellationToken.None);

        return [.. list.Items.Select(item => item.Label)];
    }

    [Fact]
    public async Task TheRequiredMembers_AreCompleted()
    {
        var labels = await Complete("""
            class Export includes StagedBuilder(Input, ^)
            {
                let Input: string;
                let Format: string;
            }
            """);

        Assert.Equal(["Format"], labels);
    }

    [Fact]
    public async Task AKeptStage_OffersItsSteps_BesideAnotherBuilder()
    {
        var labels = await Complete("""
            class Other includes StagedBuilder(Id) { let Id: i32; }
            class Export includes StagedBuilder(Input) { let Input: string; let Copies: i32; }
            func use() {
                let ready = Export.Builder::new().WithInput("a");
                let x = ready.^
            }
            """);

        Assert.Equal(["Build", "WithCopies"], labels.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("Export.Builder::new().^", "WithInput", "Build")]
    [InlineData("Export.Builder::new().WithInput(\"a\").^", "WithFormat", "Build")]
    [InlineData("Export.Builder::new().WithInput(\"a\").WithFormat(\"b\").^", "Build", "WithInput")]
    public async Task TheChain_OffersTheStepsOfItsStage(string expression, string offered, string hidden)
    {
        var labels = await Complete($$"""
            class Export includes StagedBuilder(Input, Format) { let Input: string; let Format: string; }
            func use() {
                let x = {{expression}}
            }
            """);

        Assert.Contains(offered, labels);
        Assert.DoesNotContain(hidden, labels);
    }
}