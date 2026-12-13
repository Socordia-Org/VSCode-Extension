using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.LSP.Core;

namespace Socordia.LSP.CompletionScopes;

// Offers the names visible at the cursor: local bindings and parameters first, then top-level declarations of every open unit.
public class DeclaredNamesScope(Func<IEnumerable<CompilationUnit>> openUnits, IEnumerable<MacroDeclaration> libraryMacros)
{
    public IEnumerable<CompletionItem> GetItems(CompilationUnit? current, int offset)
    {
        var visible = current is null ? [] : VisibleNames(current, offset);
        var topLevel = openUnits()
            .SelectMany(unit => unit.Declarations.Children.OfType<Declaration>())
            .Concat(libraryMacros);

        return visible
            .Concat(topLevel.Select(declaration => (Name: Workspace.NameOf(declaration), Declaration: declaration))
                .Where(entry => entry.Name is not null)
                .Select(entry => (Name: entry.Name!, Declaration: entry.Declaration)))
            .DistinctBy(entry => entry.Name)
            .Select(entry => new CompletionItem
            {
                Label = entry.Name,
                Kind = KindOf(entry.Declaration),
                Detail = entry.Declaration is MacroDeclaration ? "macro" : null
            });
    }

    // Walks from the cursor outward and collects every name bound in an enclosing scope.
    private static IEnumerable<(string Name, Declaration Declaration)> VisibleNames(CompilationUnit unit, int offset)
    {
        var cursorNode = ScopeResolver.Innermost(unit.Declarations, offset);

        for (var node = cursorNode; node is not null; node = node.Parent)
        {
            if (node is FunctionDefinition function)
            {
                foreach (var parameter in function.Signature.Parameters)
                    yield return (parameter.Name, parameter);
            }

            if (node is Block block)
            {
                foreach (var declaration in block.Children.OfType<Declaration>())
                {
                    var name = Workspace.NameOf(declaration);
                    if (name is not null && declaration.Span is { } span && span.Start <= offset)
                        yield return (name, declaration);
                }
            }
        }
    }

    // Functions get the Function kind, so the editor shows the right icon instead of the Class kind used for everything else.
    private static CompletionItemKind KindOf(Declaration declaration)
    {
        return declaration is FunctionDefinition or MacroDeclaration ? CompletionItemKind.Function : CompletionItemKind.Class;
    }
}