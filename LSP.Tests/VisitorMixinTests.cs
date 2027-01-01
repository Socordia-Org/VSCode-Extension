using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

// The editor sees what the `Visitor` mixin generates and reports where it does not fit.
public class VisitorMixinTests
{
    private const string Path = @"C:\project\main.scs";

    // A buffer set with the source of the mixin beside the document, as the editor has it with both open.
    private static (BufferManager Buffers, CompilationUnit Unit) Open(string text)
    {
        var mixin = System.IO.Path.GetFullPath(System.IO.Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..",
            "..", "Socordia", "src", "Socordia.Base", "Mixins", "Visitor.scs"));
        var buffers = new BufferManager();
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(mixin),
            new DocumentParser(buffers, _ => []).Parse(mixin, File.ReadAllText(mixin)));

        var unit = new DocumentParser(buffers, _ => []).Parse(Path, text);
        buffers.SetText(DocumentUri.FromFileSystemPath(Path), text);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(Path), unit);

        return (buffers, unit);
    }

    [Fact]
    public async Task TheGeneratedVisit_IsCompletedOnTheInterface()
    {
        const string text = """
            class Literal { }
            interface IMyVisitor includes Visitor<Literal>(result: i32) { }
            func use(visitor: IMyVisitor) {
                visitor.
            }
            """;
        var (buffers, _) = Open(text);
        var lines = text.Replace("\r\n", "\n").Split('\n');

        var list = await new CompletionHandler(buffers, new Workspace(buffers)).Handle(new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.FromFileSystemPath(Path) },
            Position = new Position(3, lines[3].Length)
        }, CancellationToken.None);

        Assert.Contains(list.Items, item => item.Label == "Visit");
    }

    [Fact]
    public void AClass_IsReportedAsUnfit()
    {
        var (_, unit) = Open("""
            class Literal { }
            class Wrong includes Visitor<Literal> { }
            """);

        Assert.Contains(unit.Messages, message => message.Text.Contains("fits interface"));
    }
}