using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.Parsing;

namespace Socordia.LSP.Core;

// The messages a document shows. A parse collects the macros of the project's other documents as well, and a message
// about one of them carries the position of that file: published here, its line and column would land in a document
// that does not hold the problem. A message without a position belongs to the parse as a whole and stays.
public static class DiagnosticsFilter
{
    public static IEnumerable<Message> OfDocument(CompilationUnit unit) =>
        unit.Messages.Where(message => message.Range?.File is not { } file
                                       || string.Equals(file.Name, unit.Document.Name, StringComparison.OrdinalIgnoreCase));
}