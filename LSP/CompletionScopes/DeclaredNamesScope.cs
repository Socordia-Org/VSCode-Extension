using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.AST.Statements;
using Socordia.LSP.Core;

namespace Socordia.LSP.CompletionScopes;

// Offers the names visible at the cursor: local bindings and parameters first, then the top-level declarations.
// Free functions of another document are only visible when its module is imported. Macros are left out because they
// are only called with `#`, where MacroCompletion takes over.
public class DeclaredNamesScope(Func<string, IEnumerable<CompilationUnit>> openUnits) : ContextCompletionHandler
{
    public DeclaredNamesScope(Func<IEnumerable<CompilationUnit>> openUnits) : this(_ => openUnits()) { }

    private readonly object _cacheLock = new();
    private long _version = -1;
    private readonly Dictionary<string, IReadOnlyList<CompilationUnit>> _unitsByDocument = new(Workspace.Paths);
    private readonly Dictionary<(string Document, bool Statement), IReadOnlyList<CompletionItem>> _topLevelCache = new();
    private readonly Dictionary<string, IReadOnlyList<CompletionItem>> _typeCache = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Document, int Offset, bool Statement), IReadOnlyList<CompletionItem>> _visibleCache = new();

    public override IReadOnlySet<CaretContextKind> Contexts { get; } = new HashSet<CaretContextKind>
    {
        CaretContextKind.Root,
        CaretContextKind.Statements,
        CaretContextKind.Members,
        CaretContextKind.Value,
        CaretContextKind.SpreadSource,
        CaretContextKind.TypePosition
    };

    public override IEnumerable<CompletionItem> GetItems(CompletionScopeContext context)
    {
        lock (_cacheLock)
        {
            if (_version != context.Version)
            {
                _version = context.Version;
                _unitsByDocument.Clear();
                _topLevelCache.Clear();
                _typeCache.Clear();
                _visibleCache.Clear();
            }

            return context.Caret.Kind switch
            {
                CaretContextKind.TypePosition => GetTypeItems(context),
                CaretContextKind.SpreadSource => GetSpreadItems(context),
                _ => GetItemsCached(context.Buffer, context.Caret.Offset,
                    context.Caret.Kind == CaretContextKind.Statements)
            };
        }
    }

    private IReadOnlyList<CompilationUnit> UnitsFor(CompilationUnit current)
    {
        var name = current.Document.Name;
        if (!_unitsByDocument.TryGetValue(name, out var units))
            _unitsByDocument[name] = units = openUnits(name).ToList();

        return units;
    }

    private IEnumerable<CompletionItem> GetSpreadItems(CompletionScopeContext context)
    {
        var expected = context.Caret.ExpectedSequenceElementType;

        return VisibleItemsCore(context.Buffer, context.Caret.Offset, statement: false,
                declaration => SpreadCompletion.IsSpreadSource(declaration, expected))
            .Concat(TopLevelItemsCore(context.Buffer, UnitsFor(context.Buffer), statement: false,
                declaration => SpreadCompletion.IsSpreadSource(declaration, expected)))
            .DistinctBy(item => (item.Label, item.Detail))
            .ToList();
    }

    private IEnumerable<CompletionItem> GetItemsCached(CompilationUnit current, int offset, bool statement)
    {
        return VisibleItems(current, offset, statement)
            .Concat(TopLevelItems(current, statement))
            .DistinctBy(item => (item.Label, item.Detail))
            .ToList();
    }

    private IReadOnlyList<CompletionItem> VisibleItems(CompilationUnit current, int offset, bool statement)
    {
        var key = (current.Document.Name, offset, statement);
        if (_visibleCache.TryGetValue(key, out var cached))
            return cached;

        var items = VisibleItemsCore(current, offset, statement).ToList();
        _visibleCache[key] = items;
        return items;
    }

    private IReadOnlyList<CompletionItem> TopLevelItems(CompilationUnit current, bool statement)
    {
        var key = (current.Document.Name, statement);
        if (_topLevelCache.TryGetValue(key, out var cached))
            return cached;

        var items = TopLevelItemsCore(current, UnitsFor(current), statement).ToList();
        _topLevelCache[key] = items;
        return items;
    }

    private IReadOnlyList<CompletionItem> GetTypeItems(CompletionScopeContext context)
    {
        var path = context.Buffer.Document.Name;
        if (_typeCache.TryGetValue(path, out var cached))
            return cached;

        var items = GetTypeItemsCore(context, UnitsFor(context.Buffer)).ToList();
        _typeCache[path] = items;
        return items;
    }

    // In a type position only types fit: the declarations of the open documents that declare a type, the primitive
    // types and the public types of the referenced libraries that the document's imports reach.
    private static IEnumerable<CompletionItem> GetTypeItemsCore(CompletionScopeContext context,
        IReadOnlyList<CompilationUnit> all)
    {
        var current = context.Buffer;
        var currentModule = ModuleNames.Of(current);

        var source = all
            .SelectMany(unit => unit.Declarations.Children.OfType<Declaration>()
                .Where(IsTypeDeclaration)
                .Select(declaration => (Unit: unit, Declaration: declaration)))
            .Select(entry => (Name: DeclarationNames.Of(entry.Declaration), entry.Declaration))
            .Where(entry => entry.Name is not null)
            .Select(entry => ToTypeItem(entry.Name!, entry.Declaration, CompletionSortText.Document));

        var primitives = GenericTypeCompletion.PrimitiveTypes
            .Select(primitive => new CompletionItem
            {
                Label = primitive.Name,
                Kind = CompletionItemKind.TypeParameter,
                Detail = "primitive",
                SortText = CompletionSortText.Document
            });

        var imports = ModuleNames.ImportedModules(current, all, context.Assemblies);

        var library = Utils.KnownLibraryTypes(context.Assemblies)
            .Where(type => !type.IsNested && !type.IsGenericTypeDefinition)
            .Where(type => string.IsNullOrEmpty(type.Namespace) || type.Namespace == currentModule
                           || imports.Contains(type.Namespace))
            .Select(type => new CompletionItem
            {
                Label = NameText.StripArity(type.Name),
                Kind = type.IsInterface ? CompletionItemKind.Interface
                    : type.IsEnum ? CompletionItemKind.Enum
                    : type.IsValueType ? CompletionItemKind.Struct
                    : CompletionItemKind.Class,
                Detail = type.Namespace ?? "library",
                SortText = CompletionSortText.Library
            });

        return source
            .Concat(primitives)
            .Concat(library)
            .DistinctBy(item => item.Label);
    }

    // In a statement only values, functions and statements fit. A type fits only when it has a static function, which
    // is called as `Type::name()`. Other declarations are not types and stay in the list.
    private static bool FitsInStatement(Declaration declaration)
    {
        if (!IsTypeDeclaration(declaration))
            return true;

        return declaration.Children.OfType<FunctionDefinition>()
            .Any(function => function.HasModifier(Modifier.Static));
    }

    // Struct and interface declarations derive from ClassDeclaration, so that pattern covers all three.
    private static bool IsTypeDeclaration(Declaration declaration) =>
        declaration is ClassDeclaration or EnumDeclaration or UnionDeclaration or DelegateDeclaration
            or BitFieldDeclaration or TypeAliasDeclaration;

    private static CompletionItem ToTypeItem(string name, Declaration declaration, string sortText) => new()
    {
        Label = name,
        Kind = declaration switch
        {
            InterfaceDeclaration => CompletionItemKind.Interface,
            EnumDeclaration => CompletionItemKind.Enum,
            StructDeclaration or UnionDeclaration or BitFieldDeclaration => CompletionItemKind.Struct,
            _ => CompletionItemKind.Class
        },
        Detail = DetailOf(declaration),
        SortText = sortText
    };

    public IEnumerable<CompletionItem> GetItems(CompilationUnit? current, int offset)
    {
        if (current is null)
            return [];

        var all = openUnits(current.Document.Name).ToList();

        return VisibleItemsCore(current, offset, statement: false)
            .Concat(TopLevelItemsCore(current, all, statement: false))
            .DistinctBy(item => (item.Label, item.Detail));
    }

    private static IEnumerable<CompletionItem> VisibleItemsCore(CompilationUnit current, int offset, bool statement,
        Func<Declaration, bool>? filter = null)
    {
        foreach (var entry in VisibleNames(current, offset))
        {
            if (entry.Declaration is { } declaration)
            {
                if (filter is not null && !filter(declaration))
                    continue;

                if (!statement || FitsInStatement(declaration))
                    yield return ToItem(entry.Name, declaration, current, CompletionSortText.Local);
            }
            else if (filter is null)
            {
                yield return new CompletionItem
                {
                    Label = entry.Name,
                    Kind = CompletionItemKind.Variable,
                    Detail = entry.Detail,
                    SortText = CompletionSortText.Local
                };
            }
        }
    }

    private static IEnumerable<CompletionItem> TopLevelItemsCore(CompilationUnit current,
        IReadOnlyList<CompilationUnit> all, bool statement, Func<Declaration, bool>? filter = null)
    {
        var currentModule = ModuleNames.Of(current);
        var imports = ModuleNames.ImportedModules(current, all);

        return all
            .SelectMany(unit => unit.Declarations.Children.OfType<Declaration>()
                .Where(declaration => declaration is not MacroDeclaration and not ModuleDeclaration
                                      and not ImportStatement)
                .Where(declaration => filter is null || filter(declaration))
                .Where(declaration => !statement || FitsInStatement(declaration))
                .Select(declaration => (Unit: unit, Declaration: declaration)))
            .Where(entry => entry.Declaration is not FunctionDefinition ||
                            FunctionCatalog.IsVisible(current, entry.Unit, currentModule, imports))
            .Select(entry => (Name: DeclarationNames.Of(entry.Declaration), entry.Declaration, entry.Unit))
            .Where(entry => entry.Name is not null)
            .Select(entry => ToItem(entry.Name!, entry.Declaration, entry.Unit, CompletionSortText.Document));
    }

    private static CompletionItem ToItem(string name, Declaration declaration, CompilationUnit unit,
        string sortText)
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
                Documentation = FunctionCatalog.DocumentationFor(SymbolFormat.Function(signature), module),
                SortText = sortText
            };
        }

        return new CompletionItem
        {
            Label = name,
            Kind = KindOf(declaration),
            Detail = DetailOf(declaration),
            SortText = sortText
        };
    }

    // Walks from the cursor outward and collects every name bound in an enclosing scope. A catch variable has no
    // declaration node, so it carries its type as detail instead.
    private static IEnumerable<(string Name, Declaration? Declaration, string? Detail)> VisibleNames(
        CompilationUnit unit, int offset)
    {
        var cursorNode = ScopeResolver.Innermost(unit.Declarations, offset);

        // The root block has no parent, and asking for it throws, so the walk stops at the last node with one.
        for (var node = cursorNode; node is not null; node = node.HasParent ? node.Parent : null)
        {
            if (node is FunctionDefinition function)
            {
                foreach (var parameter in function.Signature.Parameters)
                    yield return (parameter.Name, parameter, null);
            }

            if (node is CatchStatement catchStatement)
                yield return (catchStatement.ExceptionValueName.Name, null, catchStatement.ExceptionType.Name);

            // The root block holds the top-level declarations, which the caller adds separately so they can be
            // filtered by imports and ranked behind local names.
            if (node is Block block && node is not RootBlock)
            {
                foreach (var declaration in block.Children.OfType<Declaration>())
                {
                    var name = DeclarationNames.Of(declaration);
                    if (name is not null && declaration.Span is { } span && span.Start <= offset)
                        yield return (name, declaration, null);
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
        DelegateDeclaration => "delegate",
        UnitDeclaration => "unit",
        UnitGroupDeclaration => "unit_group",
        EnumDeclaration => "enum",
        UnionDeclaration => "union",
        BitFieldDeclaration => "bitfield",
        InterfaceDeclaration => "interface",
        StructDeclaration => "struct",
        TypeAliasDeclaration => "using",
        ClassDeclaration => "class",
        _ => null
    };
}