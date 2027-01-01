using System.Text.RegularExpressions;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Socordia.LSP.Core;

internal sealed record MixinTemplateHover(string Documentation, int Start, int End);

// Mixin templates are parsed only after expansion, so the editor works from the text itself.
// This keeps completion and hover alive while the template is incomplete.
internal static class MixinTemplateCompletion
{
    private sealed record TemplateContext(IReadOnlyList<MixinTemplateEntry> Entries, int Start, int End);

    private sealed class ScanResult
    {
        public bool InHeader;
        public bool InMixinBody;
        public bool AtMixinBodyLevel;
        public bool InLiteralOrComment;
        public int HeaderStart = -1;
        public int BodyStart = -1;
    }

    private static readonly Regex ParameterizedQuoteStart = new(@"\G\$quote\s*\(", RegexOptions.Compiled);

    private static readonly Regex ExpressionHead = new(
        @"\$(?:(?:else\s+)?if\s|for\s+\$?\w+\s+in\s|(?:let|const|set)\s+\$?\w+\s*=)", RegexOptions.Compiled);

    public static bool IsTemplateContext(string text, int offset) =>
        Resolve(text, Math.Clamp(offset, 0, text.Length)) is not null;

    public static IReadOnlyList<CompletionItem> GetItems(string text, int offset)
    {
        var context = Resolve(text, offset);
        if (context is null)
            return [];

        var range = RangeOf(text, context.Start, context.End);
        var items = new List<CompletionItem>(context.Entries.Count);

        foreach (var entry in context.Entries)
        {
            var newText = entry.InsertText ?? entry.Label;
            items.Add(new CompletionItem
            {
                Label = entry.Label,
                Kind = entry.Kind,
                Detail = entry.Detail,
                FilterText = entry.FilterText ?? entry.Label,
                SortText = entry.Label,
                Documentation = new StringOrMarkupContent(new MarkupContent
                {
                    Kind = MarkupKind.Markdown,
                    Value = entry.Documentation
                }),
                TextEdit = new TextEdit { Range = range, NewText = newText }
            });
        }

        return items;
    }

    public static MixinTemplateHover? DocumentationAt(string text, int offset)
    {
        offset = Math.Clamp(offset, 0, text.Length);
        var scan = Scan(text, offset);
        if (scan.InLiteralOrComment || !scan.InMixinBody)
            return null;

        if (TryDollarTokenAt(text, offset, out var dollarLabel, out var dollarStart, out var dollarEnd)
            && (IsInScriptMember(text, scan, offset) && MixinTemplateCatalog.ScriptDollar(dollarLabel) is { } scripted
                ? scripted
                : MixinTemplateCatalog.Dollar(dollarLabel)) is { } dollar)
        {
            return new MixinTemplateHover(dollar.Documentation, dollarStart, dollarEnd);
        }

        if (TryTransformTokenAt(text, offset, out var transformName, out var transformStart, out var transformEnd)
            && MixinTemplateCatalog.Transform(transformName) is { } transform)
        {
            return new MixinTemplateHover(transform.Documentation, transformStart, transformEnd);
        }

        if (TryRuleSelectorAt(text, offset, out var selectorText, out var selectorStart, out var selectorEnd)
            && MixinTemplateCatalog.Selector(selectorText) is { } selector)
        {
            return new MixinTemplateHover(selector.Documentation, selectorStart, selectorEnd);
        }

        if (TryLoopOptionAt(text, offset, out var optionName, out var optionStart, out var optionEnd)
            && MixinTemplateCatalog.Option(optionName) is { } option)
        {
            return new MixinTemplateHover(option.Documentation, optionStart, optionEnd);
        }

        return null;
    }

    private static TemplateContext? Resolve(string text, int rawOffset)
    {
        var offset = Math.Clamp(rawOffset, 0, text.Length);
        var scan = Scan(text, offset);
        if (scan.InLiteralOrComment)
            return null;

        if (scan.InHeader)
            return ResolveHeader(text, offset);

        if (!scan.InMixinBody)
            return null;

        var isScript = IsInScriptMember(text, scan, offset);

        return ResolveTransform(text, offset)
            ?? ResolveDollar(text, offset, isScript)
            ?? (isScript ? ResolveScriptExpression(text, scan.BodyStart, offset) : null)
            ?? ResolveRuleSelector(text, offset)
            ?? ResolveLoopOption(text, offset)
            ?? ResolveBodyRequires(text, scan, offset);
    }

    private static TemplateContext? ResolveHeader(string text, int offset)
    {
        var headerStart = FindMixinHeaderStart(text, offset);
        if (headerStart < 0)
            return null;

        var clause = ActiveHeaderClause(text, headerStart, offset);
        if (clause is null)
            return null;

        var (word, wordEnd) = clause.Value;
        if (wordEnd >= offset || wordEnd >= text.Length || !char.IsWhiteSpace(text[wordEnd]))
            return null;

        if (word is "for")
            return ResolveTargetKinds(text, wordEnd, offset);

        if (word is "requires")
            return RequirementContext(text, wordEnd, offset);

        return null;
    }

    private static int FindMixinHeaderStart(string text, int offset)
    {
        var scan = Scan(text, offset);
        return scan.HeaderStart;
    }

    private static TemplateContext? ResolveBodyRequires(string text, ScanResult scan, int offset)
    {
        if (!scan.AtMixinBodyLevel || scan.BodyStart < 0)
            return null;

        var boundary = scan.BodyStart - 1;
        var i = scan.BodyStart;
        while (i < offset)
        {
            if (TrySkipLiteralOrComment(text, i, out var end, out _))
            {
                if (end >= offset)
                    return null;
                i = end;
                continue;
            }

            if (text[i] is ';' or '{' or '}')
                boundary = i;
            i++;
        }

        var statementStart = boundary + 1;
        var prefix = text[statementStart..offset];
        var leading = prefix.Length - prefix.TrimStart().Length;
        var trimmed = prefix.TrimStart();
        const string keyword = "requires";
        if (!trimmed.StartsWith(keyword, StringComparison.Ordinal))
            return null;

        var rest = trimmed[keyword.Length..];
        if (rest.Length == 0 || !char.IsWhiteSpace(rest[0]))
            return null;

        return RequirementContext(text, statementStart + leading + keyword.Length, offset);
    }

    private static TemplateContext? RequirementContext(string text, int segmentStart, int offset)
    {
        var itemStart = FindLastTopLevelComma(text, segmentStart, offset, trackAngles: true) + 1;
        if (itemStart < segmentStart)
            itemStart = segmentStart;

        var raw = text[itemStart..offset];
        var leading = raw.Length - raw.TrimStart().Length;
        var trimmed = raw.TrimStart();
        if (trimmed.Length > 0)
        {
            if (!trimmed.All(TextSearch.IsIdentifierPart))
                return null;
            if (!MixinTemplateCatalog.RequirementKeywords.Any(entry => entry.Label.StartsWith(trimmed, StringComparison.Ordinal)))
                return null;
        }

        var start = itemStart + leading;
        var end = ScanForwardIdent(text, offset);
        return new TemplateContext(MixinTemplateCatalog.RequirementKeywords, start, end);
    }

    private static TemplateContext? ResolveTargetKinds(string text, int clauseStart, int offset)
    {
        var itemStart = FindLastTopLevelComma(text, clauseStart, offset, trackAngles: false) + 1;
        if (itemStart < clauseStart)
            itemStart = clauseStart;

        var raw = text[itemStart..offset];
        var leading = raw.Length - raw.TrimStart().Length;
        var trimmed = raw.TrimStart();
        if (trimmed.Length > 0)
        {
            if (!trimmed.All(TextSearch.IsIdentifierPart))
                return null;
            if (!MixinTemplateCatalog.TargetKinds.Any(entry => entry.Label.StartsWith(trimmed, StringComparison.Ordinal)))
                return null;
        }

        var start = itemStart + leading;
        var end = ScanForwardIdent(text, offset);
        return new TemplateContext(MixinTemplateCatalog.TargetKinds, start, end);
    }

    private static TemplateContext? ResolveDollar(string text, int offset, bool isScript)
    {
        var wordStart = offset;
        while (wordStart > 0 && TextSearch.IsIdentifierPart(text[wordStart - 1]))
            wordStart--;

        if (wordStart == 0 || text[wordStart - 1] != '$')
            return null;

        var start = wordStart - 1;
        if (start > 0 && (TextSearch.IsIdentifierPart(text[start - 1]) || text[start - 1] == '$'))
            return null;

        var end = ScanForwardIdent(text, offset);
        return new TemplateContext(
            isScript ? MixinTemplateCatalog.ScriptDollarItems : MixinTemplateCatalog.DollarItems, start, end);
    }

    // The compiler runs a member as a script when the mixin declares a parameterized quote and the member is such a
    // quote or splices one.
    private static bool IsInScriptMember(string text, ScanResult scan, int offset)
    {
        if (scan.BodyStart < 0)
            return false;

        var depth = 0;
        var memberStart = scan.BodyStart;
        var hasQuote = false;
        var splices = false;
        bool? caretMember = null;
        var i = scan.BodyStart;

        while (i < text.Length && depth >= 0)
        {
            if (TrySkipLiteralOrComment(text, i, out var end, out _))
            {
                i = end;
                continue;
            }

            var c = text[i];
            if (c == '$' && ParameterizedQuoteStart.Match(text, i).Success)
                hasQuote = splices = true;
            else if (c == '$' && string.CompareOrdinal(text, i, "$splice(", 0, "$splice(".Length) == 0)
                splices = true;
            else if (c is '{' or '(' or '[')
                depth++;
            else if (c is '}' or ')' or ']')
                depth--;

            i++;

            if (depth < 0 || depth == 0 && c is '}' or ';')
            {
                if (offset > memberStart && offset < i)
                    caretMember = splices;
                memberStart = i;
                splices = false;
            }
        }

        return hasQuote && (caretMember ?? (offset >= memberStart && splices));
    }

    // Function names fit in the condition of `$if`, the list of `$for`, the value of `$let` and `$set` and in the
    // arguments of `$(…)`, `$splice(…)` and other `$` calls.
    private static TemplateContext? ResolveScriptExpression(string text, int bodyStart, int offset)
    {
        var wordStart = offset;
        while (wordStart > 0 && TextSearch.IsIdentifierPart(text[wordStart - 1]))
            wordStart--;

        if (wordStart > 0 && text[wordStart - 1] is '$' or '.' or '|')
            return null;

        var typed = text[wordStart..offset];
        if (typed.Length > 0 && !MixinTemplateCatalog.ScriptFunctions.Any(entry =>
                entry.Label.StartsWith(typed, StringComparison.OrdinalIgnoreCase)))
            return null;

        var open = new Stack<(char Bracket, int Position)>();
        var statementStart = bodyStart;
        var i = bodyStart;
        while (i < offset)
        {
            if (TrySkipLiteralOrComment(text, i, out var end, out _))
            {
                i = end;
                continue;
            }

            var c = text[i];
            if (c is '(' or '[' or '{')
                open.Push((c, i));
            else if (c is ')' or ']' or '}' && open.Count > 0)
                open.Pop();

            if (c is '{' or '}' || c == ';' && (open.Count == 0 || open.Peek().Bracket == '{'))
                statementStart = i + 1;

            i++;
        }

        var inCall = false;
        foreach (var (bracket, position) in open)
        {
            if (bracket == '{')
                break;

            if (bracket != '(')
                continue;

            var token = TokenBeforeParen(text, position);
            if (token == "$quote")
                return null;

            inCall |= token?.StartsWith('$') == true || position > 0 && text[position - 1] == '$';
        }

        if (!inCall && !ExpressionHead.IsMatch(text[statementStart..wordStart]))
            return null;

        return new TemplateContext(MixinTemplateCatalog.ScriptFunctions, wordStart, ScanForwardIdent(text, offset));
    }

    private static TemplateContext? ResolveTransform(string text, int offset)
    {
        var wordStart = offset;
        while (wordStart > 0 && TextSearch.IsIdentifierPart(text[wordStart - 1]))
            wordStart--;

        var before = wordStart - 1;
        while (before >= 0 && char.IsWhiteSpace(text[before]))
            before--;

        if (before < 0 || text[before] != '|')
            return null;

        if (!LooksLikeDollarReceiver(text, before - 1))
            return null;

        var end = ScanForwardIdent(text, offset);
        return new TemplateContext(MixinTemplateCatalog.Transforms, wordStart, end);
    }

    private static bool LooksLikeDollarReceiver(string text, int index)
    {
        while (index >= 0)
        {
            while (index >= 0 && char.IsWhiteSpace(text[index]))
                index--;

            if (index < 0)
                return false;

            if (text[index] == ')')
            {
                var depth = 1;
                var i = index - 1;
                while (i >= 0 && depth > 0)
                {
                    if (TrySkipLiteralOrCommentBackward(text, i, out var start))
                    {
                        i = start - 1;
                        continue;
                    }

                    if (text[i] == ')')
                        depth++;
                    else if (text[i] == '(')
                        depth--;
                    i--;
                }

                if (depth != 0)
                    return false;
                index = i;
                continue;
            }

            if (!TextSearch.IsIdentifierPart(text[index]))
                return false;

            var wordStart = index;
            while (wordStart > 0 && TextSearch.IsIdentifierPart(text[wordStart - 1]))
                wordStart--;

            if (wordStart > 0 && text[wordStart - 1] == '$')
                return true;

            if (wordStart > 0 && text[wordStart - 1] == '|')
            {
                index = wordStart - 2;
                continue;
            }

            return false;
        }

        return false;
    }

    private static TemplateContext? ResolveLoopOption(string text, int offset)
    {
        var openParen = InnermostOpenParen(text, offset);
        if (openParen < 0)
            return null;

        var token = TokenBeforeParen(text, openParen);
        if (token is null || !MixinTemplateCatalog.Loops.Any(entry => entry.Label == token))
            return null;

        var segmentStart = FindLastTopLevelComma(text, openParen + 1, offset, trackAngles: false) + 1;
        if (segmentStart < openParen + 1)
            segmentStart = openParen + 1;

        var raw = text[segmentStart..offset];
        var leading = raw.Length - raw.TrimStart().Length;
        var trimmed = raw.TrimStart();
        if (trimmed.Length > 0)
        {
            if (!trimmed.All(TextSearch.IsIdentifierPart))
                return null;
            if (!MixinTemplateCatalog.LoopOptions.Any(entry => entry.Label.StartsWith(trimmed, StringComparison.Ordinal)))
                return null;
        }

        var start = segmentStart + leading;
        var end = ScanForwardIdent(text, offset);
        return new TemplateContext(MixinTemplateCatalog.LoopOptions, start, end);
    }

    private static TemplateContext? ResolveRuleSelector(string text, int offset)
    {
        var openParen = InnermostOpenParen(text, offset);
        if (openParen < 0)
            return null;

        if (TokenBeforeParen(text, openParen) != "$rule")
            return null;

        var lastComma = FindLastTopLevelComma(text, openParen + 1, offset, trackAngles: false);
        if (lastComma < 0)
            return null;

        var segmentStart = lastComma + 1;
        var raw = text[segmentStart..offset];
        var leading = raw.Length - raw.TrimStart().Length;
        var trimmed = raw.TrimStart();
        if (trimmed.Length > 0)
        {
            if (!trimmed.All(IsSelectorChar))
                return null;
            if (!MixinTemplateCatalog.RuleSelectors.Any(entry => entry.Label.StartsWith(trimmed, StringComparison.Ordinal)))
                return null;
        }

        var start = segmentStart + leading;
        var end = offset;
        while (end < text.Length && IsSelectorChar(text[end]))
            end++;

        return new TemplateContext(MixinTemplateCatalog.RuleSelectors, start, end);
    }

    private static string? TokenBeforeParen(string text, int openParen)
    {
        var i = openParen - 1;
        while (i >= 0 && char.IsWhiteSpace(text[i]))
            i--;
        if (i < 0)
            return null;

        var end = i + 1;
        while (i >= 0 && TextSearch.IsIdentifierPart(text[i]))
            i--;

        var start = i + 1;
        if (start == end)
            return null;
        if (start > 0 && text[start - 1] == '$')
            start--;

        return text[start..end];
    }

    private static int InnermostOpenParen(string text, int offset)
    {
        var stack = new Stack<int>();
        var i = 0;
        while (i < offset)
        {
            if (TrySkipLiteralOrComment(text, i, out var end, out _))
            {
                if (end > offset)
                    break;
                i = end;
                continue;
            }

            if (text[i] == '(')
                stack.Push(i);
            else if (text[i] == ')' && stack.Count > 0)
                stack.Pop();

            i++;
        }

        return stack.Count > 0 ? stack.Peek() : -1;
    }

    // Returns the index of the last comma inside the range, or -1 if there is none.
    private static int FindLastTopLevelComma(string text, int start, int end, bool trackAngles)
    {
        var last = -1;
        var paren = 0;
        var bracket = 0;
        var brace = 0;
        var angle = 0;
        var i = start;
        while (i < end)
        {
            if (TrySkipLiteralOrComment(text, i, out var skipEnd, out _))
            {
                if (skipEnd > end)
                    break;
                i = skipEnd;
                continue;
            }

            var c = text[i];
            if (c == '(') paren++;
            else if (c == ')' && paren > 0) paren--;
            else if (c == '[') bracket++;
            else if (c == ']' && bracket > 0) bracket--;
            else if (c == '{') brace++;
            else if (c == '}' && brace > 0) brace--;
            else if (trackAngles && c == '<') angle++;
            else if (trackAngles && c == '>' && angle > 0) angle--;
            else if (c == ',' && paren == 0 && bracket == 0 && brace == 0 && angle == 0)
                last = i;

            i++;
        }

        return last;
    }

    private static ScanResult Scan(string text, int offset)
    {
        var result = new ScanResult();
        var stack = new Stack<bool>();
        var inHeader = false;
        var headerStart = -1;
        var i = 0;

        while (i < offset)
        {
            if (TrySkipLiteralOrComment(text, i, out var end, out var closed))
            {
                if (end > offset || (!closed && end >= offset))
                {
                    result.InLiteralOrComment = true;
                    break;
                }
                i = end;
                continue;
            }

            var c = text[i];
            if (TextSearch.IsIdentifierStart(c))
            {
                var start = i;
                i++;
                while (i < offset && TextSearch.IsIdentifierPart(text[i]))
                    i++;

                if (stack.Count == 0 && !inHeader && text[start..i] == "mixin")
                {
                    inHeader = true;
                    headerStart = start;
                }
                continue;
            }

            if (c == '{')
            {
                if (stack.Count == 0 && inHeader)
                {
                    stack.Push(true);
                    inHeader = false;
                    result.BodyStart = i + 1;
                }
                else
                {
                    stack.Push(false);
                }
                i++;
                continue;
            }

            if (c == '}')
            {
                if (stack.Count > 0)
                    stack.Pop();
                i++;
                continue;
            }

            i++;
        }

        result.InHeader = inHeader && stack.Count == 0;
        result.HeaderStart = headerStart;
        result.InMixinBody = stack.Contains(true);
        result.AtMixinBodyLevel = stack.Count > 0 && stack.Peek();
        return result;
    }

    private static (string Word, int WordEnd)? ActiveHeaderClause(string text, int headerStart, int offset)
    {
        var i = headerStart + "mixin".Length;
        var parenDepth = 0;
        string? clause = null;
        var clauseStart = -1;
        var clauseEnd = -1;

        while (i < offset)
        {
            if (TrySkipLiteralOrComment(text, i, out var end, out _))
            {
                if (end > offset)
                    break;
                i = end;
                continue;
            }

            var c = text[i];
            if (c == '(')
            {
                parenDepth++;
                i++;
                continue;
            }
            if (c == ')' && parenDepth > 0)
            {
                parenDepth--;
                i++;
                continue;
            }
            if (parenDepth == 0 && c == ';')
            {
                clause = null;
                i++;
                continue;
            }

            if (TextSearch.IsIdentifierStart(c))
            {
                var start = i;
                i++;
                while (i < offset && TextSearch.IsIdentifierPart(text[i]))
                    i++;
                if (parenDepth == 0)
                {
                    var word = text[start..i];
                    if (word is "for" or "requires" or "includes" or "where")
                    {
                        clause = word;
                        clauseStart = i;
                        clauseEnd = i;
                    }
                }
                continue;
            }

            i++;
        }

        return clause is null ? null : (clause, clauseEnd);
    }

    private static bool TryDollarTokenAt(string text, int offset, out string label, out int start, out int end)
    {
        label = "";
        start = end = offset;

        if (offset < text.Length && text[offset] == '$')
        {
            start = offset;
            end = ScanForwardIdent(text, offset + 1);
            if (end == offset + 1)
                return false;
            label = text[start..end];
            return true;
        }

        int wordStart;
        if (offset > 0 && TextSearch.IsIdentifierPart(text[offset - 1]))
        {
            wordStart = offset;
            while (wordStart > 0 && TextSearch.IsIdentifierPart(text[wordStart - 1]))
                wordStart--;
        }
        else if (offset < text.Length && TextSearch.IsIdentifierPart(text[offset]))
        {
            wordStart = offset;
        }
        else
        {
            return false;
        }

        if (wordStart == 0 || text[wordStart - 1] != '$')
            return false;

        start = wordStart - 1;
        end = ScanForwardIdent(text, wordStart);
        label = text[start..end];
        return true;
    }

    private static bool TryTransformTokenAt(string text, int offset, out string name, out int start, out int end)
    {
        name = "";
        start = end = offset;

        int wordStart;
        if (offset > 0 && TextSearch.IsIdentifierPart(text[offset - 1]))
        {
            wordStart = offset;
            while (wordStart > 0 && TextSearch.IsIdentifierPart(text[wordStart - 1]))
                wordStart--;
        }
        else if (offset < text.Length && TextSearch.IsIdentifierPart(text[offset]))
        {
            wordStart = offset;
        }
        else
        {
            return false;
        }

        start = wordStart;
        end = ScanForwardIdent(text, wordStart);
        var before = wordStart - 1;
        while (before >= 0 && char.IsWhiteSpace(text[before]))
            before--;
        if (before < 0 || text[before] != '|')
            return false;
        if (!LooksLikeDollarReceiver(text, before - 1))
            return false;

        name = text[start..end];
        return true;
    }

    private static bool TryRuleSelectorAt(string text, int offset, out string selector, out int start, out int end)
    {
        selector = "";
        start = end = offset;

        var openParen = InnermostOpenParen(text, offset);
        if (openParen < 0 || TokenBeforeParen(text, openParen) != "$rule")
            return false;

        var lastComma = FindLastTopLevelComma(text, openParen + 1, offset, trackAngles: false);
        if (lastComma < 0)
            return false;

        var segmentStart = lastComma + 1;
        var tokenStart = offset;
        while (tokenStart > segmentStart && IsSelectorChar(text[tokenStart - 1]))
            tokenStart--;
        while (tokenStart < offset && !IsSelectorChar(text[tokenStart]))
            tokenStart++;
        if (tokenStart == offset)
            return false;
        if (text[segmentStart..tokenStart].Any(c => !char.IsWhiteSpace(c)))
            return false;

        var tokenEnd = offset;
        while (tokenEnd < text.Length && IsSelectorChar(text[tokenEnd]))
            tokenEnd++;

        start = tokenStart;
        end = tokenEnd;
        selector = text[start..end];
        return true;
    }

    private static bool TryLoopOptionAt(string text, int offset, out string name, out int start, out int end)
    {
        name = "";
        start = end = offset;

        var openParen = InnermostOpenParen(text, offset);
        if (openParen < 0)
            return false;
        var token = TokenBeforeParen(text, openParen);
        if (token is null || !MixinTemplateCatalog.Loops.Any(entry => entry.Label == token))
            return false;

        var lastComma = FindLastTopLevelComma(text, openParen + 1, offset, trackAngles: false);
        var segmentStart = lastComma < 0 ? openParen + 1 : lastComma + 1;

        int wordStart;
        if (offset > 0 && TextSearch.IsIdentifierPart(text[offset - 1]))
        {
            wordStart = offset;
            while (wordStart > segmentStart && TextSearch.IsIdentifierPart(text[wordStart - 1]))
                wordStart--;
        }
        else
        {
            return false;
        }

        if (text[segmentStart..wordStart].Any(c => !char.IsWhiteSpace(c)))
            return false;

        var wordEnd = ScanForwardIdent(text, wordStart);
        var after = wordEnd;
        while (after < text.Length && char.IsWhiteSpace(text[after]))
            after++;
        if (after >= text.Length || text[after] != ':')
            return false;

        start = wordStart;
        end = wordEnd;
        name = text[start..end];
        return true;
    }

    private static bool TrySkipLiteralOrComment(string text, int index, out int end, out bool closed)
    {
        end = index;
        closed = false;
        if (index >= text.Length)
            return false;

        var c = text[index];
        if (c == '/' && index + 1 < text.Length)
        {
            if (text[index + 1] == '/')
            {
                var i = index + 2;
                while (i < text.Length && text[i] != '\n')
                    i++;
                end = i;
                closed = i < text.Length;
                return true;
            }

            if (text[index + 1] == '*')
            {
                var close = text.IndexOf("*/", index + 2, StringComparison.Ordinal);
                if (close < 0)
                {
                    end = text.Length;
                    closed = false;
                }
                else
                {
                    end = close + 2;
                    closed = true;
                }
                return true;
            }
        }

        if (c is '"' or '\'')
        {
            var quote = c;
            var i = index + 1;
            while (i < text.Length)
            {
                if (text[i] == '\\' && i + 1 < text.Length)
                {
                    i += 2;
                    continue;
                }
                if (text[i] == quote)
                {
                    end = i + 1;
                    closed = true;
                    return true;
                }
                i++;
            }

            end = text.Length;
            closed = false;
            return true;
        }

        return false;
    }

    // Only used by the receiver lookback, where comments inside an expression are not expected.
    private static bool TrySkipLiteralOrCommentBackward(string text, int index, out int start)
    {
        start = index;
        if (index < 0)
            return false;

        if (text[index] is '"' or '\'')
        {
            var quote = text[index];
            var i = index - 1;
            while (i >= 0)
            {
                if (text[i] == quote)
                {
                    var backslashes = 0;
                    var j = i - 1;
                    while (j >= 0 && text[j] == '\\')
                    {
                        backslashes++;
                        j--;
                    }
                    if (backslashes % 2 == 0)
                    {
                        start = i;
                        return true;
                    }
                }
                i--;
            }
        }

        return false;
    }

    private static int ScanForwardIdent(string text, int offset)
    {
        var end = Math.Clamp(offset, 0, text.Length);
        while (end < text.Length && TextSearch.IsIdentifierPart(text[end]))
            end++;
        return end;
    }

    private static bool IsSelectorChar(char c) => char.IsLetterOrDigit(c) || c is '_' or '?' or '*' or '[' or ']' or ':';

    private static OmniSharp.Extensions.LanguageServer.Protocol.Models.Range RangeOf(string text, int start, int end)
    {
        var (startLine, startCharacter) = PositionOf(text, start);
        var (endLine, endCharacter) = PositionOf(text, end);
        return new OmniSharp.Extensions.LanguageServer.Protocol.Models.Range(startLine, startCharacter, endLine, endCharacter);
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
