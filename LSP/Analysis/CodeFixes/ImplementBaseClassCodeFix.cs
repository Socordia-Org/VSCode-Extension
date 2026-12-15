using Socordia.CodeAnalysis.AST;

namespace Socordia.LSP.Analysis;

// Repairs SOC021 and SOC022 by adding the missing override methods of the base class.
public sealed class ImplementBaseClassCodeFix : ICodeFixProvider
{
    public IReadOnlyList<string> FixableDiagnosticIds { get; } =
        [BaseClassOverrideAnalyzer.AbstractDescriptor.Id, BaseClassOverrideAnalyzer.VirtualDescriptor.Id];

    public IEnumerable<CodeFix> Fix(Finding finding, string documentText) =>
        ImplementMembersWriter.Create(finding, documentText, "Implement base members of");
}
