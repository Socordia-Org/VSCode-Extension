using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Analysis;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// SOC046: a feature needing a newer language version than SocordiaLangVersion allows is reported.
public class LanguageVersionTests
{
    private static IReadOnlyList<Finding> Run(string text, string? version)
    {
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(@"C:\project\main.scs", text);
        var options = version is null
            ? new Dictionary<string, string>()
            : new Dictionary<string, string> { [LanguageVersionAnalyzer.OptionKey] = version };
        var context = new AnalysisContext(unit, _ => [], options: options);
        new LanguageVersionAnalyzer().Analyze(context);

        return context.Findings;
    }

    [Fact]
    public void YieldBeyondTheSelectedVersion_IsReportedWithItsMinimumVersion()
    {
        var findings = Run(
            "func numbers() -> IEnumerable<i32> {\n    yield return 1;\n}\n", "1");

        var finding = Assert.Single(findings);
        Assert.Equal("SOC046", finding.Descriptor.Id);
        Assert.Equal("3", finding.Data);
    }

    [Fact]
    public void NoProjectVersion_ReportsNothing()
    {
        var findings = Run("func numbers() -> IEnumerable<i32> {\n    yield return 1;\n}\n", null);

        Assert.Empty(findings);
    }

    [Fact]
    public void VersionThatAllowsTheFeature_ReportsNothing()
    {
        var findings = Run("func numbers() -> IEnumerable<i32> {\n    yield return 1;\n}\n", "3");

        Assert.Empty(findings);
    }

    [Fact]
    public void SetLanguageVersion_ReplacesAnExistingProperty()
    {
        var project = "<Project>\n  <PropertyGroup>\n    <SocordiaLangVersion>1</SocordiaLangVersion>\n  </PropertyGroup>\n</Project>";

        Assert.Equal(
            "<Project>\n  <PropertyGroup>\n    <SocordiaLangVersion>3</SocordiaLangVersion>\n  </PropertyGroup>\n</Project>",
            ProjectFileWriter.SetLanguageVersion(project, "3"));
    }

    [Fact]
    public void SetLanguageVersion_AddsThePropertyToTheFirstPropertyGroup()
    {
        var project = "<Project>\n  <PropertyGroup>\n    <TargetFramework>net11.0</TargetFramework>\n  </PropertyGroup>\n</Project>";

        var written = ProjectFileWriter.SetLanguageVersion(project, "3");

        Assert.Contains("<PropertyGroup>\n    <SocordiaLangVersion>3</SocordiaLangVersion>\n    <TargetFramework>", written, StringComparison.Ordinal);
    }
}
