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
using Socordia.Core.CompilerService.Templates;
using System.Text.RegularExpressions;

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
        IEnumerable<CompilationUnit> units, CompilationUnit current, int offset, IEnumerable<string>? assemblies = null,
        SemanticModel? semanticModel = null, CancellationToken cancellationToken = default)
    {
        var unitList = units as IReadOnlyList<CompilationUnit> ?? units.ToList();
        if (unitList.Count == 0)
            return [];

        if (NestedChainCompletion.TryGetItems(receiver, unitList.Prepend(current), current.Document.Text.ToString(), offset)
            is { } steps)
            return steps;

        var model = semanticModel ?? ModelFor(unitList, current, matchings, offset, assemblies, cancellationToken);
        var receiverType = model.GetReceiverType(receiver, offset);
        if (receiverType is null)
            return [];

        var members = model.GetMembers(receiverType, MemberAccessKind.Instance);
        var typeName = receiverType.Display;
        var sourceType = members.Members.Any(member => member.Unit is not null);
        var items = new List<CompletionItem>();

        // A named tuple offers its elements by name, each typed as the element it names.
        foreach (var (elementName, elementType) in model.GetTupleElements(receiverType))
        {
            items.Add(new CompletionItem
            {
                Label = elementName,
                Kind = CompletionItemKind.Field,
                Detail = elementType,
                LabelDetails = new CompletionItemLabelDetails { Detail = elementType, Description = typeName }
            });
        }

        foreach (var member in members.Members)
        {
            var module = member.Unit is null ? null : ModuleNames.Of(member.Unit);
            switch (member.Declaration)
            {
                case FunctionDefinition function:
                    items.Add(new CompletionItem
                    {
                        Label = LabelOf(function),
                        InsertText = SymbolOfOperator(function),
                        Kind = CompletionItemKind.Method,
                        Detail = ExtensionPrefix(member) + SymbolFormat.Detail(function.Signature),
                        LabelDetails = new CompletionItemLabelDetails
                        {
                            Detail = ExtensionPrefix(member) + SymbolFormat.Detail(function.Signature),
                            Description = typeName
                        },
                        Documentation = member.Unit is null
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

        foreach (var mixinItem in LibraryMixinTemplateItems(unitList, current, receiverType, model))
            items.Add(mixinItem);

        // A source type lists its fields, properties, events and methods in that order. A foreign or library type
        // keeps the order of the model: extension members first, then the reflected members.
        if (sourceType)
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

    // A member that an implement block adds reads as an extension member, as C# shows extension methods: `(extension)`.
    private static string ExtensionPrefix(MemberSymbol member) => member.IsExtension ? "(extension) " : string.Empty;

    // An operator function is offered by its symbol, so `operator func add` reads as `+`. Other functions keep their name.
    private static string LabelOf(FunctionDefinition function) =>
        SymbolOfOperator(function) ?? function.Signature.Name.Name;

    private static string? SymbolOfOperator(FunctionDefinition function) =>
        OperatorNames.SymbolOf(function.Signature.Name.Name);

    private static IEnumerable<CompletionItem> LibraryMixinTemplateItems(
        IReadOnlyList<CompilationUnit> units, CompilationUnit current, TypeSymbol receiverType,
        SemanticModel model)
    {
        var typeName = receiverType.Display.Split('.').Last().Split('<')[0];
        var declaration = units.Prepend(current)
            .SelectMany(unit => unit.Declarations.Children)
            .OfType<ClassDeclaration>()
            .FirstOrDefault(candidate => candidate.Name == typeName);
        if (declaration is null)
            return [];

        var templates = model.GetMixins()
            .Where(mixin => mixin.IsLibrary && mixin.Template is not null)
            .ToDictionary(mixin => mixin.Name, mixin => mixin.Template!);

        var items = new List<CompletionItem>();
        foreach (var reference in declaration.Includes)
        {
            if (!templates.TryGetValue(reference.Name, out var template))
                continue;

            foreach (var member in template.Members)
            {
                var literals = member.Body.OfType<Literal>().Select(literal => literal.Text);
                foreach (var text in literals)
                {
                    foreach (Match match in Regex.Matches(text,
                                 @"\b(func|prop|let)\s+([A-Za-z_][A-Za-z0-9_]*)"))
                    {
                        var kind = match.Groups[1].Value switch
                        {
                            "func" => CompletionItemKind.Method,
                            "prop" => CompletionItemKind.Property,
                            _ => CompletionItemKind.Field
                        };
                        var name = match.Groups[2].Value;
                        items.Add(new CompletionItem
                        {
                            Label = name,
                            Kind = kind,
                            Detail = "(mixin) " + match.Groups[1].Value,
                            LabelDetails = new CompletionItemLabelDetails
                            {
                                Detail = "(mixin)",
                                Description = receiverType.Display
                            }
                        });
                    }
                }
            }
        }

        return items.DistinctBy(item => (item.Label, item.Kind));
    }

    private static SemanticModel ModelFor(IReadOnlyList<CompilationUnit> units, CompilationUnit? current,
        IReadOnlyList<AstNode> matchings, int offset, IEnumerable<string>? assemblies,
        CancellationToken cancellationToken)
    {
        var compilation = new SemanticCompilation(units, assemblies, SocordiaC.LooseProgram.BaseLibraryPath());
        return compilation.GetModel(current ?? units[0], matchings, offset, cancellationToken);
    }
}