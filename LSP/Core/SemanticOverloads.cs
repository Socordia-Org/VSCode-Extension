using Socordia.CodeAnalysis.AST;
using Socordia.Semantics;
using Socordia.Semantics.Library;
using Socordia.Semantics.Symbols;

namespace Socordia.LSP.Core;

// The overloads of a call, read through the shared semantic model. Formatting stays in the language server, while the
// candidates and their parameters come from the same binding signature help, named arguments and completion use.
public static class SemanticOverloads
{
    public static List<FunctionSignature> ForCall(BufferManager buffers, Workspace workspace, CompilationUnit buffer,
        IReadOnlyList<string> assemblies, int offset, string callee, string? receiver, string? constructorType,
        CancellationToken cancellationToken = default)
    {
        var model = workspace.Semantics
            .ModelFor(buffer, NodesAt(buffer.Declarations, offset), offset, cancellationToken);

        if (receiver is not null)
        {
            var receiverType = model.GetReceiverType(receiver, offset);
            var fromModel = FunctionCatalog.FromSymbols(model.GetMemberOverloads(receiverType?.Display, callee))
                .DistinctBy(signature => (signature.Detail, signature.Module))
                .ToList();

            return fromModel;
        }
        else if (constructorType is not null)
        {
            return FunctionCatalog.FromSymbols(model.GetConstructorOverloads(constructorType))
                .DistinctBy(signature => (signature.Detail, signature.Module))
                .ToList();
        }
        else
        {
            var units = buffers.GetBuffers().ToList();
            var imports = ModuleNames.ImportedModules(buffer, units, assemblies);
            var currentModule = ModuleNames.Of(buffer);
            var namespaces = ModuleNames.NamespacesOf(buffer, assemblies);
            return FunctionCatalog.FromSymbols(model.GetFunctionOverloads(callee, namespaces)
                    .Where(symbol => symbol.Unit is null ||
                                     FunctionCatalog.IsVisible(buffer, symbol.Unit, currentModule, imports)))
                .DistinctBy(signature => (signature.Detail, signature.Module))
                .ToList();
        }
    }

    public static List<AstNode> NodesAt(AstNode root, int offset)
    {
        var matchings = new List<AstNode>();
        Collect(root);
        return matchings;

        void Collect(AstNode node)
        {
            if (node.Span is { } span && offset >= span.Start && offset <= span.End)
                matchings.Add(node);

            foreach (var child in node.Children)
                Collect(child);
        }
    }
}
