using System.Collections.Concurrent;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.Parsing;

namespace Socordia.LSP.Core;

// Parses the macro and mixin sources of referenced libraries one by one. A library can be newer than the server, so a
// source that fails is skipped, remembered by its hash and reported once.
public static class LibrarySources
{
    private static readonly ConcurrentDictionary<string, bool> Failed = new(StringComparer.Ordinal);

    public static CompilationUnit? Parse(string source)
    {
        var hash = HungFiles.Hash(source);

        if (Failed.ContainsKey(hash))
            return null;

        var unit = SafeParser.Parse(source);

        if (unit.Messages.FirstOrDefault(message => message.Severity == MessageSeverity.Error) is not { } error)
            return unit;

        if (Failed.TryAdd(hash, true))
        {
            Console.Error.WriteLine("Socordia: a macro or mixin source of a referenced library is skipped, because "
                                    + $"this language server can not read it: {error.Text}");
        }

        return null;
    }
}
