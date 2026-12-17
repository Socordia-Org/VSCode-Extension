using OmniSharp.Extensions.LanguageServer.Protocol;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

public class CallerArgumentCompletionTests
{
    [Fact]
    public void InsideCallerArgumentName_OffersTheParametersOfTheSignature()
    {
        const string source = "func report(value: i32, total: i32, @CallerArgumentName(\"\") name: string = \"\") { }";
        var offset = source.IndexOf("(\"\")", StringComparison.Ordinal) + 2;

        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(@"C:\project\report.scs", source);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(@"C:\project\report.scs"), unit);

        Assert.True(CallerArgumentCompletion.IsCallerArgumentName(source, offset));

        var function = unit.Declarations.Children.OfType<Socordia.CodeAnalysis.AST.Declarations.FunctionDefinition>()
            .Single();
        var labels = CallerArgumentCompletion.GetItems([function])
            .Select(item => item.Label)
            .ToList();

        Assert.Equal(new[] { "value", "total", "name" }, labels);
    }

    // Outside the string of the caller-info marker the rule does not apply, so an ordinary attribute keeps its context.
    [Fact]
    public void OutsideCallerArgumentString_IsNotDetected()
    {
        const string source = "func report(@Obsolete(\"\") value: i32) { }";
        var offset = source.IndexOf("(\"\")", StringComparison.Ordinal) + 2;

        Assert.False(CallerArgumentCompletion.IsCallerArgumentName(source, offset));
    }
}
