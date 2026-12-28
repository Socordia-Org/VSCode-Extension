using Socordia.LSP.Testing;
using Xunit;

namespace Socordia.LSP.Tests;

public class MSTestRunnerTests
{
    [Fact]
    public void BuildArguments_RunsDotnetTestWithMSTestFilter()
    {
        var arguments = MSTestRunner.BuildArguments(@"C:\project\Tests.scsproj", "MathTests.Adds");

        Assert.Equal(
            ["test", @"C:\project\Tests.scsproj", "--filter", "FullyQualifiedName~MathTests.Adds", "--verbosity", "minimal"],
            arguments);
    }

    // Running all tests of a project passes no filter, so every test of the project is selected.
    [Fact]
    public void BuildArguments_WithoutFilter_RunsEveryTestOfTheProject()
    {
        var arguments = MSTestRunner.BuildArguments(@"C:\project\Tests.scsproj", null);

        Assert.Equal(["test", @"C:\project\Tests.scsproj", "--verbosity", "minimal"], arguments);
    }

    [Fact]
    public async Task RunAsync_WithoutProject_ReportsMissingProject()
    {
        var directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"socordia_lsp_{Guid.NewGuid():N}")).FullName;
        var document = Path.Combine(directory, "tests.scs");

        try
        {
            File.WriteAllText(document, "@TestClass\nclass Tests { }");

            var outcome = await MSTestRunner.RunAsync(document, "Tests");

            Assert.False(outcome.Success);
            Assert.Contains("project file", outcome.Message);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
