using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.LSP.CompletionScopes;
using Socordia.LSP.Core;

namespace Socordia.LSP.Handlers;

public class CompletionHandler : ICompletionHandler
{
    private readonly BufferManager _bufferManager;

    private readonly ContextCompletionManager _completionManager;

    private readonly Workspace _workspace;

    private readonly DeclaredNamesScope _declaredNames;

    public CompletionHandler(BufferManager bufferManager, Workspace workspace)
    {
        _bufferManager = bufferManager;
        _workspace = workspace;
        _declaredNames = new DeclaredNamesScope(bufferManager.GetBuffers, LazyLibraryMacros(workspace));

        _completionManager = new ContextCompletionManager();
        _completionManager.Add(new ImplementCompletionScope());
        _completionManager.Add(new ImportCompletionScope());
        _completionManager.Add(new FuncCompletionScope());
        _completionManager.Add(new LetCompletionScope());
        _completionManager.Add(new UsingCompletionScope());
        _completionManager.Add(new TypeCompletionScope());
        _completionManager.Add(new UnionCompletionScope());

        _completionManager.RootScope = new RootCompletionScope();
    }

    public CompletionRegistrationOptions GetRegistrationOptions(CompletionCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new CompletionRegistrationOptions
        {
            DocumentSelector = TextDocumentSyncHandler.DocumentSelector,
            WorkDoneProgress = false,
            TriggerCharacters = new[] { " ", ".", "(" }
        };
    }

    public Task<CompletionList> Handle(CompletionParams request, CancellationToken cancellationToken)
    {
        var uri = request.TextDocument.Uri;
        var buffer = _bufferManager.GetBuffer(uri);

        var offset = _workspace.OffsetAt(uri, request.Position);
        var matchings = buffer is null ? [] : GetMatchingNodesAt(buffer.Declarations, offset);

        var items = _completionManager.GetItems(matchings)
            .Concat(_declaredNames.GetItems(buffer, offset));

        var completions = new CompletionList(items);

        return Task.FromResult(completions);
    }

    // Library macros are read once, on first completion, because the referenced DLLs do not change while the server runs.
    private static IEnumerable<MacroDeclaration> LazyLibraryMacros(Workspace workspace)
    {
        var macros = new Lazy<List<MacroDeclaration>>(() =>
            MacroLibrary.LoadFrom(workspace.PrimaryDocument is { } document
                ? workspace.AssembliesFor(document)
                : []).ToList());
        return Deferred(macros);
    }

    private static IEnumerable<MacroDeclaration> Deferred(Lazy<List<MacroDeclaration>> macros)
    {
        foreach (var macro in macros.Value)
            yield return macro;
    }

    // Collects every node whose span contains the cursor offset, outermost first.
    private static List<AstNode> GetMatchingNodesAt(AstNode root, int offset)
    {
        var matchings = new List<AstNode>();
        Collect(root, offset, matchings);
        return matchings;
    }

    private static void Collect(AstNode node, int offset, List<AstNode> matchings)
    {
        if (node.Span is { } span && offset >= span.Start && offset <= span.End)
            matchings.Add(node);

        foreach (var child in node.Children)
            Collect(child, offset, matchings);
    }
}
