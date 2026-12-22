using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Socordia.LSP.Core;

// Completion inside `///` XML documentation comments: tag names after `<`, attribute names inside a tag, and
// parameter/type-parameter names or declaration names in the common attribute values.
public static class DocCommentCompletion
{
    private static readonly string[] Tags =
    [
        "summary", "param", "paramref", "returns", "remarks", "value", "example", "typeparam", "typeparamref",
        "see", "seealso", "c", "code", "para", "list", "listheader", "item", "term", "description"
    ];

    private static readonly string[] Langwords =
    [
        "true", "false", "none", "default", "self", "super", "await", "async"
    ];

    private static readonly Dictionary<string, string[]> AttributesByTag = new(StringComparer.Ordinal)
    {
        ["param"] = ["name"],
        ["paramref"] = ["name"],
        ["typeparam"] = ["name"],
        ["typeparamref"] = ["name"],
        ["see"] = ["cref", "langword", "href"],
        ["seealso"] = ["cref", "langword", "href"],
        ["list"] = ["type", "number"]
    };

    public static bool IsInDocComment(string text, int offset)
    {
        if (offset < 0 || offset > text.Length)
            return false;

        var lineStart = text.LastIndexOf('\n', Math.Max(offset - 1, 0)) + 1;
        return text[lineStart..offset].TrimStart().StartsWith("///", StringComparison.Ordinal);
    }

    public static IEnumerable<CompletionItem> GetItems(string text, int offset, CompilationUnit? buffer)
    {
        if (!IsInDocComment(text, offset))
            return [];

        var lineStart = text.LastIndexOf('\n', Math.Max(offset - 1, 0)) + 1;
        var prefix = text[lineStart..offset];

        if (TryGetValueContext(prefix, out var valueTag, out var valueAttribute, out var quoteIndex))
            return ValueItems(text, lineStart, offset, quoteIndex, valueTag, valueAttribute, buffer);

        if (TryGetAttributeContext(prefix, out var attributeTag, out var attributeStart))
            return AttributeItems(text, lineStart, offset, attributeStart, attributeTag);

        if (TryGetTagContext(prefix, out var tagStart))
            return TagItems(text, lineStart, offset, tagStart);

        if (TryGetSummaryContext(prefix, out var contentStart))
            return SummaryItems(text, lineStart, offset, contentStart);

        return [];
    }

    // True right after `///` (or its trailing whitespace), before any documentation text is written.
    private static bool TryGetSummaryContext(string prefix, out int contentStart)
    {
        var trimmed = prefix.TrimStart();
        contentStart = -1;

        if (!trimmed.StartsWith("///", StringComparison.Ordinal) || trimmed.Length > 3 &&
            !string.IsNullOrWhiteSpace(trimmed[3..]))
            return false;

        contentStart = prefix.Length - trimmed.Length + 3;
        return true;
    }

    private static IEnumerable<CompletionItem> SummaryItems(string text, int lineStart, int offset, int contentStart)
    {
        var start = lineStart + contentStart;

        yield return new CompletionItem
        {
            Label = "summary",
            Kind = CompletionItemKind.Keyword,
            Detail = "XML doc tag",
            FilterText = "summary",
            InsertTextFormat = InsertTextFormat.Snippet,
            TextEdit = (TextEditOrInsertReplaceEdit)new TextEdit
            {
                Range = RangeOf(text, start, offset),
                NewText = " <summary>$0</summary>"
            }
        };
    }

    private static IEnumerable<CompletionItem> TagItems(string text, int lineStart, int offset, int tagStart)
    {
        var start = lineStart + tagStart;

        return Tags.Select(tag => new CompletionItem
        {
            Label = tag,
            Kind = CompletionItemKind.Keyword,
            Detail = "XML doc tag",
            FilterText = tag,
            TextEdit = (TextEditOrInsertReplaceEdit)new TextEdit
            {
                Range = RangeOf(text, start, offset),
                NewText = tag + ">"
            }
        });
    }

    private static IEnumerable<CompletionItem> AttributeItems(string text, int lineStart, int offset,
        int attributeStart, string tag)
    {
        if (!AttributesByTag.TryGetValue(tag, out var attributes))
            return [];

        var start = lineStart + attributeStart;

        return attributes.Select(attribute => new CompletionItem
        {
            Label = attribute,
            Kind = CompletionItemKind.Property,
            Detail = "XML doc attribute",
            FilterText = attribute,
            TextEdit = (TextEditOrInsertReplaceEdit)new TextEdit
            {
                Range = RangeOf(text, start, offset),
                NewText = attribute + "=\""
            }
        });
    }

    private static IEnumerable<CompletionItem> ValueItems(string text, int lineStart, int offset, int quoteIndex,
        string tag, string attribute, CompilationUnit? buffer)
    {
        var start = lineStart + quoteIndex + 1;
        var values = attribute switch
        {
            "name" => NamesForTag(tag, buffer, offset),
            "cref" => DeclarationNames(buffer),
            "langword" => Langwords,
            _ => []
        };

        return values.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Select(value => new CompletionItem
        {
            Label = value,
            Kind = attribute == "langword" ? CompletionItemKind.Keyword : CompletionItemKind.Reference,
            Detail = "XML doc value",
            FilterText = value,
            TextEdit = (TextEditOrInsertReplaceEdit)new TextEdit
            {
                Range = RangeOf(text, start, offset),
                NewText = value
            }
        });
    }

    private static IEnumerable<string> NamesForTag(string tag, CompilationUnit? buffer, int offset)
    {
        var declaration = FollowingDeclaration(buffer, offset);
        if (declaration is null)
            return [];

        if (tag is "typeparam" or "typeparamref")
            return TypeParametersOf(declaration);

        return ParametersOf(declaration);
    }

    private static IEnumerable<string> ParametersOf(Declaration declaration)
    {
        if (declaration is FunctionDefinition function)
            return function.Signature.Parameters.Select(parameter => parameter.Name);

        if (declaration is ClassDeclaration type)
            return type.PrimaryParameters.Select(parameter => parameter.Name);

        return [];
    }

    private static IEnumerable<string> TypeParametersOf(Declaration declaration) => declaration switch
    {
        FunctionDefinition function => function.Signature.TypeParameters,
        ClassDeclaration type => type.TypeParameters,
        _ => []
    };

    private static IEnumerable<string> DeclarationNames(CompilationUnit? buffer)
    {
        if (buffer is null)
            return [];

        return Declarations(buffer.Declarations)
            .Select(declaration => Workspace.NameOf(declaration))
            .Where(name => !string.IsNullOrEmpty(name))
            .Select(name => name!);
    }

    private static Declaration? FollowingDeclaration(CompilationUnit? buffer, int offset)
    {
        if (buffer is null)
            return null;

        Declaration? best = null;
        foreach (var declaration in Declarations(buffer.Declarations))
        {
            if (declaration.Span is not { } span || span.Start <= offset)
                continue;

            if (best?.Span is not { } bestSpan || span.Start < bestSpan.Start)
                best = declaration;
        }

        return best;
    }

    private static IEnumerable<Declaration> Declarations(AstNode node)
    {
        foreach (var child in node.Children)
        {
            if (child is Declaration declaration)
                yield return declaration;

            foreach (var nested in Declarations(child))
                yield return nested;
        }
    }

    // True when the caret is in `<tag ` / `<tag attr` (but not inside a quoted value).
    private static bool TryGetAttributeContext(string prefix, out string tag, out int attributeStart)
    {
        tag = string.Empty;
        attributeStart = -1;

        var lt = prefix.LastIndexOf('<');
        if (lt < 0)
            return false;

        var segment = prefix[(lt + 1)..];
        if (segment.Length == 0 || segment.Contains('>') || segment.StartsWith('/'))
            return false;

        var tagEnd = 0;
        while (tagEnd < segment.Length && IsTagChar(segment[tagEnd]))
            tagEnd++;

        if (tagEnd == 0)
            return false;

        tag = segment[..tagEnd];
        if (tagEnd >= segment.Length || !char.IsWhiteSpace(segment[tagEnd]))
            return false;

        var rest = segment[tagEnd..];
        var lastWordStart = segment.Length;
        while (lastWordStart > tagEnd && IsAttributeChar(segment[lastWordStart - 1]))
            lastWordStart--;

        var beforeWord = segment[..lastWordStart].TrimEnd();
        if (beforeWord.EndsWith('=') || beforeWord.Length < tagEnd)
            return false;

        attributeStart = lt + 1 + lastWordStart;
        return true;
    }

    // True when the caret is in an attribute value such as `<param name="` or `<see cref="Na`.
    private static bool TryGetValueContext(string prefix, out string tag, out string attribute, out int quoteIndex)
    {
        tag = string.Empty;
        attribute = string.Empty;
        quoteIndex = -1;

        for (var i = prefix.Length - 1; i >= 0; i--)
        {
            if (prefix[i] is '"' or '\'')
            {
                quoteIndex = i;
                break;
            }
        }

        if (quoteIndex < 0)
            return false;

        var beforeQuote = prefix[..quoteIndex].TrimEnd();
        if (!beforeQuote.EndsWith('='))
            return false;

        var beforeEq = beforeQuote[..^1].TrimEnd();
        var attributeStart = beforeEq.Length;
        while (attributeStart > 0 && IsAttributeChar(beforeEq[attributeStart - 1]))
            attributeStart--;

        if (attributeStart == beforeEq.Length)
            return false;

        attribute = beforeEq[attributeStart..];
        var beforeAttribute = beforeEq[..attributeStart].TrimEnd();
        var lt = beforeAttribute.LastIndexOf('<');
        if (lt < 0)
            return false;

        var tagText = beforeAttribute[(lt + 1)..];
        var tagEnd = 0;
        while (tagEnd < tagText.Length && IsTagChar(tagText[tagEnd]))
            tagEnd++;

        if (tagEnd == 0 || tagText[tagEnd..].Trim().Length > 0)
            return false;

        tag = tagText[..tagEnd];
        return true;
    }

    // True when the caret is in `<` or `</` followed only by a partial tag name.
    private static bool TryGetTagContext(string prefix, out int tagStart)
    {
        tagStart = -1;
        var lt = prefix.LastIndexOf('<');
        if (lt < 0)
            return false;

        var segment = prefix[(lt + 1)..];
        if (segment.Contains('>'))
            return false;

        var closing = segment.StartsWith('/');
        if (closing)
            segment = segment[1..];

        if (!segment.All(IsTagChar))
            return false;

        tagStart = lt + 1 + (closing ? 1 : 0);
        return true;
    }

    private static bool IsTagChar(char c) => char.IsLetterOrDigit(c) || c is '_' or '.' or '-';
    private static bool IsAttributeChar(char c) => char.IsLetterOrDigit(c) || c is '_' or ':' or '-';

    private static Range RangeOf(string text, int start, int end)
    {
        var (startLine, startCharacter) = PositionOf(text, start);
        var (endLine, endCharacter) = PositionOf(text, end);
        return new Range(startLine, startCharacter, endLine, endCharacter);
    }

    private static (int Line, int Character) PositionOf(string text, int offset)
    {
        var limit = Math.Clamp(offset, 0, text.Length);
        var line = 0;
        var lineStart = 0;

        for (var i = 0; i < limit; i++)
        {
            if (text[i] == '\n')
            {
                line++;
                lineStart = i + 1;
            }
        }

        return (line, limit - lineStart);
    }
}
