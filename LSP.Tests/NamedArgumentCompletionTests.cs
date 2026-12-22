using OmniSharp.Extensions.LanguageServer.Protocol;
using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

public class NamedArgumentCompletionTests
{
    private const string Path = @"C:\project\main.scs";

    private static List<string> LabelsAtEnd(string text)
    {
        var buffers = new BufferManager();
        var parser = new DocumentParser(buffers, _ => []);
        var uri = DocumentUri.FromFileSystemPath(Path);
        var unit = parser.Parse(Path, text);
        buffers.AddOrUpdateBuffer(uri, unit);
        var workspace = new Workspace(buffers);

        return NamedArgumentCompletion.GetItems(text, text.Length, unit, buffers, workspace, [])
            .Select(item => item.Label)
            .ToList();
    }

    [Fact]
    public void NamedArgumentCompletion_OffersOnlyNamesStillFree()
    {
        var text = """
            func connect(host: string, port: i32, timeout: i32) { }
            func main() { connect(host: "localhost", 
            """;

        Assert.Equal(["port", "timeout"], LabelsAtEnd(text));
    }

    [Fact]
    public void NamedArgumentCompletion_ExcludesPositionalParameters()
    {
        var text = """
            func connect(host: string, port: i32, timeout: i32) { }
            func main() { connect("localhost", 
            """;

        Assert.Equal(["port", "timeout"], LabelsAtEnd(text));
    }

    [Fact]
    public void NamedArgumentCompletion_OffersOnlyNamesOfFittingOverloads()
    {
        var text = """
            func connect(host: string, port: i32) { }
            func connect(server: string, timeout: i32) { }
            func main() { connect(server: "localhost", 
            """;

        Assert.Equal(["timeout"], LabelsAtEnd(text));
    }

    [Fact]
    public void NamedArgumentCompletion_ForPrint_OffersTheConsoleWriteParameterNames()
    {
        var labels = LabelsAtEnd("func main() { print(");

        Assert.Contains("value", labels);
        Assert.Contains("format", labels);
    }
}
