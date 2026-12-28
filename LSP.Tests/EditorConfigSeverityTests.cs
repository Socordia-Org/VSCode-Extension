using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.Formatting;
using Socordia.CodeAnalysis.Parsing;
using Socordia.CodeAnalysis.AST;
using Socordia.LSP.Analysis;
using Socordia.LSP.Configuration;
using Xunit;

namespace Socordia.LSP.Tests;

// The severity of a rule in a file follows the .editorconfig: the rule's own key first, then its category, then the
// global key, then the default of the rule. Silent keeps a finding out of the problems but not out of its fixes.
public class EditorConfigSeverityTests
{
    private const string FilePath = @"C:\project\main.scs";

    private static readonly DiagnosticDescriptor Rule =
        new("SOC010", "Sample rule", MessageSeverity.Warning, "Style");

    private static DiagnosticSeverityResolver ResolverWith(params (string Key, string Value)[] options) =>
        new(new FakeOptions(options));

    [Fact]
    public void RuleKey_WinsOverCategoryAndGlobal()
    {
        var resolver = ResolverWith(
            ("socordia_diagnostic.SOC010.severity", "error"),
            ("socordia_analyzer_diagnostic.category-Style.severity", "silent"),
            ("socordia_analyzer_diagnostic.severity", "none"));

        Assert.Equal(ConfiguredSeverity.Error, resolver.Resolve(Rule, FilePath));
    }

    [Fact]
    public void CategoryKey_WinsOverGlobal()
    {
        var resolver = ResolverWith(
            ("socordia_analyzer_diagnostic.category-Style.severity", "suggestion"),
            ("socordia_analyzer_diagnostic.severity", "none"));

        Assert.Equal(ConfiguredSeverity.Suggestion, resolver.Resolve(Rule, FilePath));
    }

    [Fact]
    public void GlobalKey_WinsOverDefault()
    {
        var resolver = ResolverWith(("socordia_analyzer_diagnostic.severity", "error"));

        Assert.Equal(ConfiguredSeverity.Error, resolver.Resolve(Rule, FilePath));
    }

    [Fact]
    public void NoKey_FallsBackToTheDescriptorDefault()
    {
        var resolver = ResolverWith();

        Assert.Equal(ConfiguredSeverity.Warning, resolver.Resolve(Rule, FilePath));
    }

    // An unknown value is skipped rather than rejected, so the next key in the chain still applies.
    [Fact]
    public void InvalidRuleValue_FallsThroughToCategory()
    {
        var resolver = ResolverWith(
            ("socordia_diagnostic.SOC010.severity", "loud"),
            ("socordia_analyzer_diagnostic.category-Style.severity", "silent"));

        Assert.Equal(ConfiguredSeverity.Silent, resolver.Resolve(Rule, FilePath));
    }

    [Fact]
    public void KeysAndValues_AreCaseInsensitive()
    {
        var resolver = ResolverWith(("SOCORDIA_DIAGNOSTIC.soc010.SEVERITY", " Silent "));

        Assert.Equal(ConfiguredSeverity.Silent, resolver.Resolve(Rule, FilePath));
    }

    // Missing doc comments are off unless an .editorconfig asks for them.
    [Fact]
    public void MissingDocComment_DefaultsToNone()
    {
        var resolver = ResolverWith();

        Assert.Equal(ConfiguredSeverity.None, resolver.Resolve(MissingDocCommentAnalyzer.Descriptor, FilePath));
    }

    [Fact]
    public void MissingDocComment_CanBeSwitchedOnByEditorConfig()
    {
        var resolver = ResolverWith(("socordia_diagnostic.SOC007.severity", "warning"));

        Assert.Equal(ConfiguredSeverity.Warning, resolver.Resolve(MissingDocCommentAnalyzer.Descriptor, FilePath));
    }

    [Fact]
    public void Silent_IsNotPublished_ButNone_IsNotPublishedEither()
    {
        Assert.Null(SeverityMap.Of(ConfiguredSeverity.Silent));
        Assert.Null(SeverityMap.Of(ConfiguredSeverity.None));
    }

    [Theory]
    [InlineData(ConfiguredSeverity.Suggestion, DiagnosticSeverity.Hint)]
    [InlineData(ConfiguredSeverity.Warning, DiagnosticSeverity.Warning)]
    [InlineData(ConfiguredSeverity.Error, DiagnosticSeverity.Error)]
    public void VisibleLevels_MapToTheLspSeverity(ConfiguredSeverity level, DiagnosticSeverity expected)
    {
        Assert.Equal(expected, SeverityMap.Of(level));
    }

    // The provider caches the settings of a file. Without an invalidation a changed .editorconfig would be ignored.
    [Fact]
    public void Provider_CachesUntilInvalidated()
    {
        var reader = new CountingReader();
        var provider = new EditorConfigOptionsProvider(reader);

        provider.GetOptions(FilePath);
        provider.GetOptions(FilePath);
        Assert.Equal(1, reader.Reads);

        provider.Invalidate();
        provider.GetOptions(FilePath);

        Assert.Equal(2, reader.Reads);
        Assert.Equal(1, reader.Resets);
    }

    // Real file on disk: the library reads the .editorconfig, and after a change plus an invalidation the new value wins.
    [Fact]
    public void EditorConfigOnDisk_IsReadAgainAfterInvalidation()
    {
        var directory = Path.Combine(Path.GetTempPath(), "socordia-editorconfig-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        try
        {
            var source = Path.Combine(directory, "main.scs");
            var config = Path.Combine(directory, ".editorconfig");
            File.WriteAllText(source, "");
            File.WriteAllText(config, "root = true\n[*.scs]\nsocordia_analyzer_diagnostic.severity = none\n");

            var provider = new EditorConfigOptionsProvider(new EditorConfigReader());
            var resolver = new DiagnosticSeverityResolver(provider);

            Assert.Equal(ConfiguredSeverity.None, resolver.Resolve(Rule, source));

            File.WriteAllText(config, "root = true\n[*.scs]\nsocordia_analyzer_diagnostic.severity = error\n");
            provider.Invalidate();

            Assert.Equal(ConfiguredSeverity.Error, resolver.Resolve(Rule, source));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    // The example .editorconfig documents every diagnostic and formatting option. A new one must be added there, so
    // these checks fail when it is missing, and the example keeps the defaults of the code.
    [Fact]
    public void ExampleEditorConfig_ListsEveryDiagnostic_WithItsDefault()
    {
        var example = ReadExample();

        var registry = new AnalyzerRegistry();
        foreach (var analyzer in registry.Analyzers)
        {
            foreach (var descriptor in analyzer.SupportedDiagnostics)
            {
                var key = $"socordia_diagnostic.{descriptor.Id}.severity";
                Assert.True(example.ContainsKey(key), $"{key} fehlt in Source/docs/example.editorconfig");
                Assert.Equal(
                    DiagnosticSeverityResolver.DefaultOf(descriptor).ToString().ToLowerInvariant(),
                    NormalizeSeverity(example[key]));
            }
        }
    }

    [Fact]
    public void ExampleEditorConfig_ListsEveryFormattingOption_WithItsDefault()
    {
        var example = ReadExample();
        var defaults = EditorFormattingOptions.Default;

        Assert.Equal("space", example["indent_style"]);
        Assert.Equal(defaults.IndentUnit.Length.ToString(), example["indent_size"]);
        Assert.Equal(defaults.IndentUnit.Length.ToString(), example["tab_width"]);
        Assert.Equal("lf", example["end_of_line"]);
        Assert.Equal(defaults.TrimTrailingWhitespace.ToString().ToLowerInvariant(), example["trim_trailing_whitespace"]);
        Assert.Equal(defaults.InsertFinalNewline.ToString().ToLowerInvariant(), example["insert_final_newline"]);
        Assert.Equal("none", example[EditorFormattingOptions.BraceKey]);
        Assert.Equal(defaults.SpaceAroundOperators.ToString().ToLowerInvariant(), example[EditorFormattingOptions.OperatorSpaceKey]);
    }

    // Every formatting key of the options must be in the example, so a new option cannot be added without its entry.
    [Fact]
    public void ExampleEditorConfig_ListsEveryFormattingKey()
    {
        var example = ReadExample();

        string[] keys =
        [
            "indent_style", "indent_size", "tab_width", "end_of_line", "trim_trailing_whitespace",
            "insert_final_newline", EditorFormattingOptions.BraceKey, EditorFormattingOptions.OperatorSpaceKey,
            EditorFormattingOptions.MaxEmptyLinesKey, EditorFormattingOptions.SpaceAfterCommaKey,
            EditorFormattingOptions.SpaceInsideParensKey, EditorFormattingOptions.SpaceAfterKeywordKey,
            EditorFormattingOptions.SpaceBeforeCallParenKey, EditorFormattingOptions.CollapseSpacesKey,
            EditorFormattingOptions.BlankLineBetweenDeclarationsKey, EditorFormattingOptions.BlankLineAfterBlockHeaderKey,
            EditorFormattingOptions.SingleLineBlocksKey, EditorFormattingOptions.IndentCaseLabelsKey,
            EditorFormattingOptions.SpaceAroundColonKey, EditorFormattingOptions.MaxLineLengthKey,
            EditorFormattingOptions.AlignAssignmentsKey, EditorFormattingOptions.SortImportsOnSaveKey
        ];

        foreach (var key in keys)
            Assert.True(example.ContainsKey(key), $"{key} fehlt in Source/docs/example.editorconfig");
    }

    private static string NormalizeSeverity(string value) => value.Trim().ToLowerInvariant();

    // Reads the key/value lines of the example, skipping comments, blank lines and section headers.
    private static Dictionary<string, string> ReadExample()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "Source", "docs")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        var path = Path.Combine(directory.FullName, "Source", "docs", "example.editorconfig");

        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith('[') || !line.Contains('='))
                continue;

            var separator = line.IndexOf('=');
            values[line[..separator].Trim()] = line[(separator + 1)..].Trim();
        }

        return values;
    }

    [Fact]
    public void ProjectProvidersDoNotLeakToUnrelatedOrRefreshedProjects()
    {
        var registry = new AnalyzerRegistry();
        var runner = new AnalysisRunner(registry, ResolverWith());
        var unit = CompilationUnit.FromText(FilePath, "func main() { }");
        var providerAssembly = typeof(ProjectTestProvider).Assembly.Location;

        Assert.Contains(runner.Run(unit, FilePath, _ => [], [providerAssembly]),
            finding => finding.Finding.Descriptor.Id == ProjectTestProvider.Id);
        Assert.Single(registry.FixesFor(ProjectTestProvider.Id, [providerAssembly]));
        Assert.DoesNotContain(runner.Run(unit, FilePath, _ => [], []),
            finding => finding.Finding.Descriptor.Id == ProjectTestProvider.Id);
        Assert.Empty(registry.FixesFor(ProjectTestProvider.Id, []));
    }

    public sealed class ProjectTestProvider : IDiagnosticAnalyzer, ICodeFixProvider
    {
        public const string Id = "SCOPE001";
        private static readonly DiagnosticDescriptor Descriptor = new(Id, "Scope test", MessageSeverity.Warning);

        public IReadOnlyList<DiagnosticDescriptor> SupportedDiagnostics => [Descriptor];
        public IReadOnlyList<string> FixableDiagnosticIds => [Id];
        public void Analyze(AnalysisContext context) => context.Report(Descriptor, "Project analyzer ran", (0, 1));
        public IEnumerable<CodeFix> Fix(Finding finding, string documentText) => [];
    }

    private sealed class FakeOptions(params (string Key, string Value)[] options) : IEditorConfigOptionsProvider
    {
        private readonly Dictionary<string, string> _values = options.ToDictionary(
            option => option.Key, option => option.Value, StringComparer.OrdinalIgnoreCase);

        public IReadOnlyDictionary<string, string> GetOptions(string filePath) => _values;

        public void Invalidate()
        {
        }
    }

    private sealed class CountingReader : IEditorConfigReader
    {
        public int Reads { get; private set; }
        public int Resets { get; private set; }

        public IReadOnlyDictionary<string, string> Read(string filePath)
        {
            Reads++;
            return new Dictionary<string, string>();
        }

        public void Reset() => Resets++;
    }

    // The quick fix writes the severity into the editorconfig: it replaces an existing entry, adds one under the header, or
    // starts the section, and it keeps the line endings of the file.
    [Fact]
    public void SetSeverity_ReplacesAnExistingEntry()
    {
        var text = "[*.scs]\nsocordia_diagnostic.SOC004.severity = warning\n";

        Assert.Equal("[*.scs]\nsocordia_diagnostic.SOC004.severity = error\n",
            EditorConfigWriter.SetSeverity(text, "SOC004", "error"));
    }

    [Fact]
    public void SetSeverity_AddsAMissingEntryUnderTheHeader()
    {
        var text = "[*.scs]\nindent_size = 4\n";

        Assert.Equal("[*.scs]\nsocordia_diagnostic.SOC004.severity = none\nindent_size = 4\n",
            EditorConfigWriter.SetSeverity(text, "SOC004", "none"));
    }

    [Fact]
    public void SetSeverity_StartsTheSectionWhenThereIsNone()
    {
        Assert.Equal("root = true\n\n[*.scs]\nsocordia_diagnostic.SOC004.severity = warning\n",
            EditorConfigWriter.SetSeverity("root = true\n", "SOC004", "warning"));
    }

    [Fact]
    public void SetSeverity_MatchesTheKeyIgnoringCase()
    {
        var text = "[*.scs]\nSOCORDIA_DIAGNOSTIC.soc004.SEVERITY = warning\n";

        Assert.Equal("[*.scs]\nsocordia_diagnostic.SOC004.severity = error\n",
            EditorConfigWriter.SetSeverity(text, "SOC004", "error"));
    }

    [Fact]
    public void SetSeverity_KeepsCrlfLineEndings()
    {
        var text = "[*.scs]\r\nindent_size = 4\r\n";

        Assert.Equal("[*.scs]\r\nsocordia_diagnostic.SOC004.severity = none\r\nindent_size = 4\r\n",
            EditorConfigWriter.SetSeverity(text, "SOC004", "none"));
    }
}