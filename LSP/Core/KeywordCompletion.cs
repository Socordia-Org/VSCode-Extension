using System.Text.RegularExpressions;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;

namespace Socordia.LSP.Core;

// Keywords only fit where a declaration or statement starts, so the caret decides whether they are offered at all.
// The enclosing node decides which set fits: declarations at the top level, statements in a body, members in a type.
public static partial class KeywordCompletion
{
    private static readonly string[] RootKeywords =
    [
        "module", "import", "using", "unit_group", "unit", "rules", "macro", "mixin", "func", "class", "struct",
        "interface", "enum", "union", "type", "bitfield", "delegate", "implement",
        "const", "global", "public", "internal", "abstract", "sealed", "static", "async"
    ];

    private static readonly string[] StatementKeywords =
    [
        "let", "await", "if", "else", "while", "do", "for", "return", "break", "continue", "throw", "try", "catch",
        "finally", "match", "when", "switch", "case", "default", "true", "false", "none", "sizeof", "typeof", "yield",
        "self", "super"
    ];

    private static readonly string[] MemberKeywords =
    [
        "func", "let", "prop", "constructor", "destructor", "finalizer", "operator", "get", "set", "init",
        "public", "private", "protected", "internal", "static", "abstract", "override", "const", "async"
    ];

    // Modifiers may already be typed before the caret, as in `public func`.
    private static readonly HashSet<string> PrefixWords = new(StringComparer.Ordinal)
    {
        "public", "private", "protected", "internal", "static", "abstract", "sealed", "override", "extern", "operator",
        "global", "const", "async"
    };

    [GeneratedRegex(@"^(\s*@\w+(\([^)]*\))?)+")]
    private static partial Regex AnnotationPrefix();

    [GeneratedRegex(@"^catch\s*\([^)]*\)$")]
    private static partial Regex CatchSignature();

    [GeneratedRegex(@"^\s*let\s+(?:mut\s+)?\w*$")]
    private static partial Regex VariableNamePrefix();

    public static IEnumerable<CompletionItem> ItemsFor(IReadOnlyList<AstNode> matchings, string text, int offset,
        string? sortText = null)
    {
        if (IsInsideString(text, offset) || IsInsideComment(text, offset))
            return [];

        var prefix = StatementPrefix(text, offset).Trim();
        var word = TypedWord(text, offset);
        var before = word.Length == 0 ? prefix : prefix[..^word.Length].TrimEnd();

        // `let` is followed by `mut` before the variable name, and nothing else fits between them.
        if (before == "let")
            return [Keyword("mut", sortText)];

        // A `catch` signature continues with an optional `when` filter.
        if (CatchSignature().IsMatch(before))
            return [Keyword("when", sortText)];

        // `for await` and `await for` name an asynchronous loop, so the other keyword is offered in an async body.
        if (before == "for" && IsInAsyncBody(matchings))
            return [Keyword("await", sortText)];

        if (before == "await" && IsInAsyncBody(matchings))
            return [Keyword("for", sortText)];

        // A `using` alias continues with `as` before the aliased type.
        if (IsUsingAliasContinuation(before))
            return [Keyword("as", sortText)];

        if (!IsDeclarationStart(AnnotationPrefix().Replace(before, string.Empty).Trim()))
            return [];

        return KeywordsOf(PlacementOf(matchings)).Select(keyword => Keyword(keyword, sortText));
    }

    // After `let` (and an optional `mut`) a new variable name is declared; existing names do not fit there.
    public static bool IsVariableNamePosition(string text, int offset) =>
        VariableNamePrefix().IsMatch(StatementPrefix(text, offset));

    // The context the keyword and snippet lists share: only declarations, statements and members offer them, and a
    // position after `let` or inside a `using` alias offers neither.
    internal static bool TryGetSnippetContext(IReadOnlyList<AstNode> matchings, string text, int offset,
        out CompletionPlacement placement)
    {
        placement = CompletionPlacement.None;

        if (IsInsideString(text, offset) || IsInsideComment(text, offset))
            return false;

        var prefix = StatementPrefix(text, offset).Trim();
        var word = TypedWord(text, offset);
        var before = word.Length == 0 ? prefix : prefix[..^word.Length].TrimEnd();

        if (before == "let" || IsUsingAliasContinuation(before))
            return false;

        if (!IsDeclarationStart(AnnotationPrefix().Replace(before, string.Empty).Trim()))
            return false;

        placement = PlacementOf(matchings);
        return placement != CompletionPlacement.None;
    }

    // The innermost enclosing function decides whether an async loop fits, so a nested non-async function does not
    // inherit the async context of its outer function.
    private static bool IsInAsyncBody(IReadOnlyList<AstNode> matchings)
    {
        for (var i = matchings.Count - 1; i >= 0; i--)
        {
            if (matchings[i] is FunctionDefinition function)
                return function.HasModifier(Modifier.Async);
        }

        return false;
    }

    private static bool IsUsingAliasContinuation(string before) =>
        before.StartsWith("using ", StringComparison.Ordinal) && !before.Contains('=') &&
        before.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length == 2;

    private static CompletionItem Keyword(string keyword, string? sortText = null) => new()
    {
        Label = keyword,
        Kind = CompletionItemKind.Keyword,
        SortText = sortText
    };

    private static IEnumerable<string> KeywordsOf(CompletionPlacement placement) => placement switch
    {
        CompletionPlacement.Root => RootKeywords,
        CompletionPlacement.Statements => StatementKeywords,
        CompletionPlacement.Members => MemberKeywords,
        _ => []
    };

    // The innermost enclosing declaration decides the keyword set. The root block has no span, so no match means root.
    internal static CompletionPlacement PlacementOf(IReadOnlyList<AstNode> matchings)
    {
        for (var i = matchings.Count - 1; i >= 0; i--)
        {
            switch (matchings[i])
            {
                case EnumDeclaration:
                case UnitDeclaration:
                case UnitGroupDeclaration:
                    return CompletionPlacement.None;

                case ClassDeclaration:
                case ImplementationDeclaration:
                case MixinDeclaration:
                    return CompletionPlacement.Members;

                case FunctionDefinition:
                case MacroDeclaration:
                    return CompletionPlacement.Statements;
            }
        }

        return CompletionPlacement.Root;
    }

    private static bool IsDeclarationStart(string before)
    {
        if (before.Length == 0)
            return true;

        return before
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .All(word => PrefixWords.Contains(word));
    }

    // The text of the current statement or declaration, from the last separator to the caret.
    private static string StatementPrefix(string text, int offset)
    {
        var start = offset;

        while (start > 0 && text[start - 1] is not (';' or '{' or '}' or '\n'))
            start--;

        return text[start..offset];
    }

    // The word being typed right before the caret, which completion replaces.
    private static string TypedWord(string text, int offset)
    {
        var start = offset;

        while (start > 0 && IsIdentifierChar(text[start - 1]))
            start--;

        return text[start..offset];
    }

    private static bool IsIdentifierChar(char c) => char.IsLetterOrDigit(c) || c == '_';

    public static bool IsInsideString(string text, int offset)
    {
        var lineStart = text.LastIndexOf('\n', Math.Max(offset - 1, 0)) + 1;
        var quote = '\0';

        for (var i = lineStart; i < offset; i++)
        {
            var c = text[i];

            if (quote != '\0')
            {
                if (c == '\\')
                {
                    i++;
                }
                else if (c == quote)
                {
                    quote = '\0';
                }

                continue;
            }

            if (c is '"' or '\'')
                quote = c;
        }

        return quote != '\0';
    }

    public static bool IsInsideComment(string text, int offset)
    {
        var before = text[..offset];

        var blockOpen = before.LastIndexOf("/*", StringComparison.Ordinal);
        var blockClose = before.LastIndexOf("*/", StringComparison.Ordinal);

        if (blockOpen > blockClose)
            return true;

        var lineStart = text.LastIndexOf('\n', Math.Max(offset - 1, 0)) + 1;
        var line = text[lineStart..offset];

        return line.Contains("//", StringComparison.Ordinal);
    }
}
