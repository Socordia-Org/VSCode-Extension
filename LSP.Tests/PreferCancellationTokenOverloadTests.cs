using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Analysis;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// SOC035: inside an async function with a CancellationToken parameter, a call that has a CancellationToken overload
// should forward the token, so the overload that accepts it is chosen.
public class PreferCancellationTokenOverloadTests
{
    private static IReadOnlyList<Finding> Run(string text)
    {
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(@"C:\project\main.scs", text);
        var context = new AnalysisContext(unit, _ => []);
        new PreferCancellationTokenOverloadAnalyzer().Analyze(context);

        return context.Findings;
    }

    [Fact]
    public void CallInsideAsyncFunctionWithoutToken_IsReported()
    {
        var findings = Run("""
            func Load(path: string) -> i32 { return 1; }
            func Load(path: string, cancellationToken: System.Threading.CancellationToken) -> i32 { return 2; }
            async func Work(cancellationToken: System.Threading.CancellationToken) -> System.Threading.Tasks.Task {
                let value = Load("a");
                return;
            }
            """);

        var finding = Assert.Single(findings);
        Assert.Equal("SOC035", finding.Descriptor.Id);
        Assert.Equal("cancellationToken", finding.Data);
        Assert.Contains("Load", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void CallThatAlreadyPassesTheToken_IsNotReported()
    {
        var findings = Run("""
            func Load(path: string) -> i32 { return 1; }
            func Load(path: string, cancellationToken: System.Threading.CancellationToken) -> i32 { return 2; }
            async func Work(cancellationToken: System.Threading.CancellationToken) -> System.Threading.Tasks.Task {
                let value = Load("a", cancellationToken);
                return;
            }
            """);

        Assert.Empty(findings);
    }

    [Fact]
    public void PlainFunction_IsNotReported()
    {
        var findings = Run("""
            func Load(path: string) -> i32 { return 1; }
            func Load(path: string, cancellationToken: System.Threading.CancellationToken) -> i32 { return 2; }
            func Work(cancellationToken: System.Threading.CancellationToken) -> i32 {
                return Load("a");
            }
            """);

        Assert.Empty(findings);
    }

    [Fact]
    public void AsyncFunctionWithoutTokenParameter_IsNotReported()
    {
        var findings = Run("""
            func Load(path: string) -> i32 { return 1; }
            func Load(path: string, cancellationToken: System.Threading.CancellationToken) -> i32 { return 2; }
            async func Work() -> System.Threading.Tasks.Task {
                let value = Load("a");
                return;
            }
            """);

        Assert.Empty(findings);
    }

    [Fact]
    public void OverloadWithoutToken_IsNotReported()
    {
        var findings = Run("""
            func Load(path: string) -> i32 { return 1; }
            func Load(path: string, count: i32) -> i32 { return count; }
            async func Work(cancellationToken: System.Threading.CancellationToken) -> System.Threading.Tasks.Task {
                let value = Load("a");
                return;
            }
            """);

        Assert.Empty(findings);
    }

    [Fact]
    public void MethodCalledOnSelf_IsReported()
    {
        var findings = Run("""
            class Loader {
                func Load(path: string) -> i32 { return 1; }
                func Load(path: string, cancellationToken: System.Threading.CancellationToken) -> i32 { return 2; }
                async func Work(cancellationToken: System.Threading.CancellationToken) -> System.Threading.Tasks.Task {
                    let value = self.Load("a");
                    return;
                }
            }
            """);

        var finding = Assert.Single(findings);
        Assert.Equal("SOC035", finding.Descriptor.Id);
        Assert.Equal("cancellationToken", finding.Data);
    }

    [Fact]
    public void MethodCalledOnATypedParameter_IsReported()
    {
        var findings = Run("""
            class Loader {
                func Load(path: string) -> i32 { return 1; }
                func Load(path: string, cancellationToken: System.Threading.CancellationToken) -> i32 { return 2; }
            }
            async func Work(loader: Loader, cancellationToken: System.Threading.CancellationToken) -> System.Threading.Tasks.Task {
                let value = loader.Load("a");
                return;
            }
            """);

        var finding = Assert.Single(findings);
        Assert.Equal("SOC035", finding.Descriptor.Id);
    }

    [Fact]
    public void Fix_AddsTheTokenToTheCall()
    {
        const string text = "func Load(path: string) -> i32 { return 1; }\n"
            + "func Load(path: string, cancellationToken: System.Threading.CancellationToken) -> i32 { return 2; }\n"
            + "async func Work(cancellationToken: System.Threading.CancellationToken) -> System.Threading.Tasks.Task {\n"
            + "    let value = Load(\"a\");\n    return;\n}\n";
        var finding = Assert.Single(Run(text));

        var fix = Assert.Single(new PreferCancellationTokenOverloadCodeFix().Fix(finding, text));
        var updated = Apply(text, fix.Changes);

        Assert.Contains("Load(\"a\", cancellationToken)", updated, StringComparison.Ordinal);
    }

    [Fact]
    public void Fix_AddsTheTokenWhenTheCallHasNoArguments()
    {
        const string text = "func Ping() -> i32 { return 1; }\n"
            + "func Ping(cancellationToken: System.Threading.CancellationToken) -> i32 { return 2; }\n"
            + "async func Work(cancellationToken: System.Threading.CancellationToken) -> System.Threading.Tasks.Task {\n"
            + "    let value = Ping();\n    return;\n}\n";
        var finding = Assert.Single(Run(text));

        var fix = Assert.Single(new PreferCancellationTokenOverloadCodeFix().Fix(finding, text));
        var updated = Apply(text, fix.Changes);

        Assert.Contains("Ping(cancellationToken)", updated, StringComparison.Ordinal);
    }

    [Fact]
    public void AnalyzerAndFix_AreRegisteredAsBuiltIn()
    {
        var registry = new AnalyzerRegistry();

        Assert.Contains(registry.Analyzers, analyzer => analyzer is PreferCancellationTokenOverloadAnalyzer);
        Assert.Contains(registry.FixesFor("SOC035"), fix => fix is PreferCancellationTokenOverloadCodeFix);
    }

    private static string Apply(string text, IReadOnlyList<TextChange> changes)
    {
        var updated = text;
        foreach (var change in changes.OrderByDescending(change => change.Start))
        {
            updated = updated.Remove(change.Start, change.End - change.Start)
                .Insert(change.Start, change.NewText);
        }

        return updated;
    }
}
