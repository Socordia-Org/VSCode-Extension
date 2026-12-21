using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

// Hovering a mixin name shows the declaration it stands for, rendered as the code it is: for a mixin of the document as
// it was written, for one of a library from the template its type carries.
public class MixinDefinitionTests
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"mixindef_{Guid.NewGuid():N}");

    // Writes the document into a project that references the given assemblies, because a document only reaches a
    // library through its project.
    private string InProject(string source, params string[] assemblies)
    {
        Directory.CreateDirectory(_root);

        var references = string.Concat(assemblies.Select(path =>
            $"""<Reference Include="Library"><HintPath>{path}</HintPath></Reference>"""));

        File.WriteAllText(Path.Combine(_root, "app.scsproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>{references}</ItemGroup>
            </Project>
            """);

        var document = Path.Combine(_root, "use.scs");
        File.WriteAllText(document, source);

        return document;
    }

    private static Hover? Hover(string path, string text, string needle, int extra = 0)
    {
        var buffers = new BufferManager();
        var document = new DocumentParser(buffers, _ => []).Parse(path, text);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(path), document);

        var workspace = new Workspace(buffers);
        var resolver = new SymbolResolver(buffers, workspace);

        return new HoverHandler(buffers, workspace, resolver)
            .Handle(new HoverParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.FromFileSystemPath(path) },
                Position = At(text, needle, extra)
            }, CancellationToken.None)
            .Result;
    }

    private static string Markup(Hover? hover) => hover?.Contents?.MarkupContent?.Value ?? string.Empty;

    private static Position At(string text, string needle, int extra = 0)
    {
        var index = text.IndexOf(needle, StringComparison.Ordinal);
        Assert.True(index >= 0, $"The text does not contain '{needle}'.");

        var at = index + extra;
        var before = text[..(at + 1)];

        return new Position(before.Count(c => c == '\n'), at - before.LastIndexOf('\n') - 1);
    }

    [Fact]
    public void HoverOnAMixinOfTheDocument_ShowsItsDefinition()
    {
        const string text = """
            mixin Shout
            {
                implement SELF
                {
                    func Shout() -> string
                    {
                        return "hi";
                    }
                }
            }

            class Pipe includes Shout
            {
                let X: i32;
            }
            """;

        var markup = Markup(Hover(@"C:\project\use.scs", text, "includes Shout", extra: 10));

        Assert.StartsWith("```scs\nmixin Shout", markup, StringComparison.Ordinal);
        Assert.Contains("func Shout", markup, StringComparison.Ordinal);
    }

    [Fact]
    public void HoverOnALibraryMixin_ShowsTheTemplate()
    {
        const string source = """
            class Pipe includes Print
            {
                let X: i32;
            }
            """;

        var document = InProject(source, typeof(Library.Print).Assembly.Location);

        var markup = Markup(Hover(document, source, "includes Print", extra: 10));

        Assert.StartsWith("```scs\nmixin Print", markup, StringComparison.Ordinal);
        Assert.Contains("func Print", markup, StringComparison.Ordinal);
    }

    // A member generated from a library mixin points into the mixin source the template carries. The jump opens that
    // source as a virtual document, at the line of the member inside the mixin.
    [Fact]
    public async Task DefinitionOnAGeneratedMemberOfALibraryMixin_OpensTheMixinSource()
    {
        const string source = """
            class Pipe includes Print
            {
                let X: i32;
            }

            func call(p: Pipe) {
                let text = p.Print();
            }
            """;

        var path = InProject(source, typeof(Library.Print).Assembly.Location);
        var buffers = new BufferManager();
        var uri = DocumentUri.FromFileSystemPath(path);

        // The buffer gives the workspace its project; the parser then expands the project's library mixins.
        buffers.AddOrUpdateBuffer(uri, CompilationUnit.FromText(path, source));
        var workspace = new Workspace(buffers);
        var unit = new DocumentParser(buffers, workspace.MacroSourcesFor).Parse(path, source);
        buffers.AddOrUpdateBuffer(uri, unit);

        var resolver = new SymbolResolver(buffers, workspace);
        var definition = await new DefinitionHandler(buffers, workspace, resolver)
            .Handle(new DefinitionParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = uri },
                Position = At(source, "p.Print()", extra: 2)
            }, CancellationToken.None);

        var location = Assert.Single(definition!.Select(item => item.Location));
        Assert.Contains("socordia-mixin:/Print.scs", location!.Uri.ToString(), StringComparison.Ordinal);
        Assert.Equal(4, location.Range.Start.Line);

        var served = await new MetadataSourceHandler(workspace)
            .Handle(new MetadataSourceParams(location.Uri.ToString()), CancellationToken.None);

        Assert.NotNull(served.Text);
        Assert.Contains("func Print() -> string", served.Text, StringComparison.Ordinal);
    }
}