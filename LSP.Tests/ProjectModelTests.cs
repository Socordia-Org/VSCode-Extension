using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// Which libraries a document can use decides what the editor offers and which mixins and macros it finds. The model
// reads that from the project files: a `Reference` with a hint path, the projects a project references, and the
// folder a document belongs to.
public sealed class ProjectModelTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "lsp_project_" + Guid.NewGuid().ToString("N"));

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
        var path = Path.Combine(_root, relativePath);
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
        var app = Project("app/app.scsproj", """<ProjectReference Include="..\lib\lib.scsproj" />""");

        var model = ProjectModel.Load(_root);

        Assert.Contains(assembly, model.ReachableAssemblies(app), StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void ProjectOfFindsTheNearestProjectFile()
    {
        var project = Project("app/app.scsproj");
        var document = Write(@"app\src\deep\use.scs", "func main() { }");

        var model = ProjectModel.Load(_root);

        Assert.Equal(Path.GetFullPath(project), model.ProjectOf(document));
    }

    [Fact]
    public void ADocumentOutsideAProjectHasNoProject()
    {
        Project("app/app.scsproj");
        var document = Write(@"elsewhere\use.scs", "func main() { }");

        var model = ProjectModel.Load(_root);

        Assert.Null(model.ProjectOf(document));
    }

    [Fact]
    public void ProjectsInsideBinOrObjAreSkipped()
    {
        Project(@"app\app.scsproj");
        var stale = Project(@"app\obj\Debug\stale.csproj");

        var model = ProjectModel.Load(_root);

        Assert.DoesNotContain(Path.GetFullPath(stale), model.Projects.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.NotEmpty(model.Projects);
    }

    [Fact]
    public void FindProjectDirectoryFindsTheFolderOfTheDocument()
    {
        var project = Project(@"app\src\app.scsproj");
        var document = Write(@"app\src\nested\use.scs", "func main() { }");

        Assert.Equal(Path.GetDirectoryName(project), ProjectModel.FindProjectDirectory(document));
    }

    // A document outside any project falls back to its own folder, which is what the workspace reads documents from.
    [Fact]
    public void FindProjectDirectoryOfALooseDocumentIsNull()
    {
        var document = Write(@"loose\use.scs", "func main() { }");

        Assert.Null(ProjectModel.FindProjectDirectory(document));
    }
}
