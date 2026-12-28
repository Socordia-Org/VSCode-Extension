using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

public class SolutionTreeTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "socordia-solution-" + Guid.NewGuid().ToString("N"));

    public SolutionTreeTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    // A project inside a solution folder is nested in that folder, and the folder is a root of the tree.
    [Fact]
    public void Read_NestsAProjectInItsSolutionFolderInASln()
    {
        var solution = Path.Combine(_root, "App.sln");
        File.WriteAllText(solution, """
            Microsoft Visual Studio Solution File, Format Version 12.00
            Project("{2150E333-8FDC-42A3-9474-1A3956D46DE8}") = "libs", "libs", "{F0000000-0000-0000-0000-000000000001}"
            EndProject
            Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "Core", "src\Core.scsproj", "{F0000000-0000-0000-0000-000000000002}"
            EndProject
            Global
                GlobalSection(NestedProjects) = preSolution
                    {F0000000-0000-0000-0000-000000000002} = {F0000000-0000-0000-0000-000000000001}
                EndGlobalSection
            EndGlobal
            """);

        var tree = SolutionTree.Read(solution);

        var folder = Assert.Single(tree);
        Assert.Equal("libs", folder.Label);
        Assert.Equal("solutionFolder", folder.Kind);
        var project = Assert.Single(folder.Children);
        Assert.Equal("Core", project.Label);
        Assert.Equal("project", project.Kind);
        Assert.Equal(Path.Combine(_root, "src", "Core.scsproj"), project.Path);
    }

    // A project of a solution shows its references below it, grouped by their kind.
    [Fact]
    public void Read_AttachesTheReferencesOfAProjectToItsNode()
    {
        File.WriteAllText(Path.Combine(_root, "Core.scsproj"), "<Project />");
        var solution = Path.Combine(_root, "App.slnx");
        File.WriteAllText(solution, """
            <Solution>
              <Project Path="App.scsproj" />
            </Solution>
            """);
        File.WriteAllText(Path.Combine(_root, "App.scsproj"), """
            <Project>
              <ItemGroup>
                <PackageReference Include="Newtonsoft.Json" Version="13.0.3" />
              </ItemGroup>
            </Project>
            """);

        var tree = SolutionTree.Read(solution);

        var project = Assert.Single(tree);
        var group = Assert.Single(project.Children);
        Assert.Equal("Packages", group.Label);
        Assert.Equal("Newtonsoft.Json 13.0.3", Assert.Single(group.Children).Label);
    }

    // The references of a project are grouped by their kind, so packages, projects and assemblies each form a group.
    [Fact]
    public void ReferencesOf_GroupsPackagesProjectsAndAssemblies()
    {
        var project = Path.Combine(_root, "App.scsproj");
        File.WriteAllText(project, """
            <Project>
              <ItemGroup>
                <PackageReference Include="Newtonsoft.Json" Version="13.0.3" />
                <ProjectReference Include="..\Core\Core.scsproj" />
                <Reference Include="System.Net.Http, Version=4.0.0.0" />
              </ItemGroup>
            </Project>
            """);

        var groups = SolutionTree.ReferencesOf(project);

        Assert.Equal(["Packages", "Projects", "Assemblies"], groups.Select(group => group.Label));
        Assert.Equal("Newtonsoft.Json 13.0.3", Assert.Single(groups[0].Children).Label);
        Assert.Equal("Core", Assert.Single(groups[1].Children).Label);
        Assert.Equal("System.Net.Http", Assert.Single(groups[2].Children).Label);
    }

    // A solution lists any MSBuild project, so a C# project shows its references like a Socordia one does.
    [Fact]
    public void Read_ListsAPlainCSharpProjectWithItsReferences()
    {
        File.WriteAllText(Path.Combine(_root, "Lib.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <PackageReference Include="Newtonsoft.Json" Version="13.0.3" />
              </ItemGroup>
            </Project>
            """);
        var solution = Path.Combine(_root, "App.slnx");
        File.WriteAllText(solution, """
            <Solution>
              <Project Path="Lib.csproj" />
            </Solution>
            """);

        var tree = SolutionTree.Read(solution);

        var project = Assert.Single(tree);
        Assert.Equal("Lib", project.Label);
        Assert.Equal("project", project.Kind);
        Assert.Equal("Packages", Assert.Single(project.Children).Label);
    }

    // A `.slnx` keeps its projects and folders in XML, and a folder's name is the path without its slashes.
    [Fact]
    public void Read_ReadsFoldersAndProjectsOfASlnx()
    {
        var solution = Path.Combine(_root, "App.slnx");
        File.WriteAllText(solution, """
            <Solution>
              <Folder Name="/libs/">
                <Project Path="src/Core.scsproj" />
              </Folder>
              <Project Path="App.scsproj" />
            </Solution>
            """);

        var tree = SolutionTree.Read(solution);

        Assert.Equal(2, tree.Count);
        var folder = Assert.Single(tree, node => node.Kind == "solutionFolder");
        Assert.Equal("libs", folder.Label);
        Assert.Equal("Core", Assert.Single(folder.Children).Label);
        Assert.Contains(tree, node => node.Kind == "project" && node.Label == "App");
    }

    // A project that is in no solution is a project node just like one of a solution, with its references below it.
    [Fact]
    public void Project_ShowsASingleProjectWithItsReferences()
    {
        var project = Path.Combine(_root, "App.scsproj");
        File.WriteAllText(project, """
            <Project>
              <ItemGroup>
                <PackageReference Include="Newtonsoft.Json" Version="13.0.3" />
              </ItemGroup>
            </Project>
            """);

        var tree = SolutionTree.Project(project);

        var node = Assert.Single(tree);
        Assert.Equal("App", node.Label);
        Assert.Equal("project", node.Kind);
        Assert.Equal(project, node.Path);
        Assert.Equal("Packages", Assert.Single(node.Children).Label);
    }

    // A folder without a solution shows the project it holds, so a single project is outlined like one of a solution.
    [Fact]
    public async Task Handle_ShowsTheSingleProjectOfAFolderWithoutASolution()
    {
        File.WriteAllText(Path.Combine(_root, "App.scsproj"), "<Project />");
        var document = Path.Combine(_root, "Program.scs");
        File.WriteAllText(document, "");

        var result = await new SolutionTreeHandler().Handle(new SolutionTreeParams(document), CancellationToken.None);

        Assert.Null(result.Solution);
        var node = Assert.Single(result.Nodes);
        Assert.Equal("App", node.Label);
        Assert.Equal("project", node.Kind);
        Assert.Equal(Path.Combine(_root, "App.scsproj"), node.Path);
    }

    // A folder that holds several projects without a solution shows the one the document belongs to, which names itself
    // when the document is a project file.
    [Fact]
    public async Task Handle_ShowsTheProjectFileThatWasAskedForAmongSeveralProjects()
    {
        File.WriteAllText(Path.Combine(_root, "App.scsproj"), "<Project />");
        var asked = Path.Combine(_root, "Lib.scsproj");
        File.WriteAllText(asked, "<Project />");

        var result = await new SolutionTreeHandler().Handle(new SolutionTreeParams(asked), CancellationToken.None);

        Assert.Null(result.Solution);
        Assert.Equal("Lib", Assert.Single(result.Nodes).Label);
    }

    // A solution is the outline when the folder has one, even for a project the solution does not list.
    [Fact]
    public async Task Handle_PrefersTheSolutionOverASingleProject()
    {
        File.WriteAllText(Path.Combine(_root, "App.scsproj"), "<Project />");
        var solution = Path.Combine(_root, "App.slnx");
        File.WriteAllText(solution, """
            <Solution>
              <Project Path="App.scsproj" />
            </Solution>
            """);
        var document = Path.Combine(_root, "Unlisted.scs");
        File.WriteAllText(document, "");

        var result = await new SolutionTreeHandler().Handle(new SolutionTreeParams(document), CancellationToken.None);

        Assert.Equal(solution, result.Solution);
        Assert.Equal("App", Assert.Single(result.Nodes).Label);
    }

    // A document in a folder without a solution and without a project leaves the outline empty.
    [Fact]
    public async Task Handle_AnswersWithNoNodesWhenTheDocumentBelongsToNoProject()
    {
        var document = Path.Combine(_root, "Loose.scs");
        File.WriteAllText(document, "");

        var result = await new SolutionTreeHandler().Handle(new SolutionTreeParams(document), CancellationToken.None);

        Assert.Null(result.Solution);
        Assert.Empty(result.Nodes);
    }
}
