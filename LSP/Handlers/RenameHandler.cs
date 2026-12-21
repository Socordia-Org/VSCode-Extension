using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.LSP.Core;

namespace Socordia.LSP.Handlers;

public class RenameHandler(BufferManager bufferManager, Workspace workspace) : RenameHandlerBase
{
    public override Task<WorkspaceEdit?> Handle(RenameParams request, CancellationToken cancellationToken)
    {
        var uri = request.TextDocument.Uri;
        if (bufferManager.IsVirtual(uri))
            return Task.FromResult<WorkspaceEdit?>(null);

        var buffer = bufferManager.GetBuffer(uri);
        var identifier = workspace.GetIdentifierAt(uri, request.Position);

        if (buffer is null || identifier is null)
            return Task.FromResult<WorkspaceEdit?>(null);

        var newText = request.NewName;
        var workspaceEdits = new Dictionary<DocumentUri, IEnumerable<TextEdit>>();

        var offset = workspace.OffsetAt(uri, request.Position);
        var declaring = DeclaringNodeOf(buffer.Declarations, offset, identifier);
        var localScope = declaring is null || buffer.Declarations.Children.Contains(declaring)
            ? null
            : ScopeOf(declaring);

        if (localScope is not null)
        {
            // A local binding is renamed only inside the scope that declares it, so same-named symbols elsewhere stay untouched.
            var spans = IdentifiersIn(localScope, identifier)
                .Where(node => node.Span is not null)
                .Select(node => node.Span!.Value)
                .ToList();

            // A `let` keeps its name as a property of the statement rather than as an identifier node, so the name of
            // the declaration is added from the text of the declaring node.
            if (declaring is not Identifier && workspace.SpanOfName(buffer, declaring, identifier) is { } declared
                && !spans.Contains(declared))
            {
                spans.Insert(0, declared);
            }

            workspaceEdits[uri] = spans
                .Select(span => new TextEdit { NewText = newText, Range = workspace.RangeOf(buffer, span) })
                .ToList();
        }
        else
        {
            // Top-level names are renamed in every open document: their declarations and every use of the name, outside
            // comments and literals. The declarations are found once and skipped by the usage search, so no edit is doubled.
            // The project's files are loaded before the search, so a use in a file that is not open is renamed too.
            // Files already open keep their buffer.
            workspace.OpenProjectNeighborhood(uri.GetFileSystemPath());

            var declarations = workspace.FindReferencesTo(identifier).ToList();
            foreach (var (document, span) in declarations.Concat(workspace.FindUsages(identifier, declarations)))
            {
                var documentUri = DocumentUri.FromFileSystemPath(document);
                var range = workspace.RangeOf(document, span);

                if (!workspaceEdits.ContainsKey(documentUri))
                    workspaceEdits[documentUri] = new List<TextEdit>();

                ((List<TextEdit>)workspaceEdits[documentUri]).Add(new TextEdit { NewText = newText, Range = range });
            }
        }

        return Task.FromResult<WorkspaceEdit?>(new WorkspaceEdit
        {
            Changes = workspaceEdits
        });
    }

    // The node that declares the identifier under the cursor, or null when nothing in the document declares it.
    private static AstNode? DeclaringNodeOf(RootBlock root, int offset, string identifier)
    {
        var cursorNode = ScopeResolver.Innermost(root, offset);
        return ScopeResolver.Resolve(root, cursorNode, identifier);
    }

    // The scope a local declaration is visible in: the function or block that holds it.
    private static AstNode ScopeOf(AstNode declaring) =>
        declaring.Parent switch
        {
            FunctionDefinition function => function,
            Block block => block,
            _ => declaring.Parent
        };

    // Every identifier with the given name inside a node.
    private static IEnumerable<Identifier> IdentifiersIn(AstNode node, string name)
    {
        if (node is Identifier identifier && identifier.Name == name)
            yield return identifier;

        foreach (var child in node.Children)
        foreach (var match in IdentifiersIn(child, name))
            yield return match;
    }

    protected override RenameRegistrationOptions CreateRegistrationOptions(RenameCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new RenameRegistrationOptions
        {
            DocumentSelector = TextDocumentSyncHandler.DocumentSelector,
        };
    }
}