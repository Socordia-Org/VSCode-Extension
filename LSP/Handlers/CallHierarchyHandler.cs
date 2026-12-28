using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.AST.Expressions;
using Socordia.LSP.Core;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Socordia.LSP.Handlers;

// Shows the functions that call the function under the cursor (incoming) and the functions it calls (outgoing).
// Calls are matched by name, since a call carries the name of its callee rather than a resolved target.
public class CallHierarchyHandler(BufferManager bufferManager, Workspace workspace, FeatureSettings features)
    : CallHierarchyHandlerBase
{
    public override Task<Container<CallHierarchyItem>?> Handle(CallHierarchyPrepareParams request, CancellationToken cancellationToken)
    {
        if (!features.CallHierarchy)
            return Task.FromResult<Container<CallHierarchyItem>?>(null);

        var uri = request.TextDocument.Uri;
        var identifier = workspace.GetIdentifierAt(uri, request.Position);
        if (identifier is null)
            return Task.FromResult<Container<CallHierarchyItem>?>(null);

        var function = FunctionsNamed(identifier, workspace.UnitsFor(uri.GetFileSystemPath())).Cast<(CompilationUnit Unit, FunctionDefinition Function)?>().FirstOrDefault();
        if (function is null)
            return Task.FromResult<Container<CallHierarchyItem>?>(null);

        return Task.FromResult<Container<CallHierarchyItem>?>(new Container<CallHierarchyItem>(Item(function.Value.Unit, function.Value.Function, workspace)));
    }

    public override Task<Container<CallHierarchyIncomingCall>?> Handle(CallHierarchyIncomingCallsParams request, CancellationToken cancellationToken)
    {
        if (!features.CallHierarchy)
            return Task.FromResult<Container<CallHierarchyIncomingCall>?>(null);

        var name = request.Item.Name;
        var calls = new List<CallHierarchyIncomingCall>();

        foreach (var (unit, function) in FunctionsIn(workspace.ReferenceUnitsFor(request.Item.Uri.GetFileSystemPath())))
        {
            var callsInside = Calls(function).Where(call => call.Callee.Name == name).ToList();
            if (callsInside.Count == 0)
                continue;

            calls.Add(new CallHierarchyIncomingCall
            {
                From = Item(unit, function, workspace),
                FromRanges = callsInside.Select(call => workspace.RangeOf(unit, call.Span!.Value)).ToArray()
            });
        }

        return Task.FromResult<Container<CallHierarchyIncomingCall>?>(new Container<CallHierarchyIncomingCall>(calls));
    }

    public override Task<Container<CallHierarchyOutgoingCall>?> Handle(CallHierarchyOutgoingCallsParams request, CancellationToken cancellationToken)
    {
        if (!features.CallHierarchy)
            return Task.FromResult<Container<CallHierarchyOutgoingCall>?>(null);

        var calls = new List<CallHierarchyOutgoingCall>();
        var current = bufferManager.GetBuffer(request.Item.Uri);
        var source = FunctionsNamed(request.Item.Name, current is null ? [] : [current]).Cast<(CompilationUnit Unit, FunctionDefinition Function)?>().FirstOrDefault();
        if (source is null)
            return Task.FromResult<Container<CallHierarchyOutgoingCall>?>(new Container<CallHierarchyOutgoingCall>(calls));

        var units = workspace.UnitsFor(source.Value.Unit.Document.Name);
        foreach (var group in Calls(source.Value.Function).GroupBy(call => call.Callee.Name))
        {
            var target = FunctionsNamed(group.Key, units).FirstOrDefault();
            if (target.Function is null)
                continue;

            calls.Add(new CallHierarchyOutgoingCall
            {
                To = Item(target.Unit, target.Function, workspace),
                FromRanges = group.Where(call => call.Span is not null)
                    .Select(call => workspace.RangeOf(source.Value.Unit, call.Span!.Value)).ToArray()
            });
        }

        return Task.FromResult<Container<CallHierarchyOutgoingCall>?>(new Container<CallHierarchyOutgoingCall>(calls));
    }

    private static IEnumerable<(CompilationUnit Unit, FunctionDefinition Function)> FunctionsNamed(string name,
        IEnumerable<CompilationUnit> units) => FunctionsIn(units).Where(entry => entry.Function.Signature.Name?.ToString() == name);

    private static IEnumerable<(CompilationUnit Unit, FunctionDefinition Function)> FunctionsIn(IEnumerable<CompilationUnit> units) =>
        units.SelectMany(unit => Walk(unit.Declarations).OfType<FunctionDefinition>().Select(function => (unit, function)));

    // Every call inside a function, including calls nested in its body.
    private static IEnumerable<CallExpression> Calls(AstNode node) =>
        Walk(node).OfType<CallExpression>();

    private static IEnumerable<AstNode> Walk(AstNode node)
    {
        yield return node;
        foreach (var child in node.Children)
        {
            foreach (var nested in Walk(child))
                yield return nested;
        }
    }

    private static CallHierarchyItem Item(CompilationUnit unit, FunctionDefinition function, Workspace workspace)
    {
        var name = function.Signature.Name?.ToString() ?? string.Empty;
        var span = function.Span ?? (0, 0);
        var range = workspace.RangeOf(unit, span);

        return new CallHierarchyItem
        {
            Name = name,
            Kind = SymbolKind.Function,
            Uri = DocumentUri.FromFileSystemPath(unit.Document.Name),
            Range = range,
            SelectionRange = range
        };
    }

    protected override CallHierarchyRegistrationOptions CreateRegistrationOptions(CallHierarchyCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new CallHierarchyRegistrationOptions
        {
            DocumentSelector = TextDocumentSyncHandler.DocumentSelector
        };
    }
}