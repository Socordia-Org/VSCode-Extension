using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.LSP.Handlers;
using Socordia.Semantics.Binding;

namespace Socordia.LSP.Core;

public sealed record NamedArgumentCallInfo(
    string Callee,
    int CalleeStart,
    int OpenParenthesis,
    int PositionalCount,
    IReadOnlyList<string> NamedArguments,
    string? CurrentNamedArgument,
    bool AtArgumentNamePosition,
    string Prefix);

// Offers the parameter names of a call as named arguments. Only names that are still free in at least one overload
// that fits the arguments already written are offered.
public static class NamedArgumentCompletion
{
    public static IReadOnlyList<CompletionItem> GetItems(string text, int offset, CompilationUnit buffer,
        BufferManager buffers, Workspace workspace, IEnumerable<string> assemblies)
    {
        if (!TryGetCallInfo(text, offset, out var info) || !info.AtArgumentNamePosition)
            return [];

        var overloads = Overloads(text, info, buffer, buffers, workspace, assemblies.ToList());
        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var overload in overloads)
        {
            if (FreeNames(overload, info) is not { } free)
                continue;

            foreach (var name in free)
            {
                if (info.Prefix.Length > 0 && !name.StartsWith(info.Prefix, StringComparison.Ordinal))
                    continue;
                if (seen.Add(name))
                    names.Add(name);
            }
        }

        return names.Select(name => new CompletionItem
        {
            Label = name,
            Kind = CompletionItemKind.Variable,
            InsertText = $"{name}: "
        }).ToList();
    }

    // Reads the call around the caret: the callee, the arguments already completed and the argument being typed.
    public static bool TryGetCallInfo(string text, int offset, out NamedArgumentCallInfo info)
    {
        info = null!;
        offset = Math.Clamp(offset, 0, text.Length);

        var open = FindOpenParenthesis(text, offset);
        if (open < 0)
            return false;

        if (!CalleeBefore(text, open, out var callee, out var calleeStart))
            return false;

        var positional = 0;
        var named = new List<string>();
        var segmentStart = open + 1;
        var depth = 0;
        char quote = '\0';
        var lineComment = false;
        var blockComment = false;

        for (var i = open + 1; i < offset; i++)
        {
            var c = text[i];

            if (lineComment)
            {
                if (c == '\n')
                    lineComment = false;
                continue;
            }

            if (blockComment)
            {
                if (c == '*' && i + 1 < offset && text[i + 1] == '/')
                {
                    blockComment = false;
                    i++;
                }
                continue;
            }

            if (quote != '\0')
            {
                if (c == '\\')
                {
                    i++;
                    continue;
                }
                if (c == quote)
                    quote = '\0';
                continue;
            }

            if (c == '/' && i + 1 < offset)
            {
                if (text[i + 1] == '/')
                {
                    lineComment = true;
                    i++;
                    continue;
                }
                if (text[i + 1] == '*')
                {
                    blockComment = true;
                    i++;
                    continue;
                }
            }

            if (c is '"' or '\'')
            {
                quote = c;
                continue;
            }

            if (c is '(' or '[' or '{')
            {
                depth++;
                continue;
            }

            if (c is ')' or ']' or '}')
            {
                if (depth > 0)
                    depth--;
                continue;
            }

            if (c == ',' && depth == 0)
            {
                CountArgument(text[segmentStart..i], ref positional, named);
                segmentStart = i + 1;
            }
        }

        var current = text[segmentStart..offset];
        var atName = false;
        var prefix = string.Empty;
        string? currentNamed = null;

        if (TryParseNamed(current, out var currentName))
        {
            currentNamed = currentName;
        }
        else
        {
            var trimmed = current.Trim();
            if (trimmed.Length == 0 || IsIdentifier(trimmed))
            {
                atName = true;
                prefix = trimmed;
            }
        }

        info = new NamedArgumentCallInfo(callee, calleeStart, open, positional, named, currentNamed, atName, prefix);
        return true;
    }

    private static void CountArgument(string text, ref int positional, List<string> named)
    {
        if (TryParseNamed(text, out var name))
            named.Add(name);
        else if (text.Trim().Length > 0)
            positional++;
    }

    private static bool TryParseNamed(string text, out string name)
    {
        name = string.Empty;
        var index = 0;
        while (index < text.Length && char.IsWhiteSpace(text[index])) index++;
        if (index >= text.Length || !IsIdentifierStart(text[index]))
            return false;

        var start = index;
        index++;
        while (index < text.Length && IsIdentifierPart(text[index])) index++;
        name = text[start..index];

        while (index < text.Length && char.IsWhiteSpace(text[index])) index++;
        return index < text.Length && text[index] == ':' && (index + 1 >= text.Length || text[index + 1] != ':');
    }

    private static bool IsIdentifier(string text)
    {
        if (text.Length == 0 || !IsIdentifierStart(text[0]))
            return false;
        for (var i = 1; i < text.Length; i++)
            if (!IsIdentifierPart(text[i]))
                return false;
        return true;
    }

    private static bool IsIdentifierStart(char c) => char.IsLetter(c) || c == '_';

    private static bool IsIdentifierPart(char c) => char.IsLetterOrDigit(c) || c == '_';

    private static int FindOpenParenthesis(string text, int offset)
    {
        var stack = new Stack<int>();
        char quote = '\0';
        var lineComment = false;
        var blockComment = false;

        for (var i = 0; i < offset; i++)
        {
            var c = text[i];

            if (lineComment)
            {
                if (c == '\n')
                    lineComment = false;
                continue;
            }

            if (blockComment)
            {
                if (c == '*' && i + 1 < offset && text[i + 1] == '/')
                {
                    blockComment = false;
                    i++;
                }
                continue;
            }

            if (quote != '\0')
            {
                if (c == '\\')
                {
                    i++;
                    continue;
                }
                if (c == quote)
                    quote = '\0';
                continue;
            }

            if (c == '/' && i + 1 < offset)
            {
                if (text[i + 1] == '/')
                {
                    lineComment = true;
                    i++;
                    continue;
                }
                if (text[i + 1] == '*')
                {
                    blockComment = true;
                    i++;
                    continue;
                }
            }

            if (c is '"' or '\'')
            {
                quote = c;
                continue;
            }

            if (c is '(' or '[' or '{')
            {
                stack.Push(i);
                continue;
            }

            if (c is ')' or ']' or '}')
            {
                if (stack.Count > 0 && Matches(text[stack.Peek()], c))
                    stack.Pop();
            }
        }

        foreach (var index in stack)
            if (text[index] == '(')
                return index;

        return -1;
    }

    private static bool Matches(char open, char close) =>
        open == '(' && close == ')' || open == '[' && close == ']' || open == '{' && close == '}';

    private static bool CalleeBefore(string text, int open, out string callee, out int start)
    {
        callee = string.Empty;
        start = open;

        var end = open;
        if (end > 0 && text[end - 1] == '>')
            end = SkipTypeArguments(text, end);

        start = end;
        while (start > 0 && IsIdentifierPart(text[start - 1])) start--;
        if (start == end)
            return false;

        callee = text[start..end];
        return true;
    }

    private static string? ReceiverBefore(string text, int calleeStart)
    {
        var index = Math.Clamp(calleeStart, 0, text.Length);
        while (index > 0 && char.IsWhiteSpace(text[index - 1])) index--;

        if (index == 0 || text[index - 1] != '.')
            return null;

        var end = index - 1;
        var start = end;
        while (start > 0 && (char.IsLetterOrDigit(text[start - 1]) || text[start - 1] is '_' or '.')) start--;
        return start < end ? text[start..end] : null;
    }

    private static string? TypeBeforeConstructorCall(string text, int calleeStart)
    {
        var index = Math.Clamp(calleeStart, 0, text.Length);
        while (index > 0 && char.IsWhiteSpace(text[index - 1])) index--;

        if (index < 2 || text[index - 1] != ':' || text[index - 2] != ':')
            return null;

        var end = index - 2;
        if (end > 0 && text[end - 1] == '>')
            end = SkipTypeArguments(text, end);

        var start = end;
        while (start > 0 && IsIdentifierPart(text[start - 1])) start--;
        return start < end ? text[start..end] : null;
    }

    private static int SkipTypeArguments(string text, int end)
    {
        var depth = 0;
        for (var i = end - 1; i >= 0; i--)
        {
            if (text[i] == '>') depth++;
            else if (text[i] == '<' && --depth == 0)
                return i;
        }
        return end;
    }

    private static List<FunctionSignature> Overloads(string text, NamedArgumentCallInfo info, CompilationUnit buffer,
        BufferManager buffers, Workspace workspace, List<string> assemblies)
    {
        var receiver = ReceiverBefore(text, info.CalleeStart);
        var constructorType = receiver is null ? TypeBeforeConstructorCall(text, info.CalleeStart) : null;

        return SemanticOverloads.ForCall(buffers, workspace, buffer, assemblies, info.OpenParenthesis, info.Callee,
            receiver, constructorType);
    }

    private static List<string>? FreeNames(FunctionSignature signature, NamedArgumentCallInfo info)
    {
        var parameters = signature.ArgumentParameters;
        var argumentNames = new List<string?>(info.PositionalCount + info.NamedArguments.Count);
        argumentNames.AddRange(Enumerable.Repeat<string?>(null, info.PositionalCount));
        argumentNames.AddRange(info.NamedArguments);

        if (!ArgumentBinder.TryBindNames(parameters, argumentNames, allowMissingRequired: true,
                out var binding, out _))
            return null;

        var names = signature.ParameterNames;
        var used = binding.ParameterOf.Where(index => index >= 0).ToHashSet();
        return names.Where((_, index) => !used.Contains(index)).ToList();
    }
}
