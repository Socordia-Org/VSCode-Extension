using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

// A variable written without a type shows the type of its initializer as a hint after its name, the way the C#
// extension shows `int` for a `var`.
public class InlayHintTests
{
    private const string Path = @"C:\project\use.scs";

    private static InlayHint[] Hints(string source, bool enabled = true)
    {
        var buffers = new BufferManager();
        var parser = new DocumentParser(buffers, _ => []);
        var unit = parser.Parse(Path, source);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(Path), unit);

        var workspace = new Workspace(buffers);

        var container = new InlayHintHandler(buffers, workspace, new SymbolResolver(buffers, workspace),
                new EditorSettings { VariableTypeHints = enabled })
            .Handle(
                new InlayHintParams { TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.FromFileSystemPath(Path) } },
                CancellationToken.None)
            .Result;

        return container?.ToArray() ?? [];
    }

    [Fact]
    public void VariableWithoutType_ShowsTheTypeOfTheInitializer()
    {
        var hint = Assert.Single(Hints("func f() { let count = 3; }"));

        Assert.Equal(": i32", hint.Label.ToString());
        Assert.Equal(InlayHintKind.Type, hint.Kind);
    }

    [Fact]
    public void StaticLibraryCall_ShowsItsReturnTypeNotTheReceiver()
    {
        Assert.Equal(": string",
            Assert.Single(Hints("func f() { let input = System.Console::ReadLine(); }")).Label.ToString());
    }

    [Fact]
    public void StaticLibraryCallWithDifferentReturnTypes_ShowsNoHint()
    {
        // `Console.OpenStandardInput` returns one type, but `Convert.ChangeType` and others differ per overload:
        // `Math.Abs` returns a different type for each number type, so no single type is known.
        Assert.Empty(Hints("func f() { let value = System.Math::Abs(1); }"));
    }

    [Fact]
    public void StaticLibraryCall_NeverShowsTheReceiverAsTheType()
    {
        Assert.DoesNotContain(Hints("func f() { let value = System.Math::Abs(1); }"),
            hint => hint.Label.ToString() == ": System.Math");
    }

    [Fact]
    public void VariableWithType_ShowsNoHint()
    {
        Assert.Empty(Hints("func f() { let count: i32 = 3; }"));
    }

    [Fact]
    public void StringInitializer_ShowsString()
    {
        Assert.Equal(": string", Assert.Single(Hints("func f() { let name = \"Ada\"; }")).Label.ToString());
    }

    [Fact]
    public void Hint_StandsAtTheEndOfTheName()
    {
        var hint = Assert.Single(Hints("func f() { let count = 3; }"));

        // `func f() { let count` is where the name ends.
        Assert.Equal("func f() { let count".Length, hint.Position.Character);
        Assert.Equal(0, hint.Position.Line);
    }

    [Fact]
    public void Hint_IsOffWhenTheSettingIsOff()
    {
        Assert.Empty(Hints("func f() { let count = 3; }", enabled: false));
    }

    // A type that cannot be inferred gets no hint instead of a wrong one.
    [Fact]
    public void UnknownType_ShowsNoHint()
    {
        Assert.Empty(Hints("func f() { let value = unknown(); }"));
    }
}
