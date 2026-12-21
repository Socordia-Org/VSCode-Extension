using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.AST.Expressions;
using Socordia.CodeAnalysis.AST.Literals;
using Socordia.CodeAnalysis.AST.Statements;
using Socordia.CodeAnalysis.AST.TypeNames;

namespace Socordia.LSP.Core;

public sealed record SpreadSourceContext(string? ExpectedElementType);

// Recognizes a spread source after a leading `..` in a collection literal and derives the sequence element type the
// collection expects. Ordinary ranges (`1..4`) never reach this because the `..` is not at the start of an entry.
public static class SpreadCompletion
{
    public static bool TryGetContext(string text, int offset, CompilationUnit buffer, out SpreadSourceContext context)
    {
        context = new(null);

        if (!IsSpreadSourcePosition(text, offset))
            return false;

        var collection = FindCollection(buffer, offset);
        if (collection is null)
            return false;

        context = new(ExpectedElementType(collection, buffer));
        return true;
    }

    public static bool IsSpreadSourcePosition(string text, int offset)
    {
        offset = Math.Clamp(offset, 0, text.Length);

        var beforeWord = offset;
        while (beforeWord > 0 && TextSearch.IsIdentifierPart(text[beforeWord - 1]))
            beforeWord--;

        var dotsEnd = beforeWord;
        while (dotsEnd > 0 && char.IsWhiteSpace(text[dotsEnd - 1]))
            dotsEnd--;

        if (dotsEnd < 2 || text[dotsEnd - 2] != '.' || text[dotsEnd - 1] != '.')
            return false;

        var dotsStart = dotsEnd - 2;
        var stack = DelimiterStack(text, dotsStart);
        if (stack.Count == 0 || stack.Peek() != '[')
            return false;

        var afterPrevious = dotsStart;
        while (afterPrevious > 0 && char.IsWhiteSpace(text[afterPrevious - 1]))
            afterPrevious--;

        if (afterPrevious == 0)
            return false;

        var previous = text[afterPrevious - 1];
        return previous is '[' or ',';
    }

    private static Stack<char> DelimiterStack(string text, int end)
    {
        var stack = new Stack<char>();

        for (var index = 0; index < end; index++)
        {
            var c = text[index];

            if (c == '/' && index + 1 < end && text[index + 1] == '/')
            {
                index += 2;
                while (index < end && text[index] != '\n')
                    index++;
                continue;
            }

            if (c == '/' && index + 1 < end && text[index + 1] == '*')
            {
                index += 2;
                while (index + 1 < end && !(text[index] == '*' && text[index + 1] == '/'))
                    index++;
                index++;
                continue;
            }

            if (c is '"' or '\'')
            {
                var quote = c;
                index++;
                while (index < end)
                {
                    if (text[index] == '\\')
                    {
                        index += 2;
                        continue;
                    }

                    if (text[index] == quote)
                        break;

                    index++;
                }

                continue;
            }

            if (c is '[' or '(' or '{')
            {
                stack.Push(c);
                continue;
            }

            if (c is ']' or ')' or '}')
            {
                var matching = c switch
                {
                    ']' => '[',
                    ')' => '(',
                    _ => '{'
                };

                if (stack.Count > 0 && stack.Peek() == matching)
                    stack.Pop();
            }
        }

        return stack;
    }

    public static bool IsSpreadSource(Declaration declaration, string? expectedElementType)
    {
        var elementType = SequenceElementTypeOf(declaration);
        return elementType is not null
               && (expectedElementType is null
                   || string.Equals(elementType, expectedElementType, StringComparison.Ordinal));
    }

    public static bool IsSpreadSourceItem(CompletionItem item, string? expectedElementType)
    {
        var detail = item.Detail;
        if (string.IsNullOrEmpty(detail))
            return false;

        var marker = detail.LastIndexOf("): ", StringComparison.Ordinal);
        var returnType = marker >= 0 ? detail[(marker + 3)..] : detail;
        var elementType = SequenceElementType(returnType);
        return elementType is not null
               && (expectedElementType is null
                   || string.Equals(elementType, expectedElementType, StringComparison.Ordinal));
    }

    private static CollectionExpression? FindCollection(CompilationUnit buffer, int offset)
    {
        for (var node = ScopeResolver.Innermost(buffer.Declarations, offset);
             node is not null;
             node = node.HasParent ? node.Parent : null)
        {
            if (node is CollectionExpression collection
                && collection.Span is { } span
                && offset >= span.Start && offset <= span.End)
                return collection;
        }

        return null;
    }

    private static string? ExpectedElementType(CollectionExpression collection, CompilationUnit unit)
    {
        var parent = collection.HasParent ? collection.Parent : null;

        TypeName? target = parent switch
        {
            VariableStatement variable when ReferenceEquals(variable.Initializer, collection) => variable.Type,
            ReturnStatement returnStatement when ReferenceEquals(returnStatement.Value, collection) =>
                EnclosingFunction(returnStatement)?.Signature.ReturnType,
            CastExpression cast when ReferenceEquals(cast.Value, collection) => cast.Type,
            CallExpression call when call.Arguments.Any(argument => ReferenceEquals(argument, collection)) =>
                ParameterTypeOfCall(call, collection, null, unit),
            NamedArgument named when ReferenceEquals(named.Value, collection) && named.Parent is CallExpression call =>
                ParameterTypeOfCall(call, null, named.Name, unit),
            _ => null
        };

        if (target is not null && SequenceElementType(target) is { } explicitElement)
            return explicitElement;

        if (parent is CollectionExpression outer
            && outer.Elements.Any(element => ReferenceEquals(element, collection)))
        {
            return OuterElementType(ExpectedElementType(outer, unit));
        }

        if (parent is SpreadExpression spread
            && spread.HasParent
            && spread.Parent is CollectionExpression spreadOuter)
            return ExpectedElementType(spreadOuter, unit);

        return InferCollectionElementType(collection);
    }

    private static FunctionDefinition? EnclosingFunction(AstNode node)
    {
        for (var current = node; current is not null; current = current.HasParent ? current.Parent : null)
        {
            if (current is FunctionDefinition function)
                return function;
        }

        return null;
    }

    private static TypeName? ParameterTypeOfCall(CallExpression call, AstNode? argument, string? namedArgument,
        CompilationUnit unit)
    {
        var arguments = call.Arguments.ToList();
        var index = namedArgument is not null
            ? arguments.FindIndex(item => item is NamedArgument named && named.Name == namedArgument)
            : arguments.FindIndex(item => ReferenceEquals(item, argument));

        if (index < 0)
            return null;

        var functions = Descendants(unit.Declarations)
            .OfType<FunctionDefinition>()
            .Where(function => function.Signature.Name.Name == call.Callee.Name)
            .ToList();

        var types = new List<TypeName>();
        foreach (var function in functions)
        {
            var parameters = function.Signature.Parameters.ToList();
            ParameterDeclaration? parameter = namedArgument is not null
                ? parameters.FirstOrDefault(item => item.Name == namedArgument)
                : index < parameters.Count ? parameters[index] : null;

            if (parameter is not null)
                types.Add(parameter.Type!);
        }

        var distinct = types
            .GroupBy(type => SymbolFormat.TypeName(type))
            .ToList();

        return distinct.Count == 1 ? types[0] : null;
    }

    private static IEnumerable<AstNode> Descendants(AstNode node)
    {
        yield return node;

        foreach (var child in node.Children)
        {
            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
    }

    private static string? SequenceElementTypeOf(Declaration declaration) => declaration switch
    {
        VariableStatement variable => SequenceElementType(variable.Type) ?? InferredVariableElement(variable),
        ParameterDeclaration parameter => parameter.IsParams
            ? SymbolFormat.TypeName(parameter.Type)
            : SequenceElementType(parameter.Type),
        PropertyDeclaration property => SequenceElementType(property.Type),
        FunctionDefinition function => SequenceElementType(function.Signature.ReturnType),
        _ => null
    };

    private static string? InferredVariableElement(VariableStatement variable)
    {
        return variable.Initializer switch
        {
            CollectionExpression collection => InferCollectionElementType(collection),
            CastExpression cast => SequenceElementType(cast.Type),
            _ => null
        };
    }

    private static string? InferCollectionElementType(CollectionExpression collection)
    {
        string? inferred = null;

        foreach (var element in collection.Elements)
        {
            if (element is SpreadExpression)
                continue;

            var type = element switch
            {
                LiteralNode literal => LiteralType(literal),
                CastExpression cast => SymbolFormat.TypeName(cast.Type),
                _ => null
            };

            if (type is null)
                continue;

            if (inferred is null)
                inferred = type;
            else if (!string.Equals(inferred, type, StringComparison.Ordinal))
                return null;
        }

        return inferred;
    }

    private static string? LiteralType(LiteralNode literal) => literal.Value switch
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

    private static string? SequenceElementType(TypeName? type) => type switch
    {
        ArrayTypeName { Dimensions: 1 } array => SymbolFormat.TypeName(array.ElementType),
        GenericTypeName generic when generic.Name == "IEnumerable" && generic.GenericArguments.Count == 1 =>
            SymbolFormat.TypeName(generic.GenericArguments[0]),
        _ => null
    };

    private static string? OuterElementType(string? elementType) => SequenceElementType(elementType);

    private static string? SequenceElementType(string? typeText)
    {
        if (string.IsNullOrWhiteSpace(typeText))
            return null;

        var text = typeText.Trim();

        if (text.EndsWith("[]", StringComparison.Ordinal))
            return text[..^2].Trim();

        if (!text.EndsWith('>'))
            return null;

        var open = text.IndexOf('<');
        if (open <= 0)
            return null;

        var name = text[..open].Trim();
        var simpleName = name[(name.LastIndexOf('.') + 1)..];
        if (simpleName != "IEnumerable")
            return null;

        var arguments = text[(open + 1)..^1];
        var depth = 0;
        for (var index = 0; index < arguments.Length; index++)
        {
            var c = arguments[index];
            if (c == '<') depth++;
            else if (c == '>') depth--;
            else if (c == ',' && depth == 0)
                return null;
        }

        return arguments.Trim();
    }
}
