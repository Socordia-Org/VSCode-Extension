using Socordia.CodeAnalysis.AST.TypeNames;

namespace Socordia.LSP.Core;

// The simple declaration name a type reference points at, dropping qualifiers and generic arguments.
public static class TypeNameNames
{
    public static string? SimpleName(TypeName? typeName) => typeName switch
    {
        QualifiedTypeName qualified => SimpleName(qualified.Type),
        GenericTypeName generic => generic.Name,
        SimpleTypeName simple => simple.Name,
        _ => null
    };
}
