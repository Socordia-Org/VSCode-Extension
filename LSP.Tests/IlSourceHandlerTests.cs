using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

// Decompile current file shows the IL of the built assembly of the document's project.
public class IlSourceHandlerTests
{
    // The test project itself is built, so its own document has a built assembly to disassemble.
    [Fact]
    public async Task Handle_ReturnsTheIlOfTheBuiltProjectAssembly()
    {
        var document = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "LSP.Tests", "MetadataDeclarationRendererTests.cs");
        var workspace = new Workspace(new BufferManager());

        var result = await new IlSourceHandler(workspace).Handle(new IlSourceParams(Path.GetFullPath(document)), CancellationToken.None);

        Assert.Null(result.Error);
        Assert.NotNull(result.Text);
        Assert.Contains(".class", result.Text);
        Assert.Contains("MetadataDeclarationRendererTests", result.Text);
    }

    // A type lens names the type by its source name. The type sits in a namespace, so that name must still be found.
    [Fact]
    public async Task Handle_FindsATypeByItsSourceNameInItsNamespace()
    {
        var document = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "LSP.Tests", "MetadataDeclarationRendererTests.cs"));
        var workspace = new Workspace(new BufferManager());

        var result = await new IlSourceHandler(workspace).Handle(
            new IlSourceParams(document, "MetadataDeclarationRendererTests"), CancellationToken.None);

        Assert.Null(result.Error);
        Assert.Contains(".class", result.Text);
        Assert.Contains("MetadataDeclarationRendererTests", result.Text);
    }

    // A source written after the assembly was built makes the build stale, so the editor rebuilds before it decompiles.
    [Fact]
    public async Task Handle_ReportsAStaleBuildWhenASourceChangedAfterIt()
    {
        var root = Path.Combine(Path.GetTempPath(), "socordia-stale-" + Guid.NewGuid().ToString("N"));
        try
        {
            var project = Path.Combine(root, "App.scsproj");
            var source = Path.Combine(root, "main.scs");
            var assembly = Path.Combine(root, "bin", "Debug", "net10.0", "App.dll");
            Directory.CreateDirectory(Path.GetDirectoryName(assembly)!);
            File.WriteAllText(project, "<Project />");
            File.WriteAllText(source, "function main() {}");
            File.Copy(Path.Combine(AppContext.BaseDirectory, "LSP.Tests.dll"), assembly);

            File.SetLastWriteTimeUtc(source, DateTime.UtcNow.AddHours(-1));
            File.SetLastWriteTimeUtc(assembly, DateTime.UtcNow);
            var fresh = await new IlSourceHandler(new Workspace(new BufferManager())).Handle(
                new IlSourceParams(source), CancellationToken.None);

            File.SetLastWriteTimeUtc(source, DateTime.UtcNow.AddHours(1));
            var stale = await new IlSourceHandler(new Workspace(new BufferManager())).Handle(
                new IlSourceParams(source), CancellationToken.None);

            Assert.False(fresh.Stale);
            Assert.True(stale.Stale);
            Assert.Equal(project, stale.Project);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Handle_ReportsAMissingBuildForADocumentOutsideAProject()
    {
        var workspace = new Workspace(new BufferManager());
        var document = Path.Combine(Path.GetTempPath(), "no-project-here", "use.scs");

        var result = await new IlSourceHandler(workspace).Handle(new IlSourceParams(document), CancellationToken.None);

        Assert.Null(result.Text);
        Assert.NotNull(result.Error);
        Assert.True(result.NotBuilt);
    }
}
