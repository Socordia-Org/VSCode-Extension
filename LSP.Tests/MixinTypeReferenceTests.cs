using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

// Completion, hover and go-to-definition for the types a mixin names with `of:`, `$typeof` and `$hasMemberOf`.
public class MixinTypeReferenceTests
{
    private const string Path = @"C:\project\main.scs";

    private const string Source = """
        class Base { let Id: i32; }
        class Person : Base { let Address: string; }

        mixin Copies<TSource> for class
        {
            CODE
        }

        """;

    private static (BufferManager Buffers, Workspace Workspace, DocumentUri Uri, Position Position) Open(string code,
        string appended = "")
    {
        var marked = (Source + appended).Replace("\r\n", "\n").Replace("CODE", code);
        var offset = marked.IndexOf('^');
        var text = marked.Remove(offset, 1);
        var before = text[..offset];
        var position = new Position(before.Count(c => c == '\n'), offset - before.LastIndexOf('\n') - 1);
        var buffers = new BufferManager();
        var uri = DocumentUri.FromFileSystemPath(Path);
        buffers.SetText(uri, text);
        buffers.AddOrUpdateBuffer(uri, new DocumentParser(buffers, _ => []).Parse(Path, text));

        return (buffers, new Workspace(buffers), uri, position);
    }

    private static async Task<IReadOnlyList<string>> Labels(string code, string appended = "")
    {
        var (buffers, workspace, uri, position) = Open(code, appended);
        var list = await new CompletionHandler(buffers, workspace).Handle(new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = uri },
            Position = position
        }, CancellationToken.None);

        return [.. list.Items.Select(item => item.Label)];
    }

    [Theory]
    [InlineData("$fields(of: ^) { }")]
    [InlineData("$parameters(of: Per^) { }")]
    [InlineData("$if $hasMemberOf(^")]
    [InlineData("$if $typeof(^")]
    public async Task TypePosition_OffersTypesAndTypeParameters(string code)
    {
        var labels = await Labels(code);

        Assert.Contains("Person", labels);
        Assert.Contains("TSource", labels);
    }

    [Theory]
    [InlineData("$if $typeof(Person.^")]
    [InlineData("$if $hasMemberOf(Person, \"^")]
    public async Task MemberPosition_OffersMembersWithInheritedOnes(string code)
    {
        var labels = await Labels(code);

        Assert.Contains("Address", labels);
        Assert.Contains("Id", labels);
        Assert.DoesNotContain("Person", labels);
    }

    [Theory]
    [InlineData("$if $hasMemberOf(TSource, \"^")]
    [InlineData("$if $typeof(TSource.^")]
    public async Task TypeParameter_OffersTheMembersOfTheIncludedTypes(string code)
    {
        var labels = await Labels(code, """
            class Order { let Total: i32; }
            class A includes Copies<Person> { }
            class B includes Copies<Order> { }
            """);

        Assert.Equal(["Address", "Id", "Total"], labels.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task TypeParameter_PathContinuesThroughAMember()
    {
        var labels = await Labels("$if $typeof(TSource.Owner.^", """
            class Order { let Owner: Person; }
            class B includes Copies<Order> { }
            """);

        Assert.Equal(["Address", "Id"], labels.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("$fields(of: Per^son) { }")]
    [InlineData("$if $typeof(Per^son.Address) == \"string\" { }")]
    [InlineData("$if $hasMemberOf(Per^son, \"Id\") { }")]
    public async Task TypeName_HasHoverAndDefinition(string code)
    {
        var (buffers, workspace, uri, position) = Open(code);
        var resolver = new SymbolResolver(buffers, workspace);
        var document = new TextDocumentIdentifier { Uri = uri };

        var hover = await new HoverHandler(buffers, workspace, resolver).Handle(
            new HoverParams { TextDocument = document, Position = position }, CancellationToken.None);
        var definition = await new DefinitionHandler(buffers, workspace, resolver).Handle(
            new DefinitionParams { TextDocument = document, Position = position }, CancellationToken.None);

        Assert.Contains("Person", hover?.Contents.MarkupContent?.Value);
        Assert.Equal(1, Assert.Single(definition!).Location!.Range.Start.Line);
    }
}
