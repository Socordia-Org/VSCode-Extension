using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.AST.Expressions;
using Socordia.CodeAnalysis.AST.Statements;
using Socordia.CodeAnalysis.AST.Statements.Loops;
using Socordia.CodeAnalysis.AST.TypeNames;
using Socordia.Semantics;
using Socordia.Semantics.Binding;
using Socordia.Semantics.Symbols;
using Socordia.Semantics.Types;

namespace Socordia.LSP.Core;

// Reference requests need a unique answer, unlike completion and hover, which can use a best-effort symbol.
internal sealed class ReferenceSymbolBinder(SemanticModel model)
{
    private readonly string? _module = ModuleNames.Of(model.Unit);
    private readonly IReadOnlyList<(string Path, bool Wildcard)> _imports = ModuleNames.AllImportPathsOf(model.Unit);
    private readonly Dictionary<string, List<(CompilationUnit Unit, Declaration Declaration)>> _topLevel = new(StringComparer.Ordinal);

    public Symbol? Bind(AstNode node, string name)
    {
        switch (node)
        {
            case SimpleTypeName simple:
                var parent = simple.HasParent ? simple.Parent : null;
                if (parent is QualifiedTypeName qualified && !ReferenceEquals(qualified.Type, simple))
                    return null;
                if (parent is TaggedTypeName tagged && tagged.Tags.Contains(simple))
                    return TopLevelSymbol(name, null, declaration => declaration is TagDeclaration);
                return TypeSymbol(name, TypeNameText.NamespaceOf(parent as QualifiedTypeName ?? (TypeName)simple), simple);
            case MixinReference:
                return TopLevelSymbol(name, null, declaration => declaration is MixinDeclaration);
            case Identifier id:
                return BindIdentifier(id);
            default:
                return null;
        }
    }

    private Symbol? BindIdentifier(Identifier identifier)
    {
        if (!identifier.HasParent || PatternScopes.IsPropertySubpatternName(identifier))
            return null;

        var name = identifier.Name;
        var call = identifier.Parent is CallExpression expression && ReferenceEquals(expression.Callee, identifier)
            ? expression : null;
        var use = (AstNode?)call ?? identifier;

        // In `A.B::member`, only the rightmost segment on the left of `::` names the type.
        if (StaticReceiverPath(identifier) is { } path)
            return TypeSymbol(name, SplitName(path).Qualifier, identifier);
        if (IsInsideStaticReceiver(identifier))
            return null;

        if (use.Parent is BinaryOperatorExpression { Operator: "." or "::" } access && ReferenceEquals(access.Right, use))
        {
            if (access.Operator == "::" && call is not null && QualifiedGlobals(access.Left) is { } module)
                return BindCall(call, SourceSymbols(TopLevel(name).Where(candidate => ModuleNames.Of(candidate.Unit) == module)
                    .Where(candidate => candidate.Declaration is FunctionDefinition)), preferCurrentModule: false);

            return BindMember(access, name, call);
        }

        if (Ancestors(identifier).Any(node => node is ImportStatement or ModuleDeclaration or TypeAliasDeclaration))
            return null;
        if (identifier.Parent is MacroCallExpression macro && ReferenceEquals(macro.Callee, identifier))
            return TopLevelSymbol(name, null, declaration => declaration is MacroDeclaration);

        var symbol = model.GetSymbolInfo(identifier).Symbol;
        if (Ancestors(identifier).OfType<LambdaExpression>().FirstOrDefault(lambda =>
                lambda.Parameters.Any(parameter => parameter.Name == name)) is { } lambda
            && (symbol?.Declaration is not { } existing || !PatternScopes.IsWithin(lambda, existing)))
        {
            return SourceSymbol(model.Unit, lambda.Parameters.First(parameter => parameter.Name == name));
        }
        if (symbol?.Declaration is { HasParent: true } declaration && declaration.Parent is not RootBlock)
        {
            // The binding is not yet visible in its own initializer or the loop's collection expression.
            if (declaration is VariableStatement variable && PatternScopes.IsWithin(variable.Initializer, identifier)
                || declaration is Identifier { Parent: ForStatement loop } && PatternScopes.IsWithin(loop.Arr, identifier))
                return null;

            if (declaration is not FunctionDefinition || symbol.ContainingType is null)
                return symbol;

            var siblings = declaration.Parent.Children.OfType<FunctionDefinition>()
                .Where(function => SymbolReferences.DeclarationName(function) == name)
                .Select(function => SourceSymbol(symbol.Unit ?? model.Unit, function));
            return call is null ? Unique(siblings) : BindCall(call, siblings, preferCurrentModule: false);
        }

        if (call is not null)
        {
            var functions = model.GetFunctionOverloads(name)
                .Where(candidate => candidate.Unit is null || IsVisible(candidate.Unit));
            return BindCall(call, functions, preferCurrentModule: true);
        }

        return TopLevelSymbol(name, null, declaration => declaration is not MacroDeclaration);
    }

    private Symbol? BindMember(BinaryOperatorExpression access, string name, CallExpression? call)
    {
        var isStatic = access.Operator == "::";
        var display = isStatic ? TypePath(access.Left) : model.GetTypeInfo(access.Left).Display;
        if (display is null)
            return null;

        var (qualifier, simple) = SplitName(NameText.WithoutTypeArguments(display));
        var type = TypeSymbol(simple, qualifier, access.Left);
        if (type?.Declaration is not Declaration owner || type.Unit is not { } unit)
            return null;

        // The semantic model's member lookup can take a same-named type from a different module. Restrict candidates
        // to the resolved owner and implementations that resolve back to that same owner.
        var direct = owner.Children.OfType<Declaration>()
            .Where(member => SymbolReferences.DeclarationName(member) == name)
            .Select(member => SourceSymbol(unit, member));
        var extensions = model.Compilation.Units.Where(IsVisible)
            .SelectMany(candidate => candidate.Declarations.Children.OfType<ImplementationDeclaration>()
                .Select(implementation => (Unit: candidate, Implementation: implementation)))
            .Where(entry => TypeNameText.SimpleName(entry.Implementation.Target) == simple)
            .Where(entry => new ReferenceSymbolBinder(model.Compilation.GetModel(entry.Unit,
                        cancellationToken: model.CancellationToken))
                    .TypeSymbol(simple, TypeNameText.NamespaceOf(entry.Implementation.Target), entry.Implementation.Target)
                    ?.Declaration == owner)
            .SelectMany(entry => entry.Implementation.Members.OfType<Declaration>()
                .Where(member => SymbolReferences.DeclarationName(member) == name)
                .Select(member => SourceSymbol(entry.Unit, member)));

        var members = direct.Concat(extensions)
            .Where(member => isStatic == (member.IsStatic || owner.HasModifier(Modifier.Static) || member.Kind == SymbolKind.EnumMember));
        if (call is not null)
            return BindCall(call, members.Where(member => member.Declaration is FunctionDefinition), preferCurrentModule: false);

        return Unique(members);
    }

    private Symbol? TypeSymbol(string name, string? qualifier, AstNode use)
    {
        if (qualifier is null && (PrimitiveTypeNames.IsPrimitive(name) || Ancestors(use).Any(node => node switch
            {
                Signature signature => signature.TypeParameters.Contains(name),
                ClassDeclaration type => type.TypeParameters.Contains(name),
                UnionDeclaration type => type.TypeParameters.Contains(name),
                _ => false
            })))
            return null;

        return TopLevelSymbol(name, qualifier, declaration => declaration is ClassDeclaration or EnumDeclaration
            or UnionDeclaration or BitFieldDeclaration or DelegateDeclaration or TypeAliasDeclaration);
    }

    private Symbol? TopLevelSymbol(string name, string? qualifier, Func<Declaration, bool> predicate)
    {
        var candidates = TopLevel(name).Where(candidate => predicate(candidate.Declaration));
        if (qualifier is not null)
            candidates = candidates.Where(candidate => ModuleNames.Of(candidate.Unit) == qualifier);
        else
        {
            var own = candidates.Where(candidate => ModuleNames.Of(candidate.Unit) == _module).ToList();
            candidates = own.Count > 0 ? own : candidates.Where(candidate => IsVisible(candidate.Unit));
        }
        return Unique(SourceSymbols(candidates));
    }

    private List<(CompilationUnit Unit, Declaration Declaration)> TopLevel(string name)
    {
        if (!_topLevel.TryGetValue(name, out var candidates))
        {
            candidates = [.. model.Compilation.Units.SelectMany(unit => unit.Declarations.Children.OfType<Declaration>()
                .Where(declaration => SymbolReferences.DeclarationName(declaration) == name)
                .Select(declaration => (unit, declaration)))];
            _topLevel[name] = candidates;
        }
        return candidates;
    }

    private IEnumerable<Symbol> SourceSymbols(IEnumerable<(CompilationUnit Unit, Declaration Declaration)> candidates) =>
        candidates.Select(candidate => SourceSymbol(candidate.Unit, candidate.Declaration));

    private Symbol SourceSymbol(CompilationUnit unit, Declaration declaration) =>
        (ReferenceEquals(unit, model.Unit) ? model : model.Compilation.GetModel(unit, cancellationToken: model.CancellationToken))
        .GetSymbolInfo(declaration).Symbol!;

    private bool IsVisible(CompilationUnit unit)
    {
        var module = ModuleNames.Of(unit);
        return string.IsNullOrEmpty(module) || module == _module || _imports.Any(import => ModuleNames.Covers(import, module));
    }

    private Symbol? BindCall(CallExpression call, IEnumerable<Symbol> candidates, bool preferCurrentModule)
    {
        var names = call.Arguments.Select(argument => (argument as NamedArgument)?.Name).ToArray();
        var matching = candidates.Where(candidate =>
        {
            var parameters = candidate.Parameters.Select(parameter => new ArgumentParameter(parameter.Name,
                !parameter.IsOptional && !parameter.IsParams, parameter.IsParams)).ToArray();
            return ArgumentBinder.TryBind(names, parameters, parameters.All(parameter => !string.IsNullOrEmpty(parameter.Name)),
                out _, out _);
        }).ToList();

        if (preferCurrentModule)
        {
            var own = matching.Where(candidate => candidate.Unit is { } unit && ModuleNames.Of(unit) == _module).ToList();
            if (own.Count > 0)
                matching = own;
        }

        // The available semantic overloads are shape-based; do not guess between same-shape candidates.
        return Unique(matching);
    }

    private static Symbol? Unique(IEnumerable<Symbol> candidates)
    {
        using var iterator = candidates.GetEnumerator();
        if (!iterator.MoveNext())
            return null;
        var first = iterator.Current;
        return !iterator.MoveNext() ? first : null;
    }

    private static string? QualifiedGlobals(AstNode node) => TypePath(node) is { } path
        && path.EndsWith(".Globals", StringComparison.Ordinal) ? path[..^".Globals".Length] : null;

    private static string? TypePath(AstNode node) => node is TypeName type
        ? type.ToString() : ModuleDeclaration.Canonicalize(node);

    private static (string? Qualifier, string Name) SplitName(string display)
    {
        var dot = display.LastIndexOf('.');
        return dot < 0 ? (null, display) : (display[..dot], display[(dot + 1)..]);
    }

    private static string? StaticReceiverPath(Identifier identifier)
    {
        AstNode name = identifier;
        while (name.Parent is BinaryOperatorExpression { Operator: "." } dot && ReferenceEquals(dot.Right, name))
            name = dot;
        return name.Parent is BinaryOperatorExpression { Operator: "::" } access && ReferenceEquals(access.Left, name)
            ? TypePath(name) : null;
    }

    private static bool IsInsideStaticReceiver(Identifier identifier)
    {
        AstNode name = identifier;
        while (name.Parent is BinaryOperatorExpression { Operator: "." } dot)
            name = dot;
        return name.Parent is BinaryOperatorExpression { Operator: "::" } access && ReferenceEquals(access.Left, name);
    }

    private static IEnumerable<AstNode> Ancestors(AstNode node)
    {
        for (var parent = node.HasParent ? node.Parent : null; parent is not null; parent = parent.HasParent ? parent.Parent : null)
            yield return parent;
    }
}
