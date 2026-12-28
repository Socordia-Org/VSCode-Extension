using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// Which libraries a document can use decides what the editor offers and which mixins and macros it finds. The model
// reads that from the project files: a `Reference` with a hint path, the projects a project references, and the
// folder a document belongs to.
public sealed class ProjectModelTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..")), "lsp_project_" + Guid.NewGuid().ToString("N"));

    public ProjectModelTests() => Directory.CreateDirectory(_root);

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

    // An assembly that exists, so a hint path can point at it.
    private static string ExistingAssembly => typeof(BufferManager).Assembly.Location;

    private string Write(string relativePath, string content)
    {
        var path = Path.GetFullPath(Path.Combine(_root, relativePath));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);

        return path;
    }

    private string Project(string relativePath, string references = "") => Write(relativePath, $"""
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFramework>net11.0</TargetFramework>
          </PropertyGroup>
          <ItemGroup>
            {references}
          </ItemGroup>
        </Project>
        """);

    private string Hint(string assembly, string include = "Library") => $"""
        <Reference Include="{include}">
              <HintPath>{assembly}</HintPath>
            </Reference>
        """;

    [Fact]
    public void AReferenceWithAHintPathReachesTheAssemblies()
    {
        var assembly = ExistingAssembly;
        var project = Project("app/app.scsproj", Hint(assembly));

        var model = ProjectModel.Load(_root);

        Assert.Contains(assembly, model.ReachableAssemblies(project), StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void AProjectReferenceIsFollowedTransitively()
    {
        var assembly = ExistingAssembly;
        Project("lib/lib.scsproj", Hint(assembly));
        var app = Project("app/app.scsproj", """<ProjectReference Include="../lib/lib.scsproj" />""");

        var model = ProjectModel.Load(_root);

        Assert.Contains(assembly, model.ReachableAssemblies(app), StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void ProjectOfFindsTheNearestProjectFile()
    {
        var project = Project("app/app.scsproj");
        var document = Write("app/src/deep/use.scs", "func main() { }");

        var model = ProjectModel.Load(_root);

        Assert.Equal(Path.GetFullPath(project), model.ProjectOf(document));
    }

    [Fact]
    public void ADocumentOutsideAProjectHasNoProject()
    {
        Project("app/app.scsproj");
        var document = Write("elsewhere/use.scs", "func main() { }");

        var model = ProjectModel.Load(_root);

        Assert.Null(model.ProjectOf(document));
    }

    // A nested project owns its own sources; the project above it must not claim them.
    [Fact]
    public void ProjectOfPrefersTheNestedProject()
    {
        Project("app/app.scsproj");
        var inner = Project("app/sub/inner.scsproj");
        var document = Write("app/sub/src/use.scs", "func main() { }");

        var model = ProjectModel.Load(_root);

        Assert.Equal(Path.GetFullPath(inner), model.ProjectOf(document));
    }

    // Windows does not distinguish the casings, so a path in another one still names the same document. A missed
    // match means its libraries silently disappear; the class compares its project keys the same way.
    [Fact]
    public void ProjectOfUsesPlatformPathCasing()
    {
        var project = Project("app/app.scsproj");
        var document = Write("app/src/use.scs", "func main() { }");

        var model = ProjectModel.Load(_root);

        Assert.Equal(OperatingSystem.IsWindows() ? Path.GetFullPath(project) : null, model.ProjectOf(document.ToUpperInvariant()));
    }

    [Fact]
    public void LoadOfAFolderThatDoesNotExistIsEmpty()
    {
        var model = ProjectModel.Load(Path.Combine(_root, "missing"));

        Assert.Empty(model.Projects);
    }

    // A DLL that was never built cannot be offered to the editor, so the entry is dropped rather than kept.
    [Fact]
    public void AReferenceWithAMissingHintPathAddsNoAssembly()
    {
        var project = Project("app/app.scsproj", Hint(Path.Combine(_root, "lib", "not-built.dll")));

        var model = ProjectModel.Load(_root);

        Assert.Empty(model.ReachableAssemblies(project));
    }

    // Without a hint path there is no file to read, and the project does not get an assembly of its own.
    [Fact]
    public void AReferenceWithoutAHintPathAddsNoAssembly()
    {
        var project = Project("app/app.scsproj", """<Reference Include="Library" />""");

        var model = ProjectModel.Load(_root);

        Assert.Empty(model.ReachableAssemblies(project));
    }

    [Fact]
    public void ReachableAssembliesOfAProjectThatWasNotLoadedIsEmpty()
    {
        Project("app/app.scsproj");

        var model = ProjectModel.Load(_root);

        Assert.Empty(model.ReachableAssemblies(Path.Combine(_root, "elsewhere", "elsewhere.scsproj")));
    }

    // Two projects that reference each other are a mistake in the project files, but the walk must still end.
    [Fact]
    public void ReachableAssembliesEndWhenProjectsReferenceEachOther()
    {
        var assembly = ExistingAssembly;
        Project("a/a.scsproj", Hint(assembly) + """<ProjectReference Include="../b/b.scsproj" />""");
        Project("b/b.scsproj", Hint(assembly) + """<ProjectReference Include="../a/a.scsproj" />""");
        var a = Path.Combine(_root, "a", "a.scsproj");

        var model = ProjectModel.Load(_root);

        Assert.Contains(assembly, model.ReachableAssemblies(a), StringComparer.OrdinalIgnoreCase);
    }

    // The folders a document's project opens sources from: its own, and those of the projects it references,
    // transitively. A reference to a folder that is not there contributes nothing.
    [Fact]
    public void ProjectDirectoriesReachReferencedProjects()
    {
        Project("app/app.scsproj", """<ProjectReference Include="../lib/lib.scsproj" />""");
        Project("lib/lib.scsproj", """<ProjectReference Include="../core/core.scsproj" />""");
        Project("core/core.scsproj");
        var app = Path.Combine(_root, "app", "app.scsproj");

        var directories = ProjectModel.ProjectDirectories(app).ToList();

        Assert.Equal(
            [Path.Combine(_root, "app"), Path.Combine(_root, "lib"), Path.Combine(_root, "core")],
            directories,
            StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void ProjectDirectoriesSkipAReferenceThatDoesNotExist()
    {
        Project("app/app.scsproj", """<ProjectReference Include="../gone/gone.scsproj" />""");
        var app = Path.Combine(_root, "app", "app.scsproj");

        var directories = ProjectModel.ProjectDirectories(app).ToList();

        Assert.Equal([Path.Combine(_root, "app")], directories, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void ProjectDirectoriesEndWhenProjectsReferenceEachOther()
    {
        Project("a/a.scsproj", """<ProjectReference Include="../b/b.scsproj" />""");
        Project("b/b.scsproj", """<ProjectReference Include="../a/a.scsproj" />""");
        var a = Path.Combine(_root, "a", "a.scsproj");

        var directories = ProjectModel.ProjectDirectories(a).ToList();

        Assert.Equal(
            [Path.Combine(_root, "a"), Path.Combine(_root, "b")],
            directories,
            StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void ProjectsInsideBinOrObjAreSkipped()
    {
        Project("app/app.scsproj");
        var stale = Project("app/obj/Debug/stale.csproj");

        var model = ProjectModel.Load(_root);

        Assert.DoesNotContain(Path.GetFullPath(stale), model.Projects.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.NotEmpty(model.Projects);
    }

    [Fact]
    public void FindProjectDirectoryFindsTheFolderOfTheDocument()
    {
        var project = Project("app/src/app.scsproj");
        var document = Write("app/src/nested/use.scs", "func main() { }");

        Assert.Equal(Path.GetDirectoryName(project), ProjectModel.FindProjectDirectory(document));
    }

    // A document outside any project falls back to its own folder, which is what the workspace reads documents from.
    [Fact]
    public void FindProjectDirectoryOfALooseDocumentIsNull()
    {
        var document = Write("loose/use.scs", "func main() { }");

        Assert.Null(ProjectModel.FindProjectDirectory(document));
    }

    // Only the analyzers a project lists run as analyzers; a library that is merely referenced cannot add diagnostics.
    [Fact]
    public void ASocordiaAnalyzerItemIsReachableAsAnAnalyzer()
    {
        var analyzer = ExistingAssembly;
        var app = Project("app/app.scsproj", $"""<SocordiaAnalyzer Include="{analyzer}" />""");

        var model = ProjectModel.Load(_root);

        Assert.Contains(analyzer, model.ReachableAnalyzers(app), StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void APackageAnalyzerIsReachableAsAnAnalyzer()
    {
        var nugetRoot = Path.Combine(_root, "nuget");
        var analyzer = Path.Combine(nugetRoot, "myanalyzer", "1.0.0", "analyzers", "socordia", "MyAnalyzer.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(analyzer)!);
        File.WriteAllBytes(analyzer, []);
        var app = Project("app/app.scsproj", """<PackageReference Include="MyAnalyzer" Version="1.0.0" />""");

        var model = ProjectModel.Load(_root, nugetRoot);

        Assert.Contains(analyzer, model.ReachableAnalyzers(app), StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain(analyzer, model.ReachableAssemblies(app), StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void RestoredTargetUsesCompileAndTransitiveAnalyzerAssetsInsteadOfCacheGuesses()
    {
        var direct = Write("packages/direct/1.0.0/ref/net11.0/Direct.dll", "");
        var wrongTfm = Write("packages/direct/1.0.0/ref/net10.0/Wrong.dll", "");
        var runtime = Write("packages/direct/1.0.0/lib/net11.0/Runtime.dll", "");
        var transitive = Write("packages/dependency/2.0.0/lib/net11.0/Dependency.dll", "");
        var analyzer = Write("packages/dependency/2.0.0/analyzers/socordia/Rules.dll", "");
        var project = Project("app/app.scsproj", """<PackageReference Include="Direct" Version="1.0.0" />""");
        var packages = System.Text.Json.JsonSerializer.Serialize(Path.Combine(_root, "packages") + Path.DirectorySeparatorChar);
        Write("app/obj/project.assets.json", $$"""
            {
              "targets": {
                "net10.0": { "Direct/1.0.0": { "compile": { "ref/net10.0/Wrong.dll": {} } } },
                "net11.0": {
                  "Direct/1.0.0": {
                    "compile": { "ref/net11.0/Direct.dll": {}, "ref/net11.0/_._": {} },
                    "runtime": { "lib/net11.0/Runtime.dll": {} }
                  },
                  "Dependency/2.0.0": { "compile": { "lib/net11.0/Dependency.dll": {} } }
                }
              },
              "libraries": {
                "Direct/1.0.0": { "type": "package", "path": "direct/1.0.0" },
                "Dependency/2.0.0": {
                  "type": "package", "path": "dependency/2.0.0", "files": ["analyzers/socordia/Rules.dll"]
                }
              },
              "packageFolders": { {{packages}}: {} }
            }
            """);

        var model = ProjectModel.Load(_root);
        var assemblies = model.ReachableAssemblies(project).ToArray();
        Assert.Equal(new[] { direct, transitive }.Order(), assemblies.Order());
        Assert.DoesNotContain(wrongTfm, assemblies);
        Assert.DoesNotContain(runtime, assemblies);
        Assert.Equal(analyzer, Assert.Single(model.ReachableAnalyzers(project)));
    }

    [Fact]
    public void InvalidAssetsFallBackToThePackagesAvailableInTheCache()
    {
        var dll = Write("packages/example/1.0.0/lib/net11.0/Example.dll", "");
        Write("packages/example/1.0.0/lib/net9.0/Wrong.dll", "");
        var project = Project("app/app.scsproj", """<PackageReference Include="Example" Version="1.0.0" />""");
        Write("app/obj/project.assets.json", "{");

        Assert.Equal(dll, Assert.Single(ProjectModel.Load(_root, Path.Combine(_root, "packages")).ReachableAssemblies(project)));
    }

    [Fact]
    public void AReferencedLibraryIsNotAnAnalyzer()
    {
        var assembly = ExistingAssembly;
        var app = Project("app/app.scsproj", Hint(assembly));

        var model = ProjectModel.Load(_root);

        Assert.DoesNotContain(assembly, model.ReachableAnalyzers(app), StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void AnAnalyzerOfAReferencedProjectIsReachableTransitively()
    {
        var analyzer = ExistingAssembly;
        Project("lib/lib.scsproj", $"""<SocordiaAnalyzer Include="{analyzer}" />""");
        var app = Project("app/app.scsproj", """<ProjectReference Include="../lib/lib.scsproj" />""");

        var model = ProjectModel.Load(_root);

        Assert.Contains(analyzer, model.ReachableAnalyzers(app), StringComparer.OrdinalIgnoreCase);
    }
}