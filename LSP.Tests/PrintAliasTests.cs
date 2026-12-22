using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

// `print` and `println` are compiler aliases of `System.Console::Write` and `System.Console::WriteLine`. The editor
// offers them with the signatures and the origin of those methods.
public class PrintAliasTests
{
    private const string Path = @"C:\project\main.scs";

    [Fact]
    public void Print_HasTheConsoleWriteSignatures()
    {
        var signatures = PrintAlias.SignaturesOf("print");

        var value = Assert.Single(signatures, signature => signature.Declaration == "func print(value: string): none");
        Assert.Equal("System.Console", value.Module);
        Assert.Equal("(value: string): none", value.Detail);
        Assert.Contains(signatures, signature => signature.Declaration == "func print(value: obj): none");
        Assert.Contains(signatures, signature => signature.Declaration == "func print(value: bool): none");
        Assert.True(PrintAlias.IsAlias("print"));
    }

    [Fact]
    public void Print_ExposesTheRequiredParameterShape()
    {
        var value = Assert.Single(PrintAlias.SignaturesOf("print"),
            signature => signature.Declaration == "func print(value: string): none");

        var parameter = Assert.Single(value.ArgumentParameters);
        Assert.Equal("value", parameter.Name);
        Assert.True(parameter.IsRequired);
        Assert.False(parameter.IsParams);
    }

    [Fact]
    public void Println_HasTheConsoleWriteLineSignatures()
    {
        var signatures = PrintAlias.SignaturesOf("println");

        Assert.Contains(signatures, signature => signature.Declaration == "func println(): none");
        Assert.Contains(signatures, signature => signature.Declaration == "func println(value: string): none");
        Assert.All(signatures, signature => Assert.Equal("System.Console", signature.Module));
        Assert.True(PrintAlias.IsAlias("println"));
        Assert.False(PrintAlias.IsAlias("writeln"));
    }

    [Fact]
    public void Completion_OffersPrintWithTheSignatureAndOriginOfWrite()
    {
        const string text = "func main() { }";
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(Path, text);
        var caret = new CaretContext(CaretContextKind.Statements, "pri", text.Length, null);
        var context = new CompletionScopeContext(caret, unit, [], text, []);

        var items = new LibraryFunctionScope().GetItems(context).ToList();

        var print = Assert.Single(items, item => item.Label == "print" && item.Detail == "(value: string): none");
        Assert.Equal(CompletionItemKind.Function, print.Kind);
        Assert.Equal("(value: string): none", print.LabelDetails?.Detail);
        Assert.Equal("System.Console", print.LabelDetails?.Description);

        var documentation = print.Documentation?.MarkupContent?.Value;
        Assert.Contains("func print(value: string): none", documentation, StringComparison.Ordinal);
        Assert.Contains("Module: `System.Console`", documentation, StringComparison.Ordinal);

        var println = Assert.Single(items, item => item.Label == "println" && item.Detail == "(): none");
        Assert.Equal("System.Console", println.LabelDetails?.Description);
    }

    [Fact]
    public void Hover_OnPrint_ShowsTheConsoleWriteOverloadsAndOrigin()
    {
        var markup = HoverMarkup("func main() { print(\"hi\"); }", "print");

        Assert.Contains("func print(value: string): none", markup, StringComparison.Ordinal);
        Assert.Contains("Module: `System.Console`", markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Hover_OnPrintln_ShowsTheConsoleWriteLineOverloadsAndOrigin()
    {
        var markup = HoverMarkup("func main() { println(\"hi\"); }", "println");

        Assert.Contains("func println(): none", markup, StringComparison.Ordinal);
        Assert.Contains("func println(value: string): none", markup, StringComparison.Ordinal);
        Assert.Contains("Module: `System.Console`", markup, StringComparison.Ordinal);
    }

    private static string HoverMarkup(string text, string needle)
    {
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(Path, text);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(Path), unit);
        var workspace = new Workspace(buffers);
        var resolver = new SymbolResolver(buffers, workspace);

        var hover = new HoverHandler(buffers, workspace, resolver)
            .Handle(new HoverParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.FromFileSystemPath(Path) },
                Position = PositionOf(text, needle)
            }, CancellationToken.None)
            .Result;

        return hover?.Contents?.MarkupContent?.Value ?? string.Empty;
    }

    private static Position PositionOf(string text, string needle)
    {
        var index = text.IndexOf(needle, StringComparison.Ordinal);
        Assert.True(index >= 0, $"The text does not contain '{needle}'.");

        var before = text[..(index + 1)];
        return new Position(before.Count(c => c == '\n'), index - before.LastIndexOf('\n') - 1);
    }
}
