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
    public async Task Handler_RejectsAnotherScheme()
    {
        var (buffers, workspace) = Document(Source);

        var result = await new GeneratedSourceHandler(buffers, workspace)
            .Handle(new GeneratedSourceParams("socordia-mixin:/Shout.scs?doc=use.scs"), CancellationToken.None);

        Assert.Null(result.Text);
    }
}
