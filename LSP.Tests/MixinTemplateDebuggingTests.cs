using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

public class MixinTemplateDebuggingTests
{
    [Fact]
    public void UriRoundTripsOptionalTargetAndJsonFormat()
    {
        var uri = MixinExpansionTraceRenderer.UriOf("Tag/One", @"C:\project\main.scs", "Point", json: true);
        Assert.True(MixinExpansionTraceRenderer.TryParse(uri.ToString(), out var mixin, out var document, out var target, out var json));
        Assert.Equal("Tag/One", mixin);
        Assert.Equal(@"C:\project\main.scs", document);
        Assert.Equal("Point", target);
        Assert.True(json);
    }

    [Fact]
    public void RejectsMalformedOrDuplicateQueryParameters()
    {
        Assert.False(MixinExpansionTraceRenderer.TryParse("socordia-mixin-trace:/Tag.trace?doc=%ZZ", out _, out _, out _, out _));
        Assert.False(MixinExpansionTraceRenderer.TryParse("socordia-mixin-trace:/Tag.trace?doc=a&doc=b", out _, out _, out _, out _));
    }

    [Fact]
    public void RendersCompilerTraceWithoutReimplementingExpansion()
    {
        var buffers = new BufferManager();
        var path = Path.Combine(Path.GetTempPath(), "socordia-mixin-trace-main.scs");
        buffers.SetText(OmniSharp.Extensions.LanguageServer.Protocol.DocumentUri.FromFileSystemPath(path), "mixin Tag for class { $fields { let $name; } } class Point { } implement Point includes Tag;");
        var workspace = new Workspace(buffers);
        var report = MixinExpansionTraceRenderer.Render(buffers, workspace, "Tag", path, "Point", false);
        Assert.NotNull(report);
        Assert.Contains("Mixin expansion trace", report);
        Assert.Contains("Target: Point", report);
    }
}
