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

        // `Type::new(...)` is how the samples construct an instance, and every source class has a constructor.
        if (symbol.Declaration is ClassDeclaration)
        {
            members.Add(new CompletionItem
            {
                Label = "new",
                Kind = CompletionItemKind.Constructor,
                Detail = "constructor"
            });
        }

        return members
            .DistinctBy(item => (item.Label, item.Detail))
            .OrderBy(item => item.Label, StringComparer.Ordinal);
    }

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
