using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Statements;

namespace Socordia.LSP.Core;

// Decides once per request what fits at the caret. The checks keep the order of the former handler chain, so a
// more specific context wins over the general fallback.
public static class CaretContextResolver
{
    public static CaretContext Resolve(string text, int offset, Position position, IReadOnlyList<AstNode> matchings,
        CompilationUnit? buffer, IEnumerable<string>? assemblies = null)
    {
        var word = TypedWord(text, offset);
        var container = matchings.LastOrDefault();

        // The paths of a mapper attribute are strings, so this comes before the string check.
        if (MapperCompletion.IsArgument(text, offset))
            return new(CaretContextKind.MapperArgument, word, offset, container);

        // The selection of `MemberNames` and `StagedBuilder` names members of the type, not mixins.
        if (MemberSelectionCompletion.IsArgument(text, offset))
            return new(CaretContextKind.MemberSelectionArgument, word, offset, container);

        // The member name of `$hasMemberOf` is written in a string, so this comes before the string check.
        if (MixinTypeReference.IsAt(text, offset) && !KeywordCompletion.IsInsideComment(text, offset))
            return new(CaretContextKind.MixinTypeReference, word, offset, container);

        // Inside a string or a comment nothing is being declared or named, so nothing is offered. An interpolation
        // hole is code inside the string, so completion works there like in any other expression.
        if ((KeywordCompletion.IsInsideString(text, offset) && !InterpolatedStringCompletion.IsInHole(text, offset))
            || KeywordCompletion.IsInsideComment(text, offset))
            return new(CaretContextKind.None, word, offset, container);

        // Inside an `il { ... }` block the caret is on an opcode (line start) or its operand (after the opcode).
        // Read from the text, so it also works while the block is incomplete.
        switch (IlCompletion.At(text, offset).Kind)
        {
            case IlCompletion.Position.Opcode:
                return new(CaretContextKind.IlOpcode, word, offset, container);
            case IlCompletion.Position.Operand:
                return new(CaretContextKind.IlOperand, word, offset, container);
        }

        // Inside an import declaration only module segments are offered, one level at a time.
        if (ModuleCompletion.IsImportLine(text, position))
            return new(CaretContextKind.Import, word, offset, container);

        // Inside a generic argument list only types fit. This works from the text alone, so it also runs while the
        // document still fails to parse.
        if (!MacroCompletion.IsMacroCall(text, offset)
            && !AttributeCompletion.IsAttributeName(text, offset)
            && !UnitCompletion.IsUnitTypePosition(text, offset)
            && GenericTypeCompletion.IsGenericArgumentList(text, offset))
            return new(CaretContextKind.GenericArgument, word, offset, container);

        // Inside a query the source after `in` takes sequences, and a clause keyword takes the clauses. Read from the text,
        // so it works while the query is still incomplete.
        switch (QueryCaret.At(text, offset))
        {
            case QueryCaret.Position.Source:
                return new(CaretContextKind.QuerySource, word, offset, container);
            case QueryCaret.Position.Clause:
                return new(CaretContextKind.QueryClause, word, offset, container);
            case QueryCaret.Position.Collection:
                return new(CaretContextKind.QueryCollection, word, offset, container);
        }

        // Mixin template directives, loops, transforms and selectors are not parsed until expansion. Recognizing
        // them from the text keeps completion and hover working while the mixin declaration is still incomplete.
        if (MixinTemplateCompletion.IsTemplateContext(text, offset))
            return new(CaretContextKind.MixinTemplate, word, offset, container);

        if (buffer is null)
            return new(CaretContextKind.None, word, offset, container);

        // The first argument of `#typesWithAttribute(` is the name of a marker attribute, so the attributes fit there.
        if (MacroCompletion.IsTypesWithAttributeMarker(text, offset))
            return new(CaretContextKind.TypesWithAttributeMarker, word, offset, container);

        if (MacroCompletion.IsMacroCall(text, offset))
            return new(CaretContextKind.Macro, word, offset, container);

        // Inside the string of a caller-info attribute the parameter names of its signature fit, not attribute names.
        if (CallerArgumentCompletion.IsCallerArgumentName(text, offset))
            return new(CaretContextKind.CallerArgumentName, word, offset, container);

        // Inside the string of `@StringSyntax` the syntax names fit, not attribute names.
        if (StringSyntaxCompletion.IsStringSyntaxName(text, offset))
            return new(CaretContextKind.StringSyntaxName, word, offset, container);

        if (AttributeCompletion.IsAttributeName(text, offset))
            return new(CaretContextKind.Attribute, word, offset, container);

        if (UnitCompletion.IsUnitTypePosition(text, offset))
            return new(CaretContextKind.UnitTypePosition, word, offset, container);

        // Right after the name of a type declaration the `includes` clause may start, so mixins fit there too.
        if (MixinCompletion.IsMixinReference(text, position) || MixinCompletion.HeaderKeyword(text, position) is not null)
            return new(CaretContextKind.MixinReference, word, offset, container);

        // After `Enum::Member |` the next operand is a value of that enum, so the enum's members come first.
        if (FlagOperandDetector.TryGetEnumName(text, offset, out _))
            return new(CaretContextKind.FlagOperand, word, offset, container);

        // After `:`, `->`, `as`, `of`, `|` and a comma in a type list only types fit. This works from the tokens,
        // so a broken tree does not hide a type position.
        if (TypePositionDetector.IsTypePosition(text, offset))
            return new(CaretContextKind.TypePosition, word, offset, container);

        // After `let` and an optional `mut` a new variable name is declared, so existing names are not offered.
        if (KeywordCompletion.IsVariableNamePosition(text, offset))
            return new(CaretContextKind.VariableName, word, offset, container);

        // A dotted name that names a namespace is checked before a value, so `System.` offers the namespace.
        if (assemblies is not null && NamespaceCompletion.TryGetNamespace(text, offset, assemblies, out _))
            return new(CaretContextKind.NamespaceAccess, word, offset, container);

        if (MemberCompletion.TryGetReceiver(text, offset, out _))
            return new(CaretContextKind.MemberAccess, word, offset, container);

        if (StaticMemberCompletion.TryGetTypeName(text, offset, out _))
            return new(CaretContextKind.StaticMemberAccess, word, offset, container);

        // The name of an operator function is one of the names the language overloads, not a free name.
        if (OperatorNameCompletion.IsOperatorName(text, offset))
            return new(CaretContextKind.OperatorName, word, offset, container);

        // A spread source must be a sequence whose element type matches the collection's expected element type.
        if (SpreadCompletion.TryGetContext(text, offset, buffer, out var spread))
            return new(CaretContextKind.SpreadSource, word, offset, container, spread.ExpectedElementType);

        // A caret inside an import node that the line check did not catch still only offers module segments.
        if (matchings.Any(node => node is ImportStatement))
            return new(CaretContextKind.ImportScope, word, offset, container);

        return new(PlacementKind(matchings), word, offset, container);
    }

    private static CaretContextKind PlacementKind(IReadOnlyList<AstNode> matchings)
    {
        return KeywordCompletion.PlacementOf(matchings) switch
        {
            CompletionPlacement.Root => CaretContextKind.Root,
            CompletionPlacement.Statements => CaretContextKind.Statements,
            CompletionPlacement.Members => CaretContextKind.Members,
            _ => CaretContextKind.Value
        };
    }

    // The text with the word before the caret replaced by spaces. The length stays the same, so offsets still match.
    // The editor parses while the user types, and an unfinished name can swallow the declarations after it.
    public static string WithoutTypedWord(string text, int offset)
    {
        var end = Math.Clamp(offset, 0, text.Length);
        var start = end;

        while (start > 0 && TextSearch.IsIdentifierPart(text[start - 1]))
            start--;

        return start == end ? text : text[..start] + new string(' ', end - start) + text[end..];
    }

    private static string TypedWord(string text, int offset)
    {
        var start = Math.Clamp(offset, 0, text.Length);

        while (start > 0 && TextSearch.IsIdentifierPart(text[start - 1]))
            start--;

        return text[start..Math.Clamp(offset, 0, text.Length)];
    }
}
