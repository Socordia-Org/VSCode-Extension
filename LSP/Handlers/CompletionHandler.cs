using OmniSharp.Extensions.LanguageServer.Protocol;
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

    public CompletionHandler(BufferManager bufferManager, Workspace workspace)
    {
        _bufferManager = bufferManager;
        _workspace = workspace;

        _completionManager = new ContextCompletionManager(
            new ImportCompletionScope(),
            new KeywordCompletionScope(),
            new SnippetCompletionScope(),
            new DeclaredNamesScope(workspace.UnitsFor),
            new LibraryFunctionScope());
    }

    public CompletionRegistrationOptions GetRegistrationOptions(CompletionCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new CompletionRegistrationOptions
        {
            DocumentSelector = TextDocumentSyncHandler.DocumentSelector,
            WorkDoneProgress = false,
            // `#` starts a macro call, `@` starts an attribute, `::` selects a static member, `<` opens a
            // generic argument list, `$` starts an interpolation or mixin template token, `|` starts a transform chain
            // and `/` starts a doc comment, so the
            // editor asks as soon as they are typed.
            TriggerCharacters = new[] { " ", ".", "(", ",", "#", ":", "@", "<", "$", "|", "/", ">", "\"" }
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

        if (DocCommentCompletion.IsInDocComment(text, offset))
            return Task.FromResult(new CompletionList(DocCommentCompletion.GetItems(text, offset, buffer)));

        buffer = ParseWithoutTypedWord(uri, text, offset, buffer);

        var matchings = buffer is null ? [] : GetMatchingNodesAt(buffer.Declarations, offset);
        var caret = CaretContextResolver.Resolve(text, offset, request.Position, matchings, buffer,
            _workspace.AssembliesFor(uri.GetFileSystemPath()));

        // A quote also closes a string, so typing one only asks inside the strings that name something.
        if (request.Context?.TriggerCharacter == "\""
            && caret.Kind is not (CaretContextKind.MapperArgument or CaretContextKind.MixinTypeReference))
            return Task.FromResult(new CompletionList());

        return Task.FromResult(new CompletionList(
            GetItems(caret, request.Position, text, offset, matchings, buffer, uri, cancellationToken)));
    }

    // The syntax of the parameter the caret's string argument binds to, from a `@StringSyntax` mark on a source
    // function or in the metadata of a library method. Null when that parameter carries no mark.
    private string? ArgumentSyntaxAt(string text, int offset, CompilationUnit? buffer, DocumentUri uri)
    {
        if (buffer is null)
            return null;

        var (callee, activeParameter, calleeStart) = SignatureHelpHandler.FindCall(text, offset);
        if (callee is null)
            return null;

        var receiver = TextSearch.ReceiverBefore(text, calleeStart);
        var constructorType = receiver is null ? TextSearch.TypeBeforeConstructorCall(text, calleeStart) : null;
        var assemblies = _workspace.AssembliesFor(uri.GetFileSystemPath()).ToList();

        foreach (var signature in SemanticOverloads.ForCall(_bufferManager, _workspace, buffer, assemblies, offset,
                     callee, receiver, constructorType))
        {
            var syntax = signature.Source is { } function
                ? StringSyntaxCompletion.SyntaxOfSourceParameter(function, activeParameter)
                : signature.StringSyntaxes.GetValueOrDefault(activeParameter);

            if (syntax is not null)
                return syntax;
        }

        return null;
    }

    private IEnumerable<CompletionItem> GetItems(CaretContext caret, Position position, string text, int offset,
        IReadOnlyList<AstNode> matchings, CompilationUnit? buffer, DocumentUri uri,
        CancellationToken cancellationToken)
    {
        if (caret.Kind == CaretContextKind.None)
            return [];

        var path = buffer?.Document.Name ?? uri.GetFileSystemPath();
        var units = _workspace.UnitsFor(path);

        // Inside a string argument, a parameter marked `@StringSyntax` gets the content of its syntax, as the C# editor
        // offers it. Other strings keep their completion.
        if (caret.Kind == CaretContextKind.Value && ArgumentSyntaxAt(text, offset, buffer, uri) is { } syntax)
        {
            var items = StringSyntaxCompletion.ContentItemsFor(syntax).ToList();
            if (items.Count > 0)
                return items;
        }

        // Inside an import declaration only module segments are offered, one level at a time: after `import My.` the
        // next level follows, and a label never contains a dot. The text alone is enough, so this also works while
        // the document still fails to parse.
        if (caret.Kind == CaretContextKind.Import)
        {
            return ModuleCompletion.GetItems(text, position, units,
                _workspace.AssembliesFor(uri.GetFileSystemPath()));
        }

        // Inside a generic argument list only types fit. The declaration named before `<` narrows them by its
        // `where` constraints. This works from the text alone, so it also runs while the document still fails to parse.
        if (caret.Kind == CaretContextKind.GenericArgument)
        {
            return GenericTypeCompletion.GetItems(buffer, units, text, offset,
                _workspace.AssembliesFor(uri.GetFileSystemPath()).ToList());
        }

        if (caret.Kind == CaretContextKind.MapperArgument)
        {
            return MapperCompletion.ArgumentItems(buffer, units, text, offset,
                _workspace.AssembliesFor(uri.GetFileSystemPath()).ToList());
        }

        if (caret.Kind == CaretContextKind.MemberSelectionArgument)
        {
            return MemberSelectionCompletion.GetItems(buffer, units, text, offset,
                _workspace.AssembliesFor(uri.GetFileSystemPath()).ToList());
        }

        if (caret.Kind == CaretContextKind.MixinTypeReference)
        {
            return MixinTypeReference.GetItems(buffer, units, text, offset,
                _workspace.AssembliesFor(uri.GetFileSystemPath()).ToList());
        }

        if (caret.Kind == CaretContextKind.MixinTemplate)
            return MixinTemplateCompletion.GetItems(text, offset);

        if (caret.Kind is CaretContextKind.IlOpcode or CaretContextKind.IlOperand)
        {
            var ilAssemblies = _workspace.AssembliesFor(path).ToList();
            var ilModel = buffer is not null && StaticMemberCompletion.TryGetTypeName(text, offset, out _)
                ? _workspace.Semantics.ModelFor(buffer, matchings, offset, cancellationToken)
                : null;
            return IlCompletion.GetItems(text, offset, buffer, units, ilAssemblies, ilModel);
        }

        if (buffer is null)
            return [];

        var assemblies = _workspace.AssembliesFor(buffer.Document.Name).ToList();

        switch (caret.Kind)
        {
            // After `#` only macro names fit, so nothing else is offered there.
            case CaretContextKind.Macro:
                return MacroCompletion.GetItems(units, buffer, _workspace.LibraryMacroGroupsFor(path));

            // Inside the string of `@CallerArgumentExpression` or `@CallerArgumentName` only the parameter names of the
            // function fit, because the marker names one of them.
            case CaretContextKind.CallerArgumentName:
                return CallerArgumentCompletion.GetItems(matchings);

            // Inside the string of `@StringSyntax` only the syntax names fit.
            case CaretContextKind.StringSyntaxName:
                return StringSyntaxCompletion.GetItems();

            // The marker of `#typesWithAttribute` is any attribute that can be written as `@Name`. A marker names a type
            // and not a declaration, so no target narrows the list.
            case CaretContextKind.TypesWithAttributeMarker:
                return AttributeCatalog.GetItems(buffer, units, assemblies, null);

            // After `@` only attribute types fit, narrowed by the target of the declaration the attribute belongs to.
            case CaretContextKind.Attribute:
            {
                var mapperItems = MapperCompletion.AttributeItems(text, offset);
                var names = mapperItems.Select(item => item.Label).ToHashSet();
                return mapperItems.Concat(AttributeCompletion.GetItems(text, offset, matchings, buffer, units, assemblies)
                    .Where(item => !names.Contains(item.Label)));
            }

            // After `unit` in a type position only unit types and unit groups fit.
            case CaretContextKind.UnitTypePosition:
            {
                var unitModel = _workspace.Semantics.ModelFor(buffer, matchings, offset, cancellationToken);
                return UnitCompletion.GetItems(buffer, units, assemblies, unitModel);
            }

            // A type position offers the type tags. Once a tag is written, only the base types it accepts follow.
            // Ordinary type names still fit there, so they are offered alongside.
            case CaretContextKind.TypePosition:
                return TypePositionItems(text, offset, buffer, assemblies);

            // After `includes` only mixins fit, narrowed to the ones that can be applied to this kind of type. Right after
            // a type's name the mixins fit too, and the `includes` keyword is written in front of the chosen one.
            case CaretContextKind.MixinReference:
            {
                var mixinModel = _workspace.Semantics.ModelFor(buffer, matchings, offset, cancellationToken);
                return MixinCompletion.GetItems(units, matchings, assemblies,
                    MixinCompletion.HeaderKeyword(text, position), mixinModel);
            }

            // The name of an operator function is one of the names the language overloads.
            case CaretContextKind.OperatorName:
                return OperatorNameCompletion.GetItems();

            // The source of a query is a sequence in scope; a clause keyword starts the next clause.
            case CaretContextKind.QuerySource:
                return QueryCompletion.SourceItems(_workspace.Semantics.ModelFor(buffer, matchings, offset, cancellationToken), offset);

            case CaretContextKind.QueryClause:
                return QueryCompletion.ClauseItems();

            case CaretContextKind.QueryCollection:
                return QueryCompletion.CollectionItems();

            // Right after `let` only `mut` fits; existing variable names do not.
            case CaretContextKind.VariableName:
                return KeywordCompletion.ItemsFor(matchings, text, offset);

            // `Namespace.` offers the sub-namespaces and the public types of that namespace.
            case CaretContextKind.NamespaceAccess:
                return NamespaceCompletion.TryGetNamespace(text, offset, assemblies, out var namespaceName)
                    ? NamespaceCompletion.GetItems(namespaceName, assemblies)
                    : [];

            // `receiver.` offers the members of the receiver's type.
            case CaretContextKind.MemberAccess:
                if (!MemberCompletion.TryGetReceiver(text, offset, out var receiver))
                    return [];

                var receiverModel = _workspace.Semantics.ModelFor(buffer, matchings, offset, cancellationToken);
                return MemberCompletion.GetItems(receiver, matchings, units, buffer, offset,
                    assemblies, receiverModel, cancellationToken);

            // After `Type::` only the static members of that type fit.
            case CaretContextKind.StaticMemberAccess:
                if (!StaticMemberCompletion.TryGetTypeName(text, offset, out var typeName))
                    return [];

                var staticModel = _workspace.Semantics.ModelFor(buffer, matchings, offset, cancellationToken);
                return StaticMemberCompletion.GetItems(units, buffer, typeName, assemblies,
                    staticModel, offset);

            // After `Enum::Member |` the members of that enum come first, then everything else that fits.
            case CaretContextKind.FlagOperand:
                var flagModel = _workspace.Semantics.ModelFor(buffer, matchings, offset, cancellationToken);
                var flagMembers = FlagOperandDetector.TryGetEnumName(text, offset, out var enumName)
                    ? StaticMemberCompletion.GetItems(units, buffer, enumName, assemblies, flagModel, offset)
                        .Where(item => item.Kind == CompletionItemKind.EnumMember)
                        .Select(item => new CompletionItem
                        {
                            Label = item.Label,
                            Kind = item.Kind,
                            Detail = item.Detail,
                            LabelDetails = item.LabelDetails,
                            Documentation = item.Documentation,
                            SortText = "0" + item.Label
                        })
                        .ToList()
                    : [];

                return flagMembers.Concat(DefaultItems(caret, text, offset, matchings, buffer, assemblies,
                    cancellationToken));

            default:
                return DefaultItems(caret, text, offset, matchings, buffer, assemblies, cancellationToken);
        }
    }

    // The completions of the general providers, with the named arguments of the call at the caret in front.
    private IEnumerable<CompletionItem> DefaultItems(CaretContext caret, string text, int offset,
        IReadOnlyList<AstNode> matchings, CompilationUnit buffer, IReadOnlyList<string> assemblies,
        CancellationToken cancellationToken)
    {
        var namedArguments = NamedArgumentCompletion.GetItems(
            text, offset, buffer, _bufferManager, _workspace, assemblies, cancellationToken);
        var model = _workspace.Semantics.ModelFor(buffer, matchings, offset, cancellationToken);
        var completions = _completionManager.GetItems(
            new CompletionScopeContext(caret, buffer, matchings, text, assemblies, _workspace.Version, model));
        return namedArguments.Count == 0 ? completions : namedArguments.Concat(completions);
    }

    private IEnumerable<CompletionItem> TypePositionItems(string text, int offset, CompilationUnit? buffer,
        IReadOnlyList<string> assemblies)
    {
        // After `..` in a `with` clause only the integer types fit, since a range runs over them alone.
        if (TypePositionDetector.IsWithRangeEnd(text, offset))
            return RangeCompletion.GetItems();

        var tags = TagCompletion.AllTags(assemblies);
        var written = TagCompletion.WrittenTags(text, offset, tags);
        var tagItems = TagCompletion.GetItems(tags, written);

        // A tag was written, so the base type follows and the ordinary type names do not fit in its place.
        if (written.Count > 0)
            return tagItems;

        var names = buffer is null
            ? []
            : _completionManager.GetItems(new CompletionScopeContext(
                new CaretContext(CaretContextKind.TypePosition, string.Empty, offset, null), buffer, [], text,
                assemblies, _workspace.Version)).ToList();

        return tagItems.Concat(names);
    }

    // The buffer is parsed on every change, so a half-typed name such as `tes` in a body can make the parser take the
    // following function into that body. Completion parses the text with the typed word blanked out, so the
    // declarations after the caret stay visible. The buffer itself is left as it is.
    private CompilationUnit? ParseWithoutTypedWord(DocumentUri uri, string text, int offset, CompilationUnit? buffer)
    {
        if (buffer is null)
            return null;

        var blanked = CaretContextResolver.WithoutTypedWord(text, offset);
        if (ReferenceEquals(blanked, text))
            return buffer;

        return new DocumentParser(_bufferManager, _workspace.MacroSourcesFor, _workspace.UnitsFor)
            .Parse(uri.GetFileSystemPath(), blanked);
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
