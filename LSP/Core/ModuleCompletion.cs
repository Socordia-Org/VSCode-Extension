using System.Text.RegularExpressions;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;

namespace Socordia.LSP.Core;

// Completes an import path one segment at a time. `import |` offers the first segment of every module and namespace,
// `import My.|` offers the next segment, and `import My.Li|` narrows the next segment without ever showing a dot in
// the label itself.
public static class ModuleCompletion
{
    private static readonly Regex ModuleDeclaration = new(
        @"^\s*module\s+([A-Za-z_][A-Za-z0-9_.]*)\s*;",
        RegexOptions.Compiled | RegexOptions.Multiline);
    public static bool TryGetPrefix(string text, int offset, out string prefix)
    {
        prefix = string.Empty;

        if (offset <= 0 || offset > text.Length)
            return false;

        var lineStart = text.LastIndexOf('\n', Math.Max(offset - 1, 0)) + 1;
        var before = text[lineStart..offset];
        var trimmed = before.TrimStart();

        if (!trimmed.StartsWith("import", StringComparison.Ordinal))
            return false;

        var rest = trimmed["import".Length..];

        // `important` is an identifier, not the import keyword followed by a path.
        if (rest.Length > 0 && TextSearch.IsIdentifierPart(rest[0]))
            return false;

        // The import statement is complete, or the line holds something an import path cannot contain.
        if (rest.Contains(';') || rest.Any(c => !(char.IsLetterOrDigit(c) || c is '_' or '.' or ' ' or '\t')))
            return false;

        prefix = rest.Trim();
        return true;
    }

    public static IEnumerable<CompletionItem> GetItems(string prefix, string text, IEnumerable<CompilationUnit> units,
        IEnumerable<string> assemblies)
    {
        var modules = new HashSet<string>(StringComparer.Ordinal);

        // The current document may still fail to parse, so its module is read from the text as well.
        if (ModuleDeclaration.Match(text) is { Success: true } match)
            modules.Add(match.Groups[1].Value);

        foreach (var unit in units)
        {
            if (ModuleNames.Of(unit) is { Length: > 0 } module)
                modules.Add(module);
        }

        foreach (var ns in Utils.KnownNamespaces(assemblies))
            modules.Add(ns);

        var map = NamespaceMap.From(modules);

        var lastDot = prefix.LastIndexOf('.');
        var parent = lastDot >= 0 ? prefix[..lastDot] : string.Empty;
        var partial = lastDot >= 0 ? prefix[(lastDot + 1)..] : prefix;

        var segments = map.Resolve(parent)
            .Where(segment => segment.StartsWith(partial, StringComparison.OrdinalIgnoreCase))
            .OrderBy(segment => segment, StringComparer.Ordinal)
            .ToList();

        return segments.Select(segment => new CompletionItem
        {
            Label = segment,
            Kind = CompletionItemKind.Module,
            Detail = "module",
            LabelDetails = new CompletionItemLabelDetails { Detail = "module" }
        });
    }
}
