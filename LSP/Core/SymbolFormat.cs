using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.AST.TypeNames;

namespace Socordia.LSP.Core;

// Formats declarations the way the editor shows them, so hover, completion and signature help agree.
public static class SymbolFormat
{
    // A no-type name stands for a binding without an explicit type, so it is left out rather than shown by its
    // internal class name. Unit types are spelled as they are written, `unit A`.
    public static string? TypeName(TypeName? type) => type switch
    {
        null => null,
        NoTypeName => null,
        UnitTypeName unit => "unit " + unit.Unit.Name,
        _ => type.ToString()
    };

    public static string Parameter(ParameterDeclaration parameter) =>
        $"{(parameter.IsOut ? "out " : string.Empty)}{parameter.Name}: {TypeName(parameter.Type) ?? "?"}";

    public static string Parameters(Signature signature) =>
        string.Join(", ", signature.Parameters.Select(Parameter));

    public static string? ReturnType(Signature signature) => TypeName(signature.ReturnType);

    // `class Cache<K, V = string>`: the kind and name of a type with its type parameters, where a default is shown as
    // `V = string`. A type that is not generic has no list.
    public static string TypeHeader(ClassDeclaration type)
    {
        var kind = type is StructDeclaration ? "struct" : type is InterfaceDeclaration ? "interface" : "class";

        var defaults = type.TypeParameterDefaults.Select(defaultType => defaultType?.ToString()).ToList();

        return $"{kind} {type.Name}{TypeParameterList(type.TypeParameters, defaults)}";
    }

    // `<T, U = string>` for the type parameters of a type or a function, with a default shown as `U = string`. A
    // declaration without type parameters has no list, so it is written as before.
    public static string TypeParameterList(IReadOnlyList<string> names, IReadOnlyList<string?> defaults)
    {
        if (names.Count == 0)
            return string.Empty;

        var parts = names.Select((name, index) =>
            index < defaults.Count && defaults[index] is { } defaultText
                ? $"{name} = {defaultText}"
                : name);

        return $"<{string.Join(", ", parts)}>";
    }

    public static string Function(Signature signature) =>
        $"func {signature.Name.Name}({Parameters(signature)})"
        + (ReturnType(signature) is { } returnType ? $": {returnType}" : string.Empty);

    // The signature without the declaration keyword, for the detail next to a completion label.
    public static string Detail(Signature signature) =>
        $"({Parameters(signature)}): {ReturnType(signature) ?? "?"}";

    // A free function is a function declared at the top level, not a member of a type.
    public static bool IsFreeFunction(AstNode node) => node is FunctionDefinition { Parent: RootBlock };
}
