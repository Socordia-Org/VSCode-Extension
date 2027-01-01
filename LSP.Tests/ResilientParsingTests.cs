using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

public class ResilientParsingTests
{
    private const string Path = @"C:\project\main.scs";

    private static CompilationUnit Parse(string text, params string[] libraries) =>
        new DocumentParser(new BufferManager(), _ => libraries).Parse(Path, text);

    private static bool DeclaresMain(CompilationUnit unit) =>
        unit.Declarations.Children.OfType<FunctionDefinition>().Any(f => f.Signature.Name.Name == "main");

    [Theory]
    [InlineData("mixin V<..T> for interface { }")]
    [InlineData("mixin V<1> for interface { func f(); }")]
    [InlineData("mixin V< for class { func f() { } }")]
    public void BrokenFile_IsStillAnalyzed(string broken)
    {
        var unit = Parse(broken + "\nfunc main() { }");

        Assert.True(DeclaresMain(unit));
        Assert.NotEmpty(unit.Messages);
    }

    [Fact]
    public void LibrarySourceTheServerCanNotRead_IsSkippedAlone()
    {
        var unit = Parse("public struct Point includes Shout { }\nfunc main() { }",
            "public mixin Future<..T> for class { }",
            "public mixin Shout { implement SELF { func Shout() -> string { return \"hi\"; } } }");

        Assert.Empty(unit.Messages);
        Assert.True(DeclaresMain(unit));
    }

    [Fact]
    public void HungFile_IsRememberedAcrossRestarts()
    {
        var store = System.IO.Path.GetTempFileName();
        try
        {
            new HungFiles(store).Add("func main() { }");

            Assert.True(new HungFiles(store).Contains("func main() { }"));
            Assert.False(new HungFiles(store).Contains("func other() { }"));
        }
        finally
        {
            File.Delete(store);
        }
    }

    [Fact]
    public void Watchdog_RecordsTheFileBeforeItEndsTheProcess()
    {
        var store = System.IO.Path.GetTempFileName();
        try
        {
            var hungFiles = new HungFiles(store);
            using var ended = new ManualResetEventSlim();
            var recorded = false;

            using var watchdog = new ParseWatchdog(hungFiles, TimeSpan.FromMilliseconds(20), () =>
            {
                recorded = hungFiles.Contains("stuck");
                ended.Set();
            }).Watch("stuck");

            Assert.True(ended.Wait(TimeSpan.FromSeconds(10)));
            Assert.True(recorded);
        }
        finally
        {
            File.Delete(store);
        }
    }

    [Theory]
    [InlineData("99.0.0", true)]
    [InlineData("0.0.1", false)]
    public void NewerSdk_IsWarnedAbout(string version, bool warns)
    {
        var warning = CompilerInfo.NewerSdkWarning($"<Project Sdk=\"Socordia.Sdk/{version}\" />");

        Assert.Equal(warns, warning is not null);
    }
}
