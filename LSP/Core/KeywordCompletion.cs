using System.Text.RegularExpressions;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;

namespace Socordia.LSP.Core;

// Keywords only fit where a declaration or statement starts, so the caret decides whether they are offered at all.
// The enclosing node decides which set fits: declarations at the top level, statements in a body, members in a type.
public static partial class KeywordCompletion
{
    private enum Container
    {
        Root,
        Statements,
        Members,
        None
    }

    private static readonly string[] RootKeywords =
    [
        "module", "import", "using", "unit_group", "unit", "rules", "macro", "func", "class", "struct",
        "interface", "enum", "union", "type", "bitfield", "delegate", "implement",
        "const", "global", "public", "private", "protected", "internal", "abstract", "static", "extern", "override"
    ];

    private static readonly string[] StatementKeywords =
    [
        "let", "if", "else", "while", "do", "for", "return", "break", "continue", "throw", "try", "catch",
        "finally", "match", "when", "switch", "case", "default", "true", "false", "none", "sizeof", "typeof"
    ];

    private static readonly string[] MemberKeywords =
    [
        "func", "let", "prop", "constructor", "destructor", "finalizer", "operator", "get", "set", "init",
        "public", "private", "protected", "internal", "static", "abstract", "override", "extern", "const"
    ];

    // Modifiers may already be typed before the caret, as in `public func`.
    private static readonly HashSet<string> PrefixWords = new(StringComparer.Ordinal)
    {
        "public", "private", "protected", "internal", "static", "abstract", "override", "extern", "operator",
        "global", "const"
    };

    [GeneratedRegex(@"^(\s*@\w+(\([^)]*\))?)+")]
    private static partial Regex AnnotationPrefix();

    public static IEnumerable<CompletionItem> ItemsFor(IReadOnlyList<AstNode> matchings, string text, int offset)
    {
        if (IsInsideString(text, offset) || IsInsideComment(text, offset))
            return [];

        var prefix = StatementPrefix(text, offset).Trim();
        var word = TypedWord(text, offset);
        var before = word.Length == 0 ? prefix : prefix[..^word.Length].TrimEnd();

        // `let` is followed by `mut` before the variable name, and nothing else fits between them.
        if (before == "let")
            return [Keyword("mut")];

        // A `using` alias continues with `as` before the aliased type.
        if (before.StartsWith("using ", StringComparison.Ordinal) && !before.Contains('=') &&
            before.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length == 2)
            return [Keyword("as")];

        if (!IsDeclarationStart(AnnotationPrefix().Replace(before, string.Empty).Trim()))
            return [];

        return KeywordsOf(ContainerOf(matchings)).Select(Keyword);
    }

    private static CompletionItem Keyword(string keyword) => new()
    {
        Label = keyword,
        Kind = CompletionItemKind.Keyword
    };

    private static IEnumerable<string> KeywordsOf(Container container) => container switch
    {
        Container.Root => RootKeywords,
        Container.Statements => StatementKeywords,
        Container.Members => MemberKeywords,
        _ => []
    };

    // The innermost enclosing declaration decides the keyword set. The root block has no span, so no match means root.
    private static Container ContainerOf(IReadOnlyList<AstNode> matchings)
    {
        for (var i = matchings.Count - 1; i >= 0; i--)
        {
            switch (matchings[i])
            {
                case EnumDeclaration:
                case UnitDeclaration:
                case UnitGroupDeclaration:
                    return Container.None;

                case ClassDeclaration:
                case ImplementationDeclaration:
                    return Container.Members;

                case FunctionDefinition:
                case MacroDeclaration:
                    return Container.Statements;
            }
        }

        return Container.Root;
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
