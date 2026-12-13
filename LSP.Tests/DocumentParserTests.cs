using OmniSharp.Extensions.LanguageServer.Protocol;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.AST.Expressions;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// The editor parses a document the way the compiler does: macros and mixins of the other open documents and of the
// referenced libraries are collected before they are applied. A mixin that is only read from a library used to be
// unknown here, so a document that the compiler accepts was marked with "Mixin '…' is not known.".
public class DocumentParserTests
{
    private const string UsePath = @"C:\project\use.scs";
    private const string MixinsPath = @"C:\project\mixins.scs";

    private const string ShoutMixin = """
        public mixin Shout {
            implement SELF {
                func Shout() -> string {
                    return "hi";
                }
            }
        }
        """;

    private const string PointWithShout = """
        public struct Point includes Shout {
            let X: i32;
        }
        """;

    private static CompilationUnit Parse(string text, params string[] libraries) =>
        Parse(new BufferManager(), text, libraries);

    private static CompilationUnit Parse(BufferManager buffers, string text, params string[] libraries) =>
        new DocumentParser(buffers, _ => libraries).Parse(UsePath, text);

    private static IEnumerable<AstNode> Descendants(AstNode node)
    {
        foreach (var child in node.Children)
        {
            yield return child;

            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
    }

    private static bool MentionsUnknownMixin(CompilationUnit unit) =>
        unit.Messages.Any(message => message.Text.Contains("is not known", StringComparison.Ordinal));

    [Fact]
    public void MixinOfAReferencedLibrary_IsApplied()
    {
        var unit = Parse(PointWithShout, ShoutMixin);

        Assert.False(MentionsUnknownMixin(unit), string.Join(Environment.NewLine, unit.Messages.Select(m => m.Text)));
        Assert.Contains(Descendants(unit.Declarations),
            node => node is FunctionDefinition function && function.Signature.Name.Name == "Shout");
    }

    [Fact]
    public void UnknownMixin_IsStillReported()
    {
        var unit = Parse("""
            public struct Point includes Missing {
                let X: i32;
            }
            """);

        Assert.True(MentionsUnknownMixin(unit), "A mixin that nobody declares must still be reported.");
    }

    [Fact]
    public void MixinOfTheDocumentItself_IsApplied()
    {
        var unit = Parse($"{ShoutMixin}{Environment.NewLine}{PointWithShout}");

        Assert.False(MentionsUnknownMixin(unit), string.Join(Environment.NewLine, unit.Messages.Select(m => m.Text)));
        Assert.Contains(Descendants(unit.Declarations),
            node => node is FunctionDefinition function && function.Signature.Name.Name == "Shout");
    }

    // The editor keeps the declarations, so hovering the name in `includes` can show where a member came from.
    [Fact]
    public void MixinDeclaration_StaysInTheTree()
    {
        var unit = Parse($"{ShoutMixin}{Environment.NewLine}{PointWithShout}");

        Assert.Contains(Descendants(unit.Declarations),
            node => node is MixinDeclaration mixin && mixin.Name == "Shout");
    }

    [Fact]
    public void MixinOfAnotherOpenDocument_IsApplied()
    {
        var buffers = new BufferManager();
        var other = new DocumentParser(buffers, _ => []).Parse(MixinsPath, ShoutMixin);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(MixinsPath), other);

        var unit = Parse(buffers, PointWithShout);

        Assert.False(MentionsUnknownMixin(unit), string.Join(Environment.NewLine, unit.Messages.Select(m => m.Text)));
    }

    [Fact]
    public void MacroOfAReferencedLibrary_IsExpanded()
    {
        var library = """
            public macro answer() {
                <[ 42; ]>;
            }
            """;

        var unit = Parse("""
            func value() -> i32 {
                #answer();
                return 0;
            }
            """, library);

        Assert.Empty(unit.Messages);
        Assert.DoesNotContain(Descendants(unit.Declarations), node => node is MacroCallExpression);
    }
}
