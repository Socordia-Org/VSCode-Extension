using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

// The editor completes the selection of `MemberNames` and the names it generates.
public class MemberNamesTests
{
    private const string Path = @"C:\project\main.scs";

    // A buffer set with the source of the mixin beside the document, as the editor has it with both open.
    private static async Task<(IReadOnlyList<string> Labels, CompilationUnit Unit)> Complete(string marked)
    {
        var mixin = System.IO.Path.GetFullPath(System.IO.Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..",
            "..", "Socordia", "src", "Socordia.Base", "Mixins", "MemberNames.scs"));
        var buffers = new BufferManager();
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(mixin),
            new DocumentParser(buffers, _ => []).Parse(mixin, File.ReadAllText(mixin)));

        marked = marked.Replace("\r\n", "\n");
        var offset = marked.IndexOf('^');
        var text = marked.Remove(offset, 1);
        var before = text[..offset];
        var position = new Position(before.Count(c => c == '\n'), offset - before.LastIndexOf('\n') - 1);
        var uri = DocumentUri.FromFileSystemPath(Path);
        var unit = new DocumentParser(buffers, _ => []).Parse(Path, text);
        buffers.SetText(uri, text);
        buffers.AddOrUpdateBuffer(uri, unit);

        var list = await new CompletionHandler(buffers, new Workspace(buffers)).Handle(new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = uri },
            Position = position
        }, CancellationToken.None);

        return ([.. list.Items.Select(item => item.Label)], unit);
    }

    [Theory]
    [InlineData("MemberNames(^)", "Name,Price")]
    [InlineData("MemberNames(^", "Name,Price")]
    [InlineData("MemberNames(Name, ^)", "Price")]
    public async Task TheSelection_OffersTheMembersNotSelectedYet(string include, string expected)
    {
        var (labels, _) = await Complete($$"""
            class Product includes {{include}}
            {
                let Name: string;
                let Price: i32;
                private let secret: i32;
            }
            """);

        Assert.Equal(expected, string.Join(',', labels.Order(StringComparer.Ordinal)));
    }

    [Fact]
    public async Task TheGeneratedNames_AreCompleted()
    {
        var (labels, _) = await Complete("""
            class Product includes MemberNames { let Name: string; let Price: i32; }
            func use() {
                let x = Product.MemberNames::^
            }
            """);

        Assert.Contains("All", labels);
        Assert.Contains("Price", labels);
    }

    [Fact]
    public async Task AnUnknownSelection_IsReported()
    {
        var (_, unit) = await Complete("class Product includes MemberNames(Nmae) { let Name: string; }^");

        Assert.Contains(unit.Messages, message => message.Text.Contains("has no public field or property 'Nmae'"));
    }
}