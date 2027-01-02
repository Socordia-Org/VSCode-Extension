using System.Text.RegularExpressions;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.AST.Statements;
using Socordia.Semantics;
using Socordia.Semantics.Library;
using Socordia.Semantics.Symbols;
using SemanticSymbolKind = Socordia.Semantics.Symbols.SymbolKind;

namespace Socordia.LSP.Core;

// After `Type::` only the static members of that type fit, so the type name decides what is offered.
public static partial class StaticMemberCompletion
{
    // A dotted type name followed by `::` and the partial member name that completion replaces.
    [GeneratedRegex(@"([A-Za-z_][A-Za-z0-9_.]*)::[A-Za-z0-9_]*$")]
    private static partial Regex StaticAccess();

    public static bool TryGetTypeName(string text, int offset, out string typeName)
    {
        typeName = string.Empty;

        var before = text[..Math.Clamp(offset, 0, text.Length)];
        var match = StaticAccess().Match(before);

        if (!match.Success)
            return false;

        typeName = match.Groups[1].Value;
        return true;
    }

    public static IEnumerable<CompletionItem> GetItems(IEnumerable<CompilationUnit> units, CompilationUnit current,
        string typeName, IEnumerable<string>? assemblies = null, SemanticModel? model = null, int offset = 0)
    {
        var unitList = units as IReadOnlyList<CompilationUnit> ?? units.ToList();
        if (unitList.Count == 0)
            return [];

        // The semantic model knows a nested type only by its own name, so `Outer.Inner::` is read from the tree.
        if (NestedType(unitList.Prepend(current), typeName) is { } nested)
            return StaticMembersOf(nested);

        model ??= new SemanticCompilation(unitList, assemblies, SocordiaC.LooseProgram.BaseLibraryPath())
            .GetModel(current, offset: offset);

        var symbol = model.ResolveName(null, NameText.LastSegment(typeName)).Symbol;
        if (symbol is not { Kind: SemanticSymbolKind.Type, Type: { } typeSymbol })
            return [];

        var moduleOf = symbol.Unit is null ? null : ModuleNames.Of(symbol.Unit);
        var members = model.GetMembers(typeSymbol, MemberAccessKind.Static).Members
            .Select(member => ItemFor(member, typeName, moduleOf))
            .Where(item => item is not null)
            .Select(item => item!)
            .ToList();

        // `Type::new(...)` offers every constructor overload, including constructors supplied by a primary constructor
        // or mixin expansion. Library constructors are reflected by the same semantic overload path.
        var constructors = model is null
            ? []
            : model.GetConstructorOverloads(typeName)
                .Select(symbol => FunctionCatalog.FromSymbols([symbol]).FirstOrDefault())
                .OfType<FunctionSignature>()
                .DistinctBy(signature => signature.Detail)
                .Select(signature => new CompletionItem
                {
                    Label = "new",
                    Kind = CompletionItemKind.Constructor,
                    Detail = signature.Detail,
                    LabelDetails = new CompletionItemLabelDetails
                    {
                        Detail = signature.Detail,
                        Description = typeName
                    },
                    Documentation = signature.Documentation
                })
                .ToList();

        if (constructors.Count > 0)
            members.AddRange(constructors);
        else if (symbol.Declaration is ClassDeclaration declaration && declaration.PrimaryParameters.Count > 0)
        {
            var detail = "(" + string.Join(", ", declaration.PrimaryParameters
                .Select(parameter => $"{parameter.Name}: {SymbolFormat.TypeName(parameter.Type)}")) + ")";
            members.Add(new CompletionItem
            {
                Label = "new",
                Kind = CompletionItemKind.Constructor,
                Detail = detail,
                LabelDetails = new CompletionItemLabelDetails
                {
                    Detail = detail,
                    Description = typeName
                }
            });
        }
        else if (symbol.Declaration is ClassDeclaration or StructDeclaration)
        {
            members.Add(new CompletionItem
            {
                Label = "new",
                Kind = CompletionItemKind.Constructor,
                Detail = "()",
                LabelDetails = new CompletionItemLabelDetails
                {
                    Detail = "()",
                    Description = typeName
                }
            });
        }

        return members
            .DistinctBy(item => (item.Label, item.Detail))
            .OrderBy(item => item.Label, StringComparer.Ordinal);
    }

    private static ClassDeclaration? NestedType(IEnumerable<CompilationUnit> units, string typeName)
    {
        var names = typeName.Split('.');
        if (names.Length < 2)
            return null;

        var types = units.SelectMany(unit => unit.Declarations.Children.OfType<ClassDeclaration>());

        // A leading module name is no type, so the walk starts at the first segment that names one.
        for (var start = 0; start < names.Length - 1; start++)
        {
            var type = types.FirstOrDefault(candidate => candidate.Name == names[start]);

            foreach (var name in names.Skip(start + 1))
                type = type?.Children.OfType<ClassDeclaration>().FirstOrDefault(candidate => candidate.Name == name);

            if (type is not null)
                return type;
        }

        return null;
    }

    private static IEnumerable<CompletionItem> StaticMembersOf(ClassDeclaration type) =>
        type.Children.OfType<Declaration>()
            .Where(member => member.HasModifier(Modifier.Static) && !member.HasModifier(Modifier.Private))
            .Select(member => member switch
            {
                PropertyDeclaration property => ItemOf(property.Name.ToString(), CompletionItemKind.Property),
                VariableStatement field => ItemOf(field.Name.ToString(), CompletionItemKind.Field),
                FunctionDefinition function => ItemOf(function.Signature.Name.Name, CompletionItemKind.Method),
                _ => null
            })
            .OfType<CompletionItem>()
            .OrderBy(item => item.Label, StringComparer.Ordinal);

    private static CompletionItem ItemOf(string label, CompletionItemKind kind) =>
        new() { Label = label, Kind = kind, LabelDetails = new CompletionItemLabelDetails { Description = "static" } };

    private static CompletionItem? ItemFor(MemberSymbol member, string typeName, string? module)
    {
        switch (member.Declaration)
        {
            case FunctionDefinition function:
                return new CompletionItem
                {
                    Label = member.Name,
                    Kind = CompletionItemKind.Method,
                    Detail = SymbolFormat.Detail(function.Signature),
                    LabelDetails = new CompletionItemLabelDetails { Description = "static" },
                    Documentation = FunctionCatalog.DocumentationFor(SymbolFormat.Function(function.Signature), module)
                };
            case PropertyDeclaration property:
                return new CompletionItem
                {
                    Label = property.Name,
                    Kind = CompletionItemKind.Property,
                    Detail = SymbolFormat.TypeName(property.Type) ?? "property",
                    LabelDetails = new CompletionItemLabelDetails { Description = "static" }
                };
            case VariableStatement variable:
                return new CompletionItem
                {
                    Label = variable.Name,
                    Kind = CompletionItemKind.Field,
                    Detail = SymbolFormat.TypeName(variable.Type),
                    LabelDetails = new CompletionItemLabelDetails { Description = "static" }
                };
            case EventDeclaration evt:
                return new CompletionItem
                {
                    Label = evt.Name,
                    Kind = CompletionItemKind.Event,
                    Detail = SymbolFormat.TypeName(evt.HandlerType),
                    LabelDetails = new CompletionItemLabelDetails { Description = "static" }
                };
            case EnumMemberDeclaration enumMember:
                return new CompletionItem
                {
                    Label = enumMember.Name.Name,
                    Kind = CompletionItemKind.EnumMember,
                    Detail = typeName,
                    LabelDetails = new CompletionItemLabelDetails { Description = typeName }
                };
            case null:
                return new CompletionItem
                {
                    Label = member.Name,
                    Kind = member.Kind switch
                    {
                        SemanticSymbolKind.Method => CompletionItemKind.Method,
                        SemanticSymbolKind.Property => CompletionItemKind.Property,
                        SemanticSymbolKind.Event => CompletionItemKind.Event,
                        _ => CompletionItemKind.Field
                    },
                    Detail = "static",
                    LabelDetails = new CompletionItemLabelDetails { Description = typeName }
                };
            default:
                return null;
        }
    }
}
