using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

// Completion of the attributes of a `Mapper` and of what their strings name.
public class MapperCompletionTests
{
    private const string Path = @"C:\project\main.scs";

    private const string Source = """
        class Address { let City: string; let Street: string; }
        class Person { let Name: string; let Address: Address; private let Secret: string; }
        class PersonDto { let FullName: string; let Town: string; }

        ATTRIBUTE
        class PersonMapper includes Mapper<Person, PersonDto>
        {
            static func Format(value: string) -> string { return value; }
        }
        class OtherMapper includes Mapper<Address, Address> { }
        """;

    private static async Task<IReadOnlyList<CompletionItem>> Complete(string attribute, string? trigger = null)
    {
        var marked = Source.Replace("\r\n", "\n").Replace("ATTRIBUTE", attribute);
        var offset = marked.IndexOf('^');
        var text = marked.Remove(offset, 1);
        var before = text[..offset];
        var position = new Position(before.Count(c => c == '\n'), offset - before.LastIndexOf('\n') - 1);
        var buffers = new BufferManager();
        var uri = DocumentUri.FromFileSystemPath(Path);
        buffers.SetText(uri, text);
        buffers.AddOrUpdateBuffer(uri, new DocumentParser(buffers, _ => []).Parse(Path, text));

        var list = await new CompletionHandler(buffers, new Workspace(buffers)).Handle(new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = uri },
            Position = position,
            Context = trigger is null ? null : new CompletionContext { TriggerCharacter = trigger }
        }, CancellationToken.None);

        return [.. list.Items];
    }

    [Theory]
    [InlineData("@Map(\"^\")", "Address,Name")]
    [InlineData("@Map(\"Address.^\", \"Town\")", "City,Street")]
    [InlineData("@Map(\"Address.Ci^", "City,Street")]
    [InlineData("@Map(\"Name\", \"^\")", "FullName,Town")]
    [InlineData("@Ignore(\"^\")", "FullName,Town")]
    [InlineData("@IgnoreSource(\"^\")", "Address,Name")]
    [InlineData("@Map(\"Name\", \"FullName\", \"^\")", "Format")]
    [InlineData("@Uses(\"^\")", "OtherMapper,PersonMapper")]
    [InlineData("@Constant(\"Town\", \"^\")", "")]
    public async Task Strings_OfferWhatTheyName(string attribute, string expected)
    {
        var labels = (await Complete(attribute, "\"")).Select(item => item.Label).Order(StringComparer.Ordinal);

        Assert.Equal(expected, string.Join(',', labels));
    }

    [Fact]
    public async Task AttributesOfAMapper_AreOfferedFirst()
    {
        var items = await Complete("@^");
        var first = items.OrderBy(item => item.SortText ?? item.Label, StringComparer.Ordinal).Take(6);

        Assert.Equal(["Map", "Ignore", "IgnoreSource", "Constant", "Default", "Uses"], first.Select(item => item.Label));
        Assert.Single(items, item => item.Label == "Map");
    }

    [Fact]
    public async Task OtherClasses_GetNoMapperSuggestions()
    {
        var items = await Complete("@^\nclass Plain { }");

        Assert.DoesNotContain(items, item => item.Detail?.StartsWith("Mapper:") == true);
    }

    [Fact]
    public async Task AClosingQuote_OffersNothing() =>
        Assert.Empty(await Complete("@Map(\"Name\"^, \"Town\")", "\""));

    // Parses a document next to the source of the `Mapper` mixin, as the editor does with it open.
    private static (Socordia.CodeAnalysis.AST.CompilationUnit Unit, Socordia.CodeAnalysis.Mixins.MixinExpander Mixins)
        Expand(string attribute)
    {
        var mixin = System.IO.Path.GetFullPath(System.IO.Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..",
            "..", "Socordia", "src", "Socordia.Base", "Mixins", "Mapper.scs"));
        var buffers = new BufferManager();
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(mixin),
            new DocumentParser(buffers, _ => []).Parse(mixin, File.ReadAllText(mixin)));

        return new DocumentParser(buffers, _ => [])
            .ParseWithExpansion(Path, Source.Replace("ATTRIBUTE", attribute));
    }

    [Fact]
    public void AWrongPath_IsReportedInTheEditor() =>
        Assert.Contains(Expand("@Map(\"Adress.City\", \"Town\")").Unit.Messages,
            message => message.Text.Contains("Path 'Adress.City' does not exist"));

    [Fact]
    public void TheGeneratedPreview_ShowsTheMapping()
    {
        var generated = Expand("@Map(\"Name\", \"FullName\")\n@Map(\"Address.City\", \"Town\")").Mixins.GeneratedSources;

        Assert.Contains(generated, source => source.Target == "PersonMapper" && source.Source.Contains("ToPersonDto"));
    }
}
