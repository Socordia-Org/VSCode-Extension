using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.AST.TypeNames;

namespace Socordia.LSP.Core;

// A name bound by a parameter pattern such as `(x, y): (i32, i32)` has no declaration of its own, so its hover is read
// from the pattern of the function around the caret.
internal static class ParameterPatternHover
{
    public static string? Of(AstNode root, int offset, string name, AstNode? resolved)
    {
        var function = root.ThisAndDescendents.OfType<FunctionDefinition>()
            .LastOrDefault(node => node.Span is { } span && offset >= span.Start && offset <= span.End);

        // A declaration inside the function, such as a local of the same name, wins over the parameter.
        if (function is null || resolved is not null && PatternScopes.IsWithin(function, resolved))
            return null;

        foreach (var parameter in function.Signature.Parameters)
        {
            if (parameter.PatternTree is not { } tree || !parameter.PatternNames.Contains(name))
                continue;

            var type = TypeOf(tree, parameter.Type, name);
            var label = type is null ? name : $"{name}: {type}";

            return $"```scs\n(pattern variable) {label}\n```";
        }

        return null;
    }

    // The tuple element at the position of the name, or null when the type is no tuple and its parts are unknown here.
    private static TypeName? TypeOf(PatternNode node, TypeName type, string name)
    {
        if (type is not TupleTypeName tuple)
            return null;

        foreach (var (part, element) in node.Parts.Zip(tuple.Elements))
        {
            if (part.Name == name)
                return element;

            if (!part.IsLeaf && TypeOf(part, element, name) is { } nested)
                return nested;
        }

        return null;
    }
}