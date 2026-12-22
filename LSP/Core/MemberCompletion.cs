using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.AST.Expressions;
using Socordia.CodeAnalysis.AST.Literals;
using Socordia.CodeAnalysis.AST.Statements;
using Socordia.CodeAnalysis.AST.TypeNames;
using Socordia.CodeAnalysis.Operators;
using Socordia.Semantics;
using Socordia.Semantics.Library;
using Socordia.Semantics.Symbols;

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

    public static IEnumerable<CompletionItem> GetItems(string receiver, IReadOnlyList<AstNode> matchings,
        IEnumerable<CompilationUnit> units, CompilationUnit current, int offset, IEnumerable<string>? assemblies = null)
    {
        var unitList = units as IReadOnlyList<CompilationUnit> ?? units.ToList();
        if (unitList.Count == 0)
            return [];

        var model = ModelFor(unitList, current, matchings, offset, assemblies);
        var receiverType = model.GetReceiverType(receiver, offset);
        if (receiverType is null)
            return [];

        var members = model.GetMembers(receiverType, MemberAccessKind.Instance);
        var typeName = receiverType.Display;
        var typeUnit = TypeUnitOf(unitList, receiverType.Name);
        var module = typeUnit is null ? null : ModuleNames.Of(typeUnit);
        var items = new List<CompletionItem>();

        foreach (var member in members.Members)
        {
            switch (member.Declaration)
            {
                case FunctionDefinition function:
                    items.Add(new CompletionItem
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
                        Documentation = typeUnit is null
                            ? null
                            : FunctionCatalog.DocumentationFor(SymbolFormat.Function(function.Signature), module)
                    });
                    break;
                case PropertyDeclaration property:
                    items.Add(new CompletionItem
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
                    break;
                case EventDeclaration evt:
                    items.Add(new CompletionItem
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
                    break;
                case VariableStatement field:
                    items.Add(new CompletionItem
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
                    break;
                case null when member.Kind == Socordia.Semantics.Symbols.SymbolKind.Method:
                    items.Add(new CompletionItem
                    {
                        Label = member.Name,
                        Kind = CompletionItemKind.Method,
                        Detail = "method",
                        LabelDetails = new CompletionItemLabelDetails { Description = typeName }
                    });
                    break;
                case null when member.Kind is Socordia.Semantics.Symbols.SymbolKind.Property or Socordia.Semantics.Symbols.SymbolKind.Field:
                    items.Add(new CompletionItem
                    {
                        Label = member.Name,
                        Kind = member.Kind == Socordia.Semantics.Symbols.SymbolKind.Property ? CompletionItemKind.Property : CompletionItemKind.Field,
                        Detail = "property",
                        LabelDetails = new CompletionItemLabelDetails { Description = typeName }
                    });
                    break;
            }
        }

        // A source type lists its fields, properties, events and methods in that order. A foreign or library type
        // keeps the order of the model: extension members first, then the reflected members.
        if (typeUnit is not null)
            items = items.OrderBy(item => item.Kind switch
            {
                CompletionItemKind.Field => 0,
                CompletionItemKind.Property => 1,
                CompletionItemKind.Event => 2,
                CompletionItemKind.Method => 3,
                _ => 4
            }).ToList();

        return items.DistinctBy(item => (item.Label, item.Detail));
    }

    // An operator function is offered by its symbol, so `operator func add` reads as `+`. Other functions keep their name.
    private static string LabelOf(FunctionDefinition function) =>
        SymbolOfOperator(function) ?? function.Signature.Name.Name;

    private static string? SymbolOfOperator(FunctionDefinition function) =>
        OperatorNames.SymbolOf(function.Signature.Name.Name);

    // The overloads of a member call on a receiver, for signature help. The receiver's type is read from the
    // binding that introduces it, the same way member completion finds it.
    public static IEnumerable<FunctionSignature> GetFunctionOverloads(string receiver,
        IReadOnlyList<AstNode> matchings, IEnumerable<CompilationUnit> units, int offset, string name)
    {
        var unitList = units as IReadOnlyList<CompilationUnit> ?? units.ToList();
        if (unitList.Count == 0)
            yield break;

        var current = UnitOf(unitList, matchings) ?? unitList[0];
        var model = ModelFor(unitList, current, matchings, offset, assemblies: null);
        var receiverType = model.GetReceiverType(receiver, offset);
        if (receiverType is null)
            yield break;

        var typeUnit = TypeUnitOf(unitList, receiverType.Name);
        if (typeUnit is null)
            yield break;

        var module = ModuleNames.Of(typeUnit);
        foreach (var symbol in model.GetMemberOverloads(receiverType.Display, name))
        {
            if (symbol.Declaration is not FunctionDefinition function)
                continue;

            yield return FunctionCatalog.FromDeclaration(function, module);
        }
    }

    // The constructors of a type named in an open document, for a call such as `Cache<i32>::new(...)`. Libraries are not
    // searched here, so a constructor of a referenced type is not offered.
    public static IEnumerable<FunctionSignature> GetConstructorOverloads(string typeName,
        IEnumerable<CompilationUnit> units)
    {
        var unitList = units as IReadOnlyList<CompilationUnit> ?? units.ToList();
        if (unitList.Count == 0)
            yield break;

        // An enum has no constructor, so only a class is looked at here.
        if (FindType(unitList, typeName) is not ClassDeclaration type)
            yield break;

        var typeUnit = UnitOfDeclaration(unitList, type) ?? unitList[0];
        var module = ModuleNames.Of(typeUnit);
        var header = SymbolFormat.TypeHeader(type);
        var model = ModelFor(unitList, typeUnit, [], 0, assemblies: null);

        foreach (var symbol in model.GetConstructorOverloads(typeName))
        {
            if (symbol.Declaration is not ConstructorDefinition constructor)
                continue;

            yield return FunctionCatalog.FromDeclaration(constructor, module) with { TypeHeader = header };
        }
    }

    private static SemanticModel ModelFor(IReadOnlyList<CompilationUnit> units, CompilationUnit? current,
        IReadOnlyList<AstNode> matchings, int offset, IEnumerable<string>? assemblies)
    {
        var compilation = new SemanticCompilation(units, assemblies, SocordiaC.LooseProgram.BaseLibraryPath());
        return compilation.GetModel(current ?? units[0], matchings, offset);
    }

    // The document the matching nodes belong to, found by walking to the root of the syntax tree.
    private static CompilationUnit? UnitOf(IReadOnlyList<CompilationUnit> units, IReadOnlyList<AstNode> matchings)
    {
        var node = matchings.LastOrDefault();
        if (node is null)
            return units.FirstOrDefault();

        while (node.Parent is not null)
            node = node.Parent;

        return units.FirstOrDefault(unit => ReferenceEquals(unit.Declarations, node)) ?? units.FirstOrDefault();
    }

    private static CompilationUnit? UnitOfDeclaration(IReadOnlyList<CompilationUnit> units, Declaration declaration) =>
        units.FirstOrDefault(unit => unit.Declarations.Children.Contains(declaration));

    // The document that declares a source type with that name, which decides whether it is a source or foreign type.
    private static CompilationUnit? TypeUnitOf(IReadOnlyList<CompilationUnit> units, string typeName)
    {
        var simple = SimpleTypeName(typeName);
        return units.FirstOrDefault(unit => unit.Declarations.Children.OfType<Declaration>()
            .Any(type => type is ClassDeclaration or EnumDeclaration && DeclarationNames.Of(type) == simple));
    }

    private static Declaration? FindType(IReadOnlyList<CompilationUnit> units, string name)
    {
        var simple = SimpleTypeName(name);
        return units
            .SelectMany(unit => unit.Declarations.Children.OfType<Declaration>())
            .FirstOrDefault(type => type is ClassDeclaration or EnumDeclaration && DeclarationNames.Of(type) == simple);
    }

    private static string SimpleTypeName(string typeName)
    {
        var withoutArguments = typeName;
        var open = withoutArguments.IndexOf('<');
        if (open >= 0)
            withoutArguments = withoutArguments[..open].TrimEnd();

        var dot = withoutArguments.LastIndexOf('.');
        return dot < 0 ? withoutArguments : withoutArguments[(dot + 1)..];
    }
}