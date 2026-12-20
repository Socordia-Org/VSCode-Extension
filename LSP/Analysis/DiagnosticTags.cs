using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Socordia.LSP.Analysis;

// Editor tags for findings whose code is present but has no effect. The editor fades tagged diagnostics out, which
// is how unreachable code reads gray instead of red.
public static class DiagnosticTags
{
    public static Container<DiagnosticTag>? For(string? ruleId) =>
        ruleId == UnreachableCodeAnalyzer.Descriptor.Id
            ? new Container<DiagnosticTag>(DiagnosticTag.Unnecessary)
            : null;
}
