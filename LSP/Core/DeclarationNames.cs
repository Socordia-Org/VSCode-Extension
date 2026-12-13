using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.AST.Statements;

namespace Socordia.LSP.Core;

// The name a declaration introduces. Unlike Workspace.NameOf, this also covers the declarations that keep their
// name in a property, so completion can offer types and units by name.
public static class DeclarationNames
{
    public static string? Of(Declaration declaration) => declaration switch
    {
        FunctionDefinition function => function.Signature.Name.Name,
        MacroDeclaration macro => macro.Signature.Name.Name,
        TypeAliasDeclaration alias => alias.Name.Name,
        VariableStatement variable => variable.Name,
        ClassDeclaration type => type.Name,
        EnumDeclaration @enum => @enum.Name,
        UnionDeclaration union => union.Name,
        BitFieldDeclaration bitField => bitField.Name,
        UnitDeclaration unit => unit.Name,
        UnitGroupDeclaration group => group.Name,
        _ => declaration.Children.OfType<Identifier>().FirstOrDefault()?.Name
    };
}
