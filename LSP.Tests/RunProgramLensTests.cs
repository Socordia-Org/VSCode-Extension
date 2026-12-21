using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Analysis;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Socordia.LSP.Testing;
using Xunit;

namespace Socordia.LSP.Tests;

// The play button above `main` starts the program of the project. The lens carries the command the extension runs.
public class RunProgramLensTests
{
    [Fact]
    public async Task MainFunction_GetsARunLensThatStartsTheProgram()
    {
        const string text = """
            func helper()
            {
            }

            func main()
            {
            }
            """;

        var buffers = new BufferManager();
        var document = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"run_{Guid.NewGuid():N}.scs");
        var unit = new DocumentParser(buffers, _ => []).Parse(document, text);
        var uri = DocumentUri.FromFileSystemPath(document);
        buffers.AddOrUpdateBuffer(uri, unit);

        var handler = new CodeLensHandler(buffers, new Workspace(buffers), new UiCulture(),
            new AnalysisSettings());
        var lenses = await handler.Handle(new CodeLensParams { TextDocument = new TextDocumentIdentifier { Uri = uri } },
            CancellationToken.None);

        var run = Assert.Single(lenses!.Where(lens => lens.Command?.Name == "socordia.runProgram"));
        Assert.Equal("▶ Run", run.Command!.Title);
        Assert.Equal(uri.ToString(), run.Command.Arguments![0]!.ToString());
        // `main` is the fourth line of the text, counting from zero, after `helper` and a blank line.
        Assert.Equal(4, run.Range.Start.Line);

        var debug = Assert.Single(lenses!.Where(lens => lens.Command?.Name == "socordia.debugProgram"));
        Assert.Equal("Debug", debug.Command!.Title);
        Assert.Equal(4, debug.Range.Start.Line);
    }

    // A .scs file with no project around it is compiled on its own and its program runs.
    [Fact]
    public async Task LooseScsFile_RunsItsProgram()
    {
        var directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"loose_{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var document = System.IO.Path.Combine(directory, "hello.scs");
            File.WriteAllText(document, "func main()\n{\n    print(\"Hello World\");\n}\n");

            var outcome = await ProgramRunner.RunAsync(document);

            Assert.True(outcome.Success, outcome.Message);
            Assert.Contains("Hello World", outcome.Message);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
