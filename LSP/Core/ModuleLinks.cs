using OmniSharp.Extensions.LanguageServer.Protocol;
using Socordia.CodeAnalysis.AST;
using Socordia.Semantics.Modules;

namespace Socordia.LSP.Core;

// Shared LSP helpers for overlay freshness and import path span lookup grounded in Socordia.Semantics.Modules.
internal static class ModuleLinks
{
    public static bool IsCurrent(BufferManager bufferManager, CompilationUnit unit) =>
        bufferManager.GetText(DocumentUri.FromFileSystemPath(unit.Document.Name)) is not { } overlay
        || overlay == unit.Document.Text;

    // Resolves the exact span of the dotted import path (excluding `import `, whitespace, and trailing `.*` or `;`).
    // Prefers the AST expression span; falls back to scanning inside the statement span while skipping comments and
    // string literals so wildcard imports (whose expression node has no span) still map accurately.
    public static (int Start, int End)? PathSpanOf(CompilationUnit unit, ModuleImportInfo import)
    {
        if (import.PathSpan is { } pathSpan && MatchesText(unit.Document.Text, pathSpan.Start, pathSpan.End, import.Path))
            return (pathSpan.Start, pathSpan.End);

        if (import.StatementSpan is not { } statementSpan)
            return null;

        var text = unit.Document.Text;
        var limit = Math.Clamp(statementSpan.End, 0, text.Length);
        var start = Math.Clamp(statementSpan.Start, 0, limit);
        var scanner = new CodeScanner();
        var index = start;

        // Skip the leading `import` keyword (and any trivia inside the statement range).
        var sawImport = false;
        while (index < limit)
        {
            if (!scanner.IsCode(text, ref index, limit))
            {
                index++;
                continue;
            }

            var c = text[index];
            if (!sawImport)
            {
                if (TextSearch.IsIdentifierStart(c)
                    && string.CompareOrdinal(text, index, "import", 0, 6) == 0
                    && (index + 6 >= limit || !TextSearch.IsIdentifierPart(text[index + 6])))
                {
                    sawImport = true;
                    index += 6;
                    continue;
                }

                index++;
                continue;
            }

            if (char.IsWhiteSpace(c))
            {
                index++;
                continue;
            }

            // Read the dotted path segments as written, skipping embedded comments/whitespace around dots.
            var pathStart = -1;
            var pathEnd = -1;
            var matched = true;
            var segments = import.Path.Split('.');
            for (var seg = 0; seg < segments.Length; seg++)
            {
                while (index < limit)
                {
                    if (!scanner.IsCode(text, ref index, limit))
                    {
                        index++;
                        continue;
                    }

                    if (!char.IsWhiteSpace(text[index]))
                        break;

                    index++;
                }

                if (seg > 0)
                {
                    if (index >= limit || text[index] != '.')
                    {
                        matched = false;
                        break;
                    }

                    index++;
                    while (index < limit)
                    {
                        if (!scanner.IsCode(text, ref index, limit))
                        {
                            index++;
                            continue;
                        }

                        if (!char.IsWhiteSpace(text[index]))
                            break;

                        index++;
                    }
                }

                var segment = segments[seg];
                if (index + segment.Length > limit
                    || string.CompareOrdinal(text, index, segment, 0, segment.Length) != 0
                    || (index + segment.Length < limit && TextSearch.IsIdentifierPart(text[index + segment.Length])))
                {
                    matched = false;
                    break;
                }

                if (seg == 0)
                    pathStart = index;

                pathEnd = index + segment.Length;
                index += segment.Length;
            }

            return matched && pathStart >= 0 ? (pathStart, pathEnd) : null;
        }

        return null;
    }

    private static bool MatchesText(string text, int start, int end, string expected)
    {
        if (start < 0 || end > text.Length || end - start != expected.Length)
            return false;

        return string.CompareOrdinal(text, start, expected, 0, expected.Length) == 0;
    }
}
