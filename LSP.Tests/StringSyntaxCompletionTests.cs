using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

public class StringSyntaxCompletionTests
{
    [Fact]
    public void InsideStringSyntax_OffersTheSyntaxNames()
    {
        const string source = "func f(@StringSyntax(\"Re) pattern: string) { }";
        var offset = source.IndexOf("Re", StringComparison.Ordinal) + 2;

        Assert.True(StringSyntaxCompletion.IsStringSyntaxName(source, offset));
        Assert.Contains("Regex", StringSyntaxCompletion.GetItems().Select(item => item.Label));
    }

    [Fact]
    public void RegexParameter_IsRecognisedAndAPlainStringIsNot()
    {
        const string source = """
            module App;

            func is_match(@StringSyntax("Regex") pattern: string, text: string) -> bool {
                return true;
            }
            """;
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(@"C:\project\app.scs", source);
        var function = unit.Declarations.Children.OfType<Socordia.CodeAnalysis.AST.Declarations.FunctionDefinition>()
            .Single();

        Assert.Equal("Regex", StringSyntaxCompletion.SyntaxOfSourceParameter(function, 0));
        Assert.Null(StringSyntaxCompletion.SyntaxOfSourceParameter(function, 1));
    }

    [Fact]
    public void RegexCompletion_OffersTheRegexConstructs()
    {
        var labels = RegexCompletion.GetItems().Select(item => item.Label).ToList();

        Assert.Contains("\\d", labels);
        Assert.Contains("\\b", labels);
        Assert.Contains("(?<name>group)", labels);
    }

    [Fact]
    public void EachFormatSyntax_OffersItsOwnContent()
    {
        Assert.Contains("yyyy", StringSyntaxCompletion.ContentItemsFor("DateTimeFormat").Select(item => item.Label));
        Assert.Contains("N", StringSyntaxCompletion.ContentItemsFor("NumericFormat").Select(item => item.Label));
        Assert.Contains("{0}", StringSyntaxCompletion.ContentItemsFor("CompositeFormat").Select(item => item.Label));
    }

    // A library method reads its mark from the metadata, so the completion works for a function that is not in the
    // open documents.
    [Fact]
    public void LibraryParameter_ReadsItsSyntaxFromTheMetadata()
    {
        var directory = Path.Combine(Path.GetTempPath(), "lsp-ss-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var source = Path.Combine(directory, "matcher.scs");
        var assembly = Path.Combine(directory, "Matcher.dll");
        File.WriteAllText(source, """
            module Matcher;

            public func is_match(@StringSyntax("Regex") pattern: string, text: string) -> bool {
                return true;
            }
            """);

        var compiler = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "Socordia", "src", "SocordiaC", "bin", "Debug", "net11.0", "SocordiaC.dll"));
        var psi = new System.Diagnostics.ProcessStartInfo("dotnet")
        {
            UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true
        };
        foreach (var argument in new[] { compiler, source, "--library", "--root-namespace", "Matcher", "--output-path", assembly })
            psi.ArgumentList.Add(argument);
        using (var process = System.Diagnostics.Process.Start(psi)!)
        {
            process.StandardOutput.ReadToEnd();
            process.StandardError.ReadToEnd();
            process.WaitForExit();
            Assert.Equal(0, process.ExitCode);
        }

        var loaded = System.Reflection.Assembly.LoadFrom(assembly);
        var method = loaded.GetType("Matcher.Globals", throwOnError: true)!
            .GetMethod("is_match")!;

        var signature = FunctionCatalog.FromMethod(method, "is_match", "Matcher");

        Assert.Equal("Regex", signature.StringSyntaxes.GetValueOrDefault(0));
        Assert.False(signature.StringSyntaxes.ContainsKey(1));
    }

    [Fact]
    public void SyntaxWithoutContent_OffersNothing()
    {
        Assert.Empty(StringSyntaxCompletion.ContentItemsFor("Json"));
    }

    [Fact]
    public void InsideAnotherCallerMarker_IsNotASyntaxName()
    {
        const string source = "func f(@CallerArgumentName(\"val) name: string = \"\") { }";
        var offset = source.IndexOf("val", StringComparison.Ordinal) + 3;

        Assert.False(StringSyntaxCompletion.IsStringSyntaxName(source, offset));
    }
}
