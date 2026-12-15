using Socordia.CodeAnalysis.AST;

namespace Socordia.LSP.Analysis;

// Repairs SOC020 by adding the missing methods of the named interface.
public sealed class ImplementInterfaceCodeFix : ICodeFixProvider
{
    public IReadOnlyList<string> FixableDiagnosticIds { get; } = [InterfaceImplementationAnalyzer.Descriptor.Id];

    public IEnumerable<CodeFix> Fix(Finding finding, string documentText) =>
        ImplementMembersWriter.Create(finding, documentText, "Implement interface");
}
