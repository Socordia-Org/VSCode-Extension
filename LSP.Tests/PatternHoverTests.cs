using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

// Hovering a pattern binding names it a pattern variable, at the pattern and where the body uses it.
public class PatternHoverTests
{
    private const string Path = @"C:\project\main.scs";

    private static string HoverAt(string text, string needle)
    {
        var buffers = new BufferManager();
        var document = new DocumentParser(buffers, _ => []).Parse(Path, text);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(Path), document);

        var workspace = new Workspace(buffers);
        var resolver = new SymbolResolver(buffers, workspace);
        var index = text.IndexOf(needle, StringComparison.Ordinal);
        Assert.True(index >= 0, $"The text does not contain '{needle}'.");

        var before = text[..index];
        var position = new Position(before.Count(c => c == '\n'), index - before.LastIndexOf('\n') - 1);

        var hover = new HoverHandler(buffers, workspace, resolver)
            .Handle(new HoverParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.FromFileSystemPath(Path) },
                Position = position,
            }, CancellationToken.None)
            .Result;

        return hover?.Contents?.MarkupContent?.Value ?? string.Empty;
    }

    private const string Source = """
        public class Circle { let radius: i32; }
        public class Square { let side: i32; }
        public union Shape(Circle, Square);

        public func radiusOf(s: Shape) -> i32
        {
            if (s is Circle c)
            {
                return c.radius;
            }

            return -1;
        }
        """;

    [Fact]
    public void PatternBinding_AtThePattern_IsDocumented()
    {
        Assert.Contains("(pattern variable) c: Circle", HoverAt(Source, "c)"));
    }

    [Fact]
    public void PatternBinding_AtTheUse_IsDocumented()
    {
        Assert.Contains("(pattern variable) c: Circle", HoverAt(Source, "c.radius"));
    }

    // A name bound by a parameter pattern is shown on hover, both where the pattern is written and where the body uses it.
    [Fact]
    public void ParameterPatternName_IsDocumentedAtTheParameterAndTheUse()
    {
        const string text = """
            func length((x, y): (i32, i32)) -> i32
            {
                return x * x + y * y;
            }
            """;

        Assert.Contains("(pattern variable) x: i32", HoverAt(text, "x, y)"));
        Assert.Contains("(pattern variable) x: i32", HoverAt(text, "x * x"));
    }

    [Fact]
    public void Hover_ReportsTheSubjectTypeInsideAMatchingBranch()
    {
        const string text = """
            class Circle { }
            func run(subject: obj) {
                if (subject is Circle) {
                    let narrowed = subject;
                }
                let unchanged = subject;
            }
            """;

        Assert.Contains("Type in this branch: `Circle`", HoverAt(text, "subject;"));
        Assert.DoesNotContain("Type in this branch", HoverAt(text.Replace("let narrowed = subject;", "let narrowed = 1;"), "subject;"));
    }
}
