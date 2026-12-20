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

// Resolves the identifier under the cursor. Local bindings and top-level declarations win, and member access on a
// receiver (`a.b`) or a type (`Type::b`) is resolved through the type of the receiver.
public sealed class SymbolResolver(BufferManager bufferManager, Workspace workspace)
{
    private readonly BufferManager _bufferManager = bufferManager;
    private readonly Workspace _workspace = workspace;

    public ResolvedSymbol? Resolve(CompilationUnit unit, AstNode? cursorNode, string name)
    {
        // The name in a function's signature is the declaration itself, so hovering it describes that overload
        // rather than the first declaration with the same name.
        if (cursorNode is Identifier declarationName
            && declarationName.Parent is Signature declarationSignature
            && ReferenceEquals(declarationSignature.Name, declarationName)
            && declarationSignature.Parent is FunctionDefinition declaration)
        {
            return new ResolvedSymbol(unit, declaration, name);
        }

        if (TryResolveMember(unit, cursorNode, name) is { } member)
            return member;

        var node = ScopeResolver.Resolve(unit.Declarations, cursorNode, name);
        if (node is not null)
            return new ResolvedSymbol(unit, node, name);

        foreach (var candidate in _workspace.DeclarationsNamed(name))
            return new ResolvedSymbol(candidate.Unit, candidate.Declaration, name);

        return null;
    }

    // The type an expression evaluates to, as it is written in the source. Used for hover and for finding the
    // members of a receiver.
    public string? TypeOf(AstNode node, CompilationUnit unit) =>
        TypeOf(node, unit, new HashSet<AstNode>(ReferenceEqualityComparer.Instance));

    // The type a resolved declaration introduces: its declared type, or the type its initializer produces.
    public string? DeclaredTypeOf(ResolvedSymbol symbol) =>
        DeclaredTypeOf(symbol, symbol.Unit, new HashSet<AstNode>(ReferenceEqualityComparer.Instance));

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

    private ResolvedSymbol? TryResolveMember(CompilationUnit unit, AstNode? cursorNode, string name)
    {
        // The innermost node on `receiver.Method()` can be the call itself or, since every node carries its position,
        // the name of the member. The receiver is what the access on top of them gives.
        if (cursorNode is Identifier memberName)
        {
            cursorNode = memberName.Parent switch
            {
                CallExpression enclosing when ReferenceEquals(enclosing.Callee, memberName) => enclosing,
                BinaryOperatorExpression owner when ReferenceEquals(owner.Right, memberName) => owner,
                _ => cursorNode
            };
        }

        // The innermost node on a member call such as `receiver.Method()` is the call itself, so the access that
        // gives the receiver is its parent. Arguments are left to ordinary scope resolution.
        if (cursorNode is CallExpression call
            && call.Callee.Name == name
            && call.Parent is BinaryOperatorExpression access
            && access.Operator is "." or "::"
            && ReferenceEquals(access.Right, call))
        {
            cursorNode = access;
        }

        if (cursorNode is not BinaryOperatorExpression binary)
            return null;

        if (binary.Operator is not ("." or "::"))
            return null;

        if (MemberNameOf(binary.Right) != name)
            return null;

        var typeName = binary.Operator == "::"
            ? TypeNameText(binary.Left)
            : TypeOf(binary.Left, unit);

        if (typeName is null)
            return null;

        var type = FindType(unit, typeName);
        if (type is null)
            return null;

        // `Type::new(...)` creates an instance, and the constructor is generated rather than written in source.
        if (name == "new")
            return new ResolvedSymbol(type.Unit, type.Node, name);

        return FindMember(type, name);
    }

    private ResolvedSymbol? ResolveIdentifier(Identifier identifier, CompilationUnit unit)
    {
        if (TryResolveMember(unit, CursorOf(identifier), identifier.Name) is { } member)
            return member;

        var node = ScopeResolver.Resolve(unit.Declarations, CursorOf(identifier), identifier.Name);
        if (node is not null)
            return new ResolvedSymbol(unit, node, identifier.Name);

        foreach (var candidate in _workspace.DeclarationsNamed(identifier.Name))
            return new ResolvedSymbol(candidate.Unit, candidate.Declaration, identifier.Name);

        return null;
    }

    private string? TypeOf(AstNode node, CompilationUnit unit, HashSet<AstNode> visiting)
    {
        if (!visiting.Add(node))
            return null;

        try
        {
            switch (node)
            {
                case LiteralNode literal:
                    return PrimitiveTypeOf(literal.Value);
                case InterpolatedStringExpression:
                    return "string";
                case NoneLiteral:
                    return "none";
                case DefaultLiteral { Type: { } defaultType }:
                    return TypeDisplay(defaultType);
                case UnitLiteral unitLiteral:
                    return "unit " + unitLiteral.Unit;
                case CastExpression cast:
                    return TypeDisplay(cast.Type);
                case Identifier identifier:
                    return ResolveIdentifier(identifier, unit) is { } symbol
                        ? DeclaredTypeOf(symbol, symbol.Unit, visiting)
                        : null;
                case CallExpression call:
                    return ResolveIdentifier(call.Callee, unit) is { } function
                        ? DeclaredTypeOf(function, function.Unit, visiting)
                        : null;
                case UnaryOperatorExpression unary:
                    return TypeOf(unary.Operand, unit, visiting);
                case BinaryOperatorExpression binary:
                    return TypeOfBinary(binary, unit, visiting);
                default:
                    return null;
            }
        }
        finally
        {
            visiting.Remove(node);
        }
    }

    private string? TypeOfBinary(BinaryOperatorExpression binary, CompilationUnit unit, HashSet<AstNode> visiting)
    {
        switch (binary.Operator)
        {
            // `Type::new(...)` and static member access.
            case "::":
                var typeName = TypeNameText(binary.Left);
                if (typeName is null)
                    return null;

                var memberName = MemberNameOf(binary.Right);
                if (memberName is null or "new")
                    return typeName;

                // A function of a type that is not declared here, such as `System.Console::ReadLine()`, comes from the
                // libraries. The type on the left is the receiver, not the result, so it is never shown as one.
                var type = FindType(unit, typeName);
                var member = type is null ? null : FindMember(type, memberName);
                return member is null
                    ? Utils.StaticReturnType(typeName, memberName)
                    : DeclaredTypeOf(member, member.Unit, visiting);

            // `receiver.member`: the type of the member on the receiver's type.
            case ".":
                var receiverType = TypeOf(binary.Left, unit, visiting);
                var memberOf = receiverType is null ? null : FindType(unit, receiverType);
                var rightName = MemberNameOf(binary.Right);
                if (rightName is null)
                    return null;

                // `WithCancellation` is an extension on an async sequence that keeps its element type, so a loop over
                // the result still knows the loop variable's type.
                if (rightName == "WithCancellation" && receiverType is not null)
                    return receiverType;

                if (memberOf is null)
                    return null;

                var right = FindMember(memberOf, rightName);
                return right is null ? null : DeclaredTypeOf(right, right.Unit, visiting);

            default:
                return TypeOf(binary.Left, unit, visiting) ?? TypeOf(binary.Right, unit, visiting);
        }
    }

    private string? DeclaredTypeOf(ResolvedSymbol symbol, CompilationUnit unit, HashSet<AstNode> visiting)
    {
        switch (symbol.Node)
        {
            case VariableStatement variable:
                return TypeDisplay(variable.Type) ?? TypeOf(variable.Initializer, unit, visiting);
            case ParameterDeclaration parameter:
                return TypeDisplay(parameter.Type) ?? LambdaParameterType(parameter, unit);
            case FunctionDefinition function:
                return TypeDisplay(function.Signature.ReturnType);
            case EnumMemberDeclaration member:
                return member.Parent is EnumDeclaration ownerEnum ? ownerEnum.Name : null;
            case Identifier identifier:
                return DeclaredTypeOfIdentifier(identifier, unit, visiting);
            case TypeAliasDeclaration alias:
                return alias.Type is TypeName aliasType ? TypeDisplay(aliasType) : alias.Type.ToString();
            case MixinDeclaration mixin:
                return mixin.Name;
            case ClassDeclaration type:
                return type.Name;
            case EnumDeclaration enumDeclaration:
                return enumDeclaration.Name;
            case UnionDeclaration unionDeclaration:
                return unionDeclaration.Name;
            case BitFieldDeclaration bitField:
                return bitField.Name;
            case UnitDeclaration unitDeclaration:
                return unitDeclaration.Name;
            case UnitGroupDeclaration group:
                return group.Name;
            default:
                return null;
        }
    }

    private string? DeclaredTypeOfIdentifier(Identifier identifier, CompilationUnit unit, HashSet<AstNode> visiting)
    {
        switch (identifier.Parent)
        {
            case ForStatement loop when ReferenceEquals(loop.VarExpr, identifier):
                return TypeDisplay(loop.Type as TypeName) ?? ElementType(TypeOf(loop.Arr, unit, visiting));
            case CatchStatement catchStatement when ReferenceEquals(catchStatement.ExceptionValueName, identifier):
                return catchStatement.ExceptionType.Name;
            default:
                return null;
        }
    }

    // The declaration of a type by its name. A qualified name is matched by its last segment.
    private ResolvedSymbol? FindType(CompilationUnit current, string typeName)
    {
        var name = LastSegment(typeName);
        if (name.Length == 0)
            return null;

        var candidates = new List<ResolvedSymbol>();

        foreach (var unit in _bufferManager.GetBuffers())
        {
            foreach (var declaration in unit.Declarations.Children.OfType<Declaration>())
            {
                if (IsTypeDeclaration(declaration) && Workspace.NameOf(declaration) == name)
                    candidates.Add(new ResolvedSymbol(unit, declaration, name));
            }
        }

        return candidates.FirstOrDefault(candidate => ReferenceEquals(candidate.Unit, current))
               ?? candidates.FirstOrDefault();
    }

    private ResolvedSymbol? FindMember(ResolvedSymbol type, string name)
    {
        return FindMemberIn(type, name, new HashSet<AstNode>(ReferenceEqualityComparer.Instance))
               ?? FindImplementedMember(type, name);
    }

    private ResolvedSymbol? FindMemberIn(ResolvedSymbol type, string name, HashSet<AstNode> visited)
    {
        if (!visited.Add(type.Node))
            return null;

        // Only the members declared directly on the type count; a parameter of one of its methods must not shadow a
        // field with the same name. A bitfield keeps its members in a block, so those are read from the declaration.
        IEnumerable<AstNode> members = type.Node is BitFieldDeclaration bitField ? bitField.Members : type.Node.Children;

        foreach (var declaration in members.OfType<Declaration>())
        {
            if (Workspace.NameOf(declaration) == name)
                return new ResolvedSymbol(type.Unit, declaration, name);
        }

        if (type.Node is ClassDeclaration { BaseType: { } baseType } && FindType(type.Unit, baseType.ToString()) is { } baseTypeSymbol)
            return FindMemberIn(baseTypeSymbol, name, visited);

        return null;
    }

    private ResolvedSymbol? FindImplementedMember(ResolvedSymbol type, string name)
    {
        var typeName = Workspace.NameOf((Declaration)type.Node);
        if (typeName is null)
            return null;

        foreach (var unit in _bufferManager.GetBuffers())
        {
            foreach (var implementation in unit.Declarations.Children.OfType<ImplementationDeclaration>())
            {
                if (LastSegment(implementation.Target.ToString()) != typeName)
                    continue;

                foreach (var member in implementation.Members.OfType<Declaration>())
                {
                    if (Workspace.NameOf(member) == name)
                        return new ResolvedSymbol(unit, member, name);
                }
            }
        }

        return null;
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
                return parameter.Type is NoTypeName && LambdaParameterType(parameter, symbol.Unit) is { } lambdaType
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



    // A no-type name stands for a binding without an explicit type, so it is shown as unknown rather than by its
    // internal class name. Unit types are spelled as they are written, `unit A`.
    private static string? TypeDisplay(TypeName? type) => SymbolFormat.TypeName(type);

    // A lambda parameter written without a type takes the type its position has in the delegate the lambda is bound to:
    // `let add: Func<i32, i32, i32> = (a, b) => a + b;` gives `a` the type i32. Only a variable declared with a delegate
    // type gives the lambda its target here; anything else leaves the type unknown.
    // Two places give a lambda its delegate type: the declared type of the `let` it initializes, or the parameter of the
    // function it is passed to. The position of the lambda's parameter is its index in the lambda.
    private string? LambdaParameterType(ParameterDeclaration parameter, CompilationUnit unit)
    {
        if (parameter.Parent is not LambdaExpression lambda)
            return null;

        var position = lambda.Parameters.ToList().FindIndex(candidate => ReferenceEquals(candidate, parameter));
        if (position < 0)
            return null;

        switch (lambda.Parent)
        {
            case VariableStatement { Type: var declared }:
                var arguments = DelegateArguments(declared.ToString() ?? string.Empty);
                return position < arguments.Count ? arguments[position] : null;

            case CallExpression call when ResolveIdentifier(call.Callee, unit) is { Node: FunctionDefinition function }:
                var index = call.Arguments.ToList().FindIndex(argument => ReferenceEquals(argument, lambda));
                var parameters = function.Signature.Parameters.ToList();
                if (index < 0 || index >= parameters.Count)
                    return null;

                var parameterDelegate = DelegateArguments(TypeDisplay(parameters[index].Type) ?? string.Empty);
                return position < parameterDelegate.Count ? parameterDelegate[position] : null;

            default:
                return null;
        }
    }

    // The type arguments of a `Func<…>` or `Action<…>` written as text, split at the commas that are not nested in
    // brackets. A non-generic or unknown name has none, so no position matches.
    private static List<string> DelegateArguments(string text)
    {
        var open = text.IndexOf('<');
        if (open < 0 || !text.EndsWith('>') || (!text.StartsWith("Func<", StringComparison.Ordinal)
            && !text.StartsWith("Action<", StringComparison.Ordinal) && !text.StartsWith("System.Func<", StringComparison.Ordinal)
            && !text.StartsWith("System.Action<", StringComparison.Ordinal)))
            return [];

        var inner = text[(open + 1)..^1];
        var arguments = new List<string>();
        var depth = 0;
        var start = 0;
        for (var index = 0; index < inner.Length; index++)
        {
            if (inner[index] == '<') depth++;
            else if (inner[index] == '>') depth--;
            else if (inner[index] == ',' && depth == 0)
            {
                arguments.Add(inner[start..index].Trim());
                start = index + 1;
            }
        }

        arguments.Add(inner[start..].Trim());

        // For a `Func`, the last argument is the result, so only the leading ones are parameter types.
        return text.Contains("Action<", StringComparison.Ordinal) ? arguments : arguments.Take(Math.Max(0, arguments.Count - 1)).ToList();
    }

    private static string? PrimitiveTypeOf(object? value) => value switch
    {
        true or false => "bool",
        byte => "u8",
        sbyte => "i8",
        short => "i16",
        ushort => "u16",
        int => "i32",
        uint => "u32",
        long => "i64",
        ulong => "u64",
        float => "f32",
        double => "f64",
        string => "string",
        char => "char",
        _ => null
    };

    // The type of a for-loop variable is the element type: an array's element type or the single type argument of a
    // generic sequence such as IAsyncEnumerable<T>, IEnumerable<T> or List<T>.
    private static string? ElementType(string? type)
    {
        if (type is null)
            return null;

        var trimmed = type.Trim();

        if (trimmed.EndsWith("[]", StringComparison.Ordinal))
            return trimmed[..^2];

        var open = trimmed.IndexOf('<');
        if (open < 0 || !trimmed.EndsWith('>'))
            return trimmed;

        var arguments = SplitTypeArguments(trimmed[(open + 1)..^1]);
        return arguments.Count == 1 ? arguments[0].Trim() : trimmed;
    }

    private static List<string> SplitTypeArguments(string text)
    {
        var arguments = new List<string>();
        var depth = 0;
        var start = 0;

        for (var i = 0; i < text.Length; i++)
        {
            switch (text[i])
            {
                case '<':
                    depth++;
                    break;
                case '>':
                    depth--;
                    break;
                case ',' when depth == 0:
                    arguments.Add(text[start..i]);
                    start = i + 1;
                    break;
            }
        }

        arguments.Add(text[start..]);
        return arguments;
    }

    private static string? MemberNameOf(AstNode node) => node switch
    {
        Identifier identifier => identifier.Name,
        CallExpression call => call.Callee.Name,
        _ => null
    };

    private static string? TypeNameText(AstNode node) => node switch
    {
        Identifier identifier => identifier.Name,
        BinaryOperatorExpression { Operator: "." or "::" } binary =>
            Join(TypeNameText(binary.Left), TypeNameText(binary.Right)),
        _ => null
    };

    private static string? Join(string? left, string? right) =>
        left is null || right is null ? null : $"{left}.{right}";

    private static string LastSegment(string name) =>
        name[(name.LastIndexOf('.') + 1)..];

    // The mixin a generated member came from. A member written in the document itself has a position, so it is not
    // reported as generated even when it stands beside a generated one.
    private static MixinDeclaration? MixinOf(AstNode node)
    {
        if (node.Span is not null || node.Tag is not AstNode origin)
            return null;

        for (var current = origin; current is not null; current = current.HasParent ? current.Parent : null)
        {
            if (current is MixinDeclaration mixin)
                return mixin;
        }

        return null;
    }

    private static bool IsTypeDeclaration(Declaration declaration) => declaration
        is ClassDeclaration or EnumDeclaration or UnionDeclaration
        or BitFieldDeclaration or UnitDeclaration or UnitGroupDeclaration or DelegateDeclaration or TypeAliasDeclaration
        or MixinDeclaration;

    // The nearest node that carries a span, which is where resolution starts for a node without one.
    private static AstNode? CursorOf(AstNode node)
    {
        for (var current = node; current is not null; current = current.HasParent ? current.Parent : null)
        {
            if (current.Span is not null)
                return current;
        }

        return null;
    }
}
