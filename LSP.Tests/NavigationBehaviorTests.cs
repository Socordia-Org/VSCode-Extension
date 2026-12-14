using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

// The new navigation and diagnostics handlers run on a parsed document, the way the editor drives them.
public class NavigationBehaviorTests
{
    private const string Path = @"C:\project\main.scs";

    private static (BufferManager Buffers, Workspace Workspace, DocumentUri Uri) Open(string source)
    {
        var buffers = new BufferManager();
        var parser = new DocumentParser(buffers, _ => []);
        var uri = DocumentUri.FromFileSystemPath(Path);
        buffers.AddOrUpdateBuffer(uri, parser.Parse(Path, source));

        return (buffers, new Workspace(buffers), uri);
    }

    // Pull diagnostics answer with what the push path stored, and with nothing when the feature is switched off.
    [Fact]
    public void PullDiagnostics_ReturnTheStoredDiagnostics()
    {
        var (_, _, uri) = Open("let X: i32;");
        var source = new DiagnosticsSource();
        source.Store(uri, [new Diagnostic { Message = "Missing type" }]);

        var handler = new PullDiagnosticsHandler(source, new FeatureSettings());
        var report = handler.Handle(new DocumentDiagnosticParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = uri }
        }, CancellationToken.None).Result;

        var item = Assert.Single(((RelatedFullDocumentDiagnosticReport)report).Items);
        Assert.Equal("Missing type", item.Message);
    }

    [Fact]
    public void PullDiagnostics_ReturnNothingWhenSwitchedOff()
    {
        var (_, _, uri) = Open("let X: i32;");
        var source = new DiagnosticsSource();
        source.Store(uri, [new Diagnostic { Message = "Missing type" }]);

        var features = new FeatureSettings { PullDiagnostics = false };
        var handler = new PullDiagnosticsHandler(source, features);
        var report = handler.Handle(new DocumentDiagnosticParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = uri }
        }, CancellationToken.None).Result;

        Assert.Empty(((RelatedFullDocumentDiagnosticReport)report).Items);
    }

    // The selection grows from the cursor outward: the chain of parents ends at the whole document.
    [Fact]
    public void SelectionRange_GrowsFromTheCursorToTheWholeDocument()
    {
        const string source = "func Run() {\n    let x: i32;\n}\n";
        var (buffers, workspace, uri) = Open(source);

        var handler = new SelectionRangeHandler(buffers, workspace, new FeatureSettings());
        var ranges = handler.Handle(new SelectionRangeParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = uri },
            Positions = new Container<Position>(new Position(1, 8))
        }, CancellationToken.None).Result;

        var chain = new List<OmniSharp.Extensions.LanguageServer.Protocol.Models.Range>();
        for (var current = ranges!.Single(); current is not null; current = current.Parent)
            chain.Add(current.Range);

        Assert.True(chain.Count > 1, "the selection has no larger step than the word");
        Assert.Equal(new Position(0, 0), chain[^1].Start);
    }

    // A function that is called from another function shows the caller among its incoming calls.
    [Fact]
    public void CallHierarchy_ListsTheCallerOfAFunction()
    {
        const string source = "func Helper() {\n    return 1;\n}\nfunc Run() {\n    Helper();\n}\n";
        var (buffers, workspace, uri) = Open(source);

        var handler = new CallHierarchyHandler(buffers, workspace, new FeatureSettings());
        var item = handler.Handle(new CallHierarchyPrepareParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = uri },
            Position = new Position(0, 6)
        }, CancellationToken.None).Result!.Single();

        var incoming = handler.Handle(new CallHierarchyIncomingCallsParams { Item = item }, CancellationToken.None).Result!;

        var caller = Assert.Single(incoming);
        Assert.Equal("Run", caller.From.Name);
    }
}