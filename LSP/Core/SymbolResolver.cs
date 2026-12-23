using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.AST.Expressions;
using Socordia.CodeAnalysis.AST.Literals;
using Socordia.CodeAnalysis.AST.Statements;
using Socordia.CodeAnalysis.AST.Statements.Loops;
using Socordia.CodeAnalysis.AST.TypeNames;

namespace Socordia.LSP.Core;

// The declaration an identifier refers to, together with the document it lives in.
public sealed record ResolvedSymbol(CompilationUnit Unit, AstNode Node, string Name);

// Resolves the identifier under the cursor through the shared semantic model. Formatting stays here: describing a
// symbol is presentation for hover, not resolution.
public sealed class SymbolResolver
{
    private readonly WorkspaceSemanticModel _semantic;

    public SymbolResolver(BufferManager bufferManager, Workspace workspace)
    {
        _ = bufferManager;
        _semantic = workspace.Semantics;
    }

    public ResolvedSymbol? Resolve(CompilationUnit unit, AstNode? cursorNode, string name)
    {
        var symbol = _semantic.ModelFor(unit).ResolveName(cursorNode, name).Symbol;

        return symbol?.Declaration is { } declaration
            ? new ResolvedSymbol(symbol.Unit ?? unit, declaration, name)
            : null;
    }

    // The type an expression evaluates to, as it is written in the source. Used for hover and for finding the
    // members of a receiver.
    public string? TypeOf(AstNode node, CompilationUnit unit) =>
        _semantic.ModelFor(unit).GetTypeInfo(node).Display;

    // The type a resolved declaration introduces: its declared type, or the type its initializer produces.
    public string? DeclaredTypeOf(ResolvedSymbol symbol) =>
        _semantic.ModelFor(symbol.Unit).GetTypeInfo(symbol.Node).Display;

    // The code-block header shown on hover, followed by the module of a free function and its doc comment.
    public string Describe(ResolvedSymbol symbol)
    {
        var header = HeaderOf(symbol);
        var value = $"```scs\n{header}\n```";

        if (MixinOf(symbol.Node) is { } mixin)
            value += $"\n\nFrom mixin `{mixin.Name}`";

        if (SymbolFormat.IsFreeFunction(symbol.Node) && ModuleNames.Of(symbol.Unit) is { Length: > 0 } module)
            value += $"\n\nModule: `{module}`";

        var docText = DocTextOf(symbol.Node);
        return string.IsNullOrEmpty(docText) ? value : $"{value}\n\n{docText}";
    }

    public string? DocumentationOf(ResolvedSymbol symbol) => DocTextOf(symbol.Node);

    // A declaration that the parser read outside a declaration position, such as a local, never has the property
    // set, so reading it through the DocComment property would throw.
    private static string? DocTextOf(AstNode node)
    {
        if (node is not Declaration declaration)
            return null;

        return DocComments.Text(declaration);
    }

    private string HeaderOf(ResolvedSymbol symbol)
    {
        switch (symbol.Node)
        {
            case VariableStatement variable:
                var variableType = DeclaredTypeOf(symbol) ?? "?";
                return $"let {(variable.IsMutable ? "mut " : string.Empty)}{variable.Name}: {variableType}";

            case ParameterDeclaration parameter:
                // A lambda parameter without a type shows the type of its delegate position, the same as a declared one.
                return parameter.Type is NoTypeName && DeclaredTypeOf(symbol) is { } lambdaType
                    ? $"{(parameter.IsOut ? "out " : string.Empty)}{parameter.Name}: {lambdaType}"
                    : SymbolFormat.Parameter(parameter);

            case FunctionDefinition function:
                return SignatureText("func", function.Signature);

            case MacroDeclaration macro:
                return MacroSignatureText(macro.Signature);

            case DelegateDeclaration @delegate when @delegate.Children.FirstOrDefault() is Signature signature:
                return SignatureText("delegate", signature);

            // An event shows the delegate it is subscribed with, as `event Changed: ChangeHandler`.
            case EventDeclaration evt:
                return $"event {evt.Name}: {SymbolFormat.TypeName(evt.HandlerType) ?? "?"}";

            case MixinDeclaration mixin:
                return MixinSignatureText(mixin);

            case ClassDeclaration type:
                return SymbolFormat.TypeHeader(type);

            case EnumDeclaration @enum:
                return $"enum {@enum.Name}";

            case EnumMemberDeclaration member:
                return member.Parent is EnumDeclaration owner ? $"{owner.Name}.{member.Name.Name}" : member.Name.Name;

            case UnionDeclaration union:
                return $"union {union.Name}";

            case BitFieldDeclaration bitField:
                return $"bitfield {bitField.Name}";

            case UnitDeclaration unit:
                return $"unit {unit.Name} of {unit.Type}";

            case UnitGroupDeclaration group:
                return $"unit_group {group.Name} of {group.UnderlyingType}";

            case TypeAliasDeclaration alias:
                return $"using {alias.Name.Name} = {alias.Type}";

            case Identifier identifier:
                return IdentifierHeader(identifier, symbol);

            default:
                return symbol.Node is Declaration declaration
                    ? $"{declaration.GetType().Name} {symbol.Name}"
                    : symbol.Name;
        }
    }

    private string IdentifierHeader(Identifier identifier, ResolvedSymbol symbol)
    {
        var type = DeclaredTypeOf(symbol) ?? "?";

        if (PatternScopes.DeclaringPatternOf(identifier) is not null)
            return $"(pattern variable) {identifier.Name}: {type}";

        return identifier.Parent switch
        {
            ForStatement => $"(loop variable) {identifier.Name}: {type}",
            CatchStatement => $"(catch variable) {identifier.Name}: {type}",
            _ => $"{identifier.Name}: {type}"
        };
    }

    private static string SignatureText(string keyword, Signature signature)
    {
        return $"{keyword} {signature.Name.Name}({SymbolFormat.Parameters(signature)})"
               + (SymbolFormat.ReturnType(signature) is { } returnType ? $": {returnType}" : string.Empty);
    }

    // A macro body produces statements, so its signature has no return type to show.
    private static string MacroSignatureText(Signature signature) =>
        $"macro {signature.Name.Name}({SymbolFormat.Parameters(signature)})";

    // A mixin shows its parameters and the kinds of type it fits, which is what an `includes` clause needs to know.
    private static string MixinSignatureText(MixinDeclaration mixin)
    {
        var kinds = mixin.TargetKinds.Count > 0 ? " for " + string.Join(", ", mixin.TargetKinds) : string.Empty;

        // The type parameters come after the name, with their defaults, as they are written in the declaration.
        var defaults = mixin.TypeParameterDefaults.Select(defaultType => defaultType?.ToString()).ToList();
        var typeParameters = SymbolFormat.TypeParameterList(mixin.TypeParameters, defaults);

        return $"mixin {mixin.Name}{typeParameters}({SymbolFormat.Parameters(mixin.Signature)}){kinds}";
    }

    // The mixin a generated member came from. A member written in the document itself has a position, so it is not
    // reported as generated even when it stands beside a generated one.
    private static MixinDeclaration? MixinOf(AstNode node)
    {
        if (node.Span is not null || node.Origin is not { } origin)
            return null;

        for (var current = origin; current is not null; current = current.HasParent ? current.Parent : null)
        {
            if (current is MixinDeclaration mixin)
                return mixin;
        }

        return null;
    }
}