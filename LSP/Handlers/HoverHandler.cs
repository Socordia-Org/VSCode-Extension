using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.AST.Expressions;
using Socordia.CodeAnalysis.AST.Statements;
using Socordia.LSP.Core;
using Socordia.Semantics;
using Socordia.Semantics.Library;
using Socordia.Semantics.Symbols;

namespace Socordia.LSP.Handlers;

public class HoverHandler(BufferManager bufferManager, Workspace workspace, SymbolResolver resolver) : IHoverHandler
{
    public HoverRegistrationOptions GetRegistrationOptions(HoverCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new HoverRegistrationOptions
        {
            DocumentSelector = TextDocumentSyncHandler.DocumentSelector,
            WorkDoneProgress = false
        };
    }

    // The innermost index expression whose brackets contain the offset, or null when the offset is not inside one.
    private static IndexExpression? IndexAt(CompilationUnit buffer, int offset)
    {
        return buffer.Declarations.ThisAndDescendents.OfType<IndexExpression>()
            .Where(index => index.Span is { } span && offset > span.Start && offset < span.End)
            .OrderBy(index => index.Span!.Value.End - index.Span!.Value.Start)
            .FirstOrDefault();
    }

    // The documentation of the operator the offset rests on: `..<`, `..` or `^`, longest first so `..<` is not `..`.
    private static string? OperatorAt(string text, int offset)
    {
        foreach (var candidate in new[] { "..<", "..", "^" })
        {
            for (var start = Math.Max(0, offset - candidate.Length); start <= Math.Min(offset, text.Length - candidate.Length); start++)
            {
                if (string.CompareOrdinal(text, start, candidate, 0, candidate.Length) == 0
                    && offset >= start && offset <= start + candidate.Length
                    && KeywordDocumentation.ForOperator(candidate) is { } doc)
                    return doc;
            }
        }

        return null;
    }

    public Task<Hover?> Handle(HoverParams request, CancellationToken token)
    {
        var uri = request.TextDocument.Uri;
        var buffer = bufferManager.GetBuffer(uri);
        var text = buffer?.Document.Text.ToString() ?? bufferManager.GetText(uri);

        if (text is null)
            return Task.FromResult<Hover?>(null);

        var offset = buffer is null ? Workspace.OffsetAt(text, request.Position) : workspace.OffsetAt(uri, request.Position);

        if (MixinTemplateCompletion.DocumentationAt(text, offset) is { } templateDoc)
        {
            if (buffer is not null)
                return Task.FromResult<Hover?>(CreateHover(templateDoc.Documentation, buffer,
                    (templateDoc.Start, templateDoc.End)));

            // Template hover works from the text alone, so it stays available while the declaration fails to parse.
            return Task.FromResult<Hover?>(new Hover
            {
                Contents = new MarkedStringsOrMarkupContent(new MarkupContent
                {
                    Value = templateDoc.Documentation,
                    Kind = MarkupKind.Markdown
                })
            });
        }

        if (buffer is null)
            return Task.FromResult<Hover?>(null);

        var ilBlock = buffer.Declarations.ThisAndDescendents.OfType<IlStatement>()
            .FirstOrDefault(node => node.Span is { } span && offset >= span.Start && offset < span.End);
        if (ilBlock is not null)
        {
            var ilModel = workspace.Semantics.ModelFor(buffer, SemanticOverloads.NodesAt(buffer.Declarations, offset),
                offset, token);
            if (IlCompletion.DocumentationAt(ilBlock, text, offset, ilModel) is { } ilDoc)
                return Task.FromResult<Hover?>(CreateHover(ilDoc.Documentation, buffer, ilDoc.Span));
        }

        var identifier = workspace.GetIdentifierAt(uri, request.Position);

        if (identifier is null)
        {
            // An operator is not an identifier, so the operator at the cursor is looked up by its text.
            if (OperatorAt(text, offset) is { } operatorDoc)
                return Task.FromResult<Hover?>(new Hover
                {
                    Contents = new MarkedStringsOrMarkupContent(new MarkupContent
                    {
                        Value = operatorDoc,
                        Kind = MarkupKind.Markdown
                    })
                });

            // Inside the brackets of `text[0]` the element type is shown for the whole index.
            if (buffer is not null && IndexAt(buffer, offset) is { } indexAt
                && workspace.Semantics.ModelFor(buffer, SemanticOverloads.NodesAt(buffer.Declarations, offset), offset,
                    token).GetTypeInfo(indexAt).Type is { } elementType)
            {
                var header = $"```scs\n{elementType.Display}\n```";
                return Task.FromResult<Hover?>(new Hover
                {
                    Contents = new MarkedStringsOrMarkupContent(new MarkupContent
                    {
                        Value = header,
                        Kind = MarkupKind.Markdown
                    })
                });
            }

            return Task.FromResult<Hover?>(null);
        }

        var identifierSpan = workspace.GetIdentifierSpanAt(uri, request.Position);

        if (KeywordDocumentation.For(identifier) is { } keywordDoc)
            return Task.FromResult<Hover?>(CreateHover(keywordDoc, buffer, identifierSpan));
        var cursorNode = ScopeResolver.Innermost(buffer.Declarations, offset);
        var assemblies = workspace.AssembliesFor(buffer.Document.Name).ToList();
        var model = workspace.Semantics
            .ModelFor(buffer, SemanticOverloads.NodesAt(buffer.Declarations, offset), offset, token);
        var information = model.ResolveName(cursorNode, identifier);
        var symbol = information.Symbol?.Declaration is { } declaration && information.Symbol.Unit is { } unit
            ? new ResolvedSymbol(unit, declaration, identifier)
            : null;

        if (ParameterPatternHover.Of(buffer.Declarations, offset, identifier, symbol?.Node) is { } patternName)
            return Task.FromResult<Hover?>(CreateHover(patternName, buffer, identifierSpan));

        // A mixin name shows the declaration it stands for, rendered as the code it is: what a type gains by including
        // the mixin. A mixin of a library has no declaration in the text, so its definition comes from the template of
        // the type the declaration compiles to.
        var isMixinName = MixinCompletion.IsMixinReference(text, request.Position)
                          || symbol is not null && IsWithinMixin(symbol.Node);

        if (isMixinName && MixinDefinitions.Of(identifier, model) is { } definition)
        {
            return Task.FromResult<Hover?>(CreateHover(MixinDefinitions.Markup(definition), buffer, identifierSpan));
        }

        if (symbol is null)
        {
            // A type of a referenced library has no source declaration, so its summary comes from the XML file the
            // library was compiled with, next to its assembly.
            if (information.Symbol is { Kind: Socordia.Semantics.Symbols.SymbolKind.Type, ClrType: { } libraryType }
                && LibraryDocumentation.SummaryOf(libraryType) is { Length: > 0 } summary)
            {
                var header = $"```scs\n{identifier}\n```";
                return Task.FromResult<Hover?>(CreateHover($"{header}\n\n{summary}", buffer, identifierSpan));
            }

            // An element of a named tuple has no declaration, so its type is shown from the receiver's tuple type.
            if (ElementTypeOf(model, cursorNode, identifier) is { } elementType)
            {
                var header = $"```scs\n{identifier}: {elementType}\n```";
                return Task.FromResult<Hover?>(CreateHover(header, buffer, identifierSpan));
            }

            // `print` and `println` are aliases of `System.Console::Write` and `System.Console::WriteLine`, and a free
            // function of an imported module can live in a referenced library. Both have no source declaration, so
            // their overloads come from the semantic model.
            var overloads = VisibleOverloads(model, buffer, workspace.UnitsFor(buffer.Document.Name), identifier, assemblies).ToList();

            return Task.FromResult(overloads.Count == 0
                ? null
                : CreateHover(FunctionCatalog.Markup(overloads), buffer, identifierSpan));
        }

        var value = resolver.Describe(symbol);
        if (cursorNode is Identifier use && use.Name == identifier && !ReferenceEquals(symbol.Node, use)
            && symbol.Node is VariableStatement or ParameterDeclaration
            && model.GetTypeInfo(use).Type is { } effective
            && model.GetTypeInfo(symbol.Node).Type is { } declared && !effective.Equals(declared))
        {
            value += $"\n\nType in this branch: `{effective.Display}`";
        }

        if (SymbolFormat.IsFreeFunction(symbol.Node))
        {
            // A call of an overloaded free function shows every overload; the declaration itself shows its own
            // signature. The declaration is recognized by the cursor being on the name in its signature.
            var onDeclaration = ReferenceEquals(symbol.Unit, buffer)
                                && workspace.SpanOfName(buffer, symbol.Node, identifier) is { } declarationSpan
                                && identifierSpan is { } cursor
                                && declarationSpan.Start <= cursor.Start
                                && declarationSpan.End >= cursor.End;

            if (!onDeclaration)
            {
                var overloads = VisibleOverloads(model, buffer, workspace.UnitsFor(buffer.Document.Name), identifier, assemblies).ToList();
                if (overloads.Count > 1)
                {
                    value = FunctionCatalog.Markup(overloads);
                    if (resolver.DocumentationOf(symbol) is { Length: > 0 } doc)
                        value += $"\n\n{doc}";
                }
            }
        }

        // An experimental declaration shows its warning in the hover, with the message of the attribute when it has one.
        if (symbol.Node is Declaration experimentalDeclaration
            && Socordia.LSP.Analysis.ExperimentalUseAnalyzer.ExperimentalOf(experimentalDeclaration) is { } experimental)
        {
            var message = Socordia.LSP.Analysis.ExperimentalUseAnalyzer.MessageOf(experimental);
            value = $"**Experimental**{(message is null ? "" : $": {message}")}\n\n{value}";
        }

        return Task.FromResult<Hover?>(CreateHover(value, buffer, identifierSpan));
    }

    private static IEnumerable<FunctionSignature> VisibleOverloads(SemanticModel model, CompilationUnit buffer,
        IReadOnlyList<CompilationUnit> units, string name, IReadOnlyList<string> assemblies)
    {
        var imports = ModuleNames.ImportedModules(buffer, units, assemblies);
        var currentModule = ModuleNames.Of(buffer);

        return FunctionCatalog.FromSymbols(model.GetFunctionOverloads(name, ModuleNames.NamespacesOf(buffer, assemblies))
            .Where(symbol => symbol.Unit is null ||
                             FunctionCatalog.IsVisible(buffer, symbol.Unit, currentModule, imports)));
    }

    // The type of the element `name` when the cursor sits on `receiver.name` and the receiver is a named tuple.
    private static string? ElementTypeOf(SemanticModel model, AstNode? cursorNode, string name)
    {
        if (cursorNode is not Identifier member || member.Name != name
            || member.Parent is not BinaryOperatorExpression { Operator: "." } access
            || !ReferenceEquals(access.Right, member))
        {
            return null;
        }

        var receiverType = model.GetTypeInfo(access.Left).Type;
        return model.GetTupleElements(receiverType)
            .Where(element => element.Name == name)
            .Select(element => element.Type)
            .FirstOrDefault();
    }

    // True when the node belongs to a mixin declaration, so the name under the caret is the mixin's own.
    private static bool IsWithinMixin(AstNode node)
    {
        for (var current = node; current is not null; current = current.HasParent ? current.Parent : null)
        {
            if (current is MixinDeclaration)
                return true;
        }

        return false;
    }

    private Hover CreateHover(string value, CompilationUnit buffer, (int Start, int End)? span)    {
        var hover = new Hover
        {
            Contents = new MarkedStringsOrMarkupContent(new MarkupContent
            {
                Value = value,
                Kind = MarkupKind.Markdown
            })
        };

        if (span is { } range)
            hover = hover with { Range = workspace.RangeOf(buffer, range) };

        return hover;
    }
}