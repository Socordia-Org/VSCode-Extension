using Socordia.CodeAnalysis.AST;
using Socordia.Semantics;
using Socordia.Semantics.Library;
using Socordia.Semantics.Symbols;

namespace Socordia.LSP.Core;

// What fits at the caret. The kind decides which completion providers run, the container and the typed word
// describe the surrounding syntax and are used to narrow the items.
public enum CaretContextKind
{
    None,
    Root,
    Statements,
    Members,
    Value,
    Import,
    ImportScope,
    Attribute,
    TypesWithAttributeMarker,
    CallerArgumentName,
    StringSyntaxName,
    Macro,
    GenericArgument,
    SpreadSource,
    QuerySource,
    QueryClause,
    QueryCollection,
    TypePosition,
    UnitTypePosition,
    MixinReference,
    MixinTemplate,
    MixinTypeReference,
    MapperArgument,
    MemberSelectionArgument,
    NamespaceAccess,
    MemberAccess,
    StaticMemberAccess,
    FlagOperand,
    OperatorName,
    VariableName,
    IlOpcode,
    IlOperand
}

public sealed record CaretContext(
    CaretContextKind Kind,
    string TypedWord,
    int Offset,
    AstNode? Container,
    string? ExpectedSequenceElementType = null);

// The input a completion handler works on: the caret context plus the document's tree, the nodes that contain the
// caret, the project assemblies and the buffer version the caches are keyed on.
public sealed record CompletionScopeContext(
    CaretContext Caret,
    CompilationUnit Buffer,
    IReadOnlyList<AstNode> Matchings,
    string Text,
    IReadOnlyList<string> Assemblies,
    long Version = 0,
    SemanticModel? Model = null);
