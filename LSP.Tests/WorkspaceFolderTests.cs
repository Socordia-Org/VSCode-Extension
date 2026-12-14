using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// A build copies the sources into `bin` and `obj`. Reading those copies would make every declaration look declared
// twice - a mixin of the base library, for instance, would be found twice and the second copy could win a color.
public sealed class WorkspaceFolderTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "lsp_folder_" + Guid.NewGuid().ToString("N"));

    public WorkspaceFolderTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // A leftover temp folder must not fail a test run.
        }
    }

    private string Write(string relativePath)
    {
        var path = Path.Combine(_root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "class Pipe\n{\n}\n");

        return path;
    }

    private static string[] Names(BufferManager buffers) =>
        [.. buffers.GetBuffers().Select(unit => Path.GetFileName(unit.Document.Name)).Order(StringComparer.Ordinal)];

    [Fact]
    public void OpenFolder_SkipsTheCopiesABuildWrote()
    {
        var document = Write(Path.Combine("src", "app.scs"));
        Write(Path.Combine("bin", "Debug", "net11.0", "app.scs"));
        Write(Path.Combine("obj", "Debug", "app.scs"));
        Write(Path.Combine("src", "nested", "other.scs"));

        var buffers = new BufferManager();
        new Workspace(buffers).OpenFolder(document);

        Assert.Equal(["app.scs", "other.scs"], Names(buffers));
    }

    // A folder whose name merely starts with `bin` or `obj` is a source folder.
    [Theory]
    [InlineData("bin")]
    [InlineData("obj")]
    [InlineData("node_modules")]
    [InlineData("src/bin")]
    public void IsBuildOutput_IsTrueForTheFoldersOfABuild(string relativePath) =>
        Assert.True(ProjectModel.IsBuildOutput(Path.Combine(_root, relativePath, "file.scs")));

    [Theory]
    [InlineData("binary")]
    [InlineData("object")]
    [InlineData("src")]
    [InlineData("objects/models")]
    public void IsBuildOutput_IsFalseForASourceFolder(string relativePath) =>
        Assert.False(ProjectModel.IsBuildOutput(Path.Combine(_root, relativePath, "file.scs")));
}
