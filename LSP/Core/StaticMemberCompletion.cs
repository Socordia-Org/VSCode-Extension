using System.Text.RegularExpressions;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.AST.Statements;
using Socordia.Semantics;
using Socordia.Semantics.Library;
using Socordia.Semantics.Symbols;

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
        string typeName, IEnumerable<string>? assemblies = null, SemanticModel? model = null)
    {
        var type = FindType(units, current, typeName);

        // A type of a referenced library, such as System.Console, is not declared in an open document, so its static
        // members come from the library's metadata.
        if (type is null)
            return model is not null
                ? LibraryStaticMembers(model, typeName)
                : LibraryStaticMembers(typeName, assemblies ?? []);

        // The module of the type's own document is what the static member belongs to.
        var typeUnit = units.FirstOrDefault(unit => unit.Declarations.Children.Contains(type));
        var module = typeUnit is null ? null : ModuleNames.Of(typeUnit);

        // Every member of a static class is static, like `static func` or `static prop` in any other class.
        var staticClass = type.HasModifier(Modifier.Static);
        var implemented = units
            .SelectMany(unit => unit.Declarations.Children.OfType<ImplementationDeclaration>())
            .Where(implementation => implementation.Target.ToString() == typeName
                                      || LastSegment(implementation.Target.ToString()) == type.Name)
            .SelectMany(implementation => implementation.Members.OfType<Declaration>());

        var members = type.Children
            .OfType<Declaration>()
            .Concat(implemented)
            .Where(member => member.HasModifier(Modifier.Static) || staticClass)
            .Select(member => (Name: DeclarationNames.Of(member), Member: member))
            .Where(entry => entry.Name is not null)
            .Select(entry => new CompletionItem
            {
                Label = entry.Name!,
                Kind = entry.Member switch
                {
                    FunctionDefinition => CompletionItemKind.Method,
                    PropertyDeclaration => CompletionItemKind.Property,
                    EventDeclaration => CompletionItemKind.Event,
                    _ => CompletionItemKind.Field
                },
                Detail = entry.Member switch
                {
                    FunctionDefinition method => SymbolFormat.Detail(method.Signature),
                    PropertyDeclaration property => SymbolFormat.TypeName(property.Type) ?? "property",
                    VariableStatement variable => SymbolFormat.TypeName(variable.Type),
                    // A static event is subscribed with `+=`, so its delegate type is what the user needs to see.
                    EventDeclaration evt => SymbolFormat.TypeName(evt.HandlerType),
                    _ => "static"
                },
                LabelDetails = new CompletionItemLabelDetails { Description = "static" },
                Documentation = entry.Member is FunctionDefinition documented
                    ? FunctionCatalog.DocumentationFor(SymbolFormat.Function(documented.Signature), module)
                    : null
            })
            .ToList();

        // `Type::new(...)` is how the samples construct an instance, and every type has a constructor.
        members.Add(new CompletionItem
        {
            Label = "new",
            Kind = CompletionItemKind.Constructor,
            Detail = "constructor"
        });

        return members
            .DistinctBy(item => (item.Label, item.Detail))
            .OrderBy(item => item.Label, StringComparer.Ordinal);
    }

    // The static members of a library type from the semantic model. The type name may be written with its namespace,
    // and the last segment is what the index knows the type by.
    private static IEnumerable<CompletionItem> LibraryStaticMembers(SemanticModel model, string typeName)
    {
        var type = model.ResolveName(null, LastSegment(typeName)).Symbol;
        if (type is not { Kind: Socordia.Semantics.Symbols.SymbolKind.Type, Type: { } typeSymbol })
            return [];

        return model.GetMembers(typeSymbol, MemberAccessKind.Static).Members
            .Select(member => new CompletionItem
            {
                Label = member.Name,
                Kind = member.Kind switch
                {
                    Socordia.Semantics.Symbols.SymbolKind.Method => CompletionItemKind.Method,
                    Socordia.Semantics.Symbols.SymbolKind.Property => CompletionItemKind.Property,
                    _ => CompletionItemKind.Field
                },
                Detail = "static",
                LabelDetails = new CompletionItemLabelDetails { Description = typeName }
            })
            .DistinctBy(item => item.Label)
            .OrderBy(item => item.Label, StringComparer.Ordinal);
    }

    // The static methods and values of a referenced library type. Its name may be written with its namespace, and the
    // last segment is what the library index knows the type by.
    private static IEnumerable<CompletionItem> LibraryStaticMembers(string typeName, IEnumerable<string> assemblies)
    {
        var members = Utils.MembersOf(LastSegment(typeName), assemblies);
        if (members is null)
            return [];

        var methods = members.StaticMethods.Select(name => new CompletionItem
        {
            Label = name,
            Kind = CompletionItemKind.Method,
            Detail = "static",
            LabelDetails = new CompletionItemLabelDetails { Description = typeName }
        });

        // A public static property is offered as a property, a static field as a field.
        var properties = members.StaticProperties ?? new HashSet<string>(StringComparer.Ordinal);
        var values = members.StaticValues.Select(name => new CompletionItem
        {
            Label = name,
            Kind = properties.Contains(name) ? CompletionItemKind.Property : CompletionItemKind.Field,
            Detail = "static",
            LabelDetails = new CompletionItemLabelDetails { Description = typeName }
        });

        return methods.Concat(values)
            .DistinctBy(item => item.Label)
            .OrderBy(item => item.Label, StringComparer.Ordinal);
    }

    private static string LastSegment(string qualified)
    {
        var dot = qualified.LastIndexOf('.');
        return dot < 0 ? qualified : qualified[(dot + 1)..];
    }

    // A dotted name first matches a type in the same document, then one in the named module, then any type.
    private static ClassDeclaration? FindType(IEnumerable<CompilationUnit> units, CompilationUnit current,
        string typeName)
    {
        var name = typeName[(typeName.LastIndexOf('.') + 1)..];
        var qualifier = typeName.Contains('.') ? typeName[..typeName.LastIndexOf('.')] : null;

        var candidates = units
            .SelectMany(unit => unit.Declarations.Children
                .OfType<ClassDeclaration>()
                .Where(type => type.Name == name)
                .Select(type => (Unit: unit, Type: type)))
            .ToList();

        if (candidates.Count == 0)
            return null;

        var local = candidates.FirstOrDefault(candidate => ReferenceEquals(candidate.Unit, current));
        if (local.Type is not null)
            return local.Type;

        if (qualifier is not null)
        {
            var qualified = candidates.FirstOrDefault(candidate =>
                ModuleNames.Of(candidate.Unit) is { } module && module == qualifier);

            if (qualified.Type is not null)
                return qualified.Type;
        }

        return candidates[0].Type;
    }
}
