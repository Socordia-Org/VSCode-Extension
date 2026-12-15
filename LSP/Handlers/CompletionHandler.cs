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

    private readonly IEnumerable<MacroDeclaration> _libraryMacros;

    public CompletionHandler(BufferManager bufferManager, Workspace workspace)
    {
        _bufferManager = bufferManager;
        _workspace = workspace;

        var libraryMacros = new Lazy<List<MacroDeclaration>>(() =>
            MacroLibrary.LoadFrom(workspace.PrimaryDocument is { } document
                ? workspace.AssembliesFor(document)
                : []).ToList());

        _libraryMacros = Deferred(libraryMacros);
        _declaredNames = new DeclaredNamesScope(bufferManager.GetBuffers);

        _completionManager = new ContextCompletionManager();
    }

    public CompletionRegistrationOptions GetRegistrationOptions(CompletionCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new CompletionRegistrationOptions
        {
            DocumentSelector = TextDocumentSyncHandler.DocumentSelector,
            WorkDoneProgress = false,
            // `#` starts a macro call, `@` starts an annotation, `::` selects a static member and `<` opens a
            // generic argument list, so the editor asks as soon as they are typed.
            TriggerCharacters = new[] { " ", ".", "(", "#", ":", "@", "<" }
        };
    }

    public Task<CompletionList> Handle(CompletionParams request, CancellationToken cancellationToken)
    {
        var uri = request.TextDocument.Uri;
        var buffer = _bufferManager.GetBuffer(uri);
        var text = buffer?.Document.Text ?? _bufferManager.GetText(uri);

        if (text is null)
            return Task.FromResult(new CompletionList());

        var offset = buffer is null
            ? Workspace.OffsetAt(text, request.Position)
            : _workspace.OffsetAt(uri, request.Position);

        // Inside a string or a comment nothing is being declared or named, so nothing is offered.
        if (KeywordCompletion.IsInsideString(text, offset) || KeywordCompletion.IsInsideComment(text, offset))
            return Task.FromResult(new CompletionList());

        // Inside an import declaration only module segments are offered, one level at a time: after `import My.` the
        // next level follows, and a label never contains a dot. The text alone is enough, so this also works while
        // the document still fails to parse.
        if (ModuleCompletion.IsImportLine(text, request.Position))
        {
            return Task.FromResult(new CompletionList(ModuleCompletion.GetItems(text, request.Position,
                _bufferManager.GetBuffers(), _workspace.AssembliesFor(uri.GetFileSystemPath()))));
        }

        var assemblies = _workspace.AssembliesFor(uri.GetFileSystemPath()).ToList();

        // Inside a generic argument list only types fit. The declaration named before `<` narrows them by its
        // `where` constraints. This works from the text alone, so it also runs while the document still fails to parse.
        if (!MacroCompletion.IsMacroCall(text, offset)
            && !AttributeCompletion.IsAttributeName(text, offset)
            && !UnitCompletion.IsUnitTypePosition(text, offset)
            && GenericTypeCompletion.IsGenericArgumentList(text, offset))
        {
            return Task.FromResult(new CompletionList(GenericTypeCompletion.GetItems(buffer,
                _bufferManager.GetBuffers(), text, offset, assemblies)));
        }

        if (buffer is null)
            return Task.FromResult(new CompletionList());

        // After `#` only macro names fit, so nothing else is offered there.
        if (MacroCompletion.IsMacroCall(text, offset))
            return Task.FromResult(new CompletionList(MacroCompletion.GetItems(_bufferManager, buffer, _libraryMacros)));

        var matchings = GetMatchingNodesAt(buffer.Declarations, offset);

        // After `@` only attribute types fit, narrowed by the target of the declaration the annotation belongs to.
        if (AttributeCompletion.IsAttributeName(text, offset))
        {
            return Task.FromResult(new CompletionList(AttributeCompletion.GetItems(text, offset, matchings, buffer,
                _bufferManager.GetBuffers(), _workspace.AssembliesFor(buffer.Document.Name))));
        }

        // After `unit` in a type position only unit types and unit groups fit.
        if (UnitCompletion.IsUnitTypePosition(text, offset))
        {
            return Task.FromResult(new CompletionList(UnitCompletion.GetItems(buffer,
                _bufferManager.GetBuffers(), _workspace.AssembliesFor(buffer.Document.Name))));
        }

        // After `includes` only mixins fit, narrowed to the ones that can be applied to this kind of type.
        if (MixinCompletion.IsMixinReference(text, request.Position))
        {
            return Task.FromResult(
                new CompletionList(MixinCompletion.GetItems(_bufferManager.GetBuffers(), matchings,
                    _workspace.AssembliesFor(buffer.Document.Name))));
        }

        // `receiver.` offers the members of the receiver's type.
        if (MemberCompletion.TryGetReceiver(text, offset, out var receiver))
        {
            return Task.FromResult(new CompletionList(MemberCompletion.GetItems(receiver, matchings,
                _bufferManager.GetBuffers(), buffer, offset)));
        }

        // After `Type::` only the static members of that type fit.
        if (StaticMemberCompletion.TryGetTypeName(text, offset, out var typeName))
            return Task.FromResult(new CompletionList(
                StaticMemberCompletion.GetItems(_bufferManager.GetBuffers(), buffer, typeName)));

        var libraryFunctions = FunctionCatalog.FromAssemblies(
                _workspace.AssembliesFor(buffer.Document.Name),
                ModuleNames.ImportsOf(buffer))
            .Select(FunctionCatalog.ToCompletionItem);

        var items = _completionManager.GetItems(matchings, text, offset,
                [.. _workspace.AssembliesFor(buffer.Document.Name)])
            .Concat(_declaredNames.GetItems(buffer, offset))
            .Concat(libraryFunctions)
            .DistinctBy(item => (item.Label, item.Detail));

        return Task.FromResult(new CompletionList(items));
    }

    // Library macros are read once, on first completion, because the referenced DLLs do not change while the server runs.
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
