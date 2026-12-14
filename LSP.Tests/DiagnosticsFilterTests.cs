using OmniSharp.Extensions.LanguageServer.Protocol;
using Socordia.CodeAnalysis.AST;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// A document shows the messages of its own text. A parse collects the macros of the project's other documents too, and
// a message about one of them carries the position of that file: published with this document, its line and column
// would land where nothing is wrong.
public class DiagnosticsFilterTests
{
    private const string FirstPath = @"C:\project\first.scs";
    private const string SecondPath = @"C:\project\second.scs";

    private static CompilationUnit Parse(BufferManager buffers, string path, string text) =>
        new DocumentParser(buffers, _ => []).Parse(path, text);

    [Fact]
    public void MessageOfTheOwnDocument_IsKept()
    {
        const string text = """
            public macro shout() { return "a"; }

            public struct Point includes Unknown
            {
                let X: i32;
            }
            """;

        var unit = Parse(new BufferManager(), FirstPath, text);

        Assert.NotEmpty(DiagnosticsFilter.OfDocument(unit));
    }

    // The second document declares the macro again, which is a duplicate. The message belongs to that declaration, so
    // the document that holds the first one must not show it.
    [Fact]
    public void MessageOfAnotherDocument_IsLeftOut()
    {
        var buffers = new BufferManager();

        var first = Parse(buffers, FirstPath, "public macro shout() { return \"a\"; }\n");
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(FirstPath), first);

        var second = Parse(buffers, SecondPath, "public macro shout() { return \"b\"; }\n");

        var duplicate = Assert.Single(second.Messages.Where(message =>
            message.Text.Contains("declared more than once", StringComparison.Ordinal)));

        // The parse of the first document collects the second one as well, so both documents carry the message - each
        // with the position of the declaration it is about.
        Assert.Equal(SecondPath, duplicate.Range?.File?.Name);

        Assert.DoesNotContain(DiagnosticsFilter.OfDocument(first),
            message => message.Text.Contains("declared more than once", StringComparison.Ordinal));
    }
}