using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;

namespace Socordia.LSP.Core;

// Offers attribute types after `@`. The declaration the annotation belongs to decides which AttributeUsage targets
// fit: a method needs AttributeTargets.Method, a parameter AttributeTargets.Parameter, and so on.
public static class AttributeCompletion
{
    private static readonly HashSet<string> Modifiers = new(StringComparer.Ordinal)
    {
        "public", "private", "protected", "internal", "static", "abstract", "sealed", "virtual", "override", "extern",
        "const", "global", "operator"
    };

    public static bool IsAttributeName(string text, int offset)
    {
        if (offset <= 0 || offset > text.Length)
            return false;

        var start = offset;
        while (start > 0 && (TextSearch.IsIdentifierPart(text[start - 1]) || text[start - 1] == '.'))
            start--;

        return start > 0 && text[start - 1] == '@';
    }

    public static IEnumerable<CompletionItem> GetItems(string text, int offset, IReadOnlyList<AstNode> matchings,
        CompilationUnit current, IEnumerable<CompilationUnit> units, IEnumerable<string> assemblies)
    {
        var target = TargetAt(text, offset, matchings);
        return AttributeCatalog.GetItems(current, units, assemblies, target);
    }

    // The target of the declaration that follows the annotation run, or null when it cannot be determined, in which
    // case every visible attribute is offered instead of hiding possibly valid ones.
    public static AttributeTargets? TargetAt(string text, int offset, IReadOnlyList<AstNode> matchings)
    {
        var at = AnnotationStart(text, offset);
        if (at < 0)
            return null;

        var (word, wordStart) = NextDeclarationToken(text, at);

        if (IsParameter(text, at, word, wordStart, matchings))
            return AttributeTargets.Parameter;

        return word switch
        {
            "class" => AttributeTargets.Class,
            "struct" => AttributeTargets.Struct,
            "interface" => AttributeTargets.Interface,
            "enum" => AttributeTargets.Enum,
            "delegate" => AttributeTargets.Delegate,
            "union" or "type" or "bitfield" or "unit" or "unit_group" or "implement" or "rules" =>
                AttributeTargets.Class,
            "func" or "macro" or "destructor" or "finalizer" => AttributeTargets.Method,
            "constructor" => AttributeTargets.Constructor,
            "prop" => AttributeTargets.Property,
            "let" or "const" or "global" => AttributeTargets.Field,
            _ => EnclosingTarget(matchings)
        };
    }

    // An annotation in a parameter list belongs to the parameter, which follows the annotation as `name: type` or
    // `out name: type`.
    private static bool IsParameter(string text, int at, string? word, int wordStart,
        IReadOnlyList<AstNode> matchings)
    {
        if (word is null || !matchings.Any(node => node is FunctionDefinition or MacroDeclaration or DelegateDeclaration))
            return false;

        var before = LastNonSpace(text, at);
        if (before >= 0 && text[before] is '(' or ',')
            return true;

        var index = wordStart + word.Length;
        if (word == "out")
        {
            (word, wordStart) = ReadWord(text, SkipTrivia(text, index));
            if (word is null)
                return false;

            index = wordStart + word.Length;
        }

        index = SkipTrivia(text, index);
        return index < text.Length && text[index] == ':';
    }

    private static AttributeTargets? EnclosingTarget(IReadOnlyList<AstNode> matchings)
    {
        // An annotation before an enum member has no declaration keyword; the member is a field on the enum type.
        if (matchings.Any(node => node is EnumDeclaration))
            return AttributeTargets.Field;

        return null;
    }

    // The `@` that starts the annotation the cursor is in.
    private static int AnnotationStart(string text, int offset)
    {
        var index = Math.Clamp(offset, 0, text.Length);

        while (index > 0)
        {
            index--;

            if (text[index] == '@')
                return index;

            if (text[index] is '\n' or ';')
                return -1;
        }

        return -1;
    }

    // Skips the annotation run (including arguments and stacked annotations) and returns the declaration keyword,
    // ignoring modifiers such as `public` or `static`.
    private static (string? Word, int Start) NextDeclarationToken(string text, int at)
    {
        var index = at;

        while (true)
        {
            index = SkipTrivia(text, index);

            if (index >= text.Length)
                return (null, index);

            if (text[index] == '@')
            {
                index = SkipAnnotation(text, index);
                continue;
            }

            break;
        }

        while (true)
        {
            var (word, start) = ReadWord(text, index);
            if (word is null)
                return (null, index);

            if (!Modifiers.Contains(word))
                return (word, start);

            index = SkipTrivia(text, start + word.Length);
        }
    }

    private static int SkipAnnotation(string text, int index)
    {
        index++; // the @

        while (index < text.Length && (TextSearch.IsIdentifierPart(text[index]) || text[index] == '.'))
            index++;

        index = SkipTrivia(text, index);
        if (index >= text.Length || text[index] != '(')
            return index;

        var depth = 0;
        while (index < text.Length)
        {
            var c = text[index];

            if (c == '"' || c == '\'')
            {
                index = SkipString(text, index, c);
                continue;
            }

            if (c == '/' && index + 1 < text.Length && text[index + 1] == '/')
            {
                index = SkipLineComment(text, index);
                continue;
            }

            if (c == '/' && index + 1 < text.Length && text[index + 1] == '*')
            {
                index = SkipBlockComment(text, index);
                continue;
            }

            if (c == '(')
                depth++;
            else if (c == ')')
            {
                depth--;
                if (depth == 0)
                    return index + 1;
            }

            index++;
        }

        return index;
    }

    private static int SkipTrivia(string text, int index)
    {
        while (index < text.Length)
        {
            if (char.IsWhiteSpace(text[index]))
            {
                index++;
                continue;
            }

            if (text[index] == '/' && index + 1 < text.Length && text[index + 1] == '/')
            {
                index = SkipLineComment(text, index);
                continue;
            }

            if (text[index] == '/' && index + 1 < text.Length && text[index + 1] == '*')
            {
                index = SkipBlockComment(text, index);
                continue;
            }

            break;
        }

        return index;
    }

    private static int SkipLineComment(string text, int index)
    {
        while (index < text.Length && text[index] != '\n')
            index++;

        return index;
    }

    private static int SkipBlockComment(string text, int index)
    {
        index += 2;
        while (index + 1 < text.Length)
        {
            if (text[index] == '*' && text[index + 1] == '/')
                return index + 2;

            index++;
        }

        return text.Length;
    }

    private static int SkipString(string text, int index, char quote)
    {
        index++;
        while (index < text.Length)
        {
            if (text[index] == '\\')
            {
                index += 2;
                continue;
            }

            if (text[index] == quote)
                return index + 1;

            index++;
        }

        return text.Length;
    }

    private static (string? Word, int Start) ReadWord(string text, int index)
    {
        index = SkipTrivia(text, index);
        var start = index;

        while (index < text.Length && TextSearch.IsIdentifierPart(text[index]))
            index++;

        return index == start ? (null, start) : (text[start..index], start);
    }

    private static int LastNonSpace(string text, int index)
    {
        index--;
        while (index >= 0 && char.IsWhiteSpace(text[index]))
            index--;

        return index;
    }
}
