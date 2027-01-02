using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

// The read-only preview of the code a type's mixins generated for it, and the virtual document that carries it.
public class GeneratedSourceTests
{
    private const string Source = """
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

        class Point includes Shout
        {
            let X: i32;
        }
        """;

    private static (BufferManager Buffers, Workspace Workspace) Document(string source)
    {
        var path = @"C:\project\use.scs";
        var buffers = new BufferManager();
        var parser = new DocumentParser(buffers, _ => []);

        buffers.SetText(DocumentUri.FromFileSystemPath(path), source);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(path), parser.Parse(path, source));

        return (buffers, new Workspace(buffers));
    }

    [Fact]
    public void Uri_RoundTripsTargetAndDocument()
    {
        var uri = GeneratedSourceRenderer.UriOf("Shop.Point", @"C:\project\use.scs");

        Assert.True(GeneratedSourceRenderer.TryParse(uri.ToString(), out var target, out var document));
        Assert.Equal("Shop.Point", target);
        Assert.Equal(@"C:\project\use.scs", document);
    }

    [Fact]
    public async Task Handler_ReturnsTheCodeGeneratedForTheType()
    {
        var (buffers, workspace) = Document(Source);
        var uri = GeneratedSourceRenderer.UriOf("Point", @"C:\project\use.scs");

        var result = await new GeneratedSourceHandler(buffers, workspace)
            .Handle(new GeneratedSourceParams(uri.ToString()), CancellationToken.None);

        Assert.NotNull(result.Text);
        Assert.Contains("// Generated code for Point", result.Text, StringComparison.Ordinal);
        Assert.Contains("// from mixin Shout", result.Text, StringComparison.Ordinal);
        Assert.Contains("func Shout() -> string", result.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Handler_FindsAQualifiedImplementationTarget()
    {
        const string source = """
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

            implement Shop.Point includes Shout;
            """;

        var (buffers, workspace) = Document(source);
        var uri = GeneratedSourceRenderer.UriOf("Shop.Point", @"C:\project\use.scs");

        var result = await new GeneratedSourceHandler(buffers, workspace)
            .Handle(new GeneratedSourceParams(uri.ToString()), CancellationToken.None);

        Assert.NotNull(result.Text);
        Assert.Contains("func Shout() -> string", result.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Handler_ReportsWhenTheTypeHasNoGeneratedCode()
    {
        var (buffers, workspace) = Document(Source);
        var uri = GeneratedSourceRenderer.UriOf("Other", @"C:\project\use.scs");

        var result = await new GeneratedSourceHandler(buffers, workspace)
            .Handle(new GeneratedSourceParams(uri.ToString()), CancellationToken.None);

        Assert.NotNull(result.Text);
        Assert.Contains("// No mixin generated code for this target.", result.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void ExpandedTypeUri_PreservesEscapedPaths()
    {
        var path = @"C:\project\100%20done.scs";
        var uri = $"socordia-expanded:/4/Point.scs?doc={Uri.EscapeDataString(path)}";
        Assert.True(ExpandedTypeRenderer.TryParse(uri, out var target, out var document, out var offset));
        Assert.Equal("Point", target);
        Assert.Equal(path, document);
        Assert.Equal(4, offset);
    }

    [Fact]
    public async Task ExpandedType_IncludesOwnMembersAndMixinFromAnotherFile()
    {
        const string source = "module Shop;\nclass Point { let X: i32; }";
        const string other = """
            module Shop;
            mixin Shout { implement SELF { func Shout() -> string { return "hi"; } } }
            implement Shop.Point includes Shout;
            """;
        var (buffers, workspace) = Document(source);
        var path = @"C:\project\other.scs";
        var otherUri = DocumentUri.FromFileSystemPath(path);
        buffers.SetText(otherUri, other);
        buffers.AddOrUpdateBuffer(otherUri, new DocumentParser(buffers, _ => []).Parse(path, other));
        var offset = source.IndexOf("class Point", StringComparison.Ordinal);
        var uri = $"socordia-expanded:/{offset}/Point.scs?doc={Uri.EscapeDataString(@"C:\project\use.scs")}";

        var result = await new GeneratedSourceHandler(buffers, workspace)
            .Handle(new GeneratedSourceParams(uri), CancellationToken.None);

        Assert.NotNull(result.Text);
        Assert.Contains("class Point", result.Text);
        Assert.Contains("let X: i32", result.Text);
        Assert.Contains("func Shout() -> string", result.Text);
        Assert.DoesNotContain("Generated member could not be rendered", result.Text);
    }

    [Fact]
    public void ExpandedType_CombinesDirectAndUnsavedExternalMixins()
    {
        const string source = """
            mixin First { let Added: i32; }
            class Point includes First { let X: i32; }
            """;
        const string originalOther = "mixin Second { implement SELF { func Old() { } } } implement Point includes Second;";
        const string updatedOther = "mixin Second { implement SELF { func Updated() { } } } implement Point includes Second;";
        var (buffers, workspace) = Document(source);
        var uri = DocumentUri.FromFileSystemPath(@"C:\project\other.scs");
        buffers.AddOrUpdateBuffer(uri, new DocumentParser(buffers, _ => []).Parse(@"C:\project\other.scs", originalOther));
        buffers.SetText(uri, updatedOther);

        var result = ExpandedTypeRenderer.Render(buffers, workspace, "Point", @"C:\project\use.scs",
            source.IndexOf("class Point", StringComparison.Ordinal), CancellationToken.None);

        Assert.Contains("let Added: i32", result);
        Assert.Contains("func Updated()", result);
        Assert.DoesNotContain("func Old()", result);
        Assert.DoesNotContain("Generated member could not be rendered", result);
    }

    [Fact]
    public void ExpandedType_DoesNotIncludeAnotherModulesImplementation()
    {
        const string source = "module Shop; class Point { }";
        const string other = """
            module Other;
            mixin Wrong { let WrongField: i32; }
            class Point { }
            implement Other.Point includes Wrong;
            """;
        var (buffers, workspace) = Document(source);
        var uri = DocumentUri.FromFileSystemPath(@"C:\project\other.scs");
        buffers.SetText(uri, other);
        buffers.AddOrUpdateBuffer(uri, new DocumentParser(buffers, _ => []).Parse(@"C:\project\other.scs", other));

        var result = ExpandedTypeRenderer.Render(buffers, workspace, "Point", @"C:\project\use.scs",
            source.IndexOf("class Point", StringComparison.Ordinal), CancellationToken.None);

        Assert.DoesNotContain("WrongField", result);
    }

    [Fact]
    public void ExpandedType_InlinesFieldsAndInterfacesAndRemovesIncludes()
    {
        const string source = """
            mixin Marked { implements IMarked; let Extra: i32; }
            class Point includes Marked { let X: i32; }
            """;
        var (buffers, workspace) = Document(source);
        var result = ExpandedTypeRenderer.Render(buffers, workspace, "Point", @"C:\project\use.scs",
            source.IndexOf("class Point", StringComparison.Ordinal), CancellationToken.None);

        Assert.Contains("class Point  : IMarked", result);
        Assert.Contains("let Extra: i32", result);
        Assert.Contains("let X: i32", result);
        Assert.DoesNotContain("includes Marked", result);
        Assert.DoesNotContain("Generated member could not be rendered", result);
    }

    [Fact]
    public void ExpandedType_UsesUnsavedTextAndOmitsOverriddenGeneratedMembers()
    {
        const string source = """
            mixin Shout { implement SELF { func Shout() -> string { return "generated"; } } }
            class Point includes Shout { func Shout() -> string { return "own"; } }
            """;
        var (buffers, workspace) = Document(Source);
        buffers.SetText(DocumentUri.FromFileSystemPath(@"C:\project\use.scs"), source);
        var result = ExpandedTypeRenderer.Render(buffers, workspace, "Point", @"C:\project\use.scs",
            source.IndexOf("class Point", StringComparison.Ordinal), CancellationToken.None);

        Assert.Contains("return \"own\"", result);
        Assert.DoesNotContain("return \"generated\"", result);
    }

    [Fact]
    public async Task Handler_RejectsAnotherScheme()
    {
        var (buffers, workspace) = Document(Source);

        var result = await new GeneratedSourceHandler(buffers, workspace)
            .Handle(new GeneratedSourceParams("socordia-mixin:/Shout.scs?doc=use.scs"), CancellationToken.None);

        Assert.Null(result.Text);
    }
}
