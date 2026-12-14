using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.Parsing;

namespace Socordia.LSP.Analysis;

// The editor's severity for a message or a rule. Every level is kept: a hint or an info that is published as an error
// reads as a defect of the code, although the rule only suggests something.
public static class SeverityMap
{
    public static DiagnosticSeverity Of(MessageSeverity severity) => severity switch
    {
        MessageSeverity.Error => DiagnosticSeverity.Error,
        MessageSeverity.Warning => DiagnosticSeverity.Warning,
        MessageSeverity.Info => DiagnosticSeverity.Information,
        _ => DiagnosticSeverity.Hint
    };
}