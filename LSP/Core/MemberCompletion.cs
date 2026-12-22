using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.AST.Expressions;
using Socordia.CodeAnalysis.AST.Literals;
using Socordia.CodeAnalysis.AST.Statements;
using Socordia.CodeAnalysis.AST.TypeNames;
using Socordia.CodeAnalysis.Operators;

namespace Socordia.LSP.Core;

// `receiver.` offers the members of the receiver's type: its fields and its functions, including the ones an
// implement block adds to it. The receiver's type is read from the declaration that binds it.
public static class MemberCompletion
{
    public static bool TryGetReceiver(string text, int offset, out string receiver)
    {
        receiver = string.Empty;

        var before = text[..Math.Clamp(offset, 0, text.Length)];

        // Skip the member name that is being typed after the dot.
        var end = before.Length;
        while (end > 0 && TextSearch.IsIdentifierPart(before[end - 1]))
            end--;

        if (end == 0 || before[end - 1] != '.')
            return false;

        // A double dot is a range, not a member access.
        if (end >= 2 && before[end - 2] == '.')
            return false;

        var dot = end - 1;
        var start = ReceiverStart(before, dot);
        var candidate = before[start..dot].Trim();

        if (candidate.Length == 0)
            return false;

        receiver = candidate;
        return true;
    }

    // Walks back over the expression before a dot: balanced calls, indexers, type arguments and the `.`/`::` links of
    // a chain, so `Point::new(1, 2).` and `items[0].` find their whole receiver. Whitespace or an operator at the top
    // level ends the expression.
    private static int ReceiverStart(string text, int dot)
    {
        var i = dot - 1;
        var parens = 0;
        var brackets = 0;

        while (i >= 0)
        {
            var c = text[i];

            if (parens > 0 || brackets > 0)
            {
                switch (c)
                {
                    case ')' when parens > 0:
                        parens++;
                        i--;
                        continue;
                    case '(' when parens > 0:
                        parens--;
                        i--;
                        continue;
                    case ']' when brackets > 0:
                        brackets++;
                        i--;
                        continue;
                    case '[' when brackets > 0:
                        brackets--;
                        i--;
                        continue;
                }

                if (c is '"' or '\'')
                {
                    i = SkipStringBackwards(text, i);
                    continue;
                }

                i--;
                continue;
            }

            if (c == ')')
            {
                parens++;
                i--;
                continue;
            }

            if (c == ']')
            {
                brackets++;
                i--;
                continue;
            }

            if (TextSearch.IsIdentifierPart(c) || c == '.')
            {
                i--;
                continue;
            }

            // `Type::new` belongs to the receiver; a single colon ends the expression.
            if (c == ':' && i > 0 && text[i - 1] == ':')
            {
                i -= 2;
                continue;
            }

            // `Cache<i32>::new` is one receiver, so the type arguments are walked as well.
            if (c == '>')
            {
                var open = MatchingAngle(text, i);
                if (open < 0)
                    break;

                i = open - 1;
                continue;
            }

            break;
        }

        return i + 1;
    }

    private static int SkipStringBackwards(string text, int quoteIndex)
    {
        var quote = text[quoteIndex];
        for (var i = quoteIndex - 1; i >= 0; i--)
        {
            if (text[i] != quote || IsEscaped(text, i))
                continue;

            return i - 1;
        }

        return -1;
    }

    private static bool IsEscaped(string text, int index)
    {
        var backslashes = 0;
        for (var i = index - 1; i >= 0 && text[i] == '\\'; i--)
            backslashes++;

        return backslashes % 2 == 1;
    }

    private static int MatchingAngle(string text, int closeIndex)
    {
        var depth = 0;
        for (var i = closeIndex; i >= 0; i--)
        {
            if (text[i] == '>')
            {
                depth++;
                continue;
            }

            if (text[i] != '<')
                continue;

            depth--;
            if (depth == 0)
                return i;

            if (depth < 0)
                return -1;
        }

        return -1;
    }

    // The instance methods and properties of a referenced library type, such as the `Length` of a `string`.
    private static IEnumerable<CompletionItem> LibraryInstanceMembers(string typeName, IEnumerable<string>? assemblies)
    {
        var members = Utils.MembersOf(LastSegment(typeName), assemblies ?? []);
        if (members is null)
            return [];

        var properties = members.InstanceProperties ?? new HashSet<string>(StringComparer.Ordinal);

        var methods = members.InstanceMethods.Select(name => new CompletionItem
        {
            Label = name,
            Kind = CompletionItemKind.Method,
            Detail = "method",
            LabelDetails = new CompletionItemLabelDetails { Description = typeName }
        });

        var values = members.InstanceValues.Select(name => new CompletionItem
        {
            Label = name,
            Kind = properties.Contains(name) ? CompletionItemKind.Property : CompletionItemKind.Field,
            Detail = "property",
            LabelDetails = new CompletionItemLabelDetails { Description = typeName }
        });

        return methods.Concat(values).DistinctBy(item => item.Label);
    }

    public static IEnumerable<CompletionItem> GetItems(string receiver, IReadOnlyList<AstNode> matchings,
        IEnumerable<CompilationUnit> units, CompilationUnit current, int offset, IEnumerable<string>? assemblies = null)
    {
        var typeName = TypeNameOf(receiver, matchings, units, offset, assemblies);

        if (typeName is null)
            return [];

        var type = FindType(units, typeName);

        // A type of another assembly is not declared in an open document, so only the members that an implement
        // block adds to it are offered: those are the extension methods of that type.
        if (type is null)
            return ForeignTypeMembers(typeName, units).Concat(LibraryInstanceMembers(typeName, assemblies));

        // The module of the type's own document is what the member belongs to, which need not be the open document.
        var typeUnit = units.FirstOrDefault(unit => unit.Declarations.Children.Contains(type));
        var module = typeUnit is null ? null : ModuleNames.Of(typeUnit);

        // A private member is only visible inside the type's own code, so it is offered only from an implement block
        // of that type, where the caret stands within the type's code.
        var inImplement = matchings.OfType<ImplementationDeclaration>()
            .Any(implementation => LastSegment(implementation.Target.ToString()) == LastSegment(typeName));

        var fields = type.Children
            .OfType<VariableStatement>()
            .Where(field => inImplement || !field.HasModifier(Modifier.Private))
            .Select(field => new CompletionItem
            {
                Label = field.Name,
                Kind = CompletionItemKind.Field,
                Detail = SymbolFormat.TypeName(field.Type) ?? "field",
                LabelDetails = new CompletionItemLabelDetails
                {
                    Detail = SymbolFormat.TypeName(field.Type),
                    Description = typeName
                }
            });

        var functions = FunctionsOf(type, units, typeName)
            .Where(function => function is not ConstructorDefinition and not DestructorDefinition and not FinalizerDefinition)
            .Where(function => inImplement || !function.HasModifier(Modifier.Private))
            .Select(function => new CompletionItem
            {
                Label = LabelOf(function),
                InsertText = SymbolOfOperator(function),
                Kind = CompletionItemKind.Method,
                Detail = SymbolFormat.Detail(function.Signature),
                LabelDetails = new CompletionItemLabelDetails
                {
                    Detail = SymbolFormat.Detail(function.Signature),
                    Description = typeName
                },
                Documentation = FunctionCatalog.DocumentationFor(SymbolFormat.Function(function.Signature), module)
            });

        var properties = PropertiesOf(type, units, typeName)
            .Where(property => inImplement || !property.HasModifier(Modifier.Private))
            .Select(property => new CompletionItem
            {
                Label = property.Name,
                Kind = CompletionItemKind.Property,
                Detail = SymbolFormat.TypeName(property.Type) ?? "property",
                LabelDetails = new CompletionItemLabelDetails
                {
                    Detail = SymbolFormat.TypeName(property.Type),
                    Description = typeName
                }
            });

        // An event is a member too: `obj.Event` subscribes with `+=`, so it is offered with its delegate type as detail.
        var events = EventsOf(type, units, typeName)
            .Where(evt => inImplement || !evt.HasModifier(Modifier.Private))
            .Select(evt => new CompletionItem
            {
               Label = evt.Name,
               Kind = CompletionItemKind.Event,
               Detail = SymbolFormat.TypeName(evt.HandlerType) ?? "event",
               LabelDetails = new CompletionItemLabelDetails
               {
                   Detail = SymbolFormat.TypeName(evt.HandlerType),
                   Description = typeName
               }
            });

        return fields.Concat(properties).Concat(events).Concat(functions).DistinctBy(item => (item.Label, item.Detail));
    }

    // The members an implement block adds to a type of another assembly: its extension methods, offered as methods.
    private static IEnumerable<CompletionItem> ForeignTypeMembers(string typeName, IEnumerable<CompilationUnit> units)
    {
        var simple = LastSegment(WithoutTypeArguments(typeName));
        var functions = units
            .SelectMany(unit => unit.Declarations.Children.OfType<ImplementationDeclaration>())
            .Where(implementation => LastSegment(implementation.Target.ToString()) == simple)
            .SelectMany(implementation => implementation.Members.OfType<FunctionDefinition>())
            .Where(function => function is not ConstructorDefinition and not DestructorDefinition and not FinalizerDefinition)
            .Select(function => new CompletionItem
            {
                Label = LabelOf(function),
                InsertText = SymbolOfOperator(function),
                Kind = CompletionItemKind.Method,
                Detail = SymbolFormat.Detail(function.Signature),
                LabelDetails = new CompletionItemLabelDetails
                {
                    Detail = SymbolFormat.Detail(function.Signature),
                    Description = typeName
                }
            });

        return functions.DistinctBy(item => (item.Label, item.Detail));
    }

    // An operator function is offered by its symbol, so `operator func add` reads as `+`. Other functions keep their name.
    private static string LabelOf(FunctionDefinition function) =>
        SymbolOfOperator(function) ?? function.Signature.Name.Name;

    private static string? SymbolOfOperator(FunctionDefinition function) =>
        OperatorNames.SymbolOf(function.Signature.Name.Name);

    // The type name without its namespace: `System.Text.StringBuilder` names the type a receiver is declared with.
    private static string LastSegment(string qualified)
    {
        var dot = qualified.LastIndexOf('.');
        return dot < 0 ? qualified : qualified[(dot + 1)..];
    }

    // The overloads of a member call on a receiver, for signature help. The receiver's type is read from the
    // binding that introduces it, the same way member completion finds it.
    public static IEnumerable<FunctionSignature> GetFunctionOverloads(string receiver,
        IReadOnlyList<AstNode> matchings, IEnumerable<CompilationUnit> units, int offset, string name)
    {
        var typeName = TypeNameOf(receiver, matchings, units, offset, assemblies: null);
        if (typeName is null)
            yield break;

        var type = FindType(units, typeName);
        if (type is null)
            yield break;

        var typeUnit = units.FirstOrDefault(unit => unit.Declarations.Children.Contains(type));
        var module = typeUnit is null ? null : ModuleNames.Of(typeUnit);

        foreach (var function in FunctionsOf(type, units, typeName))
        {
            if (function is ConstructorDefinition or DestructorDefinition or FinalizerDefinition)
                continue;

            if (function.Signature.Name.Name != name)
                continue;

            yield return FunctionCatalog.FromDeclaration(function, module);
        }
    }

    // The type the receiver is declared with, from the innermost binding: parameter, local, then field. A binding
    // without a declared type takes the type its initializer produces.
    private static string? TypeNameOf(string receiver, IReadOnlyList<AstNode> matchings,
        IEnumerable<CompilationUnit> units, int offset, IEnumerable<string>? assemblies = null)
    {
        return TypeNameOf(receiver.Trim(), matchings, units, offset, assemblies,
            new HashSet<string>(StringComparer.Ordinal));
    }

    private static string? TypeNameOf(string receiver, IReadOnlyList<AstNode> matchings,
        IEnumerable<CompilationUnit> units, int offset, IEnumerable<string>? assemblies, HashSet<string> seen)
    {
        // `self.` completes the members of the type the caret stands in.
        if (receiver == "self")
        {
            for (var i = matchings.Count - 1; i >= 0; i--)
            {
                if (matchings[i] is ClassDeclaration type)
                    return type.Name;

                // Inside an implement block `self` is the type the block implements.
                if (matchings[i] is ImplementationDeclaration implementation)
                    return LastSegment(implementation.Target.ToString());
            }

            return null;
        }

        if (IsSimpleIdentifier(receiver))
        {
            if (!seen.Add(receiver))
                return null;

            for (var i = matchings.Count - 1; i >= 0; i--)
            {
                switch (matchings[i])
                {
                    case FunctionDefinition function:
                        var parameter = function.Signature.Parameters.FirstOrDefault(p => p.Name == receiver);
                        if (parameter is not null)
                            return SimpleName(parameter.Type);

                        // Blocks carry no span, so locals are searched in the enclosing function's body.
                        var local = LocalOf(function, receiver, offset);
                        if (local is not null)
                            return SimpleName(local.Type)
                                   ?? TypeOfExpression(local.Initializer, matchings, units, offset, assemblies, seen);
                        break;

                    case ClassDeclaration type:
                        var field = type.Children.OfType<VariableStatement>().FirstOrDefault(v => v.Name == receiver);
                        if (field is not null)
                            return SimpleName(field.Type)
                                   ?? TypeOfExpression(field.Initializer, matchings, units, offset, assemblies, seen);
                        break;
                }
            }

            return null;
        }

        // A receiver that is not a plain name is an expression, such as `Point::new(1, 2)` or `items[0]`. The text is
        // parsed with the regular expression parser, so every call and chain resolves the same way as in source.
        var expression = ParseReceiverExpression(receiver);
        return expression is null
            ? null
            : TypeOfExpression(expression, matchings, units, offset, assemblies, seen);
    }

    private static bool IsSimpleIdentifier(string text)
    {
        if (text.Length == 0 || !(char.IsLetter(text[0]) || text[0] == '_'))
            return false;

        return text.All(c => char.IsLetterOrDigit(c) || c == '_');
    }

    private static AstNode? ParseReceiverExpression(string text)
    {
        var unit = CompilationUnit.FromText("receiver.scs",
            $"func __receiver() -> none {{ let __receiver = {text}; }}");

        if (unit.Messages.Count > 0)
            return null;

        var function = unit.Declarations.Children.OfType<FunctionDefinition>().FirstOrDefault();
        var local = function?.Body?.Children.OfType<VariableStatement>().FirstOrDefault();
        return local?.Initializer;
    }

    // The type an expression produces. A binding without a type annotation gets the type of its initializer, and a
    // receiver expression gets the type of the constructor, function or member it ends with.
    private static string? TypeOfExpression(AstNode? node, IReadOnlyList<AstNode> matchings,
        IEnumerable<CompilationUnit> units, int offset, IEnumerable<string>? assemblies, HashSet<string> seen) => node switch
    {
        BinaryOperatorExpression { Operator: "::" } binary =>
            StaticMemberType(binary, matchings, units, offset, assemblies, seen),
        BinaryOperatorExpression { Operator: "." } binary =>
            MemberType(TypeOfExpression(binary.Left, matchings, units, offset, assemblies, seen), binary.Right, units),
        CallExpression call => ReturnTypeOf(call.Callee.Name, units),
        CastExpression cast => SimpleName(cast.Type),
        Identifier identifier => TypeNameOf(identifier.Name, matchings, units, offset, assemblies, seen),
        LiteralNode literal => PrimitiveTypeOf(literal.Value),
        _ => null
    };

    private static string? StaticMemberType(BinaryOperatorExpression binary, IReadOnlyList<AstNode> matchings,
        IEnumerable<CompilationUnit> units, int offset, IEnumerable<string>? assemblies, HashSet<string> seen)
    {
        var typeName = TypeNameText(binary.Left);
        if (typeName is null)
            return null;

        typeName = WithoutTypeArguments(typeName);

        return binary.Right switch
        {
            // `Type::new(...)` produces an instance of the type, which is the type itself.
            CallExpression call when call.Callee.Name == "new" => typeName,
            CallExpression call => StaticReturnTypeOf(typeName, call.Callee.Name, units),
            Identifier member => MemberValueType(typeName, member.Name, units),
            _ => null
        };
    }

    private static string? MemberType(string? receiverType, AstNode member, IEnumerable<CompilationUnit> units)
    {
        if (receiverType is null)
            return null;

        return member switch
        {
            CallExpression call => MemberReturnTypeOf(receiverType, call.Callee.Name, units),
            Identifier identifier => MemberValueType(receiverType, identifier.Name, units),
            _ => null
        };
    }

    private static string? StaticReturnTypeOf(string typeName, string name, IEnumerable<CompilationUnit> units)
    {
        var type = FindType(units, typeName);
        if (type is not null)
        {
            return FunctionsOf(type, units, typeName)
                .Where(function => function.HasModifier(Modifier.Static) || type.HasModifier(Modifier.Static))
                .Where(function => function.Signature.Name.Name == name)
                .Select(function => SimpleName(function.Signature.ReturnType))
                .FirstOrDefault(result => result is not null);
        }

        return Utils.StaticReturnType(typeName, name);
    }

    private static string? MemberReturnTypeOf(string typeName, string name, IEnumerable<CompilationUnit> units)
    {
        var type = FindType(units, typeName);
        if (type is not null)
        {
            return FunctionsOf(type, units, typeName)
                .Where(function => function is not ConstructorDefinition and not DestructorDefinition
                                   and not FinalizerDefinition)
                .Where(function => function.Signature.Name.Name == name)
                .Select(function => SimpleName(function.Signature.ReturnType))
                .FirstOrDefault(result => result is not null);
        }

        return Utils.MethodReturnType(typeName, name, isStatic: false);
    }

    private static string? MemberValueType(string typeName, string name, IEnumerable<CompilationUnit> units)
    {
        var type = FindType(units, typeName);
        if (type is not null)
        {
            var field = type.Children.OfType<VariableStatement>().FirstOrDefault(field => field.Name == name);
            if (field is not null)
                return SimpleName(field.Type);

            var property = PropertiesOf(type, units, typeName).FirstOrDefault(property => property.Name == name);
            return property is null ? null : SimpleName(property.Type);
        }

        return Utils.ValueType(typeName, name);
    }

    private static string WithoutTypeArguments(string typeName)
    {
        var open = typeName.IndexOf('<');
        return open < 0 ? typeName : typeName[..open].TrimEnd();
    }

    private static string? ReturnTypeOf(string name, IEnumerable<CompilationUnit> units)
    {
        var function = units
            .SelectMany(unit => unit.Declarations.Children.OfType<FunctionDefinition>())
            .FirstOrDefault(candidate => candidate.Signature.Name.Name == name);

        return function is null ? null : SimpleName(function.Signature.ReturnType);
    }

    private static string? TypeNameText(AstNode node) => node switch
    {
        Identifier identifier => identifier.Name,
        BinaryOperatorExpression { Operator: "." } binary =>
            Join(TypeNameText(binary.Left), TypeNameText(binary.Right)),
        _ => null
    };

    private static string? Join(string? left, string? right) =>
        left is null || right is null ? null : $"{left}.{right}";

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

    // The last local with that name that is declared before the cursor, so a later shadowing does not apply.
    private static VariableStatement? LocalOf(FunctionDefinition function, string receiver, int offset)
    {
        return DeclaredLocals((AstNode?)function.Body ?? function)
            .Where(local => local.Name == receiver && (local.Span is not { } span || span.Start <= offset))
            .LastOrDefault();
    }

    private static IEnumerable<VariableStatement> DeclaredLocals(AstNode node)
    {
        foreach (var child in node.Children)
        {
            if (child is null)
                continue;

            if (child is VariableStatement local)
                yield return local;

            foreach (var nested in DeclaredLocals(child))
                yield return nested;
        }
    }

    // `unit mA` and `Lib.Box` both name the last part for the lookup, which is the type name itself.
    private static string? SimpleName(TypeName? type) => type switch
    {
        null or NoTypeName => null,
        UnitTypeName unit => unit.Unit.Name,
        SimpleTypeName simple => simple.Name,
        QualifiedTypeName qualified => qualified.Type.ToString(),
        _ => type.ToString()
    };

    // The constructors of a type named in an open document, for a call such as `Cache<i32>::new(...)`. Libraries are not
    // searched here, so a constructor of a referenced type is not offered.
    public static IEnumerable<FunctionSignature> GetConstructorOverloads(string typeName,
        IEnumerable<CompilationUnit> units)
    {
        // An enum has no constructor, so only a class is looked at here.
        if (FindType(units, typeName) is not ClassDeclaration type)
            yield break;

        var typeUnit = units.FirstOrDefault(unit => unit.Declarations.Children.Contains(type));
        var module = typeUnit is null ? null : ModuleNames.Of(typeUnit);

        var header = SymbolFormat.TypeHeader(type);
        foreach (var function in FunctionsOf(type, units, typeName))
        {
            if (function is not ConstructorDefinition)
                continue;

            yield return FunctionCatalog.FromDeclaration(function, module) with { TypeHeader = header };
        }
    }


    private static Declaration? FindType(IEnumerable<CompilationUnit> units, string name)
    {
        var simple = LastSegment(WithoutTypeArguments(name));
        return units
            .SelectMany(unit => unit.Declarations.Children.OfType<Declaration>())
            .FirstOrDefault(type => type is ClassDeclaration or EnumDeclaration && DeclarationNames.Of(type) == simple);
    }

    // The functions of the type are its members plus the members an implement block adds to it.
    private static IEnumerable<FunctionDefinition> FunctionsOf(Declaration type, IEnumerable<CompilationUnit> units,
        string typeName)
    {
        var declared = type.Children.OfType<FunctionDefinition>();
        var simple = LastSegment(WithoutTypeArguments(typeName));

        var implemented = units
            .SelectMany(unit => unit.Declarations.Children.OfType<ImplementationDeclaration>())
            .Where(implementation => LastSegment(implementation.Target.ToString()) == simple)
            .SelectMany(implementation => implementation.Members.OfType<FunctionDefinition>());

        return declared.Concat(implemented);
    }

    // The events of the type, declared on it or added by an implement block.
    private static IEnumerable<EventDeclaration> EventsOf(Declaration type, IEnumerable<CompilationUnit> units,
        string typeName)
    {
        var declared = type.Children.OfType<EventDeclaration>();
        var simple = LastSegment(WithoutTypeArguments(typeName));

        var implemented = units
            .SelectMany(unit => unit.Declarations.Children.OfType<ImplementationDeclaration>())
            .Where(implementation => LastSegment(implementation.Target.ToString()) == simple)
            .SelectMany(implementation => implementation.Members.OfType<EventDeclaration>());

        return declared.Concat(implemented);
    }

    // The properties of the type, declared on it or added by an implement block — which is where a mixin puts them.
    private static IEnumerable<PropertyDeclaration> PropertiesOf(Declaration type, IEnumerable<CompilationUnit> units,
        string typeName)
    {
        var declared = type.Children.OfType<PropertyDeclaration>();
        var simple = LastSegment(WithoutTypeArguments(typeName));

        var implemented = units
            .SelectMany(unit => unit.Declarations.Children.OfType<ImplementationDeclaration>())
            .Where(implementation => LastSegment(implementation.Target.ToString()) == simple)
            .SelectMany(implementation => implementation.Members.OfType<PropertyDeclaration>());

        return declared.Concat(implemented);
    }
}
