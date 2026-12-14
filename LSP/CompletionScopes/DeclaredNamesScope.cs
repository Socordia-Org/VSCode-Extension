using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.AST.Statements;
using Socordia.LSP.Core;

namespace Socordia.LSP.CompletionScopes;

// Offers the names visible at the cursor: local bindings and parameters first, then the top-level declarations.
// Free functions of another document are only visible when its module is imported. Macros are left out because they
// are only called with `#`, where MacroCompletion takes over.
public class DeclaredNamesScope(Func<IEnumerable<CompilationUnit>> openUnits)
{
    public IEnumerable<CompletionItem> GetItems(CompilationUnit? current, int offset)
    {
        if (current is null)
            return [];

        var currentModule = ModuleNames.Of(current);
        var all = openUnits().ToList();
        var imports = ModuleNames.ImportedModules(current, all);

        var visible = VisibleNames(current, offset)
            .Select(entry => (entry.Name, entry.Declaration, Unit: current));

        var topLevel = all
            .SelectMany(unit => unit.Declarations.Children.OfType<Declaration>()
                .Where(declaration => declaration is not MacroDeclaration and not ModuleDeclaration
                                      and not ImportStatement)
                .Select(declaration => (Unit: unit, Declaration: declaration)))
            .Where(entry => entry.Declaration is not FunctionDefinition ||
                            FunctionCatalog.IsVisible(current, entry.Unit, currentModule, imports))
            .Select(entry => (Name: DeclarationNames.Of(entry.Declaration), entry.Declaration, entry.Unit))
            .Where(entry => entry.Name is not null)
            .Select(entry => (Name: entry.Name!, entry.Declaration, entry.Unit));

        return visible
            .Concat(topLevel)
            .Select(entry => ToItem(entry.Name, entry.Declaration, entry.Unit))
            .DistinctBy(item => (item.Label, item.Detail));
    }

    private static CompletionItem ToItem(string name, Declaration declaration, CompilationUnit unit)
    {
        if (declaration is FunctionDefinition function)
        {
            var module = ModuleNames.Of(unit);
            var signature = function.Signature;

            return new CompletionItem
            {
                Label = name,
                Kind = KindOf(declaration),
                Detail = SymbolFormat.Detail(signature),
                LabelDetails = new CompletionItemLabelDetails
                {
                    Detail = SymbolFormat.Detail(signature),
                    Description = module
                },
                Documentation = FunctionCatalog.DocumentationFor(SymbolFormat.Function(signature), module)
            };
        }

        return new CompletionItem
        {
            Label = name,
            Kind = KindOf(declaration),
            Detail = DetailOf(declaration)
        };
    }

    // Walks from the cursor outward and collects every name bound in an enclosing scope.
    private static IEnumerable<(string Name, Declaration Declaration)> VisibleNames(CompilationUnit unit, int offset)
    {
        var cursorNode = ScopeResolver.Innermost(unit.Declarations, offset);

        // The root block has no parent, and asking for it throws, so the walk stops at the last node with one.
        for (var node = cursorNode; node is not null; node = node.HasParent ? node.Parent : null)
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
                    var name = DeclarationNames.Of(declaration);
                    if (name is not null && declaration.Span is { } span && span.Start <= offset)
                        yield return (name, declaration);
                }
            }
        }
    }

    // Functions get the Function kind, so the editor shows the right icon instead of the Class kind used for everything else.
    private static CompletionItemKind KindOf(Declaration declaration)
    {
        return declaration switch
        {
            FunctionDefinition => CompletionItemKind.Function,
            PropertyDeclaration => CompletionItemKind.Property,
            VariableStatement => CompletionItemKind.Field,
            _ => CompletionItemKind.Class
        };
    }

    private static string? DetailOf(Declaration declaration) => declaration switch
    {
        FunctionDefinition function => SymbolFormat.Detail(function.Signature),
        PropertyDeclaration property => SymbolFormat.TypeName(property.Type),
        ParameterDeclaration parameter => SymbolFormat.TypeName(parameter.Type),
        VariableStatement variable => SymbolFormat.TypeName(variable.Type),
        UnitDeclaration => "unit",
        UnitGroupDeclaration => "unit_group",
        EnumDeclaration => "enum",
        UnionDeclaration => "union",
        BitFieldDeclaration => "bitfield",
        InterfaceDeclaration => "interface",
        StructDeclaration => "struct",
        TypeAliasDeclaration => "using",
        _ => null
    };
}