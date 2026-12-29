using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Analysis;
using Socordia.CodeAnalysis.AST;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

// A build copies the sources into `bin` and `obj`. Reading those copies would make every declaration look declared
// twice - a mixin of the base library, for instance, would be found twice and the second copy could win a color.
public sealed class WorkspaceFolderTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..")), "lsp_folder_" + Guid.NewGuid().ToString("N"));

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

    // A package installed while the server runs writes its assets after the workspace is open. The reload request makes
    // the index read them, so the project is known with its assets file.
    [Fact]
    public async Task ReloadProjects_ReadsThePackagesInstalledAfterOpening()
    {
        var app = Write(Path.Combine("app", "main.scs"));
        var projectFile = Path.ChangeExtension(app, ".scsproj");
        File.WriteAllText(projectFile, """<Project><ItemGroup><PackageReference Include="Direct" Version="1.0.0" /></ItemGroup></Project>""");

        var workspace = new Workspace(new BufferManager());
        workspace.AddWorkspaceFolder(_root);
        var dll = Path.Combine(_root, "packages", "direct", "1.0.0", "ref", "net11.0", "Direct.dll");
        Assert.DoesNotContain(dll, workspace.Projects.ReachableAssemblies(projectFile));

        Directory.CreateDirectory(Path.GetDirectoryName(dll)!);
        File.WriteAllText(dll, "");
        var packages = System.Text.Json.JsonSerializer.Serialize(Path.Combine(_root, "packages") + Path.DirectorySeparatorChar);
        var assets = Path.Combine(_root, "app", "obj", "project.assets.json");
        Directory.CreateDirectory(Path.GetDirectoryName(assets)!);
        File.WriteAllText(assets, $$"""
            {
              "targets": { "net11.0": { "Direct/1.0.0": { "compile": { "ref/net11.0/Direct.dll": {} } } } },
              "libraries": { "Direct/1.0.0": { "type": "package", "path": "direct/1.0.0" } },
              "packageFolders": { {{packages}}: {} }
            }
            """);

        await new ReloadProjectsHandler(workspace).Handle(new ReloadProjectsParams(), CancellationToken.None);

        Assert.Contains(dll, workspace.Projects.ReachableAssemblies(projectFile));
    }

    [Fact]
    public void CompilationAndReferencesUseTheRequestingProject()
    {
        var app = Write(Path.Combine("app", "main.scs"));
        var library = Write(Path.Combine("lib", "library.scs"));
        var unrelated = Write(Path.Combine("other", "other.scs"));
        var loose = Write(Path.Combine("loose", "loose.scs"));
        File.WriteAllText(Path.ChangeExtension(app, ".scsproj"),
            """<Project><ItemGroup><ProjectReference Include="../lib/lib.scsproj" /></ItemGroup></Project>""");
        File.WriteAllText(Path.Combine(_root, "lib", "lib.scsproj"), "<Project />");
        File.WriteAllText(Path.ChangeExtension(unrelated, ".scsproj"), "<Project />");

        var workspace = new Workspace(new BufferManager());
        workspace.AddWorkspaceFolder(_root);

        var compilation = workspace.Semantics.CompilationFor(app);
        Assert.Same(compilation, workspace.Semantics.CompilationFor(app));
        Assert.NotSame(compilation, workspace.Semantics.CompilationFor(unrelated));
        Assert.Equal(new[] { app, library }.Order(), compilation.Units.Select(unit => unit.Document.Name).Order());
        Assert.Equal(new[] { app, library }.Order(), workspace.ReferenceUnitsFor(library).Select(unit => unit.Document.Name).Order());
        Assert.Equal(loose, Assert.Single(workspace.UnitsFor(loose)).Document.Name);
        Assert.Equal(2, workspace.Semantics.ForDocument(app).FindDeclarations("Pipe").Count());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InitialWorkspaceFoldersAreIndexedWhenTheFirstSourceOpens(bool legacyRootUri)
    {
        var main = Write(Path.Combine("app", "main.scs"));
        var other = Write(Path.Combine("other", "other.scs"));
        var buffers = new BufferManager();
        var workspace = new Workspace(buffers);
        var root = DocumentUri.FromFileSystemPath(_root);
        var request = legacyRootUri ? new InitializeParams { RootUri = root } : new InitializeParams
        {
            WorkspaceFolders = new Container<WorkspaceFolder>(new WorkspaceFolder { Uri = root, Name = "test" })
        };
        var initializer = new SettingsInitializer(new AnalysisSettings(), new EditorSettings(), new FeatureSettings(),
            new UiCulture(), workspace);
        await initializer.OnInitialized(null!, request, new InitializeResult(), CancellationToken.None);
        Assert.Empty(workspace.Units);

        workspace.OpenFolder(main);

        Assert.NotNull(buffers.GetBuffer(DocumentUri.FromFileSystemPath(main)));
        Assert.NotNull(buffers.GetBuffer(DocumentUri.FromFileSystemPath(other)));
    }

    [Fact]
    public void WatchedSourcesRefreshDiskWithoutReplacingAnEditorOverlay()
    {
        var first = Write("first.scs");
        var firstUri = DocumentUri.FromFileSystemPath(first);
        var buffers = new BufferManager();
        var workspace = new Workspace(buffers);
        workspace.AddWorkspaceFolder(_root);
        var oldCompilation = workspace.Semantics.CompilationFor(first);

        var added = Write("added.scs");
        var overlay = CompilationUnit.FromText(first, "class Overlay { }");
        buffers.SetText(firstUri, overlay.Document.Text);
        buffers.AddOrUpdateBuffer(firstUri, overlay);
        File.WriteAllText(first, "class Changed { }");
        workspace.RefreshWatchedFiles([firstUri, DocumentUri.FromFileSystemPath(added)]);

        Assert.Same(overlay, buffers.GetBuffer(firstUri));
        Assert.NotSame(oldCompilation, workspace.Semantics.CompilationFor(first));
        Assert.Contains(workspace.UnitsFor(first), unit => string.Equals(unit.Document.Name, added, OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));

        buffers.Remove(firstUri);
        workspace.ReloadSourceFromDisk(firstUri);
        Assert.Contains("Changed", buffers.GetBuffer(firstUri)!.Document.Text);
        File.Delete(first);
        workspace.RefreshWatchedFiles([firstUri]);
        Assert.Null(buffers.GetBuffer(firstUri));
    }

    [Fact]
    public void ProjectAndFolderChangesRefreshScopesAndPreserveOpenLooseDocuments()
    {
        var app = Write(Path.Combine("app", "main.scs"));
        var peer = Write(Path.Combine("app", "peer.scs"));
        var uri = DocumentUri.FromFileSystemPath(app);
        var project = Path.ChangeExtension(app, ".scsproj");
        var projectUri = DocumentUri.FromFileSystemPath(project);
        var buffers = new BufferManager();
        var workspace = new Workspace(buffers);
        workspace.AddWorkspaceFolder(_root);
        Assert.Null(workspace.LanguageVersionFor(app));

        File.WriteAllText(project, "<Project><PropertyGroup><SocordiaLangVersion>1.0</SocordiaLangVersion></PropertyGroup></Project>");
        workspace.RefreshWatchedFiles([projectUri]);
        Assert.Equal("1.0", workspace.LanguageVersionFor(app));
        File.WriteAllText(project, "<Project><PropertyGroup><SocordiaLangVersion>2.0</SocordiaLangVersion></PropertyGroup></Project>");
        workspace.RefreshWatchedFiles([projectUri]);
        Assert.Equal("2.0", workspace.LanguageVersionFor(app));
        File.Delete(project);
        workspace.RefreshWatchedFiles([projectUri]);
        Assert.Null(workspace.LanguageVersionFor(app));

        File.WriteAllText(project, "<Project><PropertyGroup><SocordiaLangVersion>3.0</SocordiaLangVersion></PropertyGroup></Project>");
        workspace.RefreshWatchedFiles([projectUri]);
        var overlay = buffers.GetBuffer(uri)!;
        buffers.SetText(uri, overlay.Document.Text);
        buffers.AddOrUpdateBuffer(uri, overlay);
        workspace.RemoveWorkspaceFolder(_root);
        Assert.Same(overlay, buffers.GetBuffer(uri));
        Assert.Null(workspace.LanguageVersionFor(app));
        Assert.DoesNotContain(workspace.Units, unit => unit.Document.Name == peer);
        Assert.False(workspace.RefreshWatchedFiles([DocumentUri.FromFileSystemPath(peer)]));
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
